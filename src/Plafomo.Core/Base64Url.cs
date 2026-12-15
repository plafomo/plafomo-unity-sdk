using System;

namespace Plafomo
{
    /// <summary>
    /// Minimal base64url codec (RFC 4648 §5) for netstandard2.0, which has no
    /// built-in base64url support. Used exclusively for Plafomo personal key
    /// secrets (43-char base64url -> 32 bytes).
    /// </summary>
    internal static class Base64Url
    {
        /// <summary>
        /// Decodes a base64url string (with or without '=' padding).
        /// Throws FormatException on invalid characters or length.
        /// </summary>
        public static byte[] Decode(string base64url)
        {
            if (base64url == null) throw new ArgumentNullException("base64url");
            string s = base64url.Replace('-', '+').Replace('_', '/');
            int mod = s.Length % 4;
            if (mod == 1) throw new FormatException("Invalid base64url length: " + base64url.Length);
            if (mod == 2) s += "==";
            else if (mod == 3) s += "=";
            try
            {
                return Convert.FromBase64String(s);
            }
            catch (FormatException ex)
            {
                throw new FormatException("Invalid base64url value", ex);
            }
        }

        /// <summary>Encodes bytes to base64url WITHOUT padding.</summary>
        public static string Encode(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }
    }
}
