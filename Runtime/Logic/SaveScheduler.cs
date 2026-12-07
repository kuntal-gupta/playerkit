using System;

namespace PlayerKit
{
    /// <summary>
    /// Decides when local changes go to the cloud, so a burst of saves becomes one upload and
    /// uploads stay under the Cloud Save rate limits. Times are in seconds from any steady clock.
    /// </summary>
    public sealed class SaveScheduler
    {
        /// <summary>Wait this long after the last change before uploading.</summary>
        public double Delay = 3;
        /// <summary>Upload after this long even if changes keep coming.</summary>
        public double MaxWait = 30;
        /// <summary>Never upload more often than this.</summary>
        public double MinInterval = 10;

        private double _firstChange = double.NaN;
        private double _lastChange  = double.NaN;
        private double _lastFlush   = double.NegativeInfinity;
        private double _blockedUntil;

        public bool HasPending => !double.IsNaN(_lastChange);

        /// <summary>Uploads are paused until this time (after a rate limit or a failure).</summary>
        public double BlockedUntil => _blockedUntil;

        public void NotifyChange(double now)
        {
            if (double.IsNaN(_firstChange)) _firstChange = now;
            _lastChange = now;
        }

        /// <summary>True when a debounced upload should start now.</summary>
        public bool IsDue(double now)
        {
            if (!HasPending || now < _blockedUntil) return false;
            if (now - _lastFlush < MinInterval) return false;
            return now - _lastChange >= Delay || now - _firstChange >= MaxWait;
        }

        /// <summary>True when an upload may start now, skipping the delay (the app is going to the background).</summary>
        public bool CanFlushNow(double now) => HasPending && now >= _blockedUntil;

        /// <summary>Seconds until <see cref="IsDue"/> turns true, or +∞ when nothing is pending.</summary>
        public double SecondsUntilDue(double now)
        {
            if (!HasPending) return double.PositiveInfinity;
            var debounced = Math.Min(_lastChange + Delay, _firstChange + MaxWait);
            var due = Math.Max(debounced, Math.Max(_lastFlush + MinInterval, _blockedUntil));
            return Math.Max(0, due - now);
        }

        /// <summary>Call when an upload starts: everything pending so far is in it.</summary>
        public void FlushStarted(double now)
        {
            _lastFlush   = now;
            _firstChange = double.NaN;
            _lastChange  = double.NaN;
        }

        /// <summary>Call when an upload failed: the changes are pending again, and uploads wait <paramref name="retryAfter"/> seconds.</summary>
        public void FlushFailed(double now, double retryAfter)
        {
            NotifyChange(now);
            _firstChange = now - MaxWait; // due as soon as the block ends
            if (retryAfter > 0) _blockedUntil = Math.Max(_blockedUntil, now + retryAfter);
        }

        public void Reset()
        {
            _firstChange = _lastChange = double.NaN;
            _lastFlush = double.NegativeInfinity;
            _blockedUntil = 0;
        }
    }

    /// <summary>Waits 5, 10, 20, 40 and 80 seconds between retries, then 120 seconds.</summary>
    public static class RetryBackoff
    {
        public const double First = 5;
        public const double Max   = 120;

        /// <summary>Seconds to wait before retry number <paramref name="attempt"/> (0 = first retry).</summary>
        public static double Delay(int attempt)
        {
            if (attempt < 0) attempt = 0;
            if (attempt > 10) return Max;
            return Math.Min(Max, First * Math.Pow(2, attempt));
        }
    }
}
