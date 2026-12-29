using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Amazon;
using Amazon.Runtime;
using Amazon.Runtime.Credentials;
using Amazon.S3;
using Amazon.S3.Model;
using Amazon.SecurityToken;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CLSR.Rooms
{
    public enum PutResult
    {
        /// <summary>The store confirmed these exact bytes.</summary>
        Saved,
        /// <summary>Something is already there under this name. Only a verifier may say whether it is the same.</summary>
        Exists,
        /// <summary>Worth another try with the same name and bytes.</summary>
        Retry,
        /// <summary>Another try would fail the same way.</summary>
        Refused,
    }

    /// <summary>Where finished records go. Write-once: nothing here can overwrite, list or delete.</summary>
    public interface IObjectStore
    {
        /// <summary>Null when a recorded game may start.</summary>
        Task<string> Problem(CancellationToken stop);
        Task<(PutResult result, string code)> PutNew(Upload upload, CancellationToken stop);
        /// <summary>True: the same length and checksum. False: something else. Null: there is no verifier.</summary>
        Task<bool?> Matches(Upload upload, CancellationToken stop);
    }

    /// <summary>
    /// The private bucket. Credentials come from the SDK's own chain (a workload role); this program has no setting for
    /// a key. The upload role can only create new objects; reading a checksum needs the separate verifier role.
    /// </summary>
    public sealed class S3ObjectStore : IObjectStore, IDisposable
    {
        private readonly RoomOptions options;
        private readonly AmazonS3Client uploads;
        private AmazonS3Client verifier;

        public S3ObjectStore(RoomOptions options)
        {
            this.options = options;
            uploads = new AmazonS3Client(Config());
        }

        private AmazonS3Config Config() => new()
        {
            RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region), MaxErrorRetry = 0, Timeout = TimeSpan.FromSeconds(30), // the outbox owns every retry
        };

        public async Task<string> Problem(CancellationToken stop)
        {
            try
            {
                AWSCredentials identity = DefaultAWSCredentialsIdentityResolver.GetCredentials();
                ImmutableCredentials found = await identity.GetCredentialsAsync().WaitAsync(TimeSpan.FromSeconds(10), stop);
                return found == null || !found.UseToken ? "identity_not_temporary" : null; // long-lived keys are not accepted for a study
            }
            catch (Exception problem) when (problem is AmazonClientException or TimeoutException) { return "identity_unavailable"; }
        }

        public async Task<(PutResult, string)> PutNew(Upload upload, CancellationToken stop)
        {
            using var body = new MemoryStream(upload.Bytes, false);
            var request = new PutObjectRequest
            {
                BucketName = options.Bucket, Key = upload.Key, InputStream = body, ContentType = "text/csv; charset=utf-8", AutoCloseStream = false, IfNoneMatch = "*",
                ChecksumAlgorithm = ChecksumAlgorithm.SHA256, ChecksumSHA256 = Convert.ToBase64String(Convert.FromHexString(upload.Sha256)),
                ServerSideEncryptionMethod = options.KmsKey == null ? ServerSideEncryptionMethod.AES256 : ServerSideEncryptionMethod.AWSKMS,
            };
            if (options.KmsKey != null) request.ServerSideEncryptionKeyManagementServiceKeyId = options.KmsKey;
            try
            {
                PutObjectResponse response = await uploads.PutObjectAsync(request, stop);
                return response.HttpStatusCode == HttpStatusCode.OK && response.ChecksumSHA256 == request.ChecksumSHA256 ? (PutResult.Saved, null) : (PutResult.Retry, "unconfirmed");
            }
            catch (AmazonS3Exception problem)
            {
                int status = (int)problem.StatusCode;
                string code = "s3_" + status;
                return status == 412 ? (PutResult.Exists, code) : status == 409 || status == 408 || status == 429 || status >= 500 || status == 0 ? (PutResult.Retry, code) :
                    status is 401 or 403 ? (PutResult.Retry, code) : (PutResult.Refused, code); // a rotated identity can cause a passing 403
            }
            catch (AmazonClientException) { return (PutResult.Retry, "transport"); }
        }

        public async Task<bool?> Matches(Upload upload, CancellationToken stop)
        {
            if (options.VerifyRole == null) return null;
            try
            {
                verifier ??= new AmazonS3Client(new AssumeRoleAWSCredentials(DefaultAWSCredentialsIdentityResolver.GetCredentials(), options.VerifyRole, "clsr-rooms-verify"), Config());
                GetObjectMetadataResponse head = await verifier.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = options.Bucket, Key = upload.Key, ChecksumMode = ChecksumMode.ENABLED }, stop);
                if (string.IsNullOrEmpty(head.ChecksumSHA256)) return null;
                return head.ContentLength == upload.Length && head.ChecksumSHA256 == Convert.ToBase64String(Convert.FromHexString(upload.Sha256));
            }
            catch (AmazonServiceException) { return null; }
            catch (AmazonClientException) { return null; }
        }

        public void Dispose()
        {
            uploads.Dispose();
            verifier?.Dispose();
        }
    }

    /// <summary>A folder that behaves like the bucket, for invented data on a developer's computer.</summary>
    public sealed class LocalObjectStore : IObjectStore
    {
        private readonly string root;
        public LocalObjectStore(string root) => this.root = Path.GetFullPath(root);
        private string PathOf(Upload upload) => Path.Combine(root, upload.Key.Replace('/', Path.DirectorySeparatorChar));

        public Task<string> Problem(CancellationToken stop)
        {
            try { Directory.CreateDirectory(root); return Task.FromResult<string>(null); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return Task.FromResult("sink_unavailable"); }
        }

        public async Task<(PutResult, string)> PutNew(Upload upload, CancellationToken stop)
        {
            string path = PathOf(upload);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                await using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) await file.WriteAsync(upload.Bytes, stop);
                return (PutResult.Saved, null);
            }
            catch (IOException) when (File.Exists(path)) { return (PutResult.Exists, "exists"); }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return (PutResult.Retry, "sink"); }
        }

        public async Task<bool?> Matches(Upload upload, CancellationToken stop) => Secrets.Sha256(await File.ReadAllBytesAsync(PathOf(upload), stop)) == upload.Sha256;
    }

    /// <summary>
    /// The one worker that empties the outbox: also after a restart, with growing pauses, always the same name and the
    /// same bytes. It never touches a game or the support service.
    /// </summary>
    public sealed class DeliveryWorker : BackgroundService
    {
        private readonly RoomServices services;
        private readonly RoomRegistry registry;
        private readonly IObjectStore target;
        private readonly ILogger<DeliveryWorker> log;
        private readonly SemaphoreSlim wake = new(0, 1);
        private volatile string problem = "not_checked";
        private long checkedAt;

        public DeliveryWorker(RoomServices services, RoomRegistry registry, IObjectStore target, ILogger<DeliveryWorker> log)
        {
            this.services = services;
            this.registry = registry;
            this.target = target;
            this.log = log;
            services.UploadReady = () => { try { wake.Release(); } catch (SemaphoreFullException) { } };
            if (services.Options.Recording) registry.RecordingProblem = () => problem;
        }

        public string Readiness => services.Options.Recording ? problem ?? "ready" : "off";

        protected override async Task ExecuteAsync(CancellationToken stop)
        {
            if (target == null) return;
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await CheckIdentity(stop);
                    while (services.Store.Claim(services.Clock.Now) is Upload upload) await Deliver(upload, stop);
                    services.Store.PurgeReceipts(services.Clock.Now - services.Options.ReceiptDays * 86_400_000L);
                    await wake.WaitAsync(TimeSpan.FromSeconds(5), stop);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception failure) when (failure is not OutOfMemoryException)
                {
                    log.LogError("Research delivery had a problem ({Kind}) and goes on.", failure.GetType().Name);
                    try { await Task.Delay(5000, stop); } catch (OperationCanceledException) { return; }
                }
            }
        }

        /// <summary>Every five minutes: without a usable identity no recorded game may start.</summary>
        private async Task CheckIdentity(CancellationToken stop)
        {
            if (checkedAt != 0 && services.Clock.Now - checkedAt < (problem == null ? 300_000 : 30_000)) return;
            checkedAt = services.Clock.Now;
            string now = await target.Problem(stop);
            if (now != problem) log.LogInformation("Research delivery: {State}.", now ?? "ready");
            problem = now;
        }

        private async Task Deliver(Upload upload, CancellationToken stop)
        {
            var (result, code) = Secrets.Sha256(upload.Bytes) == upload.Sha256 ? await target.PutNew(upload, stop) : (PutResult.Refused, "staged_bytes_damaged");
            string status = result switch { PutResult.Saved => Upload.Saved, PutResult.Refused => Upload.Failed, _ => Upload.Pending };
            if (result == PutResult.Exists)
            {
                // Perhaps an earlier try of this very upload whose answer got lost. Only a matching checksum says so.
                bool? same = await target.Matches(upload, stop);
                status = same == true ? Upload.Saved : Upload.Quarantined;
                code = same == true ? null : same == false ? "different_object" : "unverified_object";
            }
            if (status == Upload.Pending && upload.Attempts >= services.Options.UploadAttempts) status = Upload.Failed;
            // 5 s, 10 s, 20 s … at most an hour, with up to half as much again at random
            double wait = Math.Min(3600, 5 * Math.Pow(2, Math.Min(20, upload.Attempts - 1))) * (1 + Random.Shared.NextDouble() / 2);
            services.Store.Settle(upload.SessionId, status, code, services.Clock.Now + (long)(wait * 1000), services.Clock.Now);
            registry.Delivered(upload.SessionId, status);
            if (status is Upload.Failed or Upload.Quarantined)
                log.LogError("ACTION NEEDED: research record {Session} is {Status} ({Code}). The staged copy is kept. See docs/OPERATIONS.md.", upload.SessionId, status, code);
        }

        public object Summary() => services.Store.Uploads().GroupBy(u => u.Status).ToDictionary(g => g.Key, g => g.Count());
    }
}
