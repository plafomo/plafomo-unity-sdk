using System;
using System.Text.RegularExpressions;

namespace Plafomo
{
    /// <summary>
    /// A Plafomo personal API key (player key), format FROZEN server-side:
    ///   plfk_&lt;16-hex-public-id&gt;_&lt;43-char-base64url-secret&gt;
    ///   regex: ^plfk_[0-9a-f]{16}_[A-Za-z0-9_-]{43}$
    /// The public id is sent in the X-Plafomo-Key-Id header and is safe to log.
    /// The secret is used ONLY locally to derive per-minute HMAC values and is
    /// NEVER transmitted. Treat instances of this class as sensitive: do not
    /// log them, do not serialize them, do not put them in exception messages.
    /// </summary>
    public sealed class PlafomoKey
    {
        /// <summary>FROZEN key format regex (mirrors the pl-ingest API index `client.key_format`).</summary>
        public const string KeyFormatRegex = @"^plfk_[0-9a-f]{16}_[A-Za-z0-9_-]{43}$";

        private static readonly Regex Pattern = new Regex(KeyFormatRegex, RegexOptions.Compiled);

        private readonly string _fullKey; // kept private on purpose: never expose the secret via ToString

        private PlafomoKey(string fullKey, string publicId, byte[] secret)
        {
            _fullKey = fullKey;
            PublicId = publicId;
            Secret = secret;
        }

        /// <summary>The 16-hex public key id (header X-Plafomo-Key-Id). Safe to log.</summary>
        public string PublicId { get; }

        /// <summary>
        /// Decoded secret bytes (32 bytes for current keys). SENSITIVE: never
        /// log, never transmit, never embed in persisted files.
        /// </summary>
        public byte[] Secret { get; }

        /// <summary>True if the string matches the frozen key format.</summary>
        public static bool IsValid(string key)
        {
            return key != null && Pattern.IsMatch(key);
        }

        /// <summary>
        /// Parses a full key. Returns false (and null) for any malformed input —
        /// never throws on format problems.
        /// </summary>
        public static bool TryParse(string key, out PlafomoKey parsed)
        {
            parsed = null;
            if (!IsValid(key)) return false;
            try
            {
                // Split on the FIRST TWO underscores only: the base64url secret
                // alphabet includes '_' itself (mirrors verify_client.py split_key
                // which uses str.split("_", 2)).
                int first = key.IndexOf('_');
                int second = key.IndexOf('_', first + 1);
                string publicId = key.Substring(first + 1, second - first - 1);
                string secretB64Url = key.Substring(second + 1);
                byte[] secret = Base64Url.Decode(secretB64Url);
                parsed = new PlafomoKey(key, publicId, secret);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        /// <summary>
        /// Parses a full key or throws FormatException with a NON-sensitive
        /// message (never echoes the key).
        /// </summary>
        public static PlafomoKey Parse(string key)
        {
            PlafomoKey parsed;
            if (!TryParse(key, out parsed))
                throw new FormatException("Invalid Plafomo key: expected format plfk_<16-hex>_<43-char-base64url-secret>.");
            return parsed;
        }

        // Explicitly avoid exposing the secret through string conversion.
        public override string ToString()
        {
            return "PlafomoKey(public_id=" + PublicId + ", secret=***)";
        }
    }
}
