using System;
using System.Collections.Generic;
using System.Globalization;

namespace Plafomo.Tests
{
    public static class QueueTests
    {
        public static void Run()
        {
            Console.WriteLine("[UnlockQueue]");

            TestRunner.Test("queue: config validation", () =>
            {
                Assert.Throws<ArgumentNullException>(() => new UnlockQueue(null), "null config");
                Assert.Throws<ArgumentException>(() => new UnlockQueue(new UnlockQueueConfig { AppKey = "k", GameVersion = "1" }), "transport required");
                Assert.Throws<ArgumentException>(() => new UnlockQueue(new UnlockQueueConfig { Transport = new FakeTransport(), GameVersion = "1" }), "app key required");
                Assert.Throws<ArgumentException>(() => new UnlockQueue(new UnlockQueueConfig { Transport = new FakeTransport(), AppKey = "k" }), "game version required");
            });

            TestRunner.Test("queue: enqueue validates items", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                Assert.Throws<ArgumentNullException>(() => tq.Queue.Enqueue(null), "null report");
                Assert.Throws<ArgumentException>(() => tq.Queue.Enqueue(new UnlockReport("", 1)), "empty origin");
                Assert.Throws<ArgumentException>(() => tq.Queue.Enqueue(new UnlockReport("x", 0)), "bad timestamp");
                Assert.Throws<ArgumentException>(() => tq.Queue.Enqueue(new UnlockReport("x", 100, -5)), "negative playtime");
            });

            TestRunner.Test("queue: no player key -> nothing is sent, items kept", () =>
            {
                var tq = new TestQueue();
                tq.EnqueueMany(2);
                Assert.Equal(0, tq.Queue.PumpAll(), "no sends without key");
                Assert.Equal(0, tq.Transport.Requests.Count, "no requests");
                Assert.Equal(2, tq.Queue.PendingCount, "items kept");
                tq.SetKey();
                Assert.Equal(1, tq.Queue.PumpAll(), "sends after key set");
                Assert.Equal(1, tq.Transport.Requests.Count, "one request");
                Assert.Equal(0, tq.Queue.PendingCount, "drained");
            });

            TestRunner.Test("queue: empty queue -> no requests", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                Assert.Equal(0, tq.Queue.PumpAll(), "nothing to pump");
                Assert.Equal(0, tq.Transport.Requests.Count, "no requests");
            });

            TestRunner.Test("queue: batching — 250 items -> 3 requests of 100/100/50", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.EnqueueMany(250);
                int sent = tq.Queue.PumpAll();
                Assert.Equal(3, sent, "three batches");
                Assert.Equal(3, tq.Transport.Requests.Count, "three requests");
                Assert.Equal(100, Json.Parse(tq.Transport.BodyOf(0))["unlocks"].Count, "batch 1 size");
                Assert.Equal(100, Json.Parse(tq.Transport.BodyOf(1))["unlocks"].Count, "batch 2 size");
                Assert.Equal(50, Json.Parse(tq.Transport.BodyOf(2))["unlocks"].Count, "batch 3 size");
                Assert.Equal(0, tq.Queue.PendingCount, "drained");
                Assert.Equal(3, tq.Results.Count, "one callback per batch");
                foreach (UnlockBatchResult r in tq.Results)
                    Assert.True(r.Success, "all succeeded");
            });

            TestRunner.Test("queue: FIFO order preserved across batches", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.EnqueueMany(150, "ach");
                tq.Queue.PumpAll();
                List<string> order = new List<string>();
                foreach (TransportRequest req in tq.Transport.Requests)
                {
                    JsonValue j = Json.Parse(System.Text.Encoding.UTF8.GetString(req.Body));
                    for (int i = 0; i < j["unlocks"].Count; i++)
                        order.Add(j["unlocks"][i]["achievement_origin_id"].AsString());
                }
                Assert.Equal(150, order.Count, "all items seen");
                for (int i = 0; i < 150; i++)
                    Assert.Equal("ach_" + i.ToString(CultureInfo.InvariantCulture), order[i], "order at " + i);
            });

            TestRunner.Test("queue: pacing — max 30 requests per rolling 60s", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.EnqueueMany(3100); // 31 batches of 100
                long minute0 = tq.Clock.Now / 60;

                int sent = tq.Queue.PumpAll();
                Assert.Equal(30, sent, "30 requests allowed in the first minute");
                Assert.Equal(30, tq.Transport.Requests.Count, "30 requests sent");
                Assert.Equal(100, tq.Queue.PendingCount, "one batch still pending");
                foreach (TransportRequest req in tq.Transport.Requests)
                    Assert.Equal(minute0.ToString(CultureInfo.InvariantCulture), req.Headers["X-Plafomo-Minute"], "same fake minute");

                // Still within the window -> nothing more.
                tq.Clock.Advance(30);
                Assert.Equal(0, tq.Queue.PumpAll(), "paced: no sends at +30s");

                // Window cleared -> the 31st batch goes.
                tq.Clock.Advance(30);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends at +60s");
                Assert.Equal(31, tq.Transport.Requests.Count, "31 requests total");
                Assert.Equal(0, tq.Queue.PendingCount, "drained");
            });

            TestRunner.Test("queue: 429 -> exponential backoff >= 60s, items kept", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.Responder = (i, req) => FakeTransport.Error(429, "rate_limited");
                tq.EnqueueMany(10);

                int sent = tq.Queue.PumpAll();
                Assert.Equal(1, sent, "first attempt sent");
                Assert.Equal(10, tq.Queue.PendingCount, "items kept for retry");

                Assert.Equal(0, tq.Queue.PumpAll(), "immediate retry blocked");
                tq.Clock.Advance(59);
                Assert.Equal(0, tq.Queue.PumpAll(), "still blocked at +59s (backoff >= 60s)");
                tq.Clock.Advance(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends at +60s");
                Assert.Equal(2, tq.Transport.Requests.Count, "two attempts");

                // Second consecutive 429 -> doubled backoff (120s).
                Assert.Equal(0, tq.Queue.PumpAll(), "blocked immediately after 2nd 429");
                tq.Clock.Advance(119);
                Assert.Equal(0, tq.Queue.PumpAll(), "blocked at +119s");
                tq.Clock.Advance(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends at +120s");
            });

            TestRunner.Test("queue: 5xx -> exponential backoff, items kept", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.Responder = (i, req) => TransportResponse.Of(503, "{\"error\":\"upstream\"}");
                tq.EnqueueMany(5);

                Assert.Equal(1, tq.Queue.PumpAll(), "first attempt");
                Assert.Equal(5, tq.Queue.PendingCount, "kept");
                tq.Clock.Advance(29);
                Assert.Equal(0, tq.Queue.PumpAll(), "blocked at +29s (base 30s)");
                tq.Clock.Advance(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends at +30s");
                // second failure -> 60s backoff
                tq.Clock.Advance(59);
                Assert.Equal(0, tq.Queue.PumpAll(), "blocked at +59s into 60s backoff");
                tq.Clock.Advance(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends at +60s");
                Assert.Equal(3, tq.Transport.Requests.Count, "three attempts");
            });

            TestRunner.Test("queue: network error -> backoff, items kept, retry later", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.ThrowNetwork = true;
                tq.EnqueueMany(7);

                Assert.Equal(1, tq.Queue.PumpAll(), "one attempt (transport threw)");
                Assert.Equal(7, tq.Queue.PendingCount, "items kept after network error");
                Assert.Equal(1, tq.Transport.Requests.Count, "attempt recorded");

                tq.Clock.Advance(29);
                Assert.Equal(0, tq.Queue.PumpAll(), "blocked at +29s");
                tq.Clock.Advance(1);
                tq.Transport.ThrowNetwork = false;
                tq.Transport.Responder = (i, req) => FakeTransport.Ok(new UnlockItemResult { OriginId = "x", Status = "provisional" });
                Assert.Equal(1, tq.Queue.PumpAll(), "retry succeeds after backoff");
                Assert.Equal(0, tq.Queue.PendingCount, "drained");
                Assert.Equal(2, tq.Transport.Requests.Count, "two attempts");
            });

            TestRunner.Test("queue: 401 family -> NO retry, batch dropped, error surfaced", () =>
            {
                string[] codes = { "bad_auth", "key_revoked", "key_owner_not_player", "app_suspended" };
                foreach (string code in codes)
                {
                    var tq = new TestQueue();
                    tq.SetKey();
                    tq.Transport.Responder = (i, req) => FakeTransport.Error(401, code);
                    tq.EnqueueMany(5);

                    int sent = tq.Queue.PumpAll();
                    Assert.Equal(1, sent, code + ": one attempt only");
                    Assert.Equal(0, tq.Queue.PendingCount, code + ": batch dropped (no retry)");
                    Assert.Equal(1, tq.Results.Count, code + ": one callback");
                    Assert.Equal(code, tq.Results[0].Error, code + ": error surfaced");
                    Assert.Equal(0, tq.Queue.PumpAll(), code + ": nothing further");
                    Assert.Equal(1, tq.Transport.Requests.Count, code + ": no extra requests");
                }
            });

            TestRunner.Test("queue: 403 client_reports_disabled -> no retry, dropped", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.Responder = (i, req) => FakeTransport.Error(403, "client_reports_disabled");
                tq.EnqueueMany(3);
                tq.Queue.PumpAll();
                Assert.Equal(0, tq.Queue.PendingCount, "dropped");
                Assert.Equal("client_reports_disabled", tq.Results[0].Error, "surfaced");
                Assert.Equal(1, tq.Transport.Requests.Count, "one attempt");
            });

            TestRunner.Test("queue: clock_skew -> offset from server_minute, ONE retry, then success", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                long localMinute = tq.Clock.Now / 60;          // 29955000
                long skewedMinute = localMinute - 5;
                tq.Transport.Responder = (i, req) =>
                    i == 0
                        ? FakeTransport.Error(401, "clock_skew", skewedMinute)
                        : FakeTransport.Ok(new UnlockItemResult { OriginId = "a_0", Status = "provisional" });
                tq.EnqueueMany(3);

                int sent = tq.Queue.PumpAll();
                Assert.Equal(1, sent, "one batch (skew retry happens inside the batch send)");
                Assert.Equal(2, tq.Transport.Requests.Count, "exactly two HTTP attempts");
                Assert.Equal(skewedMinute.ToString(CultureInfo.InvariantCulture),
                    tq.Transport.HeaderOf(1, "X-Plafomo-Minute"), "retry uses server-corrected minute");
                Assert.Equal(skewedMinute * 60 - tq.Clock.Now, tq.Queue.ClockOffsetSeconds, "offset stored in memory");
                Assert.Equal(0, tq.Queue.PendingCount, "drained after successful retry");
                Assert.Equal(1, tq.Results.Count, "one callback");
                Assert.True(tq.Results[0].Success, "retry succeeded");
                Assert.Equal("provisional", tq.Results[0].Results[0].Status, "item status surfaced");
            });

            TestRunner.Test("queue: clock_skew persisting -> exactly one retry, then surface + drop", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                long localMinute = tq.Clock.Now / 60;
                tq.Transport.Responder = (i, req) => FakeTransport.Error(401, "clock_skew", localMinute - 5);
                tq.EnqueueMany(2);

                int sent = tq.Queue.PumpAll();
                Assert.Equal(1, sent, "one batch (initial + exactly one retry inside, no loop)");
                Assert.Equal(2, tq.Transport.Requests.Count, "no further requests");
                Assert.Equal(0, tq.Queue.PendingCount, "batch dropped");
                Assert.Equal(1, tq.Results.Count, "surfaced once");
                Assert.Equal("clock_skew", tq.Results[0].Error, "error surfaced");
            });

            TestRunner.Test("queue: clock_skew without server_minute -> no retry, dropped", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.Responder = (i, req) => FakeTransport.Error(401, "clock_skew"); // no server_minute
                tq.EnqueueMany(2);
                int sent = tq.Queue.PumpAll();
                Assert.Equal(1, sent, "cannot correct without server_minute -> no retry");
                Assert.Equal(0, tq.Queue.PendingCount, "dropped");
                Assert.Equal("clock_skew", tq.Results[0].Error, "surfaced");
            });

            TestRunner.Test("queue: per-item held/rejected/duplicate statuses surfaced via callback", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.Transport.Responder = (i, req) => FakeTransport.Ok(
                    new UnlockItemResult { OriginId = "ach_0", Status = "provisional" },
                    new UnlockItemResult { OriginId = "ach_1", Status = "held", Reason = "daily_cap" },
                    new UnlockItemResult { OriginId = "ach_2", Status = "duplicate" },
                    new UnlockItemResult { OriginId = "ach_3", Status = "rejected", Reason = "unknown_achievement" });
                tq.EnqueueMany(4);
                tq.Queue.PumpAll();
                Assert.Equal(1, tq.Results.Count, "one batch callback");
                List<UnlockItemResult> items = tq.Results[0].Results;
                Assert.Equal(4, items.Count, "four item results");
                Assert.Equal("provisional", items[0].Status, "item 0");
                Assert.Equal("held", items[1].Status, "item 1");
                Assert.Equal("daily_cap", items[1].Reason, "item 1 reason");
                Assert.Equal("duplicate", items[2].Status, "item 2");
                Assert.Equal("rejected", items[3].Status, "item 3");
                Assert.Equal("unknown_achievement", items[3].Reason, "item 3 reason");
                Assert.Equal(0, tq.Queue.PendingCount, "consumed");
            });

            TestRunner.Test("queue: request carries game_version, fingerprint, auth minute", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                tq.EnqueueMany(1);
                tq.Queue.PumpAll();
                TransportRequest req = tq.Transport.Requests[0];
                Assert.Equal("POST", req.Method, "method");
                Assert.Equal("https://example.invalid/api/dev/ingest/v1/client-unlocks", req.Url, "endpoint");
                Assert.Equal("application/json", req.Headers["Content-Type"], "content type");
                Assert.Equal("plfm_sb_test00000000000000000000aa", req.Headers["X-Plafomo-Key"], "public app key");
                Assert.Equal((tq.Clock.Now / 60).ToString(CultureInfo.InvariantCulture), req.Headers["X-Plafomo-Minute"], "minute");
                JsonValue body = Json.Parse(tq.Transport.BodyOf(0));
                Assert.Equal("1.0.0-test", body["game_version"].AsString(), "game_version");
                Assert.Equal("test-device-00000000-0000-0000-0000-000000000001", body["device_fingerprint"].AsString(), "fingerprint");
            });

            TestRunner.Test("queue: success resets backoff state", () =>
            {
                var tq = new TestQueue();
                tq.SetKey();
                int[] mode = { 500, 200 };
                int calls = 0;
                tq.Transport.Responder = (i, req) =>
                {
                    int m = mode[Math.Min(calls, mode.Length - 1)];
                    calls++;
                    return m == 500 ? TransportResponse.Of(500, "{}") : FakeTransport.Ok();
                };
                tq.EnqueueMany(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "first attempt -> 500");
                tq.Clock.Advance(30);
                Assert.Equal(1, tq.Queue.PumpAll(), "retry -> 200");
                Assert.Equal(0, tq.Queue.PendingCount, "drained");
                // Backoff must be reset: enqueue again and pump immediately.
                tq.EnqueueMany(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "immediate send works after success reset");
            });
        }
    }
}
