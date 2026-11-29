using System;
using System.Linq;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Propulsion;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>OVERRIDE SAFETY: red contingencies turn amber, and a Mun return can dive straight into Kerbin's air.</summary>
    public class OverrideTests
    {
        private const double Now = 5_184_000;

        private static readonly CentralBody Mun = StockSystem.System["Mun"].Body;
        private static readonly CentralBody Kerbin = StockSystem.System["Kerbin"].Body;

        private readonly ITestOutputHelper _out;

        public OverrideTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static Patch MunOrbit(double altitude) =>
            new Patch("Mun", OrbitElements.FromApsides(Mun.GravParameter, Mun.Radius + altitude, Mun.Radius + altitude, 0, Now).StateAt(Now), Now);

        private static VesselTask Lander(Patch at, double deltaV = 1_500)
        {
            var stage = new StageDeltaV(0, 10, 5, 60, deltaV, 200);
            return new VesselTask("ship-1", "Moon Lander 1", Mun, OrbitElements.FromState(Mun.GravParameter, at.State, at.Ut), new[] { stage }, system: StockSystem.System, trajectory: at);
        }

        private Encounter Arrival(Patch from, TransferPlan plan)
        {
            Patch p = from;
            foreach (ImpulsiveBurn b in plan.Plan.Burns)
            {
                _out.WriteLine(b.Label + ": " + b.DeltaV.ToString("0.0") + " m/s");
                p = TransferPlanner.AfterBurn(StockSystem.System, p, b);
            }
            return PatchedConics.Find(StockSystem.System, p, "Kerbin", p.Ut + 1e7)!.Value;
        }

        [Fact]
        public void AnOverriddenRedTurnsAmberAndCanBeApproved()
        {
            Briefing briefing = BriefingBuilder.Build("Low Pass", OrbitChange.Periapsis(3_000), new[] { Lander(MunOrbit(50_000)) }, Now);

            Briefing overridden = briefing.Overridden();

            Assert.False(briefing.CanApprove);
            Assert.True(overridden.CanApprove);
            Assert.Contains(overridden.Contingencies, c => c.Severity == Severity.Amber && c.Text.StartsWith("overridden: the final orbit's periapsis", StringComparison.Ordinal));
            Assert.DoesNotContain(overridden.Contingencies, c => c.Severity == Severity.Red);
        }

        [Fact]
        public void APlanWithNoBurnsCannotBeOverridden()
        {
            Briefing briefing = BriefingBuilder.Build("Nowhere", OrbitChange.TransferTo("Jool", 100_000), new[] { Lander(MunOrbit(50_000)) }, Now);

            Assert.Empty(briefing.Burns);
            Assert.False(briefing.Overridden().CanApprove);
        }

        [Fact]
        public void AReturnFromTheMunTo30KmHasNoCaptureBurn()
        {
            Patch parking = MunOrbit(30_000);

            TransferPlan plan = TransferPlanner.Plan(StockSystem.System, parking, "Kerbin", 30_000, Now + 60);

            Assert.True(plan.Plan.Ok, plan.Plan.Error);
            ImpulsiveBurn leave = Assert.Single(plan.Plan.Burns);
            Assert.Equal("leave for Kerbin", leave.Label);
            Assert.InRange(leave.DeltaV, 250, 450);
            Encounter arrival = Arrival(parking, plan);
            _out.WriteLine("arrival periapsis " + ((arrival.PeriapsisRadius - Kerbin.Radius) / 1000).ToString("0.0") + " km");
            Assert.InRange(arrival.PeriapsisRadius - Kerbin.Radius, 25_000, 35_000);
            Assert.InRange(plan.Plan.Final!.PeriapsisRadius - Kerbin.Radius, 25_000, 35_000);
        }

        [Fact]
        public void AReturnFromTheMunAboveTheAirStillCaptures()
        {
            Patch parking = MunOrbit(30_000);

            TransferPlan plan = TransferPlanner.Plan(StockSystem.System, parking, "Kerbin", 100_000, Now + 60);

            Assert.True(plan.Plan.Ok, plan.Plan.Error);
            Assert.Equal("leave for Kerbin", plan.Plan.Burns[0].Label);
            Assert.Contains(plan.Plan.Burns, b => b.Label == "capture at Kerbin");
            Assert.InRange(plan.Plan.Final!.SemiMajorAxis - Kerbin.Radius, 95_000, 105_000);
        }

        [Fact]
        public void ADirectEntryBriefingIsRedUntilOverridden()
        {
            Briefing briefing = BriefingBuilder.Build("Splash Home", OrbitChange.TransferTo("Kerbin", 30_000), new[] { Lander(MunOrbit(30_000)) }, Now);

            Assert.False(briefing.CanApprove);
            Assert.Contains(briefing.Contingencies, c => c.Severity == Severity.Red && c.Text.StartsWith("direct entry", StringComparison.Ordinal));
            Assert.True(briefing.Overridden().CanApprove);
            Assert.DoesNotContain(briefing.Burns, b => b.Label.StartsWith("capture", StringComparison.Ordinal));
        }

        [Fact]
        public void AnOverriddenBurnIntoTheAirIsNotStale()
        {
            Patch parking = MunOrbit(30_000);
            ImpulsiveBurn leave = TransferPlanner.Plan(StockSystem.System, parking, "Kerbin", 30_000, Now + 60).Plan.Burns[0];
            var burn = new PlannedBurn("ship-1", leave.Label, leave.NodeUt, leave.NodeUt - 30, 60, leave.Prograde, leave.Normal, leave.Radial, null, leave.OrbitAfter, leave.Body);

            Assert.StartsWith("would put the vessel on impact course with Kerbin", FlightSafety.Stale(StockSystem.System, parking, burn, double.PositiveInfinity));
            Assert.Null(FlightSafety.Stale(StockSystem.System, parking, burn, double.PositiveInfinity, impactAllowed: true));
        }

        [Fact]
        public void TheOverrideSurvivesASaveAndDefaultsOff()
        {
            var bold = new Operation("op-1", "Bold Heron", OrbitChange.TransferTo("Kerbin", 30_000).WithOverride(true), new[] { "1" }, Array.Empty<PlannedBurn>());
            var careful = new Operation("op-2", "Careful Heron", OrbitChange.Apoapsis(90_000), new[] { "1" }, Array.Empty<PlannedBurn>());

            Mission back = MissionJson.Read(MissionJson.Write(new Mission("m-1", "Save", new[] { bold, careful })));

            Assert.True(back.Operations[0].Change.Override);
            Assert.False(back.Operations[1].Change.Override);
            Assert.Equal("Kerbin", back.Operations[0].Change.Destination);
        }
    }
}
