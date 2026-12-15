using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Plafomo
{
    /// <summary>
    /// plf-minute-v1 minute authentication (FROZEN derivation, mirrors
    /// pl-ingest KeyService and verify_client.py minute_auth):
    ///   unix_minute = floor(unix_seconds / 60)
    ///   auth = lowercase_hex( HMAC-SHA256( key = base64url_decode(secret),
    ///                                      msg = "PLFMINUTE-V1|" + str(unix_minute) ) )
    /// The server accepts the auth value for reported_minute-1, reported_minute
    /// or reported_minute+1 (clock-skew tolerance).
    /// </summary>
    public static class MinuteAuth
    {
        /// <summary>FROZEN HMAC message prefix (capital letters, pipe separator).</summary>
        public const string MessagePrefix = "PLFMINUTE-V1|";

        /// <summary>floor(unix_seconds / 60) — correct for negative values too.</summary>
        public static long ToUnixMinute(long unixSeconds)
        {
            return unixSeconds >= 0 ? unixSeconds / 60 : (unixSeconds - 59) / 60;
        }

        /// <summary>The unix minute for a DateTimeOffset.</summary>
        public static long ToUnixMinute(DateTimeOffset time)
        {
            return ToUnixMinute(time.ToUnixTimeSeconds());
        }

        /// <summary>
        /// Computes the hex auth value for a given secret and unix minute.
        /// </summary>
        public static string ComputeAuth(byte[] secret, long unixMinute)
        {
            if (secret == null) throw new ArgumentNullException("secret");
            if (secret.Length == 0) throw new ArgumentException("secret must not be empty", "secret");
            string message = MessagePrefix + unixMinute.ToString(CultureInfo.InvariantCulture);
            using (var hmac = new HMACSHA256(secret))
            {
                byte[] hash = hmac.ComputeHash(Encoding.UTF8.GetBytes(message));
                return ToLowerHex(hash);
            }
        }

        /// <summary>
        /// Convenience: computes the auth value for "now" (unix seconds).
        /// </summary>
        public static string ComputeAuthAt(byte[] secret, long unixSeconds)
        {
            return ComputeAuth(secret, ToUnixMinute(unixSeconds));
        }

        /// <summary>lowercase hex encoding.</summary>
        public static string ToLowerHex(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException("bytes");
            var sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
