using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Plafomo
{
    /// <summary>Configuration for an <see cref="UnlockQueue"/>.</summary>
    public sealed class UnlockQueueConfig
    {
        /// <summary>Required. The only IO seam (Unity adapter in production, fake in tests).</summary>
        public ITransport Transport;

        /// <summary>Required. PUBLIC app key (plfm_...) — identifies the game. Not a secret.</summary>
        public string AppKey;

        /// <summary>Required. Your game's version string, e.g. "1.0.3".</summary>
        public string GameVersion;

        /// <summary>Optional. Stable per-install identifier (NOT a hardware fingerprint).</summary>
        public string DeviceFingerprint;

        /// <summary>
        /// Optional. Path of the JSON file used to persist pending unlocks across
        /// app restarts. Null = in-memory only. Contains NO key material.
        /// </summary>
        public string StoragePath;

        /// <summary>Overrides the endpoint (tests / staging). Defaults to the production URL.</summary>
        public string EndpointUrl;

        /// <summary>The player's personal key. May be set later via SetPlayerKey().</summary>
        public PlafomoKey PlayerKey;
    }

    /// <summary>
    /// Batches, persists, paces and retries client-unlocks reports.
    ///
    /// Guarantees:
    ///  - max 100 unlocks per request (server limit);
    ///  - <= 30 requests per rolling 60s per key (server rate limit), pacing is
    ///    checked BEFORE every send and pumps simply return when paced;
    ///  - pending items survive app restarts via an atomic JSON write;
    ///  - exponential backoff on 429 (>= 60s) and on 5xx / network errors;
    ///  - NO retry on 401-family auth errors (bad_auth, key_revoked,
    ///    key_owner_not_player, app_suspended, client_reports_disabled):
    ///    the batch is surfaced to the callback and dropped;
    ///  - clock_skew: the in-memory clock offset is adjusted from the
    ///    server-provided server_minute, ONE retry is allowed, then the batch
    ///    is surfaced and dropped.
    ///
    /// Thread safety: all public members are safe to call from any thread
    /// (internal lock). Callbacks run under the lock; re-entrant calls from a
    /// callback (e.g. Enqueue inside onBatchResult) are allowed.
    /// </summary>
    public sealed class UnlockQueue : IDisposable
    {
        private const long RateLimitedBackoffBaseSeconds = 60;   // contract: >= 60s on 429
        private const long RateLimitedBackoffCapSeconds = 1800;
        private const long NetworkBackoffBaseSeconds = 30;       // 5xx / network errors
        private const long NetworkBackoffCapSeconds = 900;

        private enum BatchOutcome
        {
            Continued,   // batch finished (sent or dropped); pump may continue
            Stopped      // backoff active or paced; stop pumping for now
        }

        private readonly object _gate = new object();
        private readonly UnlockQueueConfig _config;
        private readonly IClock _clock;
        private readonly Action<UnlockBatchResult> _onBatchResult;
        private readonly Action<string> _onLog;

        private readonly List<UnlockReport> _pending = new List<UnlockReport>();
        private readonly List<long> _sentAt = new List<long>(); // rolling 60s pacing window

        private long _backoffUntilUnix;
        private int _backoffAttempt;
        private long _clockOffsetSeconds; // adjusted on clock_skew; in-memory only
        private bool _loaded;
        private bool _disposed;

        public UnlockQueue(UnlockQueueConfig config, IClock clock = null,
                           Action<UnlockBatchResult> onBatchResult = null,
                           Action<string> onLog = null)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (config.Transport == null) throw new ArgumentException("config.Transport is required", "config");
            if (string.IsNullOrEmpty(config.AppKey)) throw new ArgumentException("config.AppKey is required", "config");
            if (string.IsNullOrEmpty(config.GameVersion)) throw new ArgumentException("config.GameVersion is required", "config");
            if (string.IsNullOrEmpty(config.EndpointUrl)) config.EndpointUrl = PlafomoDefaults.ClientUnlocksUrl;

            _config = config;
            _clock = clock ?? new SystemClock();
            _onBatchResult = onBatchResult;
            _onLog = onLog;
        }

        /// <summary>Number of unlock reports waiting to be sent.</summary>
        public int PendingCount
        {
            get { lock (_gate) { EnsureLoadedLocked(); return _pending.Count; } }
        }

        /// <summary>True once a player key has been set.</summary>
        public bool HasPlayerKey
        {
            get { lock (_gate) return _config.PlayerKey != null; }
        }

        /// <summary>Current in-memory clock offset (seconds), adjusted on clock_skew. Diagnostics.</summary>
        public long ClockOffsetSeconds
        {
            get { lock (_gate) return _clockOffsetSeconds; }
        }

        /// <summary>Sets (or replaces) the player's personal key. Key material is never written to the queue storage file.</summary>
        public void SetPlayerKey(PlafomoKey key)
        {
            if (key == null) throw new ArgumentNullException("key");
            lock (_gate)
            {
                EnsureLoadedLocked();
                _config.PlayerKey = key;
            }
        }

        /// <summary>Adds one unlock report to the queue (persisted immediately when StoragePath is set).</summary>
        public void Enqueue(UnlockReport report)
        {
            if (report == null) throw new ArgumentNullException("report");
            string err;
            if (!report.IsValid(out err))
                throw new ArgumentException("invalid unlock report: " + err, "report");
            lock (_gate)
            {
                EnsureLoadedLocked();
                ThrowIfDisposedLocked();
                _pending.Add(report);
                PersistLocked();
            }
        }

        /// <summary>Adds several unlock reports.</summary>
        public void EnqueueRange(IEnumerable<UnlockReport> reports)
        {
            if (reports == null) throw new ArgumentNullException("reports");
            foreach (UnlockReport r in reports) Enqueue(r);
        }

        /// <summary>
        /// Sends up to <paramref name="maxBatches"/> batches right now, respecting
        /// pacing and backoff. Returns the number of HTTP requests actually sent.
        /// Call repeatedly (e.g. every second from a background loop) to drain the
        /// queue as limits allow.
        /// </summary>
        public int Pump(int maxBatches)
        {
            if (maxBatches < 0) throw new ArgumentOutOfRangeException("maxBatches");
            lock (_gate)
            {
                EnsureLoadedLocked();
                ThrowIfDisposedLocked();
                int sent = 0;
                while (sent < maxBatches && _pending.Count > 0)
                {
                    if (_config.PlayerKey == null) break;          // cannot authenticate yet
                    long now = _clock.NowUnixSeconds();
                    if (now < _backoffUntilUnix) break;            // backing off after failures
                    if (!TryAcquirePacingSlotLocked(now)) break;   // <= 30 requests / 60s
                    BatchOutcome outcome = SendNextBatchLocked(now);
                    sent++;
                    if (outcome == BatchOutcome.Stopped) break;
                }
                return sent;
            }
        }

        /// <summary>Pumps until the queue is empty or pacing/backoff blocks further sends.</summary>
        public int PumpAll()
        {
            return Pump(int.MaxValue);
        }

        /// <summary>Writes the current pending state to StoragePath (automatic on mutations; exposed for explicit flushes).</summary>
        public void Persist()
        {
            lock (_gate)
            {
                EnsureLoadedLocked();
                PersistLocked();
            }
        }

        public void Dispose()
        {
            lock (_gate)
            {
                if (_disposed) return;
                _disposed = true;
                PersistLocked();
            }
        }

        // ---------- internals (all under _gate) ----------

        private void ThrowIfDisposedLocked()
        {
            if (_disposed) throw new ObjectDisposedException("UnlockQueue");
        }

        private bool TryAcquirePacingSlotLocked(long now)
        {
            long cutoff = now - PlafomoDefaults.RateLimitWindowSeconds;
            _sentAt.RemoveAll(t => t <= cutoff);
            if (_sentAt.Count >= PlafomoDefaults.RateLimitPerMinute) return false;
            _sentAt.Add(now);
            return true;
        }

        private void ApplyBackoffLocked(long baseSeconds, long capSeconds, long now)
        {
            long delay = baseSeconds;
            for (int i = 0; i < _backoffAttempt && delay < capSeconds; i++)
                delay *= 2;
            if (delay > capSeconds) delay = capSeconds;
            _backoffUntilUnix = now + delay;
            _backoffAttempt++;
            Log("backing off " + delay + "s (consecutive attempt " + _backoffAttempt + ")");
        }

        private BatchOutcome SendNextBatchLocked(long localNow)
        {
            int take = Math.Min(PlafomoDefaults.MaxBatchSize, _pending.Count);
            List<UnlockReport> batch = _pending.GetRange(0, take);
            _pending.RemoveRange(0, take);

            UnlockBatchResult parsed;
            try
            {
                parsed = SendBatchWithSkewRetryLocked(batch, localNow);
            }
            catch (TransportException ex)
            {
                Log("transport error: " + ex.Message);
                _pending.InsertRange(0, batch);
                ApplyBackoffLocked(NetworkBackoffBaseSeconds, NetworkBackoffCapSeconds, localNow);
                PersistLocked();
                return BatchOutcome.Stopped;
            }
            catch (ArgumentException ex)
            {
                // Should not happen (items validated at Enqueue); surface and drop.
                Log("invalid batch dropped: " + ex.Message);
                PersistLocked();
                var bad = new UnlockBatchResult { StatusCode = 0, Error = "invalid_batch", Detail = ex.Message };
                FireResultLocked(bad);
                return BatchOutcome.Continued;
            }

            if (parsed.Success)
            {
                _backoffUntilUnix = 0;
                _backoffAttempt = 0;
                PersistLocked();
                FireResultLocked(parsed);
                return BatchOutcome.Continued;
            }

            if (parsed.Error == ResponseHandler.ErrorClockSkew)
            {
                // clock_skew surviving the one allowed retry (or missing server_minute):
                // surface it and drop the batch (the game may report these unlocks again).
                Log("clock skew persists after one retry; dropping batch of " + batch.Count);
                PersistLocked();
                FireResultLocked(parsed);
                return BatchOutcome.Continued;
            }

            if (ResponseHandler.IsNonRetryable(parsed.Error))
            {
                // 401-family: no retry, per contract. Surface and drop.
                Log("auth error '" + parsed.Error + "' (status " + parsed.StatusCode + "); dropping batch of " + batch.Count);
                PersistLocked();
                FireResultLocked(parsed);
                return BatchOutcome.Continued;
            }

            if (parsed.StatusCode == 429 || parsed.Error == ResponseHandler.ErrorRateLimited)
            {
                _pending.InsertRange(0, batch);
                ApplyBackoffLocked(RateLimitedBackoffBaseSeconds, RateLimitedBackoffCapSeconds, localNow);
                PersistLocked();
                return BatchOutcome.Stopped;
            }

            if (parsed.StatusCode >= 500)
            {
                _pending.InsertRange(0, batch);
                ApplyBackoffLocked(NetworkBackoffBaseSeconds, NetworkBackoffCapSeconds, localNow);
                PersistLocked();
                return BatchOutcome.Stopped;
            }

            // Any other status (4xx oddities, 0): retrying will not help — surface and drop.
            Log("unexpected response (status " + parsed.StatusCode + ", error '" + parsed.Error + "'); dropping batch of " + batch.Count);
            PersistLocked();
            FireResultLocked(parsed);
            return BatchOutcome.Continued;
        }

        /// <summary>
        /// Sends one batch; on clock_skew with a server_minute, adjusts the
        /// in-memory offset and allows EXACTLY ONE retry, then returns whatever
        /// came back.
        /// </summary>
        private UnlockBatchResult SendBatchWithSkewRetryLocked(List<UnlockReport> batch, long localNow)
        {
            UnlockBatchResult first = SendBatchOnceLocked(batch, localNow);
            if (first.Error == ResponseHandler.ErrorClockSkew && first.ServerMinute.HasValue)
            {
                long serverMinute = first.ServerMinute.Value;
                _clockOffsetSeconds = serverMinute * 60 - localNow;
                Log("clock skew: resynced (offset " + _clockOffsetSeconds + "s, server_minute " +
                    serverMinute.ToString(CultureInfo.InvariantCulture) + "); retrying once");
                return SendBatchOnceLocked(batch, localNow);
            }
            return first;
        }

        private UnlockBatchResult SendBatchOnceLocked(List<UnlockReport> batch, long localNow)
        {
            long authMinute = MinuteAuth.ToUnixMinute(localNow + _clockOffsetSeconds);
            byte[] body = RequestBuilder.BuildBody(_config.GameVersion, _config.DeviceFingerprint, batch);
            TransportRequest request = RequestBuilder.BuildRequest(
                _config.EndpointUrl, _config.AppKey, _config.PlayerKey, authMinute, body);
            TransportResponse response = _config.Transport.Send(request); // may throw TransportException
            if (response == null)
                throw new TransportException("transport returned null response");
            return ResponseHandler.Parse(response.StatusCode, response.BodyText);
        }

        private void FireResultLocked(UnlockBatchResult parsed)
        {
            Action<UnlockBatchResult> handler = _onBatchResult;
            if (handler == null) return;
            try
            {
                handler(parsed);
            }
            catch (Exception ex)
            {
                Log("onBatchResult callback threw: " + ex.Message);
            }
        }

        private void Log(string message)
        {
            if (_onLog != null)
            {
                try { _onLog(message); }
                catch { /* logging must never break the queue */ }
            }
        }

        // ---------- persistence ----------

        private void EnsureLoadedLocked()
        {
            if (_loaded) return;
            _loaded = true;
            if (string.IsNullOrEmpty(_config.StoragePath)) return;
            try
            {
                if (!File.Exists(_config.StoragePath)) return;
                string text = File.ReadAllText(_config.StoragePath);
                if (string.IsNullOrWhiteSpace(text)) return;
                JsonValue json = Json.Parse(text);
                if (json == null || json.Kind != JsonKind.Object)
                    throw new JsonParseException("root is not an object");

                JsonValue backoff = json["backoff_until"];
                if (backoff != null && backoff.Kind == JsonKind.Number)
                {
                    long? b = backoff.AsLong();
                    if (b.HasValue && b.Value > 0) _backoffUntilUnix = b.Value;
                }

                JsonValue pending = json["pending"];
                if (pending != null && pending.Kind == JsonKind.Array)
                {
                    int skipped = 0;
                    for (int i = 0; i < pending.Count; i++)
                    {
                        JsonValue item = pending[i];
                        if (item == null || item.Kind != JsonKind.Object) { skipped++; continue; }
                        var u = new UnlockReport
                        {
                            AchievementOriginId = GetString(item, "o"),
                            ReportedAtUnixSeconds = GetLong(item, "t") ?? 0,
                            PlaytimeSeconds = GetInt(item, "p"),
                            EventSource = GetString(item, "e"),
                            PlatformAccountId = GetString(item, "a"),
                            PlatformEventId = GetString(item, "x")
                        };
                        string err;
                        if (u.IsValid(out err)) _pending.Add(u);
                        else skipped++;
                    }
                    if (skipped > 0) Log("queue state: skipped " + skipped + " invalid item(s)");
                }
                if (_pending.Count > 0)
                    Log("restored " + _pending.Count.ToString(CultureInfo.InvariantCulture) + " pending unlock(s) from storage");
            }
            catch (Exception ex)
            {
                Log("queue state file unreadable (" + ex.Message + "); starting fresh");
                try
                {
                    string quarantine = _config.StoragePath + ".corrupt-" +
                        DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
                    File.Move(_config.StoragePath, quarantine);
                }
                catch { /* best effort */ }
                _pending.Clear();
                _backoffUntilUnix = 0;
            }
        }

        private void PersistLocked()
        {
            if (string.IsNullOrEmpty(_config.StoragePath)) return;
            try
            {
                var sb = new StringBuilder("{\"version\":1");
                if (_backoffUntilUnix > 0)
                    sb.Append(",\"backoff_until\":").Append(_backoffUntilUnix.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"pending\":[");
                for (int i = 0; i < _pending.Count; i++)
                {
                    UnlockReport u = _pending[i];
                    if (i > 0) sb.Append(',');
                    sb.Append("{\"o\":\"").Append(Json.Escape(u.AchievementOriginId))
                      .Append("\",\"t\":").Append(u.ReportedAtUnixSeconds.ToString(CultureInfo.InvariantCulture));
                    if (u.PlaytimeSeconds.HasValue)
                        sb.Append(",\"p\":").Append(u.PlaytimeSeconds.Value.ToString(CultureInfo.InvariantCulture));
                    if (!string.IsNullOrEmpty(u.EventSource))
                        sb.Append(",\"e\":\"").Append(Json.Escape(u.EventSource)).Append('"');
                    if (!string.IsNullOrEmpty(u.PlatformAccountId))
                        sb.Append(",\"a\":\"").Append(Json.Escape(u.PlatformAccountId)).Append('"');
                    if (!string.IsNullOrEmpty(u.PlatformEventId))
                        sb.Append(",\"x\":\"").Append(Json.Escape(u.PlatformEventId)).Append('"');
                    sb.Append('}');
                }
                sb.Append("]}");

                string dir = Path.GetDirectoryName(_config.StoragePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string tmp = _config.StoragePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString());
                if (File.Exists(_config.StoragePath)) File.Delete(_config.StoragePath);
                File.Move(tmp, _config.StoragePath);
            }
            catch (Exception ex)
            {
                Log("failed to persist queue state: " + ex.Message);
            }
        }

        private static string GetString(JsonValue obj, string key)
        {
            JsonValue v = obj[key];
            return v != null && v.Kind == JsonKind.String ? v.StringValue : null;
        }

        private static long? GetLong(JsonValue obj, string key)
        {
            JsonValue v = obj[key];
            return v != null && v.Kind == JsonKind.Number ? v.AsLong() : null;
        }

        private static int? GetInt(JsonValue obj, string key)
        {
            long? l = GetLong(obj, key);
            if (!l.HasValue) return null;
            return (int)l.Value;
        }
    }
}
