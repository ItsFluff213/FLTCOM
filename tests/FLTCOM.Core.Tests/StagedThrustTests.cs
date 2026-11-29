using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using Xunit;
using Xunit.Abstractions;

namespace FLTCOM.Core.Tests
{
    /// <summary>The stop a stack of stages makes, against a step-by-step burn of the same stages.</summary>
    public class StagedThrustTests
    {
        private const double G0 = 9.80665;
        private const double MunGravity = 1.63;

        private readonly ITestOutputHelper _out;

        public StagedThrustTests(ITestOutputHelper output)
        {
            _out = output;
        }

        private static ThrustStage Stage(int stage, double kN, double startT, double endT, double isp) =>
            new ThrustStage(stage, kN * 1000, startT * 1000, endT * 1000, isp * G0);

        /// <summary>The 18:47 lander's descent stages.</summary>
        private static IReadOnlyList<ThrustStage> MoonGoon => new[] { Stage(3, 215, 7.597, 6.760, 320), Stage(2, 60, 4.474, 2.477, 345) };

        /// <summary>
        /// Burns the stages straight against the fall one after another, nothing pushing for the staging pause between
        /// two, and the last stage's thrust at its dry mass past its fuel: metres and seconds until the speed is gone.
        /// </summary>
        private static (double Distance, double Time) Integrate(IReadOnlyList<ThrustStage> stages, double speed, double g)
        {
            const double dt = 1e-3;
            double v = speed, x = 0, t = 0;
            for (int i = 0; ; i++)
            {
                ThrustStage s = stages[Math.Min(i, stages.Count - 1)];
                bool past = i >= stages.Count;
                if (i > 0 && !past)
                {
                    double pause = StagedThrust.StagingPause * Math.Max(1, stages[i - 1].Stage - s.Stage);
                    for (double p = 0; p < pause; p += dt)
                    {
                        v += g * dt;
                        x += v * dt;
                        t += dt;
                    }
                }
                double m = past ? s.EndMass : s.StartMass;
                while (v > 0 && (past || m > s.EndMass))
                {
                    double a = s.Thrust / m - g;
                    double before = v;
                    v -= a * dt;
                    x += (before + Math.Max(0, v)) / 2 * dt;
                    t += dt;
                    if (!past)
                    {
                        m -= s.MassFlow * dt;
                    }
                }
                if (v <= 0)
                {
                    return (x, t);
                }
            }
        }

        [Theory]
        [InlineData(150)]
        [InlineData(300)]
        [InlineData(500)]
        [InlineData(870)]
        public void TheStopMatchesTheStagesBurnedOneAfterAnother(double speed)
        {
            StagedThrust thrust = StagedThrust.Of(MoonGoon);

            double distance = thrust.StopDistance(speed, MunGravity);
            double time = thrust.StopTime(speed, MunGravity);
            (double x, double t) = Integrate(MoonGoon, speed, MunGravity);

            _out.WriteLine($"{speed} m/s: {distance:0} m in {time:0.0} s, step by step {x:0} m in {t:0.0} s; {thrust.Describe(speed, MunGravity)}");
            Assert.Equal(x, distance, x * 0.002 + 1);
            Assert.Equal(t, time, 0.05);
        }

        [Fact]
        public void AStopTheFuelCannotFinishIsFinishedOnTheLastStageDry()
        {
            var weak = new[] { Stage(3, 215, 7.597, 7.3, 320), Stage(2, 20, 4.474, 4.2, 345) };
            StagedThrust thrust = StagedThrust.Of(weak);
            const double speed = 600;

            Assert.True(thrust.Capacity(MunGravity) < speed);
            (double x, double t) = Integrate(weak, speed, MunGravity);
            Assert.Equal(x, thrust.StopDistance(speed, MunGravity), x * 0.002 + 1);
            Assert.Contains("cannot stop from 600 m/s", thrust.Describe(speed, MunGravity));
        }

        [Fact]
        public void ALastStageThatCannotOutpushGravityNeverStops()
        {
            StagedThrust thrust = StagedThrust.Of(new[] { Stage(2, 5, 4.0, 3.5, 345) });

            Assert.True(double.IsPositiveInfinity(thrust.StopDistance(100, MunGravity)));
            Assert.True(thrust.MaxSpeed(10_000, MunGravity) < 1e-3);
        }

        [Theory]
        [InlineData(500)]
        [InlineData(5_000)]
        [InlineData(20_000)]
        public void OneUnchangingThrustIsTheOldSquareRootRule(double height)
        {
            const double mass = 5_000, force = 30_000;
            double expected = Math.Sqrt(2 * (force / mass - MunGravity) * height);

            Assert.Equal(expected, StagedThrust.Constant(mass, force).MaxSpeed(height, MunGravity), expected * 1e-6);
        }

        [Theory]
        [InlineData(1_000)]
        [InlineData(6_000)]
        [InlineData(30_000)]
        public void TheSpeedAllowedAtAHeightStopsInThatHeight(double height)
        {
            StagedThrust thrust = StagedThrust.Of(MoonGoon);

            double speed = thrust.MaxSpeed(height, MunGravity);

            Assert.Equal(height, thrust.StopDistance(speed, MunGravity), height * 1e-4);
        }

        [Theory]
        [InlineData(6_000)]
        [InlineData(30_000)]
        public void AStopTheFirstStageCannotFinishAllowsLessSpeedThanTheFirstStageAlone(double height)
        {
            double staged = StagedThrust.Of(MoonGoon).MaxSpeed(height, MunGravity);
            double first = StagedThrust.Constant(7_597, 215_000).MaxSpeed(height, MunGravity);

            _out.WriteLine($"{height} m: {staged:0} m/s on the stages, {first:0} m/s on the first stage alone");
            Assert.True(staged < first, "planned on the first stage alone it would brake later");
        }

        [Theory]
        [InlineData(0.05)]
        [InlineData(0.3)]
        [InlineData(0.7)]
        public void AStopAcrossTheGroundMayStartFasterThanStraightDownAndStillStopsAboveIt(double sinDown)
        {
            // A 25 kN stage after a short strong one, 18 km up: straight down it would brake from orbit at once.
            var stages = new[] { Stage(3, 215, 6.0, 5.6, 320), Stage(2, 25, 3.5, 1.8, 345) };
            StagedThrust thrust = StagedThrust.Of(stages);
            const double height = 18_000;

            double down = thrust.MaxSpeed(height, MunGravity);
            double across = thrust.MaxSpeed(height, MunGravity, sinDown);
            double drop = Fall(stages, across, sinDown, MunGravity);

            _out.WriteLine($"sin {sinDown}: {across:0} m/s across vs {down:0} m/s straight down; the stop flown against the motion drops {drop:0} m");
            Assert.True(across >= down);
            Assert.True(drop < height, $"dropped {drop:0} m of {height} m");
            Assert.Equal(down, thrust.MaxSpeed(height, MunGravity, 1), 6);
        }

        /// <summary>The height a full-thrust stop against the motion loses, the stages burned in turn: a step-by-step 2D flight.</summary>
        private static double Fall(IReadOnlyList<ThrustStage> stages, double speed, double sinDown, double g)
        {
            const double dt = 1e-3;
            double vx = speed * Math.Sqrt(1 - sinDown * sinDown), vz = -speed * sinDown, z = 0, t = 0, low = 0;
            for (int i = 0; i < stages.Count; i++)
            {
                ThrustStage s = stages[i];
                if (i > 0)
                {
                    for (double p = 0; p < StagedThrust.StagingPause; p += dt)
                    {
                        vz -= g * dt;
                        z += vz * dt;
                    }
                }
                for (double m = s.StartMass; m > s.EndMass; m -= s.MassFlow * dt)
                {
                    double v = Math.Sqrt(vx * vx + vz * vz);
                    if (v < 0.05 || (vx <= 0 && vz >= 0))
                    {
                        return -Math.Min(low, z);
                    }
                    double a = s.Thrust / m;
                    vx -= a * vx / v * dt;
                    vz += (-a * vz / v - g) * dt;
                    z += vz * dt;
                    low = Math.Min(low, z);
                    t += dt;
                }
            }
            return double.PositiveInfinity;
        }

        [Fact]
        public void TheStackAfterSpendingTheFirstStageStartsWithTheSecond()
        {
            StagedThrust thrust = StagedThrust.Of(MoonGoon);
            double first = MoonGoon[0].DeltaV;

            StagedThrust after = thrust.After(first + 1);

            Assert.Equal(new[] { 2 }, after.Stages.Select(s => s.Stage).ToArray());
            Assert.Equal(thrust.DeltaV - first - 1, after.DeltaV, 3);
            Assert.Equal(60_000 / 4_474.0, after.Burning.Accel, 2);
        }

        [Fact]
        public void TheLiveVesselLinesUpWithThePlan()
        {
            // Mid-burn on stage 3 at 7.2 t: the rest of stage 3 from 7.2 t, then stage 2.
            StagedThrust burning = StagedThrust.Live(MoonGoon, 7_200, 215_000);
            Assert.Equal(0, burning.Pause);
            Assert.Equal(215_000 / 7_200.0, burning.Accel, 6);
            Assert.Equal(new[] { 3, 2 }, burning.Stages.Select(s => s.Stage).ToArray());

            // Stage 3 dry and still attached, nothing burning: a pause, then stage 2.
            StagedThrust staging = StagedThrust.Live(MoonGoon, 6_760, 0);
            Assert.Equal(StagedThrust.StagingPause, staging.Pause);
            Assert.Equal(new[] { 2 }, staging.Stages.Select(s => s.Stage).ToArray());

            // Without a plan, the thrust it has now.
            StagedThrust unknown = StagedThrust.Live(null, 7_000, 215_000);
            Assert.True(unknown.Unlimited);
        }

        [Fact]
        public void EachStageIsDescribedWithItsThrustFuelBurnAndDeltaV()
        {
            string text = StagedThrust.Of(MoonGoon).Describe(870, MunGravity);

            _out.WriteLine(text);
            Assert.Contains("stage 3 215 kN, fuel 0.84 t, burns", text);
            Assert.Contains("stage 2 60 kN, fuel 2.00 t, burns", text);
            Assert.Contains("stop from 870 m/s takes", text);
        }
    }
}
