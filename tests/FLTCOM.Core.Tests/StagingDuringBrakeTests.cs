using System;
using FLTCOM.Core.Landing;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// A stage that burns out during the braking burn leaves the vessel without thrust for a moment, until the next
    /// engine lights. The descent must carry on braking toward the target, not take the moment as the end of the braking
    /// burn and stop on the spot, kilometres short.
    /// </summary>
    public class StagingDuringBrakeTests
    {
        private const double G0 = 9.80665;
        private const double Tick = 0.02;
        private const double Isp = 345;
        private const double TurnRate = 20 * Math.PI / 180;
        private readonly ITestOutputHelper _out;

        public StagingDuringBrakeTests(ITestOutputHelper output)
        {
            _out = output;
        }

        [Theory]
        [InlineData(double.PositiveInfinity)]
        [InlineData(5)]
        [InlineData(20)]
        public void ABriefLossOfThrustWhileBrakingStillLandsOnTheTarget(double secondsIntoBrake)
        {
            LandingBody body = LandingTests.Mun;
            const double ground = 2_800;
            const double thrust = 60_000;
            double mass = 4_000;
            LandingTarget target = LandingTarget.At(Angles.ToRadians(-6.2), Angles.ToRadians(-60));
            OrbitElements orbit = OrbitElements.Circular(body.Mu, body.Radius + 20_000, Angles.ToRadians(6), 0);
            LandingPlan plan = LandingPlanner.Plan(body, new LandingCraft(mass, 1.16, thrust, 0, 0, Isp * G0), orbit, target, ground, 0);
            Assert.True(plan.Ok, plan.Error);
            StateVector s = orbit.StateAt(plan.BurnUt);
            Vector3d x = s.Position;
            Vector3d v = s.Velocity + s.Prograde * plan.Prograde + s.Normal * plan.Normal + s.RadialOut * plan.Radial;
            mass /= Math.Exp(plan.DeorbitDeltaV / (Isp * G0));
            var guide = new LandingGuide(body, target, ground, 1.16, 0, 0, 20, Terrain.Level(ground), SafeSlope.Default, null);

            Vector3d nose = (v - s.Velocity).Normalized;
            double ut = plan.BurnUt;
            double? brakeStart = null;
            double highestFinal = 0;
            while (x.Magnitude - body.Radius > ground)
            {
                Assert.True(ut < plan.BurnUt + 3_600, "no touchdown within an hour; phase " + guide.Phase);
                if (brakeStart == null && guide.Phase == LandingPhase.Brake)
                {
                    brakeStart = ut;
                }
                bool staging = brakeStart is double b && ut - b >= secondsIntoBrake && ut - b < secondsIntoBrake + 1;
                double available = staging ? 0 : thrust;
                LandingCommand c = guide.Step(new LandingInput(ut, x, v, mass, available, nose, ground, false, false));
                Assert.Equal(LandingStatus.Running, c.Status);
                if (guide.Phase == LandingPhase.Final)
                {
                    highestFinal = Math.Max(highestFinal, x.Magnitude - body.Radius - ground);
                }
                nose = Turn(nose, c.Direction, TurnRate * Tick);
                double r = x.Magnitude;
                v += (x * (-body.Mu / (r * r * r)) + nose * (c.Throttle * available / mass)) * Tick;
                x += v * Tick;
                mass -= c.Throttle * available / (Isp * G0) * Tick;
                ut += Tick;
            }
            Vector3d up = x.Normalized;
            double miss = LandingAim.Horizontal(body.Surface(target.Latitude, target.Longitude, ground, ut) - x, up).Magnitude;
            _out.WriteLine($"stage lost {secondsIntoBrake} s into the brake: final phase from {highestFinal:0} m up, touchdown {miss:0} m from the target");
            Assert.True(miss < 500, $"touchdown {miss:0} m from the target; the final phase began {highestFinal:0} m above the ground");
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
    }
}
