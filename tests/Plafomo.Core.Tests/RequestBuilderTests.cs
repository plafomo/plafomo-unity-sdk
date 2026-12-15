using System;
using System.Collections.Generic;

namespace Plafomo.Tests
{
    public static class RequestBuilderTests
    {
        private const string Endpoint = "https://example.invalid/api/dev/ingest/v1/client-unlocks";

        public static void Run()
        {
            Console.WriteLine("[RequestBuilder]");

            TestRunner.Test("request: reported_at format is frozen UTC 'Z' string", () =>
            {
                Assert.Equal("1970-01-01T00:00:00Z", RequestBuilder.FormatReportedAt(0), "epoch");
                Assert.Equal("2026-12-15T12:38:04Z", RequestBuilder.FormatReportedAt(1797338284), "fixed vector");
                Assert.Equal("2035-12-31T23:59:59Z", RequestBuilder.FormatReportedAt(2082758399), "max int32");
            });

            TestRunner.Test("request: full body schema matches the frozen contract", () =>
            {
                var unlock = new UnlockReport("trophy_0042", 1797338284, 5400, "self", "acct-123", "pev-9");
                byte[] body = RequestBuilder.BuildBody("1.0.3", "dev-fp-1", new List<UnlockReport> { unlock });
                JsonValue j = Json.Parse(System.Text.Encoding.UTF8.GetString(body));

                Assert.Equal(JsonKind.Object, j.Kind, "root object");
                Assert.Equal("1.0.3", j["game_version"].AsString(), "game_version");
                Assert.Equal("dev-fp-1", j["device_fingerprint"].AsString(), "device_fingerprint");
                JsonValue unlocks = j["unlocks"];
                Assert.NotNull(unlocks, "unlocks present");
                Assert.Equal(1, unlocks.Count, "one unlock");
                JsonValue u = unlocks[0];
                Assert.Equal("trophy_0042", u["achievement_origin_id"].AsString(), "origin id");
                Assert.Equal("2026-12-15T12:38:04Z", u["reported_at"].AsString(), "reported_at");
                Assert.Equal(5400L, u["playtime_seconds"].AsLong().Value, "playtime");
                Assert.Equal("self", u["event_source"].AsString(), "event_source");
                Assert.Equal("acct-123", u["platform_account_id"].AsString(), "platform_account_id");
                Assert.Equal("pev-9", u["platform_event_id"].AsString(), "platform_event_id");
            });

            TestRunner.Test("request: optional fields omitted when null (C8-style minimal item)", () =>
            {
                var unlock = new UnlockReport("ach_1", 1797338284); // only required fields
                byte[] body = RequestBuilder.BuildBody("1.0.0", null, new List<UnlockReport> { unlock });
                string text = System.Text.Encoding.UTF8.GetString(body);
                JsonValue j = Json.Parse(text);
                Assert.Equal("1.0.0", j["game_version"].AsString(), "game_version");
                Assert.Null(j["device_fingerprint"], "device_fingerprint omitted when null");
                JsonValue u = j["unlocks"][0];
                Assert.Equal("ach_1", u["achievement_origin_id"].AsString(), "origin id");
                Assert.Equal("2026-12-15T12:38:04Z", u["reported_at"].AsString(), "reported_at");
                Assert.Null(u["playtime_seconds"], "playtime omitted");
                Assert.Null(u["event_source"], "event_source omitted");
                Assert.Null(u["platform_account_id"], "platform_account_id omitted");
                Assert.Null(u["platform_event_id"], "platform_event_id omitted");
            });

            TestRunner.Test("request: strings are escaped (quotes, backslashes, unicode)", () =>
            {
                var unlock = new UnlockReport("quo\"te\\path\u00e9", 1797338284, null, "platform_callback");
                byte[] body = RequestBuilder.BuildBody("1.0.0 \"v\"", null, new List<UnlockReport> { unlock });
                JsonValue j = Json.Parse(System.Text.Encoding.UTF8.GetString(body));
                Assert.Equal("1.0.0 \"v\"", j["game_version"].AsString(), "escaped game_version round-trip");
                Assert.Equal("quo\"te\\path\u00e9", j["unlocks"][0]["achievement_origin_id"].AsString(), "escaped origin round-trip");
                Assert.Equal("platform_callback", j["unlocks"][0]["event_source"].AsString(), "event_source");
            });

            TestRunner.Test("request: batch limit 100 enforced", () =>
            {
                var many = new List<UnlockReport>();
                for (int i = 0; i < 101; i++) many.Add(new UnlockReport("a" + i, 1797338284));
                Assert.Throws<ArgumentException>(() => RequestBuilder.BuildBody("1.0.0", null, many), ">100 rejected");
                many.RemoveAt(100);
                byte[] body = RequestBuilder.BuildBody("1.0.0", null, many);
                JsonValue j = Json.Parse(System.Text.Encoding.UTF8.GetString(body));
                Assert.Equal(100, j["unlocks"].Count, "exactly 100 accepted");
            });

            TestRunner.Test("request: invalid items and missing game_version rejected", () =>
            {
                Assert.Throws<ArgumentException>(
                    () => RequestBuilder.BuildBody(null, null, new List<UnlockReport>()), "game_version required");
                Assert.Throws<ArgumentException>(
                    () => RequestBuilder.BuildBody("1.0.0", null, new List<UnlockReport> { new UnlockReport("", 1) }),
                    "empty origin id rejected");
                Assert.Throws<ArgumentException>(
                    () => RequestBuilder.BuildBody("1.0.0", null, new List<UnlockReport> { new UnlockReport("x", 0) }),
                    "reported_at <= 0 rejected");
                Assert.Throws<ArgumentNullException>(
                    () => RequestBuilder.BuildBody("1.0.0", null, null), "null unlocks rejected");
            });

            TestRunner.Test("request: headers carry the four frozen auth headers", () =>
            {
                PlafomoKey key = PlafomoKey.Parse(KatVectors.All[0].FullKey);
                long minute = KatVectors.All[0].UnixMinute;
                byte[] body = RequestBuilder.BuildBody("1.0.0", "fp", new List<UnlockReport> { new UnlockReport("a", 1797338284) });
                TransportRequest req = RequestBuilder.BuildRequest(Endpoint, "plfm_sb_publicappkey000000000001", key, minute, body);

                Assert.Equal("POST", req.Method, "method");
                Assert.Equal(Endpoint, req.Url, "url");
                Assert.Equal("application/json", req.Headers["Content-Type"], "content type");
                Assert.Equal("plfm_sb_publicappkey000000000001", req.Headers["X-Plafomo-Key"], "public app key header");
                Assert.Equal(key.PublicId, req.Headers["X-Plafomo-Key-Id"], "key id header");
                Assert.Equal(minute.ToString(System.Globalization.CultureInfo.InvariantCulture), req.Headers["X-Plafomo-Minute"], "minute header");
                Assert.Equal(MinuteAuth.ComputeAuth(key.Secret, minute), req.Headers["X-Plafomo-Auth"], "auth header = per-minute HMAC");
                // The secret itself must NEVER appear in headers or body:
                string secretB64 = KatVectors.All[0].SecretB64Url;
                foreach (KeyValuePair<string, string> h in req.Headers)
                    Assert.NotContains(h.Value, secretB64, "secret must not appear in header " + h.Key);
                Assert.NotContains(System.Text.Encoding.UTF8.GetString(req.Body), secretB64, "secret must not appear in body");
            });

            TestRunner.Test("request: BuildRequest validates arguments", () =>
            {
                PlafomoKey key = PlafomoKey.Parse(KatVectors.All[0].FullKey);
                byte[] body = new byte[] { 1 };
                Assert.Throws<ArgumentException>(() => RequestBuilder.BuildRequest(null, "k", key, 1, body), "endpoint required");
                Assert.Throws<ArgumentException>(() => RequestBuilder.BuildRequest(Endpoint, null, key, 1, body), "app key required");
                Assert.Throws<ArgumentNullException>(() => RequestBuilder.BuildRequest(Endpoint, "k", null, 1, body), "player key required");
                Assert.Throws<ArgumentNullException>(() => RequestBuilder.BuildRequest(Endpoint, "k", key, 1, null), "body required");
            });
        }
    }
}
