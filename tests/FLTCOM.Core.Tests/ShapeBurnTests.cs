using System;
using System.Collections.Generic;
using FLTCOM.Core.Execution;
using FLTCOM.Core.Missions;
using FLTCOM.Core.TwoBody;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class ShapeBurnTests
    {
        private const double Mu = 3.5316e12;
        private const double Radius = 600_000;

        private static OrbitElements Ellipse(double pe, double ap) => OrbitElements.FromApsides(Mu, Radius + pe, Radius + ap, 0, 0);

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        [InlineData(2.5)]
        [InlineData(4.0)]
        public void OnThePlannedOrbitNothingIsLeftToGain(double trueAnomaly)
        {
            OrbitElements target = Ellipse(75_000, 120_000);
            StateVector on = target.StateAtTrueAnomaly(trueAnomaly);

            Vector3d gain = ShapeBurn.VelocityToGain(Mu, target.PeriapsisRadius, target.ApoapsisRadius, on);

            Assert.True(gain.Magnitude < 1e-6, gain.Magnitude.ToString("0.000000"));
        }

        [Fact]
        public void BelowACircularTargetTheVesselIsAskedToLevelOffAtTheTargetAngularMomentum()
        {
            double r = Radius + 73_000;
            double target = Radius + 75_000;
            var climbing = new StateVector(new Vector3d(r, 0, 0), new Vector3d(120, 1_500, 0));

            Vector3d wanted = climbing.Velocity + ShapeBurn.VelocityToGain(Mu, target, target, climbing);

            Assert.Equal(0, wanted.X, 6);
            Assert.Equal(Math.Sqrt(Mu * target) / r, wanted.Y, 6);
            Assert.Equal(0, wanted.Z, 6);
        }

        [Fact]
        public void BetweenTheApsidesTheRadialSpeedKeepsItsSign()
        {
            OrbitElements target = Ellipse(75_000, 120_000);
            StateVector rising = target.StateAtTrueAnomaly(1.0);
            StateVector falling = target.StateAtTrueAnomaly(-1.0);
            var risingSlow = new StateVector(rising.Position, rising.Velocity * 0.98);
            var fallingSlow = new StateVector(falling.Position, falling.Velocity * 0.98);

            Vector3d up = ShapeBurn.VelocityToGain(Mu, target.PeriapsisRadius, target.ApoapsisRadius, risingSlow) + risingSlow.Velocity;
            Vector3d down = ShapeBurn.VelocityToGain(Mu, target.PeriapsisRadius, target.ApoapsisRadius, fallingSlow) + fallingSlow.Velocity;

            Assert.True((up - rising.Velocity).Magnitude < 1e-6);
            Assert.True((down - falling.Velocity).Magnitude < 1e-6);
        }

        [Fact]
        public void TheGainStaysInTheVesselsPlane()
        {
            var tilted = new StateVector(new Vector3d(Radius + 74_000, 0, 0), new Vector3d(30, 1_800, 300));

            Vector3d gain = ShapeBurn.VelocityToGain(Mu, Radius + 75_000, Radius + 75_000, tilted);

            Vector3d normal = Vector3d.Cross(tilted.Position, tilted.Velocity).Normalized;
            Assert.Equal(0, Vector3d.Dot(gain, normal), 6);
        }

        [Fact]
        public void ALaunchBurnFliesToTheOrbitThePlanExpects()
        {
            OrbitElements after = Ellipse(75_000, 80_000);
            var burn = new PlannedBurn("v", "periapsis to 75 km", 100, 80, 40, 1_000, 0, 0, expected: after);

            Assert.Equal((after.PeriapsisRadius, after.ApoapsisRadius), ShapeBurn.Target(burn));
        }

        [Fact]
        public void AReloadedBurnFallsBackToTheSavedFinalOrbit()
        {
            OrbitElements after = Ellipse(75_000, 75_000);
            var burn = new PlannedBurn("v", "periapsis to 75 km", 100, 80, 40, 1_000, 0, 0, orbitAfter: after);

            Assert.Equal((after.PeriapsisRadius, after.ApoapsisRadius), ShapeBurn.Target(burn));
        }

        public static IEnumerable<object[]> NodeBurns() => new[]
        {
            new object[] { new PlannedBurn("v", "plane change", 100, 80, 40, 10, 300, 0, expected: Ellipse(75_000, 75_000)) },
            new object[] { new PlannedBurn("v", "to Mun", 100, 80, 40, 860, 0, 0, body: "Mun", expected: Ellipse(75_000, 75_000)) },
            new object[] { new PlannedBurn("v", "unknown", 100, 80, 40, 100, 0, 0) },
        };

        [Theory]
        [MemberData(nameof(NodeBurns))]
        public void BurnsThatTurnThePlaneLeaveTheBodyOrHaveNoPlannedOrbitFlyTheirNode(PlannedBurn burn)
        {
            Assert.Null(ShapeBurn.Target(burn));
        }
    }
}
