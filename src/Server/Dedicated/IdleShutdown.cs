using System;

namespace PerformativeMail.Server.Dedicated
{
    /// <summary>
    /// Doc 06 §6 "dedicated server: shuts down 60 s after the last player leaves". The countdown
    /// runs while nobody is connected, from boot when nobody has come yet, and a connection during
    /// it calls it off. It reads connections, not the run: a run that the empty-server grace
    /// returns to the Lobby (balance emptyServerGraceSeconds) does not touch it.
    /// </summary>
    public sealed class IdleShutdown
    {
        private readonly double _seconds;
        private double _emptySince;
        private bool _empty = true;

        /// <param name="seconds">0 = never.</param>
        /// <param name="bootTime">The clock's reading at boot: with nobody yet, the count starts there.</param>
        public IdleShutdown(double seconds, double bootTime)
        {
            _seconds = seconds;
            _emptySince = bootTime;
        }

        public bool Enabled => _seconds > 0;
        /// <summary>Nobody connected, so the countdown runs (when enabled).</summary>
        public bool CountingDown => Enabled && _empty;

        /// <summary>What changed at this reading, for the log.</summary>
        public enum Change { None, Started, Cancelled, Due }

        /// <summary>Feeds the number of connections at <paramref name="now"/> (seconds on the same clock as the boot time).</summary>
        public Change Update(int connections, double now)
        {
            if (connections > 0)
            {
                bool was = _empty;
                _empty = false;
                return was && Enabled ? Change.Cancelled : Change.None;
            }
            if (!_empty)
            {
                _empty = true;
                _emptySince = now;
                return Enabled ? Change.Started : Change.None;
            }
            return Enabled && now - _emptySince >= _seconds ? Change.Due : Change.None;
        }

        /// <summary>Seconds until the exit while counting down, else the whole delay.</summary>
        public double SecondsLeft(double now) => CountingDown ? Math.Max(0, _seconds - (now - _emptySince)) : _seconds;
    }
}
