using System;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Propulsion;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// Landing on a moon straight from a parking orbit around Kerbin: a flyby transfer, one aim burn halfway that bends the
    /// pass down onto the target, and the descent guide from the moment the vessel crosses into the moon's sphere.
    /// </summary>
    public class DirectLandingTests
    {
        private const double Now = 5_184_000;
        private const double G0 = 9.80665;
        private const double Tick = 0.05;
        private const double Thrust = 60_000;
        private const double Isp = 320;
        private const double Mass = 6_000;
        private const double WarpLead = 60;
        private readonly ITestOutputHelper _out;

        public DirectLandingTests(ITestOutputHelper output)
        {
            _out = output;
        }

        internal static LandingBody Mun => new LandingBody(StockSystem.System["Mun"].Body, 138_984.38, 0, 0, null);

        internal static LandingBody Minmus => new LandingBody(StockSystem.System["Minmus"].Body, 40_400, 0, 0, null);

        private static LandingCraft Lander => new LandingCraft(Mass, 0, Thrust, exhaustVelocity: Isp * G0);

        private static LandingTarget At(double longitude) => LandingTarget.At(Angles.ToRadians(3), Angles.ToRadians(longitude));

        [Theory]
        [InlineData("Mun", 300.0)]
        [InlineData("Mun", 180.0)]
        [InlineData("Mun", 120.0)]
        [InlineData("Minmus", 180.0)]
        [InlineData("Minmus", 300.0)]
        public void TheAimHalfwayToTheMoonPutsThePredictedLandingOnTheTarget(string name, double longitude)
        {
            DirectLandingPlan plan = Plan(name, longitude);

            Assert.True(plan.Ok, plan.Error);
            _out.WriteLine($"{name} lon {longitude}: leg {plan.Leg.Sum(b => b.DeltaV):0} m/s, aim {plan.Aim!.Burn.Magnitude:0.0} m/s, braking {plan.Aim.Prediction.DeltaVExpended:0} m/s, miss {plan.Aim.Miss:0} m");
            Assert.True(plan.Aim.Miss < 500, $"plans a landing {plan.Aim.Miss:0} m off");
            Assert.Equal("Kerbin", plan.Aim.At.Body);
        }

        [Fact]
        public void ATargetRoundTheFarSideIsRefusedWithWhereThePassComesIn()
        {
            DirectLandingPlan plan = Plan("Mun", 0);

            Assert.False(plan.Ok);
            _out.WriteLine(plan.Error);
            Assert.Contains("far side of Mun", plan.Error);
            Assert.Contains("comes in over", plan.Error);
        }

        [Theory]
        [InlineData("Mun", 300.0)]
        [InlineData("Minmus", 240.0)]
        public void FromAnEightyKilometreKerbinOrbitTheVesselLandsOnTheMoonTarget(string name, double longitude)
        {
            LandingBody body = name == "Mun" ? Mun : Minmus;
            LandingTarget target = At(longitude);
            DirectLandingPlan plan = Plan(name, longitude);
            Assert.True(plan.Ok, plan.Error);

            Patch vessel = StockSystem.KerbinOrbit(80_000, Now);
            double mass = Mass;
            foreach (ImpulsiveBurn b in plan.Leg)
            {
                vessel = TransferPlanner.AfterBurn(StockSystem.System, vessel, b);
                mass /= Math.Exp(b.DeltaV / (Isp * G0));
            }
            // The aim flown 1% long and 1 degree off, so the guide has a miss of kilometres to take up inside the sphere.
            vessel = PatchedConics.Coast(StockSystem.System, vessel, plan.Aim!.At.Ut);
            Vector3d aim = plan.Aim.Burn;
            double c = Math.Cos(Angles.ToRadians(1)), s = Math.Sin(Angles.ToRadians(1));
            var flown = new Vector3d((aim.X * c - aim.Y * s) * 1.01, (aim.X * s + aim.Y * c) * 1.01, aim.Z * 1.01);
            vessel = new Patch(vessel.Body, Targeting.Apply(vessel.State, flown.X, flown.Y, flown.Z), vessel.Ut);
            mass /= Math.Exp(flown.Magnitude / (Isp * G0));
            Patch entry = PatchedConics.Find(StockSystem.System, vessel, name, vessel.Ut + 3e6)!.Value.Entry;

            Landing landing = Descend(body, target, entry, mass);

            _out.WriteLine($"{name} lon {longitude}: entry to touchdown {landing.Ut - entry.Ut:0} s, warped {landing.Warped:0} s, corrections {landing.Corrected:0.0} m/s,"
                + $" touchdown {landing.Speed:0.00} m/s, {landing.Distance:0} m off, braking from {landing.BrakeUt - entry.Ut:0} s");
            Assert.True(landing.Warped > 0.5 * (landing.Ut - entry.Ut), $"warped only {landing.Warped:0} s of {landing.Ut - entry.Ut:0}");
            Assert.True(landing.Distance < 500, $"lands {landing.Distance:0} m off");
            Assert.True(landing.Speed < 3, $"touchdown at {landing.Speed:0.00} m/s");
        }

        [Fact]
        public void TheBriefingWeighsTheDirectLandingAgainstCapturingFirst()
        {
            Briefing briefing = BriefingBuilder.Build("Grey Heron", OrbitChange.LandOn("Mun", At(300)), new[] { Task(StockSystem.KerbinOrbit(80_000, Now), Mun) }, Now);

            _out.WriteLine(briefing.Format(Now));
            Assert.True(briefing.CanApprove, string.Join("; ", briefing.Contingencies.Select(c => c.Text)));
            Assert.Equal(new[] { DirectLanding.AimLabel, LandingBriefing.DescentLabel }, briefing.Burns.Skip(briefing.Burns.Count - 2).Select(b => b.Label));
            DirectApproach approach = briefing.Approach!;
            _out.WriteLine($"direct {approach.DeltaV:0.0} m/s, capture first {approach.CaptureDeltaV:0.0} m/s, arrives at {approach.ArrivalSpeed:0} m/s");
            Assert.InRange(approach.ArrivalSpeed, 807, 1_200);
            // For this lander the two are within about 1 % of each other (0.4 m/s apart when braking planned on the thrust
            // it had, 11 m/s with braking planned on its stages), so the test asks that the briefing weighs them, not which wins.
            double capture = Assert.NotNull(approach.CaptureDeltaV);
            Assert.InRange(capture, 0.97 * approach.DeltaV, 1.03 * approach.DeltaV);
            Assert.Equal(capture < approach.DeltaV, briefing.Contingencies.Any(c => c.Text.StartsWith("capturing into low orbit first")));
            Assert.Equal(approach.DeltaV, briefing.RequiredDeltaV, 6);
            Assert.True(briefing.Burns[^1].StartUt > briefing.Burns[^2].StartUt + 1_000, "the descent waits for the sphere entry");
        }

        [Fact]
        public void AfterAnErrantTransferBurnTheRestIsTheAimAndTheDescent()
        {
            DirectLandingPlan plan = Plan("Mun", 300);
            ImpulsiveBurn eject = plan.Leg[0];
            Patch flown = TransferPlanner.AfterBurn(StockSystem.System, StockSystem.KerbinOrbit(80_000, Now),
                new ImpulsiveBurn(eject.Label, eject.NodeUt, eject.Prograde * 1.005, eject.Normal, eject.Radial));
            Patch later = PatchedConics.Coast(StockSystem.System, flown, eject.NodeUt + 300);

            Briefing rest = BriefingBuilder.Build("Grey Heron", OrbitChange.LandOn("Mun", At(300)), new[] { Task(later, Mun) }, later.Ut);

            Assert.True(rest.CanApprove, string.Join("; ", rest.Contingencies.Select(c => c.Text)));
            Assert.Equal(new[] { DirectLanding.AimLabel, LandingBriefing.DescentLabel }, rest.Burns.Select(b => b.Label));
            _out.WriteLine($"re-aim {rest.Burns[0].DeltaV:0.0} m/s after a 0.5% long ejection");
        }

        [Fact]
        public void ABodyWithAirIsRefusedBecauseTheEntryWouldComeInAboveEscapeSpeed()
        {
            Patch munOrbit = new Patch("Mun", OrbitElements.Circular(StockSystem.System["Mun"].Body.GravParameter, StockSystem.System["Mun"].Body.Radius + 30_000, 0, 0).StateAt(Now), Now);

            Briefing briefing = BriefingBuilder.Build("Grey Heron", OrbitChange.LandOn("Kerbin", At(300)), new[] { Task(munOrbit, LandingTests.Kerbin) }, Now);

            Assert.False(briefing.CanApprove);
            Assert.Empty(briefing.Burns);
            Assert.Contains("Kerbin has an atmosphere", briefing.Contingencies[0].Text);
            Assert.Contains("transfer into orbit first, then land", briefing.Contingencies[0].Text);
        }

        [Fact]
        public void ADirectLandingSurvivesTheMissionFile()
        {
            OrbitChange change = OrbitChange.LandOn("Minmus", At(240));

            var op = new Operation("op-1", "Grey Heron", change, new[] { "v-1" }, Array.Empty<PlannedBurn>());
            OrbitChange back = MissionJson.Read(MissionJson.Write(new Mission("m-1", "Save", new[] { op }))).Operations[0].Change;

            Assert.Equal(OrbitChangeKind.Land, back.Kind);
            Assert.Equal("Minmus", back.Destination);
            Assert.Equal(change.Landing!.Longitude, back.Landing!.Longitude, 9);
            Assert.Contains("on Minmus", back.Describe());
        }

        private static VesselTask Task(Patch at, LandingBody destination)
        {
            const double start = 6, dry = 2.5, thrust = 60;
            double ve = Isp * G0;
            var stage = new StageDeltaV(0, start, dry, thrust, ve * Math.Log(start / dry), (start - dry) / (thrust / ve));
            var context = new LandingContext(destination, start * 1000, 0, 0, 1000, 0, homeBody: false);
            CentralBody here = StockSystem.System[at.Body].Body;
            return new VesselTask("v-1", "Lander", here, OrbitElements.FromState(here.GravParameter, at.State, at.Ut), new[] { stage }, system: StockSystem.System, trajectory: at, landing: context);
        }

        private static DirectLandingPlan Plan(string name, double longitude) =>
            DirectLanding.Plan(StockSystem.System, StockSystem.KerbinOrbit(80_000, Now), name == "Mun" ? Mun : Minmus, Lander, At(longitude), 0, Now + 60);

        private sealed class Landing
        {
            public double Ut;
            public double BrakeUt = double.NaN;
            public double Warped;
            public double Corrected;
            public double Speed;
            public double Distance;
        }

        /// <summary>
        /// Flies the descent guide from the sphere entry as the plugin does: thrust on 50 ms ticks, and any coast longer than
        /// a minute on rails to a minute before the foretold braking.
        /// </summary>
        private static Landing Descend(LandingBody body, LandingTarget target, Patch entry, double mass)
        {
            var guide = new LandingGuide(body, target, 0, 0, 0, 1000, 20, Terrain.Level(0), SafeSlope.Default, null);
            var landing = new Landing();
            Vector3d x = entry.State.Position, v = entry.State.Velocity;
            double ut = entry.Ut;
            Vector3d forward = (v * -1).Normalized;
            while (ut < entry.Ut + 40_000)
            {
                if (x.Magnitude - body.Radius <= 0)
                {
                    landing.Ut = ut;
                    landing.Speed = body.AirVelocity(x, v).Magnitude;
                    landing.Distance = (x.Normalized * body.Radius - body.Surface(target.Latitude, target.Longitude, 0, ut)).Magnitude;
                    landing.Corrected = guide.CorrectionSpent;
                    return landing;
                }
                LandingCommand command = guide.Step(new LandingInput(ut, x, v, mass, Thrust, forward, 0, false, false));
                Assert.Equal(LandingStatus.Running, command.Status);
                if (guide.Phase == LandingPhase.Coast && guide.BrakeStartUt is double brake && brake - WarpLead - ut > 30)
                {
                    double span = brake - WarpLead - ut;
                    StateVector on = Kepler.Propagate(body.Mu, new StateVector(x, v), span);
                    (x, v, ut) = (on.Position, on.Velocity, ut + span);
                    landing.Warped += span;
                    continue;
                }
                if (guide.Phase == LandingPhase.Brake && double.IsNaN(landing.BrakeUt))
                {
                    landing.BrakeUt = ut;
                }
                forward = command.Direction;
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + command.Direction * (command.Throttle * Thrust / mass)) * Tick;
                x += v * Tick;
                mass -= command.Throttle * Thrust / (Isp * G0) * Tick;
                ut += Tick;
            }
            throw new Xunit.Sdk.XunitException("no touchdown; phase " + guide.Phase);
        }
    }
}
