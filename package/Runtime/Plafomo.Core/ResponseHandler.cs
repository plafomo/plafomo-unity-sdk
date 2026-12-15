using System;
using System.Collections.Generic;

namespace Plafomo
{
    /// <summary>Per-item result of one unlock report (frozen server shape: p/s/r).</summary>
    public sealed class UnlockItemResult
    {
        /// <summary>The achievement origin_id ("p" field).</summary>
        public string OriginId;

        /// <summary>"provisional" | "held" | "duplicate" | "rejected" ("s" field).</summary>
        public string Status;

        /// <summary>Reason ("r" field): unknown_achievement, future_timestamp, daily_cap, velocity, min_playtime, ... May be null.</summary>
        public string Reason;

        public override string ToString()
        {
            return OriginId + " -> " + Status + (string.IsNullOrEmpty(Reason) ? "" : " (" + Reason + ")");
        }
    }

    /// <summary>Outcome of one client-unlocks HTTP call.</summary>
    public sealed class UnlockBatchResult
    {
        public int StatusCode;

        /// <summary>True on HTTP 200 with a parsable body (individual items may still be held/rejected).</summary>
        public bool Success;

        /// <summary>Per-item results (200 responses).</summary>
        public List<UnlockItemResult> Results = new List<UnlockItemResult>();

        /// <summary>
        /// Request-level error code on non-200: bad_auth, key_revoked,
        /// key_owner_not_player, clock_skew, rate_limited, app_suspended,
        /// client_reports_disabled — or a synthetic code (http_XXX,
        /// invalid_json, empty_body, transport_error) for non-server responses.
        /// </summary>
        public string Error;

        /// <summary>Server's current unix minute — present on clock_skew responses.</summary>
        public long? ServerMinute;

        /// <summary>Truncated raw body for diagnostics (never contains secrets).</summary>
        public string Detail;
    }

    /// <summary>
    /// Parses client-unlocks responses per the frozen contract:
    ///   200: {"results":[{"p":"&lt;origin_id&gt;","s":"provisional|held|duplicate|rejected","r":"&lt;reason&gt;"}]}
    ///   non-200: {"error":"&lt;code&gt;", "server_minute":&lt;int&gt; (clock_skew only)}
    /// </summary>
    public static class ResponseHandler
    {
        /// <summary>
        /// Request-level errors that must NEVER be retried (auth is broken;
        /// retrying a revoked/unknown key is pointless and wastes rate limit).
        /// clock_skew and rate_limited are handled separately by the queue.
        /// </summary>
        public static readonly HashSet<string> NonRetryableErrors = new HashSet<string>(StringComparer.Ordinal)
        {
            "bad_auth",
            "key_revoked",
            "key_owner_not_player",
            "app_suspended",
            "client_reports_disabled"
        };

        public const string ErrorClockSkew = "clock_skew";
        public const string ErrorRateLimited = "rate_limited";

        public static UnlockBatchResult Parse(int statusCode, string bodyText)
        {
            var r = new UnlockBatchResult { StatusCode = statusCode };

            if (statusCode == 200)
            {
                if (string.IsNullOrEmpty(bodyText))
                {
                    r.Error = "empty_body";
                    return r;
                }
                JsonValue json;
                try
                {
                    json = Json.Parse(bodyText);
                }
                catch (JsonParseException ex)
                {
                    r.Error = "invalid_json";
                    r.Detail = Truncate(bodyText, 300);
                    r.Detail = r.Detail + " (" + ex.Message + ")";
                    return r;
                }
                JsonValue results = json["results"];
                if (results == null || results.Kind != JsonKind.Array)
                {
                    r.Error = "malformed_response";
                    r.Detail = Truncate(bodyText, 300);
                    return r;
                }
                for (int i = 0; i < results.Count; i++)
                {
                    JsonValue item = results[i];
                    if (item == null || item.Kind != JsonKind.Object) continue;
                    var parsed = new UnlockItemResult
                    {
                        OriginId = item["p"] != null ? item["p"].AsString() : null,
                        Status = item["s"] != null ? item["s"].AsString() : null,
                        Reason = item["r"] != null ? item["r"].AsString() : null
                    };
                    r.Results.Add(parsed);
                }
                r.Success = true;
                return r;
            }

            // Non-200: expect {"error": "..."} (plus server_minute on clock_skew).
            if (!string.IsNullOrEmpty(bodyText))
            {
                try
                {
                    JsonValue json = Json.Parse(bodyText);
                    JsonValue err = json["error"];
                    if (err != null && err.Kind == JsonKind.String)
                        r.Error = err.StringValue;
                    JsonValue sm = json["server_minute"];
                    if (sm != null)
                        r.ServerMinute = sm.AsLong();
                    r.Detail = Truncate(bodyText, 300);
                }
                catch (JsonParseException)
                {
                    // Not JSON (proxy error page, etc.) — fall through with synthetic error.
                }
            }
            if (string.IsNullOrEmpty(r.Error))
                r.Error = "http_" + statusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return r;
        }

        /// <summary>True if the error must not be retried (401-family, per contract).</summary>
        public static bool IsNonRetryable(string errorCode)
        {
            return errorCode != null && NonRetryableErrors.Contains(errorCode);
        }

        private static string Truncate(string s, int max)
        {
            if (s == null) return null;
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}
