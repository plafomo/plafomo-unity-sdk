using System;

namespace Plafomo.Tests
{
    public static class MinuteAuthTests
    {
        public static void Run()
        {
            Console.WriteLine("[MinuteAuth]");

            TestRunner.Test("minute auth: KAT vectors reproduce python-derived HMAC byte-for-byte", () =>
            {
                Assert.True(KatVectors.All.Length >= 3, "at least 3 KAT vectors");
                foreach (KatVector v in KatVectors.All)
                {
                    // Path 1: raw secret bytes -> auth
                    byte[] secret = Base64Url.Decode(v.SecretB64Url);
                    string auth = MinuteAuth.ComputeAuth(secret, v.UnixMinute);
                    Assert.Equal(v.ExpectedAuth, auth,
                        "KAT mismatch for minute " + v.UnixMinute + " (secret " + v.SecretB64Url.Substring(0, 6) + "...)");

                    // Path 2: full key parse -> auth (integration of parse + derive)
                    PlafomoKey k = PlafomoKey.Parse(v.FullKey);
                    string auth2 = MinuteAuth.ComputeAuth(k.Secret, v.UnixMinute);
                    Assert.Equal(v.ExpectedAuth, auth2, "KAT mismatch via PlafomoKey.Parse");
                }
            });

            TestRunner.Test("minute auth: frozen message prefix", () =>
            {
                Assert.Equal("PLFMINUTE-V1|", MinuteAuth.MessagePrefix, "prefix must be exactly 'PLFMINUTE-V1|'");
            });

            TestRunner.Test("minute auth: unix_minute = floor(unix_seconds/60) incl. negative floor", () =>
            {
                Assert.Equal(0L, MinuteAuth.ToUnixMinute(0), "t=0");
                Assert.Equal(0L, MinuteAuth.ToUnixMinute(59), "t=59");
                Assert.Equal(1L, MinuteAuth.ToUnixMinute(60), "t=60");
                Assert.Equal(1L, MinuteAuth.ToUnixMinute(119), "t=119");
                Assert.Equal(29955638L, MinuteAuth.ToUnixMinute(1797338284), "t=1797338284");
                Assert.Equal(-1L, MinuteAuth.ToUnixMinute(-1), "floor(-1/60) = -1");
                Assert.Equal(-1L, MinuteAuth.ToUnixMinute(-60), "floor(-60/60) = -1");
                Assert.Equal(-2L, MinuteAuth.ToUnixMinute(-61), "floor(-61/60) = -2");
            });

            TestRunner.Test("minute auth: ComputeAuthAt agrees with ComputeAuth(ToUnixMinute(...))", () =>
            {
                byte[] secret = Base64Url.Decode(KatVectors.All[1].SecretB64Url);
                long t = 1797338284;
                Assert.Equal(
                    MinuteAuth.ComputeAuth(secret, MinuteAuth.ToUnixMinute(t)),
                    MinuteAuth.ComputeAuthAt(secret, t),
                    "convenience path");
            });

            TestRunner.Test("minute auth: output is 64-char lowercase hex", () =>
            {
                byte[] secret = Base64Url.Decode(KatVectors.All[0].SecretB64Url);
                string auth = MinuteAuth.ComputeAuth(secret, 12345);
                Assert.Equal(64, auth.Length, "hex length");
                foreach (char c in auth)
                    Assert.True((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'), "lowercase hex char: " + c);
            });

            TestRunner.Test("minute auth: empty secret rejected", () =>
            {
                Assert.Throws<ArgumentException>(() => MinuteAuth.ComputeAuth(new byte[0], 1), "empty secret");
                Assert.Throws<ArgumentNullException>(() => MinuteAuth.ComputeAuth(null, 1), "null secret");
            });
        }
    }

    public static class Base64UrlTests
    {
        public static void Run()
        {
            Console.WriteLine("[Base64Url]");

            TestRunner.Test("base64url: round-trip incl. '-'/'_' alphabet chars", () =>
            {
                byte[] data = new byte[32];
                for (int i = 0; i < data.Length; i++) data[i] = (byte)(i * 8 + 0xfb);
                string encoded = Base64Url.Encode(data);
                Assert.Equal(43, encoded.Length, "32 bytes -> 43 unpadded base64url chars");
                Assert.True(encoded.IndexOf('-') >= 0 || encoded.IndexOf('_') >= 0,
                    "fixture exercises the url-safe alphabet: " + encoded);
                byte[] decoded = Base64Url.Decode(encoded);
                Assert.Equal(data.Length, decoded.Length, "decoded length");
                for (int i = 0; i < data.Length; i++)
                    Assert.Equal(data[i], decoded[i], "byte " + i);
            });

            TestRunner.Test("base64url: Decode accepts padded and unpadded input", () =>
            {
                byte[] a = Base64Url.Decode("QUJD");          // 4 chars -> 3 bytes
                Assert.Equal(3, a.Length, "QUJD -> 3 bytes");
                Assert.Equal("ABC", System.Text.Encoding.ASCII.GetString(a), "QUJD content");
                byte[] b = Base64Url.Decode("QUJDRA");        // 6 chars (mod 2, implicit '==') -> 4 bytes
                Assert.Equal(4, b.Length, "QUJDRA -> 4 bytes");
                Assert.Equal("ABCD", System.Text.Encoding.ASCII.GetString(b), "QUJDRA content");
                byte[] c = Base64Url.Decode("QUJDRA==");      // explicit padding tolerated
                Assert.Equal(b.Length, c.Length, "padded == unpadded length");
                for (int i = 0; i < b.Length; i++)
                    Assert.Equal(b[i], c[i], "padded == unpadded bytes");
            });

            TestRunner.Test("base64url: invalid length rejected", () =>
            {
                Assert.Throws<FormatException>(() => Base64Url.Decode("A"), "1-char input");
                Assert.Throws<FormatException>(() => Base64Url.Decode("ABCDE"), "5-char input");
            });
        }
    }
}
