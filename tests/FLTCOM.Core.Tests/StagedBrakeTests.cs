using System;
using System.Collections.Generic;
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
    /// A descent stage that runs dry while it brakes. The guide braked as if the thrust it had then would last, so when a
    /// strong stage with little fuel burnt out the weak stage after it could not stop in the height left. Two flights of
    /// 2026-11-27 crashed this way. The braking must be planned on every stage the vessel will burn, with the engines that
    /// fire and the fuel they draw, and the briefing must refuse a vessel whose stages cannot stop in time.
    /// </summary>
    public class StagedBrakeTests
    {
        private const double G0 = 9.80665;
        private const double TurnRate = 20 * Math.PI / 180;
        private const double WarpLead = 60;

        /// <summary>Seconds between a stage running dry and the next one pushing: the 18:47 flight staged in under half a second.</summary>
        private const double StagingDelay = 0.5;

        private readonly ITestOutputHelper _out;

        public StagedBrakeTests(ITestOutputHelper output)
        {
            _out = output;
        }

        /// <summary>
        /// The 18:47 lander: a 215 kN stage with 0.84 t of fuel (366 m/s), then a 60 kN stage on 4.47 t with 2 t of fuel.
        /// </summary>
        internal static Rocket MoonGoon1847() => new Rocket(
            Stage(3, 215, 7.597, 6.760, 320),
            Stage(2, 60, 4.474, 2.477, 345));

        /// <summary>The 16:00 lander: the same stages, but only 0.24 t (111 m/s) left in the 215 kN stage when the descent began.</summary>
        internal static Rocket MoonGoon1600() => new Rocket(
            Stage(3, 215, 7.003, 6.760, 320),
            Stage(2, 60, 4.474, 2.477, 345));

        /// <summary>
        /// The 18:47 flight from its descent CSV (20261127-184740), picked up 91 km over the Mun on the direct arrival from
        /// Kerbin orbit, 47 km from 10.92 S 52.24 W, falling at 666 m/s with 378 m/s across. The ground is the height under
        /// the flown track by distance from the target. The strong stage ran dry 5.7 km above the ground at 412 m/s down
        /// and 300 m/s across, and 60 kN could not stop that.
        /// </summary>
        [Fact]
        public void Replay1847TheDirectArrivalStagesMidBrakeAndTouchesDownSoftly()
        {
            LandingBody body = LandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(-10.92), Angles.ToRadians(-52.24));
            const double site = 3_658.757;
            double[] ground =
            {
                site, 3534, 3358, 3226, 3203, 3311, 3417, 3384, 3535, 3735, 3663, 3616, 3672, 3777, 3844, 3871, 3887, 3895, 3942, 4012,
                3994, 3973, 3857, 3782, 3736, 3839, 3817, 3597, 3503, 3908, 4064, 4133, 4138, 4211, 4121, 3948, 3731, 3585, 3477, 3589,
                3533, 3412, 3369, 3511, 3845, 3920, 4063, 4275, 4359, 4345, 4352,
            };
            (StateVector start, double ut, Terrain terrain) = FromCsv(body, target, ground, (91_422.285, -666.031, 377.858, -8.507, -38.935), (-8.581, -39.312));

            Flight f = Fly(body, target, terrain, site, start, ut, MoonGoon1847(), warp: false);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, "the strong stage never ran dry\n" + f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.Miss < 1_000, f.Describe());
        }

        /// <summary>
        /// The 16:00 flight from its descent CSV (20261127-160022), picked up coasting 12.3 km up, 92 km from 5.4 N 42.17 E,
        /// at 526 m/s across. The brake trickled the short stage at 8 % throttle until it ran dry 2.7 km above the ground at
        /// 439 m/s across, and 60 kN met 2.7 km high ground 7 km short of the site. The ground is the height under the flown
        /// track by distance from the target; the last 7 km, never flown, rise from the site to that high ground.
        /// </summary>
        [Fact]
        public void Replay1600TheShortStageRunsDryOverHighGroundAndTheLanderStillTouchesDownSoftly()
        {
            LandingBody body = LandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(5.4), Angles.ToRadians(42.17));
            const double site = 891.477;
            double[] ground =
            {
                site, site, site, site + 600, site + 1200, 2300, 2600, 2740, 2810, 2804, 2803, 2836, 2837, 2782, 2742, 2730, 2679, 2475, 2287, 2041,
                1873, 1686, 1584, 1546, 1706, 1837, 1735, 1620, 1521, 1577, 1684, 1660, 1779, 1769, 1660, 1599, 1593, 1553, 1409, 1324,
                1380, 1484, 1425, 1187, 925, 799, 608, 594, 706, 645, 660, 869, 928, 800, 654, 605, 642, 618, 921, 1176,
                1293, 1401, 1526, 1545, 1533, 1513, 1290, 1173, 1203, 1204, 1349, 1775, 1878, 1917, 1947, 1963,
            };
            (StateVector start, double ut, Terrain terrain) = FromCsv(body, target, ground, (12_344.197, -42.105, 526.009, 4.203, 14.797), (4.255, 15.610));

            Flight f = Fly(body, target, terrain, site, start, ut, MoonGoon1600(), warp: false);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, "the strong stage never ran dry\n" + f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.Miss < 1_000, f.Describe());
        }

        [Fact]
        public void TheDirectArrivalPlannedFromKerbinOrbitStagesMidBrakeAndTouchesDownOnTheSite()
        {
            // The 18:47 lander on the pass the direct landing plans from an 80 km Kerbin orbit, arriving at about 870 m/s.
            LandingBody body = DirectLandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(-10.92), Angles.ToRadians(-52.24));
            Patch entry = DirectEntry(body, target);

            Flight f = Fly(body, target, Terrain.Level(0), 0, entry.State, entry.Ut, MoonGoon1847(), warp: true);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, "the strong stage never ran dry\n" + f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.Miss < 1_000, f.Describe());
        }

        [Fact]
        public void AShortStageFromOrbitRunsDryOverACraterRimAndTheLanderStillTouchesDownSoftly()
        {
            // The 16:00 lander from a 20 km orbit toward a lowland at 891 m behind 2.7 km high ground.
            LandingBody body = LandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(5.4), Angles.ToRadians(42.17));
            const double ground = 891;
            Terrain highland = Crater(body, target, ground, 1_800, 2_000, 4_000, 14_000);
            Rocket rocket = MoonGoon1600();
            (StateVector start, double ut) = Deorbit(body, target, ground, rocket);

            Flight f = Fly(body, target, highland, ground, start, ut, rocket, warp: false);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, "the strong stage never ran dry\n" + f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.LowestOverHigh > LandingGuide.CruiseHeight, f.Describe());
        }

        [Theory]
        [InlineData(550, 25)]
        [InlineData(400, 15)]
        [InlineData(250, 15)]
        public void AStrongEngineWithLittleFuelIsBrakedOnTheStageAfterIt(double fuelKg, double weakKN)
        {
            // 215 kN on 6 t that runs dry within seconds of braking, then 15 or 25 kN on 3.5 t: the stop is the weak stage's.
            // Planned on the 215 kN it has when braking starts, the descent brakes late, the weak stage finishes the stop
            // short of the target, and the lander comes down 5 to 24 km from it.
            LandingBody body = LandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(-6.2), Angles.ToRadians(-60));
            const double ground = 1_500;
            var rocket = new Rocket(Stage(3, 215, 6.0, 6.0 - fuelKg / 1000, 320), Stage(2, weakKN, 3.5, 1.8, 345));
            (StateVector start, double ut) = Deorbit(body, target, ground, rocket);

            Flight f = Fly(body, target, Terrain.Level(ground), ground, start, ut, rocket, warp: false);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.Miss < 1_000, f.Describe());
        }

        [Fact]
        public void AWeakEngineWithLotsOfFuelIsBriefedOnTheStrongStageThatTouchesDown()
        {
            // 12 kN on 8 t is 0.92 g of the Mun: that stage alone could never hover. It burns its tonne of fuel for over four
            // minutes braking, then 60 kN on 4.5 t (8.2 g) finishes the stop and lands. Gated on the thrust it has now, the
            // briefing refused it as too weak to brake.
            VesselTask task = Lander(WeakThenStrong, Terrain.Level(1_500), 1_500);

            Briefing b = BriefingBuilder.Build("Touchdown", OrbitChange.Land(LandingTarget.At(Angles.ToRadians(2), Angles.ToRadians(30))), new[] { task }, 0);

            _out.WriteLine(b.Format(0));
            Assert.True(b.CanApprove, string.Join("; ", b.Contingencies.Select(c => c.Text)));
            Assert.True(b.RequiredDeltaV < task.AvailableDeltaV, b.RequiredDeltaV + " of " + task.AvailableDeltaV);
        }

        [Fact]
        public void AWeakEngineWithLotsOfFuelFliesTheBriefedDescentAndTouchesDownSoftly()
        {
            LandingBody body = LandingTests.Mun;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(-6.2), Angles.ToRadians(-60));
            const double ground = 1_500;
            var rocket = new Rocket(Stage(3, 12, 8.0, 7.0, 320), Stage(2, 60, 4.474, 2.774, 345));
            (StateVector start, double ut) = Deorbit(body, target, ground, rocket);

            Flight f = Fly(body, target, Terrain.Level(ground), ground, start, ut, rocket, warp: false);

            _out.WriteLine(f.Describe());
            Assert.True(f.Stagings >= 1, f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.Miss < 1_000, f.Describe());
        }

        [Fact]
        public void TheBriefingRefusesATouchdownOnAStageTooWeakToHover()
        {
            // 60 kN with too little fuel to finish the descent, then 7.7 kN on 4.5 t: 1.05 g of the Mun when it lights. The
            // stop can just be made, but the stage that lands the vessel could barely hold it up.
            VesselTask task = Lander(new[] { Flow(3, 60, 6.0, 4.8, 320), Flow(2, 7.7, 4.5, 2.0, 345) }, Terrain.Level(1_500), 1_500);

            Briefing b = BriefingBuilder.Build("Touchdown", OrbitChange.Land(LandingTarget.At(Angles.ToRadians(2), Angles.ToRadians(30))), new[] { task }, 0);

            _out.WriteLine(b.Format(0));
            Assert.False(b.CanApprove);
            Assert.Contains(b.Contingencies, c => c.Severity == Severity.Red && c.Text.Contains("1.05 on Mun at touchdown, on stage 2"));
        }

        [Fact]
        public void TheBriefingRefusesADirectArrivalTheStagesCannotStop()
        {
            // About 870 m/s at the Mun, with a transfer stage holding little more than the transfer, a 215 kN stage with
            // 0.25 t of fuel, then 5 kN on 3.5 t: 2.6 km/s of delta-v in the weak stage, but it pushes 1.4 m/s² against the
            // Mun's 1.63 until it has burned most of its fuel, and to its last drop it takes off only about 550 m/s against gravity.
            Patch at = StockSystem.KerbinOrbit(80_000, DirectNow);
            VesselTask task = DirectLander(at, new[] { Flow(4, 215, 14.0, 10.6, 320), Flow(3, 215, 7.6, 7.35, 320), Flow(2, 5, 3.5, 1.6, 345) });

            Briefing b = BriefingBuilder.Build("Grey Heron", OrbitChange.LandOn("Mun", DirectTarget), new[] { task }, DirectNow);

            Contingency red = Assert.Single(b.Contingencies, c => c.Severity == Severity.Red);
            _out.WriteLine(red.Text);
            Assert.False(b.CanApprove);
            Assert.Contains("cannot stop", red.Text);
            Assert.Contains("stage 2 5 kN", red.Text);
        }

        [Fact]
        public void TheBriefingRefusesALandingFromOrbitTheStagesCannotStop()
        {
            // From a 20 km orbit: 215 kN with 0.1 t, then 3 kN on 3.5 t, which pushes less than the Mun's gravity until
            // the last tenth of its fuel. 2.7 km/s of delta-v, five times the orbital speed, and still no stop.
            VesselTask task = Lander(new[] { Flow(3, 215, 6.0, 5.9, 320), Flow(2, 3, 3.5, 1.6, 345) }, Terrain.Level(1_500), 1_500);

            Briefing b = BriefingBuilder.Build("Touchdown", OrbitChange.Land(LandingTarget.At(Angles.ToRadians(2), Angles.ToRadians(30))), new[] { task }, 0);

            _out.WriteLine(string.Join("\n", b.Contingencies.Select(c => c.Severity + " " + c.Text)));
            Assert.False(b.CanApprove);
            Assert.Contains(b.Contingencies, c => c.Severity == Severity.Red && c.Text.Contains("cannot stop"));
        }

        [Fact]
        public void TheBriefingAcceptsTheStagesThatCanStop()
        {
            Patch at = StockSystem.KerbinOrbit(80_000, DirectNow);
            VesselTask task = DirectLander(at, new[] { Flow(4, 215, 14.0, 9.0, 320), Flow(3, 215, 7.6, 6.76, 320), Flow(2, 60, 4.474, 2.477, 345) });

            Briefing b = BriefingBuilder.Build("Grey Heron", OrbitChange.LandOn("Mun", DirectTarget), new[] { task }, DirectNow);

            _out.WriteLine(b.Format(DirectNow));
            Assert.True(b.CanApprove, string.Join("; ", b.Contingencies.Select(c => c.Text)));
        }

        [Fact]
        public void AStateFallingStraightDownIsPredictedNotThrown()
        {
            // Falling straight in, as the 18:47 lander was at 18:49:42 when the old predictor threw "only closed orbits
            // are supported, eccentricity 1": no angular momentum, e = 1 at any energy below escape.
            LandingBody body = LandingTests.Mun;
            var craft = new LandingCraft(4_000, 0, 60_000, exhaustVelocity: 345 * G0);
            Vector3d up = new Vector3d(0.3, -0.5, 0.8).Normalized;
            foreach ((double height, double down) in new[] { (5_000.0, 0.0), (12_000.0, 150.0), (30_000.0, 400.0) })
            {
                Vector3d x = up * (body.Radius + 1_000 + height);
                Vector3d v = up * -down;
                LandingPrediction p = ReentryPredictor.Predict(body, craft, new StateVector(x, v), 0, ReentrySettings.For(body, craft, 1_000));

                _out.WriteLine($"{height} m up, {down} m/s down: {p.Outcome} after {p.Ut:0} s at {p.TouchdownSpeed:0.0} m/s, {p.DeltaVExpended:0} m/s");
                Assert.True(p.Landed);
                Assert.True(p.TouchdownSpeed < LandingBriefing.MaxPredictedTouchdown, p.TouchdownSpeed.ToString());
            }
        }

        [Theory]
        [InlineData(-1e-12, 0)]
        [InlineData(1e-12, 1e-9)]
        public void ANearlyParabolicPassIsPredictedNotThrown(double overEscape, double across)
        {
            LandingBody body = LandingTests.Mun;
            var craft = new LandingCraft(4_000, 0, 60_000, exhaustVelocity: 345 * G0);
            double r = body.Radius + 60_000;
            double escape = Math.Sqrt(2 * body.Mu / r);
            Vector3d x = new Vector3d(r, 0, 0);
            // Down at escape speed to a hair, with almost nothing across: e is 1 to the last digits.
            Vector3d v = new Vector3d(-escape * (1 + overEscape), across, 0);
            LandingPrediction p = ReentryPredictor.Predict(body, craft, new StateVector(x, v), 0, ReentrySettings.For(body, craft, 0));

            _out.WriteLine($"{p.Outcome} after {p.Ut:0} s at {p.TouchdownSpeed:0.0} m/s");
            Assert.True(p.Landed);
        }

        // ---- the vessel -------------------------------------------------------------------------------------------

        private static ThrustStage Stage(int stage, double kN, double startT, double endT, double isp) =>
            new ThrustStage(stage, kN * 1000, startT * 1000, endT * 1000, isp * G0);

        /// <summary>12 kN on 8 t with a tonne of fuel, then 60 kN on 4.5 t: the weak stage burns long and lands nothing.</summary>
        private static StageDeltaV[] WeakThenStrong => new[] { Flow(3, 12, 8.0, 7.0, 320), Flow(2, 60, 4.474, 2.774, 345) };

        private static StageDeltaV Flow(int stage, double kN, double startT, double endT, double isp)
        {
            double ve = isp * G0;
            return new StageDeltaV(stage, startT, endT, kN, ve * Math.Log(startT / endT), (startT - endT) / (kN / ve));
        }

        /// <summary>
        /// Stages that burn in turn: a stage pushes until its fuel is gone, then nothing pushes for <see cref="StagingDelay"/>,
        /// then the spent stage is dropped and the next one lights.
        /// </summary>
        internal sealed class Rocket
        {
            private readonly ThrustStage[] _stages;
            private int _index;
            private double _dryAt = double.NaN;

            public Rocket(params ThrustStage[] stages)
            {
                _stages = stages;
                Mass = stages[0].StartMass;
            }

            public IReadOnlyList<ThrustStage> Plan => _stages;

            public double Mass { get; private set; }

            public int Stagings { get; private set; }

            public double Thrust => !double.IsNaN(_dryAt) || _index >= _stages.Length ? 0 : _stages[_index].Thrust;

            public double ExhaustVelocity => _stages[Math.Min(_index, _stages.Length - 1)].ExhaustVelocity;

            public void Burn(double throttle, double dt, double ut)
            {
                if (!double.IsNaN(_dryAt))
                {
                    if (ut - _dryAt >= StagingDelay)
                    {
                        _dryAt = double.NaN;
                        _index++;
                        Stagings++;
                        if (_index < _stages.Length)
                        {
                            Mass = _stages[_index].StartMass;
                        }
                    }
                    return;
                }
                if (_index >= _stages.Length)
                {
                    return;
                }
                ThrustStage s = _stages[_index];
                Mass = Math.Max(s.EndMass, Mass - throttle * s.MassFlow * dt);
                if (Mass <= s.EndMass + 1e-6)
                {
                    _dryAt = ut;
                }
            }

            /// <summary>Spends <paramref name="deltaV"/> as a burn on rails, before the flight starts.</summary>
            public void Spend(double deltaV)
            {
                ThrustStage s = _stages[_index];
                Mass = Math.Max(s.EndMass, Mass * Math.Exp(-deltaV / s.ExhaustVelocity));
            }
        }

        // ---- the flight -------------------------------------------------------------------------------------------

        /// <summary>The guide's view of the vessel: what the plugin reads each tick, the stage plan with it.</summary>
        private static LandingInput Input(double ut, Vector3d x, Vector3d v, Rocket rocket, Vector3d nose, double ground) =>
            new LandingInput(ut, x, v, rocket.Mass, rocket.Thrust, nose, ground, false, false, rocket.Plan);

        private static Flight Fly(LandingBody body, LandingTarget target, ITerrain terrain, double targetAltitude, StateVector start, double startUt, Rocket rocket, bool warp)
        {
            var guide = new LandingGuide(body, target, targetAltitude, 0, 0, 1000, 20, terrain, SafeSlope.Default, null);
            Vector3d x = start.Position, v = start.Velocity;
            double ut = startUt;
            Vector3d nose = (body.AirVelocity(x, v) * -1).Normalized;
            var story = new System.Text.StringBuilder();
            LandingPhase phase = guide.Phase;
            int stagings = 0;
            double lowest = double.PositiveInfinity;
            while (ut < startUt + 40_000)
            {
                double lat = body.Latitude(x);
                double lon = body.Longitude(x, ut);
                double ground = terrain.Height(lat, lon);
                double agl = x.Magnitude - body.Radius - ground;
                Vector3d air = body.AirVelocity(x, v);
                Vector3d up = x.Normalized;
                double across = LandingAim.Horizontal(air, up).Magnitude;
                double fromTarget = SiteSurveyor.Distance(target.Latitude, target.Longitude, lat, lon, body.Radius);
                if (ground > targetAltitude + 1)
                {
                    lowest = Math.Min(lowest, agl);
                }
                if (agl <= 0)
                {
                    story.Append($"  down with {rocket.Mass / 1000:0.000} t\n");
                    return new Flight(air.Magnitude, across, fromTarget, lowest, rocket.Stagings, story.ToString());
                }
                LandingCommand c = guide.Step(Input(ut, x, v, rocket, nose, ground));
                Assert.Equal(LandingStatus.Running, c.Status);
                if (guide.Phase != phase)
                {
                    phase = guide.Phase;
                    story.Append($"  {phase} at {agl:0} m up, {across:0} m/s across, {Vector3d.Dot(air, up):0} m/s up, {fromTarget / 1000:0.0} km out, {rocket.Mass / 1000:0.000} t\n");
                }
                if (rocket.Stagings != stagings)
                {
                    stagings = rocket.Stagings;
                    story.Append($"  staged to {rocket.Thrust / 1000:0} kN at {agl:0} m up, {across:0} m/s across, {Vector3d.Dot(air, up):0} m/s up\n");
                }
                if (warp && guide.Phase == LandingPhase.Coast && guide.BrakeStartUt is double brake && brake - WarpLead - ut > 30)
                {
                    double span = brake - WarpLead - ut;
                    StateVector on = Kepler.Propagate(body.Mu, new StateVector(x, v), span);
                    (x, v, ut) = (on.Position, on.Velocity, ut + span);
                    continue;
                }
                double tick = agl > 20_000 && c.Throttle == 0 ? 0.1 : 0.02;
                nose = Turn(nose, c.Direction, TurnRate * tick);
                double thrust = rocket.Thrust;
                double mass = rocket.Mass;
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + nose * (c.Throttle * thrust / mass)) * tick;
                x += v * tick;
                rocket.Burn(c.Throttle, tick, ut);
                ut += tick;
            }
            throw new Xunit.Sdk.XunitException("no touchdown; phase " + guide.Phase + "\n" + story);
        }

        private static Vector3d Turn(Vector3d nose, Vector3d wanted, double most)
        {
            double off = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(nose, wanted))));
            if (off < 1e-9)
            {
                return nose;
            }
            Vector3d axis = Vector3d.Cross(nose, wanted);
            axis = axis.Magnitude > 1e-12 ? axis.Normalized : Vector3d.Cross(nose, Math.Abs(nose.Z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0)).Normalized;
            return Vector3d.Rotate(nose, axis, Math.Min(off, most)).Normalized;
        }

        /// <summary>A deorbit from a 20 km orbit planned for the rocket's first stage, the burn spent from it.</summary>
        private static (StateVector Start, double Ut) Deorbit(LandingBody body, LandingTarget target, double ground, Rocket rocket)
        {
            OrbitElements orbit = OrbitElements.Circular(body.Mu, body.Radius + 20_000, Angles.ToRadians(6), 0);
            LandingPlan plan = LandingPlanner.Plan(body, new LandingCraft(rocket.Mass, 0, rocket.Thrust, exhaustVelocity: rocket.ExhaustVelocity), orbit, target, ground, 0);
            Assert.True(plan.Ok, plan.Error);
            StateVector s = orbit.StateAt(plan.BurnUt);
            rocket.Spend(plan.DeorbitDeltaV);
            return (new StateVector(s.Position, s.Velocity + s.Prograde * plan.Prograde + s.Normal * plan.Normal + s.RadialOut * plan.Radial), plan.BurnUt);
        }

        private const double DirectNow = 5_184_000;

        private static LandingTarget DirectTarget => LandingTarget.At(Angles.ToRadians(-10.92), Angles.ToRadians(-52.24));

        /// <summary>The pass into the Mun's sphere after the planned leg and aim from an 80 km Kerbin orbit, flown as planned.</summary>
        private static Patch DirectEntry(LandingBody body, LandingTarget target)
        {
            Patch vessel = StockSystem.KerbinOrbit(80_000, DirectNow);
            DirectLandingPlan plan = DirectLanding.Plan(StockSystem.System, vessel, body, new LandingCraft(20_000, 0, 215_000, exhaustVelocity: 320 * G0), target, 0, DirectNow + 60);
            Assert.True(plan.Ok, plan.Error);
            foreach (ImpulsiveBurn b in plan.Leg)
            {
                vessel = TransferPlanner.AfterBurn(StockSystem.System, vessel, b);
            }
            vessel = PatchedConics.Coast(StockSystem.System, vessel, plan.Aim!.At.Ut);
            Vector3d aim = plan.Aim.Burn;
            vessel = new Patch(vessel.Body, Targeting.Apply(vessel.State, aim.X, aim.Y, aim.Z), vessel.Ut);
            return PatchedConics.Find(StockSystem.System, vessel, "Mun", vessel.Ut + 3e6)!.Value.Entry;
        }

        private static VesselTask Lander(IReadOnlyList<StageDeltaV> stages, ITerrain terrain, double targetAltitude)
        {
            OrbitElements orbit = OrbitElements.Circular(LandingTests.Mun.Body.GravParameter, LandingTests.Mun.Body.Radius + 20_000, Angles.ToRadians(6), 0);
            var context = new LandingContext(LandingTests.Mun, stages[0].StartMass * 1000, 0, 0, 1000, targetAltitude, homeBody: false, terrain);
            return new VesselTask("v-1", "Lander", LandingTests.Mun.Body, orbit, stages, landing: context);
        }

        private static VesselTask DirectLander(Patch at, IReadOnlyList<StageDeltaV> stages)
        {
            var context = new LandingContext(DirectLandingTests.Mun, stages[0].StartMass * 1000, 0, 0, 1000, 0, homeBody: false);
            CentralBody here = StockSystem.System[at.Body].Body;
            return new VesselTask("v-1", "Lander", here, OrbitElements.FromState(here.GravParameter, at.State, at.Ut), stages, system: StockSystem.System, trajectory: at, landing: context);
        }

        /// <summary>
        /// A flight picked up from a row of its descent CSV: height, vertical and horizontal speed over the ground, latitude
        /// and longitude in degrees, the heading from a later row's latitude and longitude, and the ground under the track
        /// by whole kilometres from the target (the last value beyond).
        /// </summary>
        private static (StateVector Start, double Ut, Terrain Ground) FromCsv(LandingBody body, LandingTarget target, double[] groundByKm, (double Alt, double Up, double Across, double Lat, double Lon) row, (double Lat, double Lon) later)
        {
            const double ut = 1_000;
            Vector3d x = body.Surface(Angles.ToRadians(row.Lat), Angles.ToRadians(row.Lon), row.Alt, ut);
            Vector3d up = x.Normalized;
            Vector3d ahead = body.Surface(Angles.ToRadians(later.Lat), Angles.ToRadians(later.Lon), row.Alt, ut) - x;
            Vector3d heading = (ahead - up * Vector3d.Dot(ahead, up)).Normalized;
            Vector3d air = up * row.Up + heading * row.Across;
            var terrain = new Terrain((lat, lon) =>
            {
                double km = SiteSurveyor.Distance(target.Latitude, target.Longitude, lat, lon, body.Radius) / 1000;
                int i = (int)Math.Floor(km);
                return i >= groundByKm.Length - 1 ? groundByKm[groundByKm.Length - 1] : groundByKm[i] + (groundByKm[i + 1] - groundByKm[i]) * (km - i);
            });
            return (new StateVector(x, air + Vector3d.Cross(body.Spin, x)), ut, terrain);
        }

        private static Terrain Crater(LandingBody body, LandingTarget target, double floor, double rim, double inner, double top, double width)
        {
            double slope = top - inner;
            return new Terrain((lat, lon) =>
            {
                double r = SiteSurveyor.Distance(target.Latitude, target.Longitude, lat, lon, body.Radius);
                double rise = (r - inner) / slope;
                double fall = (top + width + slope - r) / slope;
                return floor + rim * Math.Max(0, Math.Min(1, Math.Min(rise, fall)));
            });
        }

        private sealed class Flight
        {
            public Flight(double speed, double across, double miss, double lowestOverHigh, int stagings, string story)
            {
                Speed = speed;
                Across = across;
                Miss = miss;
                LowestOverHigh = lowestOverHigh;
                Stagings = stagings;
                Story = story;
            }

            public double Speed { get; }

            public double Across { get; }

            public double Miss { get; }

            public double LowestOverHigh { get; }

            public int Stagings { get; }

            public string Story { get; }

            public string Describe() =>
                $"down at {Speed:0.0} m/s ({Across:0.0} across), {Miss:0} m from the target, {Stagings} stagings, lowest {LowestOverHigh:0} m over high ground\n{Story}";
        }
    }
}
