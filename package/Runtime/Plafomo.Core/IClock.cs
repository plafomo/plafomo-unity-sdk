using System;

namespace Plafomo
{
    /// <summary>Injectable clock (tests use a fake; production uses wall time).</summary>
    public interface IClock
    {
        /// <summary>Current wall-clock time as unix seconds.</summary>
        long NowUnixSeconds();
    }

    public sealed class SystemClock : IClock
    {
        public long NowUnixSeconds()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }
}
