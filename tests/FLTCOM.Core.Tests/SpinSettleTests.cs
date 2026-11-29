using System;
using FLTCOM.Core.Landing;
using FLTCOM.Core.TwoBody;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class SpinSettleTests
    {
        [Fact]
        public void ASwingHoldsStillUntilItStaysCalmForASecond()
        {
            var settle = new SpinSettle();
            Assert.False(settle.Step(0, 10, 5000));
            Assert.True(settle.Step(0.1, 30, 5000));
            Assert.True(settle.Step(0.5, 12, 5000));
            Assert.True(settle.Step(1.0, 3, 5000));
            Assert.True(settle.Step(1.5, 3, 5000));
            Assert.False(settle.Step(2.0, 3, 5000));
        }

        [Fact]
        public void ACalmBrokenByAnotherSwingStartsOver()
        {
            var settle = new SpinSettle();
            settle.Step(0, 30, 5000);
            settle.Step(0.5, 2, 5000);
            settle.Step(1.0, 8, 5000);
            Assert.True(settle.Step(1.6, 2, 5000));
            Assert.True(settle.Step(2.5, 2, 5000));
            Assert.False(settle.Step(2.6, 2, 5000));
        }

        [Fact]
        public void NearTheGroundTheLanderKeepsFlying()
        {
            var settle = new SpinSettle();
            Assert.False(settle.Step(0, 40, 200));
            Assert.True(settle.Step(0.1, 40, 400));
            Assert.False(settle.Step(0.2, 40, 250));
        }

        [Fact]
        public void TheCommandNeverRunsFarAheadOfThePointing()
        {
            var pointing = new Vector3d(1, 0, 0);
            var command = new Vector3d(0, 1, 0);
            Vector3d leashed = AttitudeSlew.Leash(command, pointing);
            double lead = Math.Acos(Vector3d.Dot(leashed, pointing));
            Assert.Equal(AttitudeSlew.MaxLead, lead, 6);
            Assert.True(Vector3d.Dot(leashed, command) > 0);

            var near = new Vector3d(1, 0.05, 0);
            Assert.Equal(1, Vector3d.Dot(AttitudeSlew.Leash(near, pointing), near.Normalized), 9);
        }

        [Theory]
        [InlineData(0.15, 0, 0)]
        [InlineData(0, -0.15, 0)]
        [InlineData(0, 0, 0.15)]
        public void AFastTurnOnAnyAxisIsLeftToStockSasToBrake(double x, double y, double z)
        {
            Assert.True(AttitudeSlew.SasBraking(x, y, z));
        }

        [Fact]
        public void ASlowTurnStillTakesNewDirections()
        {
            Assert.False(AttitudeSlew.SasBraking(0.05, -0.05, 0.05));
        }

        [Fact]
        public void FollowingTheCommandNeverTurnsFastEnoughForStockSasToStartBraking()
        {
            var nose = new Vector3d(1, 0, 0);
            var goal = new Vector3d(-1, 0.2, 0);
            const double tick = 0.02;
            for (int i = 0; i < 3_000; i++)
            {
                Vector3d next = AttitudeSlew.Leash(AttitudeSlew.Toward(nose, goal, tick), nose);
                double rate = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(nose, next)))) / tick;
                Assert.False(AttitudeSlew.SasBraking(rate, 0, 0), $"the command asked for {rate:0.000} rad/s");
                nose = next;
            }
            Assert.True(Vector3d.Dot(nose, goal.Normalized) > 0.9999);
        }
    }
}
