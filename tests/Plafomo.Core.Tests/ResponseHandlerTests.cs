using System;

namespace Plafomo.Tests
{
    public static class ResponseHandlerTests
    {
        public static void Run()
        {
            Console.WriteLine("[ResponseHandler]");

            TestRunner.Test("response: 200 with all four per-item statuses", () =>
            {
                string body = "{\"results\":[" +
                    FakeTransport.ItemJson("a1", "provisional") + "," +
                    FakeTransport.ItemJson("a2", "held", "daily_cap") + "," +
                    FakeTransport.ItemJson("a3", "duplicate") + "," +
                    FakeTransport.ItemJson("a4", "rejected", "unknown_achievement") + "]}";
                UnlockBatchResult r = ResponseHandler.Parse(200, body);
                Assert.True(r.Success, "success");
                Assert.Equal(4, r.Results.Count, "four items");
                Assert.Equal("a1", r.Results[0].OriginId, "p field -> OriginId");
                Assert.Equal("provisional", r.Results[0].Status, "s field -> Status");
                Assert.Null(r.Results[0].Reason, "missing r -> null Reason");
                Assert.Equal("held", r.Results[1].Status, "held");
                Assert.Equal("daily_cap", r.Results[1].Reason, "held reason");
                Assert.Equal("duplicate", r.Results[2].Status, "duplicate");
                Assert.Equal("rejected", r.Results[3].Status, "rejected");
                Assert.Equal("unknown_achievement", r.Results[3].Reason, "rejected reason");
            });

            TestRunner.Test("response: 200 with empty results", () =>
            {
                UnlockBatchResult r = ResponseHandler.Parse(200, "{\"results\":[]}");
                Assert.True(r.Success, "success");
                Assert.Equal(0, r.Results.Count, "no items");
            });

            TestRunner.Test("response: 401 error codes", () =>
            {
                UnlockBatchResult r = ResponseHandler.Parse(401, "{\"error\":\"bad_auth\"}");
                Assert.False(r.Success, "not success");
                Assert.Equal(401, r.StatusCode, "status kept");
                Assert.Equal("bad_auth", r.Error, "error code");
                Assert.Null(r.ServerMinute, "no server_minute");

                UnlockBatchResult rev = ResponseHandler.Parse(401, "{\"error\":\"key_revoked\"}");
                Assert.Equal("key_revoked", rev.Error, "key_revoked");

                UnlockBatchResult owner = ResponseHandler.Parse(401, "{\"error\":\"key_owner_not_player\"}");
                Assert.Equal("key_owner_not_player", owner.Error, "key_owner_not_player");
            });

            TestRunner.Test("response: clock_skew carries server_minute", () =>
            {
                UnlockBatchResult r = ResponseHandler.Parse(401, "{\"error\":\"clock_skew\",\"server_minute\":29955637}");
                Assert.Equal("clock_skew", r.Error, "error code");
                Assert.NotNull(r.ServerMinute, "server_minute present");
                Assert.Equal(29955637L, r.ServerMinute.Value, "server_minute value");
            });

            TestRunner.Test("response: 429 rate_limited", () =>
            {
                UnlockBatchResult r = ResponseHandler.Parse(429, "{\"error\":\"rate_limited\"}");
                Assert.Equal("rate_limited", r.Error, "error code");
                Assert.Equal(429, r.StatusCode, "status");
            });

            TestRunner.Test("response: 403 client_reports_disabled", () =>
            {
                UnlockBatchResult r = ResponseHandler.Parse(403, "{\"error\":\"client_reports_disabled\"}");
                Assert.Equal("client_reports_disabled", r.Error, "error code");
            });

            TestRunner.Test("response: malformed bodies degrade gracefully", () =>
            {
                UnlockBatchResult empty = ResponseHandler.Parse(200, "");
                Assert.Equal("empty_body", empty.Error, "empty body on 200");

                UnlockBatchResult junk200 = ResponseHandler.Parse(200, "<html>not json</html>");
                Assert.Equal("invalid_json", junk200.Error, "invalid json on 200");

                UnlockBatchResult noResults = ResponseHandler.Parse(200, "{\"foo\":1}");
                Assert.Equal("malformed_response", noResults.Error, "200 without results array");

                UnlockBatchResult plain502 = ResponseHandler.Parse(502, "<html>bad gateway</html>");
                Assert.Equal("http_502", plain502.Error, "synthetic code for non-JSON 5xx");

                UnlockBatchResult noError = ResponseHandler.Parse(500, "{}");
                Assert.Equal("http_500", noError.Error, "synthetic code when error field missing");
            });

            TestRunner.Test("response: non-retryable classification (401 family)", () =>
            {
                Assert.True(ResponseHandler.IsNonRetryable("bad_auth"), "bad_auth");
                Assert.True(ResponseHandler.IsNonRetryable("key_revoked"), "key_revoked");
                Assert.True(ResponseHandler.IsNonRetryable("key_owner_not_player"), "key_owner_not_player");
                Assert.True(ResponseHandler.IsNonRetryable("app_suspended"), "app_suspended");
                Assert.True(ResponseHandler.IsNonRetryable("client_reports_disabled"), "client_reports_disabled");
                Assert.False(ResponseHandler.IsNonRetryable("clock_skew"), "clock_skew retried once via offset");
                Assert.False(ResponseHandler.IsNonRetryable("rate_limited"), "rate_limited backed off");
                Assert.False(ResponseHandler.IsNonRetryable(null), "null");
            });
        }
    }
}
