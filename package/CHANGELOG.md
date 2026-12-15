# Changelog

## 0.1.0 — first release (client-direct unlock reporting)

- `Plafomo.Core` (pure C#, netstandard2.0, zero Unity dependencies, dotnet-tested):
  - `PlafomoKey` — parse/validate personal keys (`^plfk_[0-9a-f]{16}_[A-Za-z0-9_-]{43}$`);
    public id + base64url-decoded secret; secret never logged/serialized.
  - `MinuteAuth` — plf-minute-v1: `lowercase_hex(HMAC-SHA256(secret, "PLFMINUTE-V1|" + unix_minute))`;
    KAT vectors cross-checked byte-for-byte against a python3 reference implementation.
  - `RequestBuilder` — frozen client-unlocks body schema + the four auth headers.
  - `UnlockQueue` — batching (<=100/request), JSON persistence across restarts,
    pacing (<=30 requests/min/key), exponential backoff on 429 (>=60s) and 5xx/network,
    no retry on 401-family errors, clock_skew resync from `server_minute` with ONE retry.
  - `ResponseHandler` — per-item results (provisional/held/duplicate/rejected + reason)
    and request-level errors (bad_auth, key_revoked, key_owner_not_player, clock_skew,
    rate_limited, app_suspended, client_reports_disabled).
  - `ITransport` — the only IO seam (fake transports in tests; no real network in the harness).
- `Plafomo.Unity` (thin adapters, Unity 2021.3+):
  - `UnityWebRequestTransport` — main-thread UnityWebRequest, blocking pump-thread `Send()`.
  - `PlayerPrefsKeyStore` — player key entered once, stored with a documented security tradeoff.
  - `DeviceFingerprint` — random per-install GUID in persistentDataPath (not a hardware fingerprint).
  - `PlafomoSDK` — static facade: `Initialize` / `SetPlayerKey` / `ReportUnlock` /
    `FlushNow` / `Shutdown`, background pump thread, flush-on-init, `BatchReported` event.
- Sample: `Samples~/ApiKeyDemo` — runtime-built minimal EN UI (key input, test-report
  button, per-item result log) hosted by a tiny scene.
- Tests: dotnet console harness (`tests/`) — key parsing, KAT minute auth, request
  building, response mapping, queue batching/pacing/backoff/clock-skew, persistence
  round-trip. All green on .NET SDK 8 (see repo README).
