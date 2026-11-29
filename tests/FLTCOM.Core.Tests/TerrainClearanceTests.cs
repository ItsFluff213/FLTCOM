using System;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// High ground between the vessel and the target. The braking measured its height from the target, so over a
    /// ridge higher than the target it ran out of height with speed left and flew into the ridge. It must end above the
    /// highest ground on the way, and stop rather than begin the final descent at speed.
    /// </summary>
    public class TerrainClearanceTests
    {
        private const double G0 = 9.80665;
        private const double Tick = 0.02;
        private const double Isp = 320;
        private const double TurnRate = 20 * Math.PI / 180;
        private const double Ground = 891;
        private const double Ridge = 1_800;

        /// <summary>
        /// Lowest the vessel may fly over the ridge, metres above the ground: the final descent's cruise height, the
        /// lowest the guidance means to fly anywhere short of the touchdown.
        /// </summary>
        private const double LowestOverRidge = LandingGuide.CruiseHeight;

        private readonly ITestOutputHelper _out;

        public TerrainClearanceTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static LandingTarget Target => LandingTarget.At(Angles.ToRadians(5.4), Angles.ToRadians(42.17));

        private static OrbitElements Orbit(LandingBody body) => OrbitElements.Circular(body.Mu, body.Radius + 20_000, Angles.ToRadians(6), 0);

        /// <summary>
        /// The target on level ground in a crater, its rim <see cref="Ridge"/> higher, rising from <paramref name="inner"/>
        /// to <paramref name="top"/> metres from the target, level for <paramref name="width"/>, falling as steeply
        /// beyond: whichever way the descent comes, the rim lies across its track.
        /// </summary>
        private static Terrain Crater(LandingBody body, double inner, double top, double width)
        {
            double slope = top - inner;
            return new Terrain((lat, lon) =>
            {
                double r = SiteSurveyor.Distance(Target.Latitude, Target.Longitude, lat, lon, body.Radius);
                double rise = (r - inner) / slope;
                double fall = (top + width + slope - r) / slope;
                return Ground + Ridge * Math.Max(0, Math.Min(1, Math.Min(rise, fall)));
            });
        }

        [Theory]
        [InlineData(4_000, 100_000)]
        [InlineData(7_000, 215_000)]
        public void ARidgeAcrossTheApproachIsClearedAndTheLanderTouchesDownOnTheTarget(double mass, double thrust)
        {
            LandingBody body = LandingTests.Mun;
            Terrain crater = Crater(body, 3_000, 5_000, 2_000);

            Flight f = Fly(body, crater, mass, thrust, stageAfter: double.PositiveInfinity, thrustAfter: thrust, massDropped: 0);

            _out.WriteLine(f.Describe());
            Assert.True(f.Speed < 2, f.Describe());
            Assert.True(f.Miss < 200, f.Describe());
            Assert.True(f.LowestOverRidge > LowestOverRidge, f.Describe());
        }

        [Theory]
        [InlineData(20)]
        [InlineData(40)]
        [InlineData(55)]
        public void LosingMostOfTheThrustMidBrakeOverHighGroundStillTouchesDownSoftly(double secondsIntoBrake)
        {
            // The crash of 2026-11-27: 7.0 t on 215 kN braking toward a target in a lowland with high ground 2.3 to 2.8
            // km up for the last 18 km before it. The spent stage dropped 2.4 t and left a 60 kN engine 55 s into the brake.
            LandingBody body = LandingTests.Mun;
            Terrain highland = Crater(body, 2_000, 4_000, 14_000);

            Flight f = Fly(body, highland, 7_000, 215_000, stageAfter: secondsIntoBrake, thrustAfter: 60_000, massDropped: 2_430);

            _out.WriteLine(f.Describe());
            Assert.True(f.Speed < 3, f.Describe());
            Assert.True(f.LowestOverRidge > LowestOverRidge, f.Describe());
        }

        [Fact]
        public void TheBriefingPaysForBrakingOverTheRidgeAndNamesIt()
        {
            OrbitChange land = OrbitChange.Land(Target);
            Briefing level = BriefingBuilder.Build("Touchdown", land, new[] { LandingTests.MunLander(fuelTonnes: 1.5, thrust: 100, Terrain.Level(Ground)) }, 0);
            Briefing ridged = BriefingBuilder.Build("Touchdown", land, new[] { LandingTests.MunLander(fuelTonnes: 1.5, thrust: 100, Crater(LandingTests.Mun, 3_000, 5_000, 2_000)) }, 0);

            Contingency note = Assert.Single(ridged.Contingencies, c => c.Text.Contains("high ground"));
            _out.WriteLine(note.Text);
            Assert.DoesNotContain(level.Contingencies, c => c.Text.Contains("high ground"));
            Assert.True(ridged.RequiredDeltaV > level.RequiredDeltaV, ridged.RequiredDeltaV + " vs " + level.RequiredDeltaV);
        }

        [Fact]
        public void ACliffAheadInsideTheStoppingDistanceTurnsTheBrakingIntoAStopThatClearsIt()
        {
            // 400 m/s east, 1.5 km over level ground, 3.5 km short of a cliff that tops out 500 m above the vessel: at 23 m/s²
            // of spare thrust it needs over 4 km to stop, so it must stop at full thrust rather than brake on into the face.
            // The target lies 16 km beyond, out of reach once stopped, so it sets down on the level ground before the cliff.
            LandingBody body = LandingTests.Mun;
            const double cliffFrom = 3_500, cliffTo = 4_500, cliff = 2_000, thrust = 100_000;
            double mass = 4_000;
            double Along(double lon) => lon * body.Radius;
            var terrain = new Terrain((lat, lon) => cliff * Math.Max(0, Math.Min(1, (Along(lon) - cliffFrom) / (cliffTo - cliffFrom))));
            LandingTarget target = LandingTarget.At(0, 20_000 / body.Radius);
            var guide = new LandingGuide(body, target, cliff, 0, 0, 0, 0, terrain, SafeSlope.Default, null);

            double ut = 0;
            Vector3d x = body.Surface(0, 0, 1_500, ut);
            Vector3d east = (body.Surface(0, 1e-6, 1_500, ut) - x).Normalized;
            Vector3d v = east * 400 + Vector3d.Cross(body.Spin, x);
            Vector3d nose = east * -1;
            bool stopped = false;
            double downSpeed = double.NaN, downAlong = double.NaN;
            var story = new System.Text.StringBuilder();
            for (int i = 0; i < 600 / Tick; i++)
            {
                double lat = body.Latitude(x), lon = body.Longitude(x, ut);
                double ground = terrain.Height(lat, lon);
                double agl = x.Magnitude - body.Radius - ground;
                Vector3d air = body.AirVelocity(x, v);
                if (agl <= 0)
                {
                    (downSpeed, downAlong) = (air.Magnitude, Along(lon));
                    story.Append($"down at {air.Magnitude:0.0} m/s, {Along(lon) / 1000:0.0} km along, phase {guide.Phase}\n");
                    break;
                }
                LandingCommand c = guide.Step(new LandingInput(ut, x, v, mass, thrust, nose, ground, false, false));
                if (guide.Stopping && !stopped)
                {
                    stopped = true;
                    story.Append($"stopping at {agl:0} m up, {LandingAim.Horizontal(air, x.Normalized).Magnitude:0} m/s across, {(cliffFrom - Along(lon)) / 1000:0.0} km short of the cliff\n");
                }
                nose = Turn(nose, c.Direction, TurnRate * Tick);
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + nose * (c.Throttle * thrust / mass)) * Tick;
                x += v * Tick;
                mass -= c.Throttle * thrust / (Isp * G0) * Tick;
                ut += Tick;
            }

            _out.WriteLine(story.ToString());
            Assert.True(stopped, story.ToString());
            Assert.True(downSpeed < 2, story.ToString());
            Assert.True(downAlong < cliffFrom || downAlong > cliffTo, story.ToString());
        }

        private Flight Fly(LandingBody body, ITerrain terrain, double mass, double thrust, double stageAfter, double thrustAfter, double massDropped)
        {
            OrbitElements orbit = Orbit(body);
            LandingPlan plan = LandingPlanner.Plan(body, new LandingCraft(mass, 0, thrust, exhaustVelocity: Isp * G0), orbit, Target, Ground, 0);
            Assert.True(plan.Ok, plan.Error);
            StateVector s = orbit.StateAt(plan.BurnUt);
            Vector3d x = s.Position;
            Vector3d v = s.Velocity + s.Prograde * plan.Prograde + s.Normal * plan.Normal + s.RadialOut * plan.Radial;
            mass /= Math.Exp(plan.DeorbitDeltaV / (Isp * G0));
            var guide = new LandingGuide(body, Target, Ground, 0, 0, 0, 20, terrain, SafeSlope.Default, null);

            Vector3d nose = (v - s.Velocity).Normalized;
            double ut = plan.BurnUt;
            double? brakeStart = null;
            bool staged = false;
            double lowest = double.PositiveInfinity;
            var story = new System.Text.StringBuilder();
            LandingPhase phase = guide.Phase;
            bool stopping = false;
            while (ut < plan.BurnUt + 3_600)
            {
                double lat = body.Latitude(x);
                double lon = body.Longitude(x, ut);
                double ground = terrain.Height(lat, lon);
                double agl = x.Magnitude - body.Radius - ground;
                double fromTarget = SiteSurveyor.Distance(Target.Latitude, Target.Longitude, lat, lon, body.Radius);
                Vector3d air = body.AirVelocity(x, v);
                Vector3d up = x.Normalized;
                double across = LandingAim.Horizontal(air, up).Magnitude;
                if (ground > Ground + 1)
                {
                    lowest = Math.Min(lowest, agl);
                }
                if (agl <= 0)
                {
                    story.Append($"  {guide.Touchdown?.Describe()}\n");
                    return new Flight(air.Magnitude, fromTarget, lowest, across, SiteSurveyor.SpotSlope(terrain, body.Radius, lat, lon), story.ToString());
                }
                if (brakeStart == null && guide.Phase == LandingPhase.Brake)
                {
                    brakeStart = ut;
                }
                if (!staged && brakeStart is double b && ut - b >= stageAfter)
                {
                    staged = true;
                    thrust = thrustAfter;
                    mass -= massDropped;
                    story.Append($"  staged to {thrust / 1000:0} kN at {agl:0} m up, {across:0} m/s across, {fromTarget / 1000:0.0} km out\n");
                }
                LandingCommand c = guide.Step(new LandingInput(ut, x, v, mass, thrust, nose, ground, false, false));
                Assert.Equal(LandingStatus.Running, c.Status);
                if (guide.Phase != phase || guide.Stopping != stopping)
                {
                    phase = guide.Phase;
                    stopping = guide.Stopping;
                    story.Append($"  {phase}{(stopping ? " (stopping)" : "")} at {agl:0} m up, {across:0} m/s across, {Vector3d.Dot(air, up):0} m/s up, {fromTarget / 1000:0.0} km out\n");
                }
                nose = Turn(nose, c.Direction, TurnRate * Tick);
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + nose * (c.Throttle * thrust / mass)) * Tick;
                x += v * Tick;
                mass -= c.Throttle * thrust / (Isp * G0) * Tick;
                ut += Tick;
            }
            throw new Xunit.Sdk.XunitException("no touchdown within an hour; phase " + guide.Phase + "\n" + story);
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

        private sealed class Flight
        {
            public Flight(double speed, double miss, double lowestOverRidge, double across, double slope, string story)
            {
                Speed = speed;
                Miss = miss;
                LowestOverRidge = lowestOverRidge;
                Across = across;
                Slope = slope;
                Story = story;
            }

            /// <summary>At the ground, m/s.</summary>
            public double Speed { get; }

            public double Miss { get; }

            /// <summary>Lowest height over any ground higher than the target, metres.</summary>
            public double LowestOverRidge { get; }

            public double Across { get; }

            public double Slope { get; }

            public string Story { get; }

            public string Describe() =>
                $"down at {Speed:0.0} m/s ({Across:0.0} across), {Miss:0} m from the target on {Angles.ToDegrees(Slope):0.0} deg, lowest {LowestOverRidge:0} m over the high ground\n{Story}";
        }
    }
}
