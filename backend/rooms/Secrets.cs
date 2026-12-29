using System;
using System.Security.Cryptography;
using System.Text;

namespace CLSR.Rooms
{
    /// <summary>
    /// Random names, one-way digests and the encryption of everything private that touches a disk. A seat credential is
    /// derived from the player's own admission nonce, so a repeated request gets the same one while the store holds
    /// only its digest.
    /// </summary>
    public sealed class Secrets
    {
        private readonly byte[] seats, digests, data;

        public Secrets(byte[] master)
        {
            master ??= RandomNumberGenerator.GetBytes(32); // disposable service: gone with the process
            byte[] Derive(string purpose) => HKDF.DeriveKey(HashAlgorithmName.SHA256, master, 32, info: Encoding.ASCII.GetBytes("clsr-rooms:" + purpose));
            seats = Derive("seat");
            digests = Derive("digest");
            data = Derive("data");
        }

        public static string Token(int bytes = 32) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
        public static string Code() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        public static int Pick(int count) => RandomNumberGenerator.GetInt32(count);

        public string Credential(string roomId, int seat, string admissionId) => Mac(seats, "credential|" + roomId + "|" + seat + "|" + admissionId);
        public string Lease(string roomId, int seat, string connection) => Mac(seats, "lease|" + roomId + "|" + seat + "|" + connection);
        /// <summary>One way and keyed, so a stolen file cannot be searched for a code or a nonce.</summary>
        public string Digest(string kind, string value) => Mac(digests, kind + "|" + value);

        public static bool Same(string a, string b) =>
            a != null && b != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

        public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        private static string Mac(byte[] key, string text) => Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

        /// <summary>AES-256-GCM. <paramref name="about"/> ties the bytes to their row, so they cannot be moved to another one.</summary>
        public byte[] Seal(byte[] plain, string about)
        {
            var box = new byte[12 + 16 + plain.Length];
            RandomNumberGenerator.Fill(box.AsSpan(0, 12));
            using var aes = new AesGcm(data, 16);
            aes.Encrypt(box.AsSpan(0, 12), plain, box.AsSpan(28), box.AsSpan(12, 16), Encoding.UTF8.GetBytes(about));
            return box;
        }

        public byte[] Open(byte[] box, string about)
        {
            var plain = new byte[box.Length - 28];
            using var aes = new AesGcm(data, 16);
            aes.Decrypt(box.AsSpan(0, 12), box.AsSpan(28), box.AsSpan(12, 16), plain, Encoding.UTF8.GetBytes(about));
            return plain;
        }
    }
}
