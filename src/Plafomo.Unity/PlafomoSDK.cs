using System;
using System.IO;
using System.Threading;
using UnityEngine;

namespace Plafomo.Unity
{
    /// <summary>
    /// Plafomo achievement unlock reporting — static facade (the only class
    /// game code needs).
    ///
    /// Typical use:
    ///   // once at startup:
    ///   PlafomoSDK.Initialize(new PlafomoSdkConfig {
    ///       AppKey = "plfm_...",                 // your game's PUBLIC app key
    ///       GameVersion = Application.version
    ///   });
    ///
    ///   // once, when the player has entered their personal key
    ///   // (dashboard -> "Developer API Key" card -> shown exactly once):
    ///   PlafomoSDK.SetPlayerKey(keyFromPlayer);
    ///
    ///   // on every achievement unlock:
    ///   PlafomoSDK.ReportUnlock("trophy_0042", playtimeSeconds: 5400);
    ///
    /// Everything is fire-and-forget: reports are queued, persisted across
    /// restarts, paced (<= 30 requests/min per key) and retried with
    /// exponential backoff by a background pump thread. Never block the main
    /// thread on SDK calls except FlushNow() (explicit, rarely needed).
    /// </summary>
    public static class PlafomoSDK
    {
        private static readonly object InitLock = new object();
        private static UnlockQueue _queue;
        private static UnityWebRequestTransport _transport;
        private static Thread _pumpThread;
        private static volatile bool _pumpRunning;
        private static Action<string> _log;

        /// <summary>True after a successful Initialize.</summary>
        public static bool IsInitialized
        {
            get { lock (InitLock) return _queue != null; }
        }

        /// <summary>
        /// Fired once per sent batch (HTTP 200 with per-item results, or a
        /// request-level error). THREADING: fires on the SDK's background pump
        /// thread — marshal to the main thread yourself if you touch UI.
        /// </summary>
        public static event Action<UnlockBatchResult> BatchReported;

        /// <summary>Unlocks currently queued (pending send).</summary>
        public static int PendingCount
        {
            get
            {
                UnlockQueue q = _queue;
                return q != null ? q.PendingCount : 0;
            }
        }

        /// <summary>
        /// Initializes the SDK. Safe to call multiple times (later calls are
        /// no-ops). Restores a previously stored player key and any persisted
        /// unlock backlog (flush-on-init: the pump starts draining immediately).
        /// </summary>
        public static void Initialize(PlafomoSdkConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (string.IsNullOrEmpty(config.AppKey))
                throw new ArgumentException("AppKey is required (your game's PUBLIC Plafomo app key, plfm_...)", "config");

            lock (InitLock)
            {
                if (_queue != null)
                {
                    Log("PlafomoSDK already initialized — ignoring duplicate Initialize call");
                    return;
                }

                _log = config.Log ?? (m => Debug.Log("[Plafomo] " + m));
                _transport = new UnityWebRequestTransport();
                MainThreadDispatcher.Instance; // make sure the main-thread driver exists

                string storagePath = Path.Combine(Application.persistentDataPath, "Plafomo", "unlock_queue.json");

                var queueConfig = new UnlockQueueConfig
                {
                    Transport = _transport,
                    AppKey = config.AppKey,
                    GameVersion = string.IsNullOrEmpty(config.GameVersion) ? "1.0.0" : config.GameVersion,
                    DeviceFingerprint = DeviceFingerprint.GetOrGenerate(),
                    StoragePath = storagePath
                    // EndpointUrl left null -> PlafomoDefaults.ClientUnlocksUrl (production)
                };
                if (!string.IsNullOrEmpty(config.EndpointUrl))
                    queueConfig.EndpointUrl = config.EndpointUrl;

                // Restore a previously entered player key, if any.
                string savedKey = PlayerPrefsKeyStore.Load();
                PlafomoKey parsed;
                if (!string.IsNullOrEmpty(savedKey) && PlafomoKey.TryParse(savedKey, out parsed))
                {
                    queueConfig.PlayerKey = parsed;
                    _log("restored stored player key (public_id=" + parsed.PublicId + ")");
                }

                _queue = new UnlockQueue(queueConfig, new SystemClock(), OnBatchResultInternal, _log);
                StartPump();

                _log("initialized (game_version=" + queueConfig.GameVersion +
                     ", pending backlog=" + _queue.PendingCount + ")");
            }
        }

        /// <summary>
        /// Stores the player's personal API key (entered once in-game) and
        /// enables reporting. Returns false when the key string is malformed.
        /// </summary>
        public static bool SetPlayerKey(string fullKey)
        {
            PlafomoKey parsed;
            if (!PlafomoKey.TryParse(fullKey, out parsed))
            {
                Log("SetPlayerKey: invalid key format (expected plfk_<16-hex>_<43-char-base64url-secret>)");
                return false;
            }

            UnlockQueue q;
            lock (InitLock)
            {
                q = _queue;
                if (q == null)
                    throw new InvalidOperationException("PlafomoSDK.Initialize(...) must be called before SetPlayerKey");
            }

            PlayerPrefsKeyStore.Save(fullKey); // NOTE: PlayerPrefs is plaintext on most platforms — see PlayerPrefsKeyStore
            q.SetPlayerKey(parsed);            // outside InitLock: queue lock must never nest under InitLock
            Log("player key stored (public_id=" + parsed.PublicId + "); queued unlocks will start reporting");
            return true;
        }

        /// <summary>Forgets the stored player key (reporting stops; queue is kept).</summary>
        public static void ClearPlayerKey()
        {
            PlayerPrefsKeyStore.Clear();
            Log("player key cleared — reporting disabled until SetPlayerKey is called again");
            // NOTE: the queue keeps its in-memory key until app restart or a new SetPlayerKey;
            // clearing here only removes the persisted copy.
        }

        /// <summary>
        /// Reports one earned achievement. Fire-and-forget: the item is queued,
        /// persisted and sent by the background pump (paced <= 30 req/min).
        /// </summary>
        /// <param name="achievementOriginId">The achievement's origin_id in your game's Plafomo catalog.</param>
        /// <param name="playtimeSeconds">Optional playtime; the server may hold items below the catalog minimum.</param>
        /// <param name="platformAccountId">Optional (e.g. PSN/Xbox account id); stored for future cross-checks.</param>
        /// <param name="platformEventId">Optional platform event id; stored for future cross-checks.</param>
        /// <param name="eventSource">"self" (default) or "platform_callback".</param>
        public static void ReportUnlock(string achievementOriginId,
                                        int? playtimeSeconds = null,
                                        string platformAccountId = null,
                                        string platformEventId = null,
                                        string eventSource = "self")
        {
            if (string.IsNullOrEmpty(eventSource)) eventSource = "self";
            if (eventSource != "self" && eventSource != "platform_callback")
                throw new ArgumentException("eventSource must be 'self' or 'platform_callback'", "eventSource");

            UnlockQueue q;
            lock (InitLock)
            {
                q = _queue;
                if (q == null)
                    throw new InvalidOperationException("PlafomoSDK.Initialize(...) must be called before ReportUnlock");
            }

            var report = new UnlockReport(
                achievementOriginId,
                DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                playtimeSeconds,
                eventSource,
                platformAccountId,
                platformEventId);
            q.Enqueue(report); // validates the item (throws ArgumentException on bad input)
        }

        /// <summary>
        /// Drains the queue right now (respects pacing/backoff — returns when
        /// the queue is empty or a limit blocks further sends). BLOCKS the
        /// calling thread; the background pump already does this every second,
        /// so this is only for explicit moments (e.g. before app quit).
        /// </summary>
        public static void FlushNow()
        {
            UnlockQueue q;
            lock (InitLock) q = _queue;
            if (q != null) q.PumpAll();
        }

        /// <summary>Stops the pump and disposes the queue (persists pending items). Mostly for tests/editor.</summary>
        public static void Shutdown()
        {
            Thread pumpThread;
            UnlockQueue q;
            lock (InitLock)
            {
                _pumpRunning = false;
                pumpThread = _pumpThread;
                _pumpThread = null;
                q = _queue;
                _queue = null;
            }
            if (pumpThread != null && pumpThread != Thread.CurrentThread && !pumpThread.Join(2000))
                Log("warning: pump thread did not stop within 2s");
            if (q != null) q.Dispose();
            _transport = null;
        }

        // ---------- internals ----------

        private static void OnBatchResultInternal(UnlockBatchResult result)
        {
            Action<UnlockBatchResult> handler = BatchReported;
            if (handler != null)
            {
                try { handler(result); }
                catch (Exception e) { Debug.LogException(e); }
            }

            // Human-readable log line (never contains key material).
            if (result.Success)
            {
                foreach (UnlockItemResult item in result.Results)
                    Log("unlock " + item);
            }
            else
            {
                Log("batch failed: " + result.Error + " (status " + result.StatusCode + ")");
            }
        }

        private static void StartPump()
        {
            _pumpRunning = true;
            _pumpThread = new Thread(PumpLoop)
            {
                IsBackground = true,
                Name = "PlafomoUnlockPump"
            };
            _pumpThread.Start();
        }

        private static void PumpLoop()
        {
            while (_pumpRunning)
            {
                try
                {
                    UnlockQueue q = _queue;
                    if (q != null) q.PumpAll();
                }
                catch (Exception e)
                {
                    try { Log("pump error: " + e.Message); }
                    catch { /* never let logging kill the pump */ }
                }
                try { Thread.Sleep(1000); }
                catch { /* thread interrupted */ }
            }
        }

        private static void Log(string message)
        {
            Action<string> sink = _log;
            if (sink != null)
            {
                try { sink(message); }
                catch { /* logging must never break the SDK */ }
            }
        }
    }
}
