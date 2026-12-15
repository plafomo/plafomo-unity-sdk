using System;

namespace Plafomo.Unity
{
    /// <summary>
    /// Static (developer-side) configuration for <see cref="PlafomoSDK.Initialize"/>.
    /// Everything here is PUBLIC configuration — safe to embed in the game build.
    /// The player's personal key is NOT part of this config; it is entered by
    /// the player in-game and passed to <see cref="PlafomoSDK.SetPlayerKey"/>.
    /// </summary>
    public sealed class PlafomoSdkConfig
    {
        /// <summary>
        /// Required. Your game's PUBLIC Plafomo app key (plfm_...). Identifies
        /// the game to the ingest API. Not a secret — the app SECRET (used for
        /// server-to-server HMAC calls) is never needed inside the game.
        /// </summary>
        public string AppKey;

        /// <summary>Your game's version, e.g. "1.0.3". Sent with every report as game_version.</summary>
        public string GameVersion = "1.0.0";

        /// <summary>
        /// Optional endpoint override (staging/tests). Leave null for the
        /// production ingest endpoint.
        /// </summary>
        public string EndpointUrl = null;

        /// <summary>Optional log sink. Defaults to UnityEngine.Debug.Log with a [Plafomo] prefix.</summary>
        public Action<string> Log = null;
    }
}
