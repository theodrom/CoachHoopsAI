using System.Security.Cryptography;
using System.Text;

namespace CoachHoopsAI.Api.Authorization
{
    // Owner access for the CoachHoopsAI back office (first used by Competition Feeds).
    //
    // The app has no staff sign-in yet, and that decision is still open. Until it is made,
    // owners are listed in server configuration, each with the SHA-256 hash of a random
    // owner key that only they hold:
    //
    //   "OwnerAccess": { "Owners": [ { "Name": "...", "KeySha256": "<64 hex digits>" } ] }
    //
    // A request proves owner access with "Authorization: OwnerKey <key>". With no owners
    // configured every owner endpoint answers 401 (fail closed). Keys are never stored, only
    // their hashes; generating one is described in Docs/ADR-0012.
    public static class OwnerAccess
    {
        public const string Scheme = "OwnerKey";
        public const string Policy = "Owner";
        public const string Role = "Owner";
        public const string SectionName = "OwnerAccess";

        // Every owner endpoint lives under this prefix (and requires Policy).
        public const string RoutePrefix = "/api/owner";

        // A key shorter than this cannot have come from the documented generator (32
        // random bytes, Base64url), so it is refused before hashing.
        public const int MinimumKeyLength = 32;

        public static string HashKey(string key) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    public sealed class OwnerAccessOptions
    {
        public List<OwnerEntry> Owners { get; set; } = [];
    }

    public sealed class OwnerEntry
    {
        public string Name { get; set; } = "";

        // Hex SHA-256 of the owner's key (either case).
        public string KeySha256 { get; set; } = "";
    }

    // Finds the owner a presented key belongs to. Compares hashes in constant time and
    // checks every configured owner, so the time taken does not reveal which entry (if any)
    // came close.
    public static class OwnerKeyVerifier
    {
        public static string? FindOwner(OwnerAccessOptions options, string? presentedKey)
        {
            if (string.IsNullOrEmpty(presentedKey) || presentedKey.Length < OwnerAccess.MinimumKeyLength)
                return null;

            var presented = SHA256.HashData(Encoding.UTF8.GetBytes(presentedKey));
            string? match = null;
            foreach (var owner in options.Owners)
            {
                if (string.IsNullOrWhiteSpace(owner.Name) || !TryParseHash(owner.KeySha256, out var stored))
                    continue;

                if (CryptographicOperations.FixedTimeEquals(presented, stored))
                    match ??= owner.Name.Trim();
            }
            return match;
        }

        private static bool TryParseHash(string? hex, out byte[] hash)
        {
            hash = [];
            if (hex is not { Length: 64 })
                return false;
            try
            {
                hash = Convert.FromHexString(hex);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
