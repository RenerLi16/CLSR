using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using CLSR.Online;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CLSR.Rooms
{
    /// <summary>
    /// HTTP in front of the rooms: exact origins, size and type limits, strict JSON, bearer credentials, admission
    /// limits and error codes. It writes no request line, header, code, body or address to any log.
    /// </summary>
    public sealed class RoomApi
    {
        private static readonly JsonSerializerOptions Strict = new()
        {
            IncludeFields = true, MaxDepth = 8, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false, NumberHandling = JsonNumberHandling.Strict,
        };
        private static readonly Dictionary<string, int> Statuses = new()
        {
            [RoomError.BadRequest] = 400, [RoomError.Answers] = 400, [RoomError.Events] = 400, [RoomError.Plan] = 400, [RoomError.Credential] = 401, [RoomError.Origin] = 403, [RoomError.NotOwner] = 403,
            [RoomError.NotFound] = 404, [RoomError.Denied] = 404, [RoomError.Closed] = 410, [RoomError.TooLarge] = 413, [RoomError.RateLimited] = 429, [RoomError.Unavailable] = 503, [RoomError.Recording] = 503,
        }; // everything else is a conflict with the present state: 409

        private readonly RoomOptions options;
        private readonly RoomRegistry registry;
        private readonly DeliveryWorker delivery;
        private readonly RoomServices services;
        private readonly ILogger<RoomApi> log;
        private readonly CancellationToken stopping;
        private readonly HashSet<string> origins;
        private readonly byte[] addressKey = RandomNumberGenerator.GetBytes(32);
        private readonly object limits = new();
        private readonly Dictionary<string, Bucket> admissions = new();
        private readonly Bucket allAdmissions = new(300, 5), allRequests = new(4000, 1000);

        public RoomApi(RoomServices services, RoomRegistry registry, DeliveryWorker delivery, IHostApplicationLifetime life, ILogger<RoomApi> log)
        {
            this.services = services;
            this.registry = registry;
            this.delivery = delivery;
            this.log = log;
            options = services.Options;
            origins = new HashSet<string>(options.Origins, StringComparer.Ordinal);
            stopping = life.ApplicationStopping;
        }

        public async Task Handle(HttpContext http)
        {
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.Vary = "Origin";
            try { await Route(http); }
            catch (RoomRefusal refusal) { await Refuse(http, refusal.Error, refusal.RetryAfterMs); }
            catch (Exception problem) when (problem is JsonException or BadHttpRequestException) { await Refuse(http, RoomError.BadRequest); }
            catch (StoreException) { await Refuse(http, RoomError.Unavailable, 1000); }
            catch (OperationCanceledException) { } // the device went away, or the service is stopping
            catch (Exception problem) when (problem is not OutOfMemoryException)
            {
                log.LogError("A request failed ({Kind}).", problem.GetType().Name); // never what it contained
                await Refuse(http, RoomError.Unavailable, 1000);
            }
        }

        private async Task Route(HttpContext http)
        {
            string path = http.Request.Path.Value ?? "", method = http.Request.Method;
            if (http.Request.QueryString.HasValue) throw new RoomRefusal(RoomError.NotFound);
            if (path == "/healthz" && method == "GET") { await Write(http, 200, new { status = "ok" }); return; }
            if (path == "/readyz" && method == "GET") { await Ready(http); return; }
            if (!path.StartsWith(RoomProtocol.Base + "/", StringComparison.Ordinal)) throw new RoomRefusal(RoomError.NotFound);

            string origin = http.Request.Headers.Origin.Count == 1 ? http.Request.Headers.Origin[0] : null;
            bool none = http.Request.Headers.Origin.Count == 0;
            if (origin != null && origins.Contains(origin)) http.Response.Headers.AccessControlAllowOrigin = origin;
            else if (!(none && options.AllowNoOrigin)) throw new RoomRefusal(RoomError.Origin); // unknown, repeated, opaque ("null") and missing ones alike
            if (method == "OPTIONS") { Preflight(http); return; }
            if (!options.Volatile && http.Request.Headers["X-Forwarded-Proto"].ToString() == "http") throw new RoomRefusal(RoomError.Origin);
            if (allRequests.Take(services.Clock.Now) is int wait and > 0) throw new RoomRefusal(RoomError.RateLimited, wait);

            if (path == RoomProtocol.Info)
            {
                if (method != "GET") throw new RoomRefusal(RoomError.NotFound);
                await Write(http, 200, registry.Info());
                return;
            }
            if (method != "POST") throw new RoomRefusal(RoomError.NotFound);
            switch (path)
            {
                case RoomProtocol.Create:
                    LimitAdmission(http);
                    await Write(http, 200, registry.Create(await Read<AdmissionRequest>(http)));
                    break;
                case RoomProtocol.Join:
                    LimitAdmission(http);
                    await Write(http, 200, registry.Join(await Read<AdmissionRequest>(http)));
                    break;
                case RoomProtocol.Resume:
                {
                    var (room, seat) = Seat(http);
                    await Write(http, 200, registry.Resume(room, seat, await Read<ResumeRequest>(http)));
                    break;
                }
                case RoomProtocol.Sync: await Sync(http); break;
                case RoomProtocol.Command:
                {
                    var (room, seat) = Seat(http);
                    await Write(http, 200, room.Command(seat, await Read<DisplayRequest>(http)));
                    break;
                }
                case RoomProtocol.Locale:
                {
                    var (room, seat) = Seat(http);
                    await Write(http, 200, room.SetLocale(seat, await Read<LocaleRequest>(http)));
                    break;
                }
                case RoomProtocol.Events:
                {
                    var (room, seat) = Seat(http);
                    await Write(http, 200, room.Events(seat, await Read<EventsRequest>(http)));
                    break;
                }
                default: throw new RoomRefusal(RoomError.NotFound);
            }
        }

        /// <summary>One versioned long poll. While it waits it holds no lock, no database connection and no thread.</summary>
        private async Task Sync(HttpContext http)
        {
            var (room, seat) = Seat(http);
            SyncRequest q = await Read<SyncRequest>(http);
            RoomReply reply = room.Sync(seat, q, out Task changed);
            if (reply == null)
            {
                using var ends = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, stopping);
                Task time = Task.Delay(TimeSpan.FromSeconds(RoomProtocol.PollHoldSeconds), ends.Token);
                await Task.WhenAny(changed ?? time, time);
                http.RequestAborted.ThrowIfCancellationRequested();
                ends.Cancel();
                reply = room.AfterWait(seat, q);
            }
            await Write(http, 200, reply);
        }

        private (Room room, int seat) Seat(HttpContext http)
        {
            string value = http.Request.Headers.Authorization.Count == 1 ? http.Request.Headers.Authorization[0] : null;
            const string bearer = "Bearer ";
            if (value == null || !value.StartsWith(bearer, StringComparison.Ordinal) || value.Length > 200) throw new RoomRefusal(RoomError.Credential);
            return registry.Authenticate(value.Substring(bearer.Length));
        }

        private static async Task<T> Read<T>(HttpContext http)
        {
            string type = http.Request.ContentType ?? "";
            if (!type.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase)) throw new RoomRefusal(RoomError.BadRequest);
            if (http.Request.ContentLength > RoomProtocol.MaxRequestBytes) throw new RoomRefusal(RoomError.TooLarge);
            using var body = new MemoryStream();
            using var slow = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
            slow.CancelAfter(TimeSpan.FromSeconds(8)); // a slow sender holds nothing for long
            var buffer = new byte[8192];
            int read;
            while ((read = await http.Request.Body.ReadAsync(buffer, slow.Token)) > 0)
            {
                body.Write(buffer, 0, read);
                if (body.Length > RoomProtocol.MaxRequestBytes) throw new RoomRefusal(RoomError.TooLarge);
            }
            return JsonSerializer.Deserialize<T>(body.GetBuffer().AsSpan(0, (int)body.Length), Strict) ?? throw new RoomRefusal(RoomError.BadRequest);
        }

        private static void Preflight(HttpContext http)
        {
            string[] wanted = http.Request.Headers.AccessControlRequestHeaders.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            string method = http.Request.Headers.AccessControlRequestMethod.ToString();
            if (method is not ("POST" or "GET") || wanted.Any(h => !h.Equals("authorization", StringComparison.OrdinalIgnoreCase) && !h.Equals("content-type", StringComparison.OrdinalIgnoreCase)))
                throw new RoomRefusal(RoomError.Origin);
            http.Response.Headers.Vary = "Origin, Access-Control-Request-Method, Access-Control-Request-Headers";
            http.Response.Headers.AccessControlAllowMethods = "GET, POST";
            http.Response.Headers.AccessControlAllowHeaders = "Authorization, Content-Type";
            http.Response.Headers.AccessControlMaxAge = "600";
            http.Response.StatusCode = 204;
        }

        /// <summary>
        /// Creation and guessing are slowed for each network address and for the service. A whole class may share one
        /// address, so the limit is generous, and an address never says who somebody is. Only a keyed digest stays in memory.
        /// </summary>
        private void LimitAdmission(HttpContext http)
        {
            long now = services.Clock.Now;
            IPAddress address = http.Connection.RemoteIpAddress;
            if (options.TrustProxy && http.Request.Headers["X-Forwarded-For"].ToString().Split(',').Last().Trim() is { Length: > 0 } forwarded && IPAddress.TryParse(forwarded, out IPAddress real)) address = real;
            string key = Convert.ToHexString(HMACSHA256.HashData(addressKey, address?.GetAddressBytes() ?? Array.Empty<byte>()));
            int wait;
            lock (limits)
            {
                if (admissions.Count > 5000) foreach (string idle in admissions.Where(e => e.Value.Idle(now)).Select(e => e.Key).ToList()) admissions.Remove(idle);
                if (!admissions.TryGetValue(key, out Bucket own)) admissions[key] = own = new Bucket(60, 1);
                wait = Math.Max(own.Take(now), allAdmissions.Take(now));
            }
            if (wait > 0) throw new RoomRefusal(RoomError.RateLimited, Math.Max(1000, wait));
        }

        /// <summary>For the operator only, with the operator's own token. Names of settings and counts, never a value.</summary>
        private async Task Ready(HttpContext http)
        {
            string sent = http.Request.Headers.Authorization.ToString();
            if (options.OperatorToken == null || !Secrets.Same(sent, "Bearer " + options.OperatorToken)) throw new RoomRefusal(RoomError.NotFound);
            await Write(http, 200, new
            {
                profile = options.Profile, recording = delivery.Readiness, store = options.Volatile ? "volatile" : services.Store.Problem ?? "ready", board = services.Board.Version,
                support = !options.AiEnabled ? "off" : options.AiProvider + (options.AiLoopback ? " (loopback)" : ""), draining = options.Draining || services.Store.Draining,
                admission = registry.Problem() is { Length: > 0 } problem ? problem : "open", rooms = registry.Count, active = registry.Active, uploads = delivery.Summary(),
            });
        }

        private static Task Refuse(HttpContext http, string error, int retryAfterMs = 0)
        {
            if (http.Response.HasStarted || http.RequestAborted.IsCancellationRequested) return Task.CompletedTask;
            if (retryAfterMs > 0) http.Response.Headers.RetryAfter = Math.Max(1, (retryAfterMs + 999) / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Write(http, Statuses.TryGetValue(error, out int status) ? status : 409, new RoomReply { error = error, retryAfterMs = retryAfterMs });
        }

        private static async Task Write(HttpContext http, int status, object body)
        {
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(body, body.GetType(), Room.Json);
            http.Response.StatusCode = status;
            http.Response.ContentType = "application/json";
            http.Response.ContentLength = bytes.Length;
            await http.Response.Body.WriteAsync(bytes, http.RequestAborted);
        }
    }
}
