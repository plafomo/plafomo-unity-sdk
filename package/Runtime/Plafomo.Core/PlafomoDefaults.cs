namespace Plafomo
{
    /// <summary>Frozen pl-ingest defaults.</summary>
    public static class PlafomoDefaults
    {
        /// <summary>Client-direct unlock reporting endpoint (plf-minute-v1).</summary>
        public const string ClientUnlocksUrl = "https://www.plafomo.com/api/dev/ingest/v1/client-unlocks";

        /// <summary>Max unlocks per request (server-enforced).</summary>
        public const int MaxBatchSize = 100;

        /// <summary>Authenticated calls per minute per key (server-enforced, 429 beyond).</summary>
        public const int RateLimitPerMinute = 30;

        /// <summary>Rolling window for the rate limit, seconds.</summary>
        public const long RateLimitWindowSeconds = 60;
    }
}
