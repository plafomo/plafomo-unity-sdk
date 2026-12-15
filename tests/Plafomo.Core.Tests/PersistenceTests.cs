using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace Plafomo.Tests
{
    public static class PersistenceTests
    {
        private static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "plafomo-sdk-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void Run()
        {
            Console.WriteLine("[Persistence]");

            TestRunner.Test("persistence: round-trip survives a fresh queue instance", () =>
            {
                string path = Path.Combine(TempDir(), "queue.json");

                // Session 1: enqueue 3 rich items, then "app restart" (dispose).
                var tq1 = new TestQueue(path);
                tq1.SetKey();
                tq1.Queue.Enqueue(new UnlockReport("ach_one", 1797338100, 5400, "self", "acct-1", "pev-1"));
                tq1.Queue.Enqueue(new UnlockReport("ach_two", 1797338200));
                tq1.Queue.Enqueue(new UnlockReport("ach_\"quoted\"\\back", 1797338300, 0, "platform_callback"));
                Assert.Equal(3, tq1.Queue.PendingCount, "three pending");
                Assert.True(File.Exists(path), "state file written");
                tq1.Queue.Dispose();

                // Session 2: brand-new queue on the same file — items restored.
                var tq2 = new TestQueue(path);
                Assert.Equal(3, tq2.Queue.PendingCount, "restored pending count before any pump");
                tq2.SetKey();
                tq2.Transport.Responder = (i, req) => FakeTransport.Ok(
                    new UnlockItemResult { OriginId = "ach_one", Status = "provisional" },
                    new UnlockItemResult { OriginId = "ach_two", Status = "provisional" },
                    new UnlockItemResult { OriginId = "ach_\"quoted\"\\back", Status = "held", Reason = "min_playtime" });
                int sent = tq2.Queue.PumpAll();
                Assert.Equal(1, sent, "one batch");
                Assert.Equal(0, tq2.Queue.PendingCount, "drained");

                // Verify the restored fields arrived unchanged.
                JsonValue body = Json.Parse(tq2.Transport.BodyOf(0));
                JsonValue unlocks = body["unlocks"];
                Assert.Equal(3, unlocks.Count, "three items in the request");
                Assert.Equal("ach_one", unlocks[0]["achievement_origin_id"].AsString(), "item 1 origin");
                Assert.Equal("2026-12-15T12:35:00Z", unlocks[0]["reported_at"].AsString(), "item 1 reported_at preserved");
                Assert.Equal(5400L, unlocks[0]["playtime_seconds"].AsLong().Value, "item 1 playtime preserved");
                Assert.Equal("self", unlocks[0]["event_source"].AsString(), "item 1 event_source preserved");
                Assert.Equal("acct-1", unlocks[0]["platform_account_id"].AsString(), "item 1 platform_account_id preserved");
                Assert.Equal("pev-1", unlocks[0]["platform_event_id"].AsString(), "item 1 platform_event_id preserved");
                Assert.Null(unlocks[1]["playtime_seconds"], "item 2 optional fields stay omitted");
                Assert.Equal("ach_\"quoted\"\\back", unlocks[2]["achievement_origin_id"].AsString(), "item 3 escaping round-trip");
                Assert.Equal("platform_callback", unlocks[2]["event_source"].AsString(), "item 3 event_source");
            });

            TestRunner.Test("persistence: state file contains NO key material", () =>
            {
                string path = Path.Combine(TempDir(), "queue.json");
                var tq = new TestQueue(path);
                KatVector v = KatVectors.All[0];
                tq.SetKey(v.FullKey);
                tq.EnqueueMany(2);
                string text = File.ReadAllText(path);
                Assert.NotContains(text, v.FullKey, "full key must not be in the state file");
                Assert.NotContains(text, v.SecretB64Url, "secret must not be in the state file");
                Assert.NotContains(text, v.PublicId, "public id not needed in queue state (not asserted either way — just informational)");
            });

            TestRunner.Test("persistence: backoff state survives restart", () =>
            {
                string path = Path.Combine(TempDir(), "queue.json");
                var tq1 = new TestQueue(path);
                tq1.SetKey();
                tq1.Transport.Responder = (i, req) => FakeTransport.Error(429, "rate_limited");
                tq1.EnqueueMany(2);
                tq1.Queue.PumpAll(); // -> 429, backoff T+60 persisted
                Assert.True(File.Exists(path), "state written");
                tq1.Queue.Dispose();

                var tq2 = new TestQueue(path);
                Assert.Equal(2, tq2.Queue.PendingCount, "items restored");
                tq2.SetKey();
                Assert.Equal(0, tq2.Queue.PumpAll(), "backoff honored after restart");
                tq2.Clock.Advance(60);
                Assert.Equal(1, tq2.Queue.PumpAll(), "sends after persisted backoff expires");
            });

            TestRunner.Test("persistence: corrupt state file -> fresh start, file quarantined", () =>
            {
                string dir = TempDir();
                string path = Path.Combine(dir, "queue.json");
                File.WriteAllText(path, "{ this is not json {{{");

                var tq = new TestQueue(path);
                Assert.Equal(0, tq.Queue.PendingCount, "starts empty despite corrupt file");
                Assert.False(File.Exists(path), "corrupt file moved aside");
                // quarantine file exists
                string[] files = Directory.GetFiles(dir);
                Assert.Equal(1, files.Length, "quarantined file present");
                Assert.Contains(Path.GetFileName(files[0]), ".corrupt-", "quarantine naming");

                // queue still works
                tq.SetKey();
                tq.EnqueueMany(1);
                Assert.Equal(1, tq.Queue.PumpAll(), "sends after recovery");
            });

            TestRunner.Test("persistence: StoragePath subdirectory is created", () =>
            {
                string path = Path.Combine(TempDir(), "nested", "deep", "queue.json");
                var tq = new TestQueue(path);
                tq.SetKey();
                tq.EnqueueMany(1);
                Assert.True(File.Exists(path), "file created in nested dirs");
            });

            TestRunner.Test("persistence: atomic write leaves no .tmp leftovers", () =>
            {
                string dir = TempDir();
                string path = Path.Combine(dir, "queue.json");
                var tq = new TestQueue(path);
                tq.SetKey();
                tq.EnqueueMany(3);
                tq.Queue.PumpAll();
                string[] leftovers = Directory.GetFiles(dir, "*.tmp");
                Assert.Equal(0, leftovers.Length, "no .tmp leftovers");
            });
        }
    }
}
