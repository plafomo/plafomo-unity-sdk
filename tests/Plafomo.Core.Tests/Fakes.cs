using System;
using System.Collections.Generic;
using System.Text;

namespace Plafomo.Tests
{
    /// <summary>Deterministic clock for pacing/backoff tests (no real waiting).</summary>
    public sealed class FakeClock : IClock
    {
        public long Now;

        public FakeClock(long startUnixSeconds = 1797300000)
        {
            Now = startUnixSeconds;
        }

        public long NowUnixSeconds()
        {
            return Now;
        }

        public void Advance(long seconds)
        {
            Now += seconds;
        }
    }

    /// <summary>In-memory ITransport: records requests, replays canned responses.</summary>
    public sealed class FakeTransport : ITransport
    {
        public readonly List<TransportRequest> Requests = new List<TransportRequest>();

        /// <summary>(callIndex, request) -> response. Null = always 200 with empty results.</summary>
        public Func<int, TransportRequest, TransportResponse> Responder;

        /// <summary>When true, Send throws TransportException (network failure simulation).</summary>
        public bool ThrowNetwork;

        public TransportResponse Send(TransportRequest request)
        {
            Requests.Add(request);
            if (ThrowNetwork) throw new TransportException("simulated network failure");
            if (Responder != null) return Responder(Requests.Count - 1, request);
            return Ok();
        }

        public string BodyOf(int index)
        {
            return Encoding.UTF8.GetString(Requests[index].Body);
        }

        public string HeaderOf(int index, string name)
        {
            string v;
            return Requests[index].Headers.TryGetValue(name, out v) ? v : null;
        }

        public static TransportResponse Ok(params UnlockItemResult[] items)
        {
            var sb = new StringBuilder("{\"results\":[");
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(ItemJson(items[i].OriginId, items[i].Status, items[i].Reason));
            }
            sb.Append("]}");
            return TransportResponse.Of(200, sb.ToString());
        }

        public static TransportResponse EmptyOk()
        {
            return TransportResponse.Of(200, "{\"results\":[]}");
        }

        public static TransportResponse Error(int status, string code, long? serverMinute = null)
        {
            var sb = new StringBuilder("{\"error\":\"").Append(Json.Escape(code)).Append('"');
            if (serverMinute.HasValue)
                sb.Append(",\"server_minute\":").Append(serverMinute.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            sb.Append('}');
            return TransportResponse.Of(status, sb.ToString());
        }

        public static string ItemJson(string originId, string status, string reason = null)
        {
            var sb = new StringBuilder("{\"p\":\"").Append(Json.Escape(originId))
                .Append("\",\"s\":\"").Append(Json.Escape(status)).Append('"');
            if (reason != null)
                sb.Append(",\"r\":\"").Append(Json.Escape(reason)).Append('"');
            sb.Append('}');
            return sb.ToString();
        }
    }

    /// <summary>Convenience wrapper: clock + transport + queue + captured callbacks.</summary>
    public sealed class TestQueue
    {
        public FakeClock Clock;
        public FakeTransport Transport;
        public UnlockQueue Queue;
        public readonly List<UnlockBatchResult> Results = new List<UnlockBatchResult>();
        public readonly List<string> Logs = new List<string>();
        public string StoragePath;

        public TestQueue(string storagePath = null)
        {
            Clock = new FakeClock();
            Transport = new FakeTransport();
            StoragePath = storagePath;
            Build();
        }

        public void Build()
        {
            var config = new UnlockQueueConfig
            {
                Transport = Transport,
                AppKey = "plfm_sb_test00000000000000000000aa",
                GameVersion = "1.0.0-test",
                DeviceFingerprint = "test-device-00000000-0000-0000-0000-000000000001",
                StoragePath = StoragePath,
                EndpointUrl = "https://example.invalid/api/dev/ingest/v1/client-unlocks"
            };
            Queue = new UnlockQueue(config, Clock, r => Results.Add(r), m => Logs.Add(m));
        }

        public void SetKey(string fullKey = null)
        {
            Queue.SetPlayerKey(PlafomoKey.Parse(fullKey ?? KatVectors.All[0].FullKey));
        }

        public void EnqueueMany(int count, string prefix = "ach")
        {
            for (int i = 0; i < count; i++)
                Queue.Enqueue(new UnlockReport(prefix + "_" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), Clock.Now + i));
        }
    }
}
