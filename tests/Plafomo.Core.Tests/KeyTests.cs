using System;

namespace Plafomo.Tests
{
    public static class KeyTests
    {
        // Synthetic fixtures ONLY (no real key material).
        private const string PublicId = "0123456789abcdef";
        // Exactly 43 base64url chars (26 letters + 10 digits + 7 letters).
        private const string Secret43 = "AbCdEfGhIjKlMnOpQrStUvWxYz0123456789ABCDEFG";
        private const string ValidKey = "plfk_0123456789abcdef_" + Secret43;

        public static void Run()
        {
            Console.WriteLine("[PlafomoKey]");

            TestRunner.Test("key: fixtures are well-formed", () =>
            {
                Assert.Equal(16, PublicId.Length, "public id length");
                Assert.Equal(43, Secret43.Length, "secret length");
                Assert.Equal(65, ValidKey.Length, "full key length: 5 ('plfk_') + 16 + 1 + 43");
            });

            TestRunner.Test("key: valid key passes regex", () =>
            {
                Assert.True(PlafomoKey.IsValid(ValidKey), "ValidKey should be valid");
                foreach (KatVector v in KatVectors.All)
                    Assert.True(PlafomoKey.IsValid(v.FullKey), "KAT vector key should be valid");
            });

            TestRunner.Test("key: parse exposes public_id and decoded secret", () =>
            {
                PlafomoKey k = PlafomoKey.Parse(ValidKey);
                Assert.Equal(PublicId, k.PublicId, "public id");
                Assert.Equal(32, k.Secret.Length, "secret byte length (43 b64url chars -> 32 bytes)");
                byte[] expected = Base64Url.Decode(Secret43);
                Assert.Equal(32, expected.Length, "test fixture decodes to 32 bytes");
                for (int i = 0; i < expected.Length; i++)
                    Assert.Equal(expected[i], k.Secret[i], "secret byte " + i);
            });

            TestRunner.Test("key: secret containing '_' and '-' parses (split on first two underscores)", () =>
            {
                // base64url alphabet includes '_' and '-'; only the FIRST two underscores split.
                string secret = new string('_', 31) + "-" + new string('_', 11); // 43 chars
                Assert.Equal(43, secret.Length, "fixture length");
                string key = "plfk_fedcba9876543210_" + secret;
                Assert.True(PlafomoKey.IsValid(key), "key with '-' in secret must be valid");
                PlafomoKey k = PlafomoKey.Parse(key);
                Assert.Equal("fedcba9876543210", k.PublicId, "public id");
                Assert.Equal(32, k.Secret.Length, "secret decodes to 32 bytes");
                byte[] expected = Base64Url.Decode(secret);
                for (int i = 0; i < expected.Length; i++)
                    Assert.Equal(expected[i], k.Secret[i], "secret byte " + i);
            });

            TestRunner.Test("key: invalid keys rejected", () =>
            {
                string[] invalid =
                {
                    null,
                    "",
                    "plfk_",
                    "plfk_0123456789abcde_" + Secret43,                        // 15-hex public id
                    "plfk_0123456789abcdef0_" + Secret43,                      // 17-hex public id
                    "plfk_0123456789ABCDEF_" + Secret43,                       // uppercase hex public id
                    "PLFK_0123456789abcdef_" + Secret43,                       // wrong prefix case
                    "plfm_0123456789abcdef_" + Secret43,                       // wrong prefix
                    "plfk_" + PublicId + "_" + Secret43.Substring(0, 42),      // 42-char secret
                    "plfk_" + PublicId + "_" + Secret43 + "H",                 // 44-char secret
                    "plfk_" + PublicId + Secret43,                             // missing second '_'
                    "plfk_" + PublicId + "_" + Secret43.Substring(0, 42) + "*", // invalid char '*'
                    "plfk_" + PublicId + "_" + Secret43.Substring(0, 20) + " " + Secret43.Substring(21), // space in secret
                    " plfk_" + PublicId + "_" + Secret43,                      // leading space
                    ValidKey + "x"                                             // trailing junk
                };
                foreach (string bad in invalid)
                    Assert.False(PlafomoKey.IsValid(bad), "must be invalid: [" + (bad ?? "null") + "]");
            });

            TestRunner.Test("key: TryParse never throws; Parse throws FormatException without echoing key", () =>
            {
                PlafomoKey parsed;
                Assert.False(PlafomoKey.TryParse("garbage", out parsed), "TryParse returns false");
                Assert.Null(parsed, "out param null");
                FormatException ex = Assert.Throws<FormatException>(
                    () => PlafomoKey.Parse("plfk_short_secret_key"), "Parse throws");
                Assert.NotContains(ex.Message, "plfk_short_secret_key", "exception message must not echo the key");
            });

            TestRunner.Test("key: ToString never exposes the secret", () =>
            {
                PlafomoKey k = PlafomoKey.Parse(ValidKey);
                string s = k.ToString();
                Assert.Contains(s, PublicId, "ToString shows public id");
                Assert.NotContains(s, Secret43, "ToString must not show secret");
            });

            TestRunner.Test("key: KAT vector keys parse and decode to 32-byte secrets", () =>
            {
                foreach (KatVector v in KatVectors.All)
                {
                    PlafomoKey k = PlafomoKey.Parse(v.FullKey);
                    Assert.Equal(v.PublicId, k.PublicId, "public id");
                    Assert.Equal(32, k.Secret.Length, "secret length");
                }
            });
        }
    }
}
