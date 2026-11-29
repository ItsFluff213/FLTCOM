using System;
using FLTCOM.Core.Landing;
using FLTCOM.Core.TwoBody;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// The coast before the braking burn is warped through on rails: the guide says when the braking will begin, and a
    /// descent that skips the coast along its conic to a minute before that still lands on the target.
    /// </summary>
    public class DescentWarpTests
    {
        private const double G0 = 9.80665;
        private const double Tick = 0.05;
        private const double Thrust = 20_000;
        private const double Isp = 320;
        private const double Ground = 1_500;
        private const double Lead = 60;
        private readonly ITestOutputHelper _out;

        public DescentWarpTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static LandingTarget Target => LandingTarget.At(Angles.ToRadians(3), Angles.ToRadians(40));

        [Fact]
        public void TheGuideForetellsWhenTheBrakingBegins()
        {
            Flight flight = Fly(warp: false);

            _out.WriteLine($"coast from {flight.CoastUt:0}, brake foretold {flight.ForetoldBrakeUt:0.0}, began {flight.BrakeUt:0.0}");
            Assert.True(flight.BrakeUt - flight.CoastUt > 120, $"coast of {flight.BrakeUt - flight.CoastUt:0} s");
            Assert.InRange(flight.BrakeUt - flight.ForetoldBrakeUt, -2, 2);
        }

        [Fact]
        public void ADescentWarpedToAMinuteBeforeBrakingStillLandsOnTheTarget()
        {
            Flight flight = Fly(warp: true);

            _out.WriteLine($"warped {flight.Warped:0} s; brake began {flight.BrakeUt - flight.WarpedTo:0.0} s after the warp; touchdown {flight.Speed:0.00} m/s, {flight.Distance:0} m off");
            Assert.True(flight.Warped > 60, $"warped only {flight.Warped:0} s");
            Assert.InRange(flight.BrakeUt - flight.WarpedTo, Lead - 2, Lead + 2);
            Assert.True(flight.Distance < 500, $"lands {flight.Distance:0} m off");
            Assert.True(flight.Speed < 3, $"touchdown at {flight.Speed:0.00} m/s");
        }

        private sealed class Flight
        {
            public double CoastUt = double.NaN;
            public double ForetoldBrakeUt = double.NaN;
            public double BrakeUt = double.NaN;
            public double WarpedTo = double.NaN;
            public double Warped;
            public double Speed;
            public double Distance;
        }

        private static Flight Fly(bool warp)
        {
            LandingBody body = LandingTests.Mun;
            double mass = 3_000;
            OrbitElements orbit = OrbitElements.Circular(body.Mu, body.Radius + 80_000, Angles.ToRadians(6), 0);
            LandingPlan plan = LandingPlanner.Plan(body, new LandingCraft(mass, 0, Thrust, exhaustVelocity: Isp * G0), orbit, Target, Ground, 100);
            Assert.True(plan.Ok, plan.Error);
            StateVector s = orbit.StateAt(plan.BurnUt);
            Vector3d x = s.Position;
            Vector3d v = s.Velocity + s.Prograde * plan.Prograde + s.Normal * plan.Normal + s.RadialOut * plan.Radial;
            mass /= Math.Exp(plan.DeorbitDeltaV / (Isp * G0));
            var guide = new LandingGuide(body, Target, Ground, 0, 0, 1000, 20, Terrain.Level(Ground), SafeSlope.Default, null);
            var flight = new Flight();
            double ut = plan.BurnUt;
            Vector3d forward = (x * -1).Normalized;
            while (ut < plan.BurnUt + 7_200)
            {
                if (x.Magnitude - body.Radius <= Ground)
                {
                    flight.Speed = body.AirVelocity(x, v).Magnitude;
                    flight.Distance = (x.Normalized * (body.Radius + Ground) - body.Surface(Target.Latitude, Target.Longitude, Ground, ut)).Magnitude;
                    return flight;
                }
                LandingCommand c = guide.Step(new LandingInput(ut, x, v, mass, Thrust, forward, Ground, false, false));
                Assert.Equal(LandingStatus.Running, c.Status);
                if (guide.Phase == LandingPhase.Coast && double.IsNaN(flight.CoastUt))
                {
                    flight.CoastUt = ut;
                    flight.ForetoldBrakeUt = guide.BrakeStartUt!.Value;
                    if (warp && flight.ForetoldBrakeUt - Lead > ut)
                    {
                        flight.WarpedTo = flight.ForetoldBrakeUt - Lead;
                        flight.Warped = flight.WarpedTo - ut;
                        StateVector on = Kepler.Propagate(body.Mu, new StateVector(x, v), flight.Warped);
                        (x, v, ut) = (on.Position, on.Velocity, flight.WarpedTo);
                        continue;
                    }
                }
                if (guide.Phase == LandingPhase.Brake && double.IsNaN(flight.BrakeUt))
                {
                    flight.BrakeUt = ut;
                }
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
