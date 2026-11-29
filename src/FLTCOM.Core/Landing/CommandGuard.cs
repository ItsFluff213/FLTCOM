using System;
using System.Globalization;

namespace FLTCOM.Core.Landing
{
    /// <summary>What the guidance does on a tick that threw.</summary>
    public enum GuardVerdict
    {
        /// <summary>Keep flying the last command: the throttle and the direction the tick before set.</summary>
        Hold,

        /// <summary>The guidance has failed too long to trust the last command: cut the throttle and hand control back.</summary>
        GiveUp,
    }

    /// <summary>
    /// What a descent does when its guidance throws. Cutting the throttle at once guarantees a crash mid-brake, where the
    /// last command (full thrust against the fall) is close to right for a second or two; flying it forever is not, as it
    /// would stop the fall and climb. So a tick that throws holds the last command for <see cref="Grace"/> seconds, each
    /// failure loud in the log, and the guidance gives up only if it keeps failing that long.
    /// </summary>
    public sealed class CommandGuard
    {
        /// <summary>Seconds the last command is held while the guidance keeps throwing.</summary>
        public const double Grace = 2;

        /// <summary>Least seconds between two log lines for the same run of failures; the first and the last are always logged.</summary>
        public const double LogInterval = 0.5;

        private double? _since;
        private double _logged = double.NegativeInfinity;
        private int _failures;

        /// <summary>The guidance threw on the last tick and has not ticked cleanly since.</summary>
        public bool Failing => _since != null;

        /// <summary>A tick that threw at <paramref name="ut"/>: whether to hold or give up, and the log line to write, if any.</summary>
        public (GuardVerdict Verdict, string? Line) Fail(double ut, Exception error)
        {
            if (error == null)
            {
                throw new ArgumentNullException(nameof(error));
            }
            double since = _since ?? ut;
            _since = since;
            _failures++;
            double failing = ut - since;
            if (failing >= Grace)
            {
                return (GuardVerdict.GiveUp, "GUIDANCE ERROR for " + F(failing) + " s (" + _failures + " ticks): throttle cut, control handed back. " + error);
            }
            if (_failures > 1 && ut - _logged < LogInterval)
            {
                return (GuardVerdict.Hold, null);
            }
            _logged = ut;
            string line = _failures == 1
                ? "GUIDANCE ERROR, holding the last throttle and direction for up to " + F(Grace) + " s: " + error
                : "GUIDANCE ERROR still, " + _failures + " ticks over " + F(failing) + " s, holding the last command: " + error.Message;
            return (GuardVerdict.Hold, line);
        }

        /// <summary>A tick that ran cleanly: the log line when it ends a run of failures, null otherwise.</summary>
        public string? Succeeded(double ut)
        {
            if (_since is not double since)
            {
                return null;
            }
            string line = "guidance recovered after " + _failures + " failed ticks over " + F(ut - since) + " s";
            _since = null;
            _failures = 0;
            _logged = double.NegativeInfinity;
            return line;
        }

        private static string F(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
