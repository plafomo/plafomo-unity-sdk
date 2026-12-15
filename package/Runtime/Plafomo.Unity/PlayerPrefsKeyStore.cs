using UnityEngine;

namespace Plafomo.Unity
{
    /// <summary>
    /// Stores the player's personal API key in Unity PlayerPrefs. The player
    /// enters the key ONCE (dashboard -> "Developer API Key" card -> shown
    /// exactly once); the game keeps it here across restarts.
    ///
    /// SECURITY NOTE — read this:
    /// PlayerPrefs is NOT encrypted storage. On most platforms the value ends
    /// up in a plaintext registry key (Windows), plist (iOS) or prefs XML
    /// (Android) readable by anyone with device/backup access. The Plafomo
    /// contract treats on-device key storage as best-effort obfuscation — the
    /// secret is NEVER transmitted (only per-minute HMAC values derived from
    /// it) — so PlayerPrefs is acceptable for v0. For stronger security, move
    /// this class to the OS keychain via a native plugin (iOS Keychain /
    /// Android Keystore / Windows DPAPI); that is a planned follow-up.
    ///
    /// Revocation: rotating/revoking the key on the dashboard kills it
    /// server-side instantly (401 key_revoked). The stored copy then stops
    /// working; ask the player for the new key and call SetPlayerKey again.
    /// </summary>
    public static class PlayerPrefsKeyStore
    {
        private const string PrefsKey = "plafomo.player_api_key";

        /// <summary>Stores the full key (plfk_...). Call PlayerPrefs.Save afterwards.</summary>
        public static void Save(string fullKey)
        {
            PlayerPrefs.SetString(PrefsKey, fullKey ?? string.Empty);
            PlayerPrefs.Save();
        }

        /// <summary>Returns the stored key, or null when none is stored.</summary>
        public static string Load()
        {
            string value = PlayerPrefs.GetString(PrefsKey, string.Empty);
            return string.IsNullOrEmpty(value) ? null : value;
        }

        /// <summary>Removes the stored key (e.g. when the player signs out / rotates).</summary>
        public static void Clear()
        {
            PlayerPrefs.DeleteKey(PrefsKey);
            PlayerPrefs.Save();
        }
    }
}
