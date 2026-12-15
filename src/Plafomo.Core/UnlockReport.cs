using System;

namespace Plafomo
{
    /// <summary>
    /// One achievement unlock to report. Mirrors the frozen client-unlocks body
    /// item schema: achievement_origin_id, reported_at, playtime_seconds,
    /// event_source, platform_account_id, platform_event_id.
    /// </summary>
    public sealed class UnlockReport
    {
        /// <summary>Required. The achievement's origin_id in the game's Plafomo catalog.</summary>
        public string AchievementOriginId;

        /// <summary>
        /// Required. Unix seconds (UTC) when the unlock happened. Serialized as
        /// "yyyy-MM-ddTHH:mm:ssZ" (same format the reference client sends).
        /// </summary>
        public long ReportedAtUnixSeconds;

        /// <summary>Optional. Playtime in seconds; server may hold items below the catalog min_playtime_seconds.</summary>
        public int? PlaytimeSeconds;

        /// <summary>Optional. "self" (default) or "platform_callback"; anything else is rejected server-side.</summary>
        public string EventSource;

        /// <summary>Optional. Stored server-side for future console cross-checks; not validated in v0.</summary>
        public string PlatformAccountId;

        /// <summary>Optional. Stored server-side for future console cross-checks; not validated in v0.</summary>
        public string PlatformEventId;

        public UnlockReport()
        {
        }

        public UnlockReport(string achievementOriginId, long reportedAtUnixSeconds,
                            int? playtimeSeconds = null, string eventSource = null,
                            string platformAccountId = null, string platformEventId = null)
        {
            AchievementOriginId = achievementOriginId;
            ReportedAtUnixSeconds = reportedAtUnixSeconds;
            PlaytimeSeconds = playtimeSeconds;
            EventSource = eventSource;
            PlatformAccountId = platformAccountId;
            PlatformEventId = platformEventId;
        }

        /// <summary>Basic self-check used by the queue before enqueueing.</summary>
        public bool IsValid(out string error)
        {
            if (string.IsNullOrEmpty(AchievementOriginId) || AchievementOriginId.Trim().Length == 0)
            {
                error = "achievement_origin_id is required";
                return false;
            }
            if (ReportedAtUnixSeconds <= 0)
            {
                error = "reported_at must be a positive unix timestamp";
                return false;
            }
            if (PlaytimeSeconds.HasValue && PlaytimeSeconds.Value < 0)
            {
                error = "playtime_seconds must be >= 0";
                return false;
            }
            error = null;
            return true;
        }
    }
}
