using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Plafomo
{
    /// <summary>
    /// Builds client-unlocks request bodies and headers EXACTLY per the frozen
    /// pl-ingest contract (API index `client` section + verify_client.py C8):
    ///   body: {"game_version","device_fingerprint","unlocks":[
    ///          {"achievement_origin_id","reported_at","playtime_seconds",
    ///           "event_source","platform_account_id","platform_event_id"}]}
    ///   reported_at: "yyyy-MM-ddTHH:mm:ssZ" (UTC, second precision)
    ///   headers: X-Plafomo-Key (public APP key), X-Plafomo-Key-Id (16-hex
    ///            public key id), X-Plafomo-Minute (unix minute), X-Plafomo-Auth
    ///            (lowercase hex HMAC per plf-minute-v1), Content-Type.
    /// Optional fields are OMITTED when null (reference client does the same).
    /// </summary>
    public static class RequestBuilder
    {
        public const int MaxBatchSize = PlafomoDefaults.MaxBatchSize;

        /// <summary>Formats a unix timestamp as the frozen reported_at string (UTC, "Z").</summary>
        public static string FormatReportedAt(long unixSeconds)
        {
            DateTimeOffset dto = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            return dto.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) + "Z";
        }

        /// <summary>
        /// Builds the JSON body. Throws ArgumentException on null/oversized input.
        /// </summary>
        public static byte[] BuildBody(string gameVersion, string deviceFingerprint, IList<UnlockReport> unlocks)
        {
            if (string.IsNullOrEmpty(gameVersion))
                throw new ArgumentException("game_version is required", "gameVersion");
            if (unlocks == null) throw new ArgumentNullException("unlocks");
            if (unlocks.Count > MaxBatchSize)
                throw new ArgumentException("batch size " + unlocks.Count + " exceeds max " + MaxBatchSize, "unlocks");

            var sb = new StringBuilder(256 + unlocks.Count * 128);
            sb.Append("{\"game_version\":\"").Append(Json.Escape(gameVersion)).Append('"');
            if (!string.IsNullOrEmpty(deviceFingerprint))
            {
                sb.Append(",\"device_fingerprint\":\"").Append(Json.Escape(deviceFingerprint)).Append('"');
            }
            sb.Append(",\"unlocks\":[");
            for (int i = 0; i < unlocks.Count; i++)
            {
                UnlockReport u = unlocks[i];
                if (u == null) throw new ArgumentException("unlock at index " + i + " is null", "unlocks");
                string err;
                if (!u.IsValid(out err))
                    throw new ArgumentException("unlock at index " + i + ": " + err, "unlocks");
                if (i > 0) sb.Append(',');
                sb.Append("{\"achievement_origin_id\":\"").Append(Json.Escape(u.AchievementOriginId)).Append('"');
                sb.Append(",\"reported_at\":\"").Append(FormatReportedAt(u.ReportedAtUnixSeconds)).Append('"');
                if (u.PlaytimeSeconds.HasValue)
                {
                    sb.Append(",\"playtime_seconds\":")
                      .Append(u.PlaytimeSeconds.Value.ToString(CultureInfo.InvariantCulture));
                }
                if (!string.IsNullOrEmpty(u.EventSource))
                {
                    sb.Append(",\"event_source\":\"").Append(Json.Escape(u.EventSource)).Append('"');
                }
                if (!string.IsNullOrEmpty(u.PlatformAccountId))
                {
                    sb.Append(",\"platform_account_id\":\"").Append(Json.Escape(u.PlatformAccountId)).Append('"');
                }
                if (!string.IsNullOrEmpty(u.PlatformEventId))
                {
                    sb.Append(",\"platform_event_id\":\"").Append(Json.Escape(u.PlatformEventId)).Append('"');
                }
                sb.Append('}');
            }
            sb.Append("]}");
            return Encoding.UTF8.GetBytes(sb.ToString());
        }

        /// <summary>
        /// Builds the full TransportRequest (headers + body) for one batch.
        /// </summary>
        public static TransportRequest BuildRequest(string endpointUrl, string appKey, PlafomoKey playerKey,
                                                    long authUnixMinute, byte[] body)
        {
            if (string.IsNullOrEmpty(endpointUrl)) throw new ArgumentException("endpoint required", "endpointUrl");
            if (string.IsNullOrEmpty(appKey)) throw new ArgumentException("app key required", "appKey");
            if (playerKey == null) throw new ArgumentNullException("playerKey");
            if (body == null) throw new ArgumentNullException("body");

            var req = new TransportRequest
            {
                Method = "POST",
                Url = endpointUrl,
                Body = body
            };
            req.Headers["Content-Type"] = "application/json";
            req.Headers["X-Plafomo-Key"] = appKey;                 // PUBLIC app key — identifies the game
            req.Headers["X-Plafomo-Key-Id"] = playerKey.PublicId;  // 16-hex public id — safe to log
            req.Headers["X-Plafomo-Minute"] = authUnixMinute.ToString(CultureInfo.InvariantCulture);
            req.Headers["X-Plafomo-Auth"] = MinuteAuth.ComputeAuth(playerKey.Secret, authUnixMinute);
            return req;
        }
    }
}
