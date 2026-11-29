using System;
using FLTCOM.Core.Planning;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// Launch to a stable orbit in <see cref="LaunchToOrbitSim"/>: the real ascent guide, the real finishing-burn plan,
    /// and a port of the plugin's node executor. A launch passes with periapsis above 70 km and apoapsis within 10 km of
    /// the target.
    /// </summary>
    public class LaunchToOrbitTests
    {
        private const double Target = 75_000;

        private readonly ITestOutputHelper _output;

        public LaunchToOrbitTests(ITestOutputHelper output)
        {
            _output = output;
        }

        /// <summary>About the stock Kerbal X: 130 t on the pad, lift-off thrust-to-weight near 1.6, three stages.</summary>
        internal static SimVessel KerbalXLike() => new SimVessel("Kerbal X", 17_000, 2.0, 10,
            new SimStage(2_300_000, 280, 305, 56_000, 8_000),
            new SimStage(1_500_000, 285, 310, 36_000, 4_000),
            new SimStage(250_000, 90, 350, 9_000, 0));

        /// <summary>
        /// The moon goon of evidence-2026-11-27: 56.5 t, five Swivels on the pad (four on radial boosters that drop at
        /// burnout, 0.34 t/s in the log), the core Swivel with a little fuel left after the ascent, a Poodle stage and a
        /// Spark lander. 6.76 km/s in vacuum, as the log's delta-v line reads.
        /// </summary>
        internal static SimVessel MoonGoon() => new SimVessel("moon goon", 2_500, 4.0, 8,
            new SimStage(5 * 215_000, 250, 320, 29_000, 9_800),
            new SimStage(215_000, 250, 320, 2_900, 2_000),
            new SimStage(250_000, 90, 350, 6_700, 2_200),
            new SimStage(20_000, 265, 320, 1_500, 0));

        /// <summary>
        /// The clock jumps of the moon goon flights, from Luna Multiplayer's time sync. In the air the ascent logs show the
        /// clock leaping about 3.3 s every 10.5 s with the rocket nearly still. Above the air the jumps thin out: the final
        /// orbits (a on target, e 0.020 and 0.025) put the lag over the finishing burn at 6 to 7 s, two jumps. A node
        /// executor that matches the planned velocity at a fixed node time ends such a burn with 0.10 m/s left on an orbit
        /// tilted by the mean motion times the lag, Pe near 60 km; the finishing burn steers on ShapeBurn so it does not.
        /// </summary>
        internal static ClockJumps LunaTimeSync() => new ClockJumps(10.5, 3.3, 45);

        private SimResult Run(SimVessel vessel, ClockJumps? jumps = null)
        {
            SimResult result = LaunchToOrbitSim.Fly(vessel, LaunchTarget.Circular(Target), jumps);
            foreach (string line in result.Trace)
            {
                _output.WriteLine(line);
            }
            _output.WriteLine(result.ToString());
            return result;
        }

        private static void AssertStableOrbit(SimResult r)
        {
            Assert.True(r.Periapsis > 70_000, r.ToString());
            Assert.True(Math.Abs(r.Apoapsis - Target) < 10_000, r.ToString());
            Assert.StartsWith("burn complete", r.Note);
        }

        [Fact]
        public void KerbalXReachesA75KmOrbit() => AssertStableOrbit(Run(KerbalXLike()));

        [Fact]
        public void MoonGoonReachesA75KmOrbit() => AssertStableOrbit(Run(MoonGoon()));

        [Fact]
        public void MoonGoonReachesA75KmOrbitUnderLunaTimeSync() => AssertStableOrbit(Run(MoonGoon(), LunaTimeSync()));

        [Fact]
        public void KerbalXReachesA75KmOrbitUnderLunaTimeSync() => AssertStableOrbit(Run(KerbalXLike(), LunaTimeSync()));

        [Fact]
        public void MoonGoonReachesA75KmOrbitWithTheClockJumpingThroughTheBurn() => AssertStableOrbit(Run(MoonGoon(), new ClockJumps(10.5, 3.3)));
    }
}
