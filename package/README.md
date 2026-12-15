# Plafomo SDK for Unity (v0.1.0)

Client-direct achievement unlock reporting for Plafomo — for games on
non-Steam platforms (console ports, indie builds) that have no developer
server in the loop.

The player generates a **personal API key** on the Plafomo keys page, pastes
it into your game ONCE, and your game then reports every earned achievement
directly to Plafomo. Each request is authenticated with a **per-minute HMAC
derived from the key secret** (scheme: `plf-minute-v1`) — the key secret is
never transmitted, only the short-lived HMAC value.

One active key per player at any moment: generating a new key on the
dashboard rotates (revokes) the old one; revoking kills reporting instantly.

---

## Install (UPM)

**From the tarball** (recommended for v0):
Unity → Window → Package Manager → `+` → Install package from tarball… →
pick `plafomo-sdk-unity-0.1.0.tgz`.

**From git** (if you host this repo):
Package Manager → `+` → Install package from git URL… →
`https://<your-host>/pl-unity-sdk.git?path=/package#sdk-v0.1.0`
(the package lives in the repo's `package/` directory).

Requires Unity **2021.3+**. The runtime code has no third-party dependencies.
The sample scene uses UnityEngine.UI (built into modern Unity projects).

What you get:

```
Runtime/Plafomo.Core/     pure C# — key parsing, minute auth, request building,
                          persistent+paced+retried unlock queue, response handling
Runtime/Plafomo.Unity/    Unity adapters — UnityWebRequest transport, PlayerPrefs
                          key store, device fingerprint, PlafomoSDK facade
Samples~/ApiKeyDemo/      sample scene with a minimal UI (key input, test report,
                          result log)
```

---

## Setup

### 0. Prerequisites (developer side, one-time)

1. Your game must exist in the Plafomo catalog: a Plafomo **app** (with its
   PUBLIC app key, `plfm_...`) and the game's **achievement catalog**
   (`origin_id`s) registered server-side by/with Plafomo. See the integration
   guide for catalog registration. **Achievements your game reports must
   already be in the catalog** — unknown `origin_id`s come back per-item as
   `rejected / unknown_achievement`.
2. Take note of your app's PUBLIC app key. It identifies the game and is safe
   to embed in the client. (The app *secret* used for server-to-server HMAC
   calls is a different thing and is never needed inside the game.)

### 1. Initialize

```csharp
using Plafomo;
using Plafomo.Unity;

void Awake()
{
    PlafomoSDK.Initialize(new PlafomoSdkConfig
    {
        AppKey = "plfm_...",          // your game's PUBLIC app key
        GameVersion = Application.version
    });
}
```

`Initialize` restores a previously stored player key and any persisted unlock
backlog, then starts a background pump that drains the queue (paced, retried).
It is safe to call once at startup; duplicate calls are no-ops.

### 2. Player enters their key (once)

The player signs in to Plafomo, opens the **Developer API Key** card on their
dashboard, and clicks *Generate key*. The full key (`plfk_...`) is shown
**exactly once** — the player pastes it into your game:

```csharp
bool ok = PlafomoSDK.SetPlayerKey(keyFromPlayer);
if (!ok) {
    // malformed input — ask again. Expected format:
    // plfk_<16-hex-public-id>_<43-char-base64url-secret>
}
```

The key is stored on the device (see *Security notes* below) and reused on
later launches — you only need to ask when none is stored or when reporting
fails with `key_revoked`.

### 3. Report unlocks

```csharp
// minimal:
PlafomoSDK.ReportUnlock("trophy_0042");

// with playtime + platform cross-check fields:
PlafomoSDK.ReportUnlock(
    achievementOriginId: "trophy_0042",
    playtimeSeconds: 5400,
    platformAccountId: psnOrXboxAccountId,   // optional, stored not validated (v0)
    platformEventId: platformEventId);       // optional
```

`ReportUnlock` is fire-and-forget and never blocks: the item is validated,
queued, persisted to disk and sent by the background pump. Calls are cheap —
report as often as unlocks happen.

Optional: observe per-batch outcomes (UI, analytics):

```csharp
PlafomoSDK.BatchReported += result =>
{
    // THREADING: fires on the SDK's background thread.
    if (result.Success)
        foreach (var item in result.Results)
            Debug.Log(item.OriginId + " -> " + item.Status + " " + item.Reason);
    else
        Debug.Log("report batch failed: " + result.Error);
};
```

### Sample scene walkthrough

Import the **ApiKeyDemo** sample (Package Manager → Plafomo SDK → Samples →
Import), open `Samples/ApiKeyDemo/ApiKeyDemo.unity` and press Play:

1. In `ApiKeyDemoRunner.cs`, set `DemoAppKey` to your public app key and
   `DemoAchievementOriginId` to a real catalog `origin_id`.
2. The scene builds its UI at runtime: paste the player key → **Save key** →
   **Report test unlock**. The log shows the server's per-item result
   (`provisional`, `held`, `duplicate`, `rejected` + reason).

---

## Server behavior you must know

Reports are processed by a server-side trust pipeline. Everything below is
decided server-side — the SDK only transports and surfaces results.

**Per-item statuses** (each unlock in a batch gets one):

| Status | Meaning |
|---|---|
| `provisional` | Accepted into the pipeline; waits out the app's **hold window** (default 72h), then becomes `accepted` and counts toward rewards. |
| `held` | Flagged for review or limits: `daily_cap` (daily unlock cap per app), `velocity` (too many reports in a trailing window), `min_playtime` (reported playtime below the achievement's minimum). Held items can still be promoted/rejected by the game's Plafomo admins. |
| `duplicate` | This player already has this achievement recorded — zero side effects. |
| `rejected` | Dropped: `unknown_achievement` (not in your game's catalog), `future_timestamp` (reported_at more than 5 min in the future), `bad_timestamp`, `invalid_event_source`. |

Rewards **finalize server-side** after the hold window — do not grant
rewards client-side based on a `provisional` result.

**Limits** (per app, per player):

- **Rate limit:** 30 authenticated calls per minute per key. Beyond that the
  server answers `429 rate_limited`. The SDK paces itself at ≤30 requests/min
  and backs off (≥60s, exponential) on 429 — but if your game queues an
  enormous backlog, expect it to drain over minutes, not seconds.
- **Daily cap / velocity:** configured per app (defaults: 100 unlocks/day,
  20 reports per trailing 10 min). Exceeding them yields `held`, not errors.

**Clock skew:** the server accepts requests whose auth minute is within
±1 minute of the server minute. If your device clock is off by more, the
server answers `401 clock_skew` **with the current `server_minute`**; the SDK
resyncs its in-memory clock offset from that value and retries once
automatically. No action needed from you.

**Request-level errors** (whole batch, surfaced via `BatchReported` / logs):

| Error | Meaning | SDK behavior |
|---|---|---|
| `bad_auth` | Unknown app key or key id, missing/wrong auth value, bad minute format | No retry; batch dropped. Usually a config problem. |
| `key_revoked` | Player rotated or revoked their key | No retry; batch dropped. Ask the player for the new key (`SetPlayerKey`). |
| `key_owner_not_player` | Key owner's account is no longer a player account | No retry; batch dropped. |
| `app_suspended` | The app is suspended | No retry; batch dropped. Contact Plafomo. |
| `client_reports_disabled` | Admin kill switch for client reports | No retry; batch dropped. |
| `clock_skew` | Device clock beyond ±1 min | Auto-resync + ONE retry, then dropped. |

Dropped batches are surfaced to your `BatchReported` handler — decide whether
to re-queue them yourself (e.g. after the player enters a fresh key).

---

## Security notes

- **The key secret is never transmitted.** Only a per-minute HMAC value
  (`PLFMINUTE-V1|<unix_minute>`, hex, keyed by the secret) leaves the device.
  Captured traffic reveals nothing reusable: each minute's value is useless
  for other minutes.
- **The key is stored on the device** (Unity PlayerPrefs in v0). PlayerPrefs
  is *plaintext* on most platforms — anyone with device or backup access can
  read it. This matches the Plafomo threat model (the secret only unlocks
  *reporting* for that player, capped by server-side limits), but for
  stronger security move storage to the OS keychain (iOS Keychain / Android
  Keystore / Windows DPAPI) via a native plugin — planned follow-up.
- **Revocation is instant.** Owners can rotate or revoke their key from the
  dashboard at any time; a revoked key stops reporting immediately
  (`key_revoked`). Only ONE key is active per player — generating a new key
  revokes the old one.
- **Never log keys.** The SDK's `PlafomoKey.ToString()` deliberately masks
  the secret; keep it that way in your own code. Only the 16-hex *public id*
  is safe to log.
- **Device fingerprint** is a random per-install GUID (not a hardware
  fingerprint); it resets on reinstall/clear-data. The server uses it only
  for anomaly flagging (device clusters), never for identity.

---

## API summary

```csharp
PlafomoSDK.Initialize(PlafomoSdkConfig)      // once at startup
PlafomoSDK.SetPlayerKey(string fullKey)      // once per player; false = malformed
PlafomoSDK.ClearPlayerKey()                  // forget stored key
PlafomoSDK.ReportUnlock(originId, playtimeSeconds?, platformAccountId?, platformEventId?, eventSource?)
PlafomoSDK.FlushNow()                        // blocking drain (rarely needed)
PlafomoSDK.PendingCount                      // queued items
PlafomoSDK.BatchReported                     // event: per-batch results/errors
PlafomoSDK.Shutdown()                        // stop pump + persist (tests/editor)
```

Lower level (if you need it): `Plafomo.Core` works standalone —
`PlafomoKey.Parse`, `MinuteAuth.ComputeAuth`, `RequestBuilder.BuildBody /
BuildRequest`, `UnlockQueue` (with `UnlockQueueConfig`, `ITransport`,
`IClock`), `ResponseHandler.Parse`. It has zero Unity dependencies and is
covered by the dotnet test harness (including KAT vectors cross-checked
against the python reference implementation).

## Versioning

- v0.1.0 — reliable unlock reporting only (this release).
