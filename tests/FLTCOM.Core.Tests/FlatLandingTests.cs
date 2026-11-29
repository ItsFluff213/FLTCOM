using System;
using FLTCOM.Core.Landing;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// The final descent over uneven ground: it picks level ground within what the fuel reaches, flies there at a
    /// cruise height, and measures its height from the ground under it rather than from the target.
    /// </summary>
    public class FlatLandingTests
    {
        private const double G0 = 9.80665;
        private const double Tick = 0.05;
        private const double Thrust = 20_000;
        private const double Isp = 320;
        private const double TargetLatitude = 3;
        private const double TargetLongitude = 40;
        private const double Height = 1_500;
        private static readonly double Tan10 = Math.Tan(Angles.ToRadians(10));
        private readonly ITestOutputHelper _out;

        public FlatLandingTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static LandingTarget Target => LandingTarget.At(Angles.ToRadians(TargetLatitude), Angles.ToRadians(TargetLongitude));

        /// <summary>Metres north and east of the target, flat-earth close to it.</summary>
        private static (double North, double East) FromTarget(LandingBody body, double latitude, double longitude) =>
            ((latitude - Target.Latitude) * body.Radius, (longitude - Target.Longitude) * Math.Cos(Target.Latitude) * body.Radius);

        private static double Clamp(double x, double most) => Math.Max(-most, Math.Min(most, x));

        [Fact]
        public void ASteepTargetWithAFlatShelfNearbyLandsOnTheShelf()
        {
            // A 10° hillside rising north through the target, with a level shelf 150 m in radius centred 400 m east.
            LandingBody body = LandingTests.Mun;
            var hill = new Terrain((lat, lon) =>
            {
                (double north, double east) = FromTarget(body, lat, lon);
                return Math.Sqrt(north * north + (east - 400) * (east - 400)) < 150 ? Height : Height + Tan10 * Clamp(north, 1_000);
            });
            double mass = 3_000;
            OrbitElements orbit = OrbitElements.Circular(body.Mu, body.Radius + 20_000, Angles.ToRadians(6), 0);
            LandingPlan plan = LandingPlanner.Plan(body, new LandingCraft(mass, 0, Thrust, exhaustVelocity: Isp * G0), orbit, Target, Height, 100);
            Assert.True(plan.Ok, plan.Error);
            StateVector s = orbit.StateAt(plan.BurnUt);
            Vector3d v = s.Velocity + s.Prograde * plan.Prograde + s.Normal * plan.Normal + s.RadialOut * plan.Radial;
            mass /= Math.Exp(plan.DeorbitDeltaV / (Isp * G0));
            var guide = new LandingGuide(body, Target, Height, 0, 0, 1000, 20, hill, SafeSlope.Default, DeltaV(mass, 1_200));

            Landing landing = Fly(body, guide, hill, s.Position, v, plan.BurnUt, mass);

            TouchdownSpot spot = Assert.IsType<TouchdownSpot>(guide.Touchdown);
            _out.WriteLine(spot.Describe());
            _out.WriteLine($"touchdown {landing.Speed:0.00} m/s on {Angles.ToDegrees(landing.Slope):0.0}°, {landing.North:0} m N {landing.East:0} m E of the target");
            Assert.Equal(TouchdownChoice.Level, spot.Choice);
            Assert.True(landing.Speed < 2, $"touchdown at {landing.Speed:0.00} m/s");
            Assert.InRange(landing.Slope, 0, SafeSlope.Default);
            Assert.InRange(Math.Sqrt(landing.North * landing.North + (landing.East - 400) * (landing.East - 400)), 0, 150);
        }

        [Fact]
        public void ArrivingAKilometreOffTargetOverASlopeFliesOnAndLandsOnTheLevelTarget()
        {
            // 10° rising north everywhere but a level disc 200 m in radius round the target; the vessel hovers 150 m up, 1 km south.
            LandingBody body = LandingTests.Mun;
            var slope = new Terrain((lat, lon) =>
            {
                (double north, double east) = FromTarget(body, lat, lon);
                return Math.Sqrt(north * north + east * east) < 200 ? Height : Height + Tan10 * Clamp(north, 3_000);
            });
            (double lat, double lon) = SiteSurveyor.Offset(Target.Latitude, Target.Longitude, 1_000, Math.PI, body.Radius);
            Vector3d x = body.Surface(lat, lon, slope.Height(lat, lon) + 150, 0);
            Vector3d v = Vector3d.Cross(body.Spin, x);
            var guide = new LandingGuide(body, Target, Height, 0, 0, 1000, 20, slope, SafeSlope.Default, 600);

            Landing landing = Fly(body, guide, slope, x, v, 0, 2_500);

            TouchdownSpot spot = Assert.IsType<TouchdownSpot>(guide.Touchdown);
            _out.WriteLine(spot.Describe());
            _out.WriteLine($"touchdown {landing.Speed:0.00} m/s on {Angles.ToDegrees(landing.Slope):0.0}° after {landing.Seconds:0} s, {landing.North:0} m N {landing.East:0} m E of the target");
            Assert.Equal(TouchdownChoice.Target, spot.Choice);
            Assert.True(landing.Speed < 2, $"touchdown at {landing.Speed:0.00} m/s");
            Assert.InRange(landing.Slope, 0, SafeSlope.Default);
            Assert.InRange(Math.Sqrt(landing.North * landing.North + landing.East * landing.East), 0, 200);
        }

        [Fact]
        public void GroundLowerThanTheTargetIsDescendedToAtTheUsualPace()
        {
            // The briefing thought the ground 190 m higher than it is. Measured from the target, the vessel would think
            // itself 10 m up and creep the last 150 m down at a metre a second.
            LandingBody body = LandingTests.Mun;
            Terrain level = Terrain.Level(Height);
            Vector3d x = body.Surface(Target.Latitude, Target.Longitude, Height + 150, 0);
            Vector3d v = Vector3d.Cross(body.Spin, x);
            var guide = new LandingGuide(body, Target, Height + 190, 0, 0, 1000, 20, level, SafeSlope.Default, 600);

            Landing landing = Fly(body, guide, level, x, v, 0, 2_500);

            _out.WriteLine($"touchdown {landing.Speed:0.00} m/s after {landing.Seconds:0} s");
            Assert.True(landing.Speed < 2, $"touchdown at {landing.Speed:0.00} m/s");
            Assert.InRange(landing.Seconds, 0, 60);
        }

        [Theory]
        [InlineData(null, 1.63, 200, LandingGuide.UnknownReach, LandingGuide.UnknownReach)]
        [InlineData(5_000.0, 1.63, 200, LandingGuide.MaxReach, LandingGuide.MaxReach)]
        [InlineData(100.0, 1.63, 200, LandingGuide.MinReach, LandingGuide.MinReach)]
        // 0.8 * 300 = 240 m/s usable; 1.63 * (200 / 3 + 15) = 133 m/s for the way down, 30 to speed up and stop:
        // 77 m/s of hover is 47 s, 707 m at 15 m/s.
        [InlineData(300.0, 1.63, 200, 700, 715)]
        public void TheReachIsWhatTheFuelLeftHoversAcross(double? deltaV, double gravity, double agl, double least, double most) =>
            Assert.InRange(LandingGuide.Reach(deltaV, gravity, agl), least, most);

        private static double DeltaV(double mass, double dry) => Isp * G0 * Math.Log(mass / dry);

        private readonly struct Landing
        {
            public Landing(double speed, double slope, double north, double east, double seconds)
            {
                Speed = speed;
                Slope = slope;
                North = north;
                East = east;
                Seconds = seconds;
            }

            public double Speed { get; }

            /// <summary>Of the ground round the touchdown, as the site survey reads it.</summary>
            public double Slope { get; }

            public double North { get; }

            public double East { get; }

            public double Seconds { get; }
        }

        private static Landing Fly(LandingBody body, LandingGuide guide, ITerrain terrain, Vector3d x, Vector3d v, double ut, double mass)
        {
            double start = ut;
            Vector3d forward = (x * -1).Normalized;
            while (ut < start + 7_200)
            {
                double lat = body.Latitude(x);
                double lon = body.Longitude(x, ut);
                double ground = terrain.Height(lat, lon);
                if (x.Magnitude - body.Radius <= ground)
                {
                    (double north, double east) = FromTarget(body, lat, lon);
                    return new Landing(body.AirVelocity(x, v).Magnitude, SiteSurveyor.SpotSlope(terrain, body.Radius, lat, lon), north, east, ut - start);
                }
                LandingCommand c = guide.Step(new LandingInput(ut, x, v, mass, Thrust, forward, ground, false, false));
                Assert.Equal(LandingStatus.Running, c.Status);
                forward = c.Direction;
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + c.Direction * (c.Throttle * Thrust / mass)) * Tick;
                x += v * Tick;
                mass -= c.Throttle * Thrust / (Isp * G0) * Tick;
                ut += Tick;
            }
            throw new Xunit.Sdk.XunitException("no touchdown within two hours; phase " + guide.Phase);
        }
    }
}
