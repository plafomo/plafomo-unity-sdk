using System;
using System.IO;
using UnityEngine;

namespace Plafomo.Unity
{
    /// <summary>
    /// Stable per-install device identifier: a random GUID generated on first
    /// use and persisted under Application.persistentDataPath.
    ///
    /// This is deliberately NOT a hardware fingerprint — it changes if the
    /// player reinstalls the game or clears its data, which is fine for v0
    /// (the server only uses device_fingerprint for device-cluster anomaly
    /// flagging, never for identity).
    /// </summary>
    public static class DeviceFingerprint
    {
        private const string FileName = "plafomo_device_id";

        /// <summary>Uses Application.persistentDataPath.</summary>
        public static string GetOrGenerate()
        {
            return GetOrGenerate(Application.persistentDataPath);
        }

        /// <summary>Explicit path (tests / custom storage roots).</summary>
        public static string GetOrGenerate(string persistentDataPath)
        {
            if (string.IsNullOrEmpty(persistentDataPath))
                throw new ArgumentException("persistentDataPath is required", "persistentDataPath");
            try
            {
                string path = Path.Combine(persistentDataPath, FileName);
                if (File.Exists(path))
                {
                    string existing = File.ReadAllText(path).Trim();
                    if (existing.Length > 0) return existing;
                }
                string fresh = Guid.NewGuid().ToString();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, fresh);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                return fresh;
            }
            catch (Exception e)
            {
                // Never block the game over a fingerprint: fall back to an ephemeral id.
                Debug.LogWarning("[Plafomo] device fingerprint persistence failed (" + e.Message +
                                 "); using an ephemeral id for this session");
                return Guid.NewGuid().ToString();
            }
        }
    }
}
