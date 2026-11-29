using System;
using System.Collections.Generic;
using FLTCOM.Core.Protocol;

namespace FLTCOM.Core.Surface
{
    /// <summary>Reads a body's coverage at most once every <see cref="IntervalSeconds"/>, and answers from the last read in between.</summary>
    public sealed class CoverageClock
    {
        public const double IntervalSeconds = 8;

        private readonly Dictionary<string, (double At, ScanCoverage? Coverage)> _last = new Dictionary<string, (double, ScanCoverage?)>();

        public ScanCoverage? Get(string body, double nowSeconds, Func<ScanCoverage?> read)
        {
            if (_last.TryGetValue(body, out var known) && nowSeconds - known.At < IntervalSeconds && nowSeconds >= known.At)
            {
                return known.Coverage;
            }
            ScanCoverage? coverage = read();
            _last[body] = (nowSeconds, coverage);
            return coverage;
        }
    }
}
