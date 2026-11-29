using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class CommandGuardTests
    {
        private const double Tick = 0.02;

        [Fact]
        public void AThrowingTickHoldsTheLastCommandAndSaysSoLoudly()
        {
            var guard = new CommandGuard();

            (GuardVerdict verdict, string? line) = guard.Fail(100, new ArgumentException("no closed orbit through this state"));

            Assert.Equal(GuardVerdict.Hold, verdict);
            Assert.NotNull(line);
            Assert.Contains("GUIDANCE ERROR", line);
            Assert.Contains("no closed orbit through this state", line);
            Assert.True(guard.Failing);
        }

        [Fact]
        public void ItGivesUpOnlyAfterFailingForTheWholeGrace()
        {
            var guard = new CommandGuard();
            var verdicts = new List<(double Ut, GuardVerdict Verdict)>();
            for (double ut = 0; ut < CommandGuard.Grace + 0.5; ut += Tick)
            {
                verdicts.Add((ut, guard.Fail(ut, new InvalidOperationException("boom")).Verdict));
            }

            Assert.All(verdicts.Where(v => v.Ut < CommandGuard.Grace - 1e-9), v => Assert.Equal(GuardVerdict.Hold, v.Verdict));
            Assert.Equal(GuardVerdict.GiveUp, verdicts.First(v => v.Ut >= CommandGuard.Grace).Verdict);
        }

        [Fact]
        public void ARunOfFailuresLogsAFewLinesNotOneATick()
        {
            var guard = new CommandGuard();
            var lines = new List<string>();
            for (double ut = 0; ut < CommandGuard.Grace - 0.1; ut += Tick)
            {
                if (guard.Fail(ut, new InvalidOperationException("boom")).Line is string line)
                {
                    lines.Add(line);
                }
            }

            Assert.InRange(lines.Count, 2, (int)(CommandGuard.Grace / CommandGuard.LogInterval) + 1);
        }

        [Fact]
        public void ACleanTickEndsTheRunAndStartsTheGraceAfresh()
        {
            var guard = new CommandGuard();
            guard.Fail(0, new InvalidOperationException("boom"));
            guard.Fail(1.5, new InvalidOperationException("boom"));

            string? recovered = guard.Succeeded(1.52);
            (GuardVerdict verdict, _) = guard.Fail(3.0, new InvalidOperationException("boom"));

            Assert.Contains("recovered after 2 failed ticks", recovered);
            Assert.False(guard.Succeeded(3.02) == null);
            Assert.Equal(GuardVerdict.Hold, verdict);
            Assert.Null(guard.Succeeded(3.04));
        }
    }
}
