# Plafomo.Unity adapters — Unity-only code

These files are NOT compiled or tested on the build server (no Unity Editor /
Unity assemblies there). They are thin, deliberately obvious adapters over
`Plafomo.Core` (which IS dotnet-tested — see `tests/`).

| File | Role |
|---|---|
| `MainThreadDispatcher.cs` | Hidden MonoBehaviour draining a ConcurrentQueue on the main thread (UnityWebRequest requirement). |
| `UnityWebRequestTransport.cs` | `ITransport` impl: main-thread UnityWebRequest coroutine; `Send()` blocks the pump thread with a timeout; network failures -> `TransportException`; HTTP error statuses returned as responses. |
| `PlayerPrefsKeyStore.cs` | Player key persistence (PlayerPrefs) + security note (plaintext tradeoff; OS keychain = follow-up). |
| `DeviceFingerprint.cs` | Random per-install GUID persisted in `persistentDataPath` (NOT a hardware fingerprint). |
| `PlafomoSdkConfig.cs` | Public developer config (AppKey, GameVersion, endpoint override, log sink). |
| `PlafomoSDK.cs` | Static facade: `Initialize`, `SetPlayerKey`, `ReportUnlock`, `FlushNow`, `Shutdown`, `BatchReported` event; background pump thread (1s tick); flush-on-init from persisted backlog. |

Compile-time expectations (verified by review only, not by a compiler here):
- Unity 2021.3+ (uses `UnityWebRequest.Result`, coroutines, `ConcurrentQueue`).
- No dependencies beyond `UnityEngine` core + `Plafomo.Core`.
- The sample (in `samples/ApiKeyDemo/`) additionally needs `UnityEngine.UI`
  (com.unity.ugui — built into modern Unity projects; sample scripts compile
  into Assembly-CSharp after sample import, which auto-references UnityEngine.UI).
