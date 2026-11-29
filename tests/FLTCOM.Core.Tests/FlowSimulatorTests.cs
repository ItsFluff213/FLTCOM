using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Propulsion;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class FlowSimulatorTests
    {
        private const int AllVessel = 1;
        private const int StagePriority = 3;
        private static readonly FlowResource[] None = new FlowResource[0];

        private static FlowResource[] Fuel(double units) =>
            new[] { new FlowResource("LiquidFuel", units, units, 0.005), new FlowResource("Oxidizer", units * 1.222, units * 1.222, 0.005) };

        private static FlowEngine Engine(double thrust, double isp) =>
            new FlowEngine(thrust, 0, isp, 9.80665, false, new[] { new FlowPropellant("LiquidFuel", 0.9, false, StagePriority), new FlowPropellant("Oxidizer", 1.1, false, StagePriority) });

        [Fact]
        public void OneEngineOnOneTankMatchesTheRocketEquation()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var tank = new FlowPart(2, "tank", -1, 0.5, Fuel(200));
            var engine = new FlowPart(3, "engine", 0, 1.0, None) { Engine = Engine(200, 340) };
            pod.Links.Add(2); tank.Links.AddRange(new uint[] { 1, 3 }); engine.Links.Add(2);
            tank.CrossFeed.AddRange(new uint[] { 1, 2, 3 }); engine.CrossFeed.AddRange(new uint[] { 1, 2, 3 }); pod.CrossFeed.AddRange(new uint[] { 1, 2, 3 });

            IReadOnlyList<StageDeltaV> stages = FlowSimulator.Estimate(new FlowVessel(1, new[] { pod, tank, engine }));

            double fuelMass = 200 * 0.005 + 200 * 1.222 * 0.005;
            double start = 1.0 + 0.5 + 1.0 + fuelMass;
            double expected = 340 * 9.80665 * Math.Log(start / (start - fuelMass));
            StageDeltaV stage = Assert.Single(stages);
            Assert.Equal(0, stage.Stage);
            Assert.Equal(expected, stage.DeltaV, 0);
        }

        [Fact]
        public void ASpentStageIsDroppedBeforeTheNextOneBurns()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var upperTank = new FlowPart(2, "upper", -1, 0.5, Fuel(100));
            var upperEngine = new FlowPart(3, "upper-engine", 0, 0.5, None) { Engine = Engine(60, 345) };
            var decoupler = new FlowPart(4, "decoupler", 0, 0.2, None) { IsDecoupler = true, DecouplesId = 5 };
            var lowerTank = new FlowPart(5, "lower", 1, 1.0, Fuel(400));
            var lowerEngine = new FlowPart(6, "lower-engine", 1, 1.5, None) { Engine = Engine(200, 320) };
            Chain(pod, upperTank, upperEngine, decoupler, lowerTank, lowerEngine);
            foreach (FlowPart p in new[] { pod, upperTank, upperEngine, decoupler }) { p.CrossFeed.RemoveAll(id => id >= 5); }
            foreach (FlowPart p in new[] { lowerTank, lowerEngine }) { p.CrossFeed.RemoveAll(id => id <= 4); }

            IReadOnlyList<StageDeltaV> stages = FlowSimulator.Estimate(new FlowVessel(2, new[] { pod, upperTank, upperEngine, decoupler, lowerTank, lowerEngine }));
            Assert.Equal(new[] { 1, 0 }, stages.Select(s => s.Stage).ToArray());
            Assert.All(stages, s => Assert.True(s.DeltaV > 500));
            Assert.True(stages[0].StartMass > stages[1].StartMass);
        }

        [Fact]
        public void AStackDecouplerFacingUpDropsItselfAndTheStageBelow()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var upperTank = new FlowPart(2, "upper", -1, 0.5, Fuel(100));
            var upperEngine = new FlowPart(3, "upper-engine", 0, 0.5, None) { Engine = Engine(60, 345) };
            var decoupler = new FlowPart(4, "decoupler", 0, 0.2, None) { IsDecoupler = true, DecouplesId = 3 };
            var lowerTank = new FlowPart(5, "lower", 1, 1.0, Fuel(400));
            var lowerEngine = new FlowPart(6, "lower-engine", 1, 1.5, None) { Engine = Engine(200, 320) };
            Chain(pod, upperTank, upperEngine, decoupler, lowerTank, lowerEngine);
            foreach (FlowPart p in new[] { pod, upperTank, upperEngine }) { p.CrossFeed.RemoveAll(id => id >= 4); }
            foreach (FlowPart p in new[] { decoupler, lowerTank, lowerEngine }) { p.CrossFeed.RemoveAll(id => id <= 3); }

            IReadOnlyList<StageDeltaV> stages = FlowSimulator.Estimate(new FlowVessel(2, new[] { pod, upperTank, upperEngine, decoupler, lowerTank, lowerEngine }));

            double upper = 1.0 + 0.5 + 0.5 + 100 * 2.222 * 0.005;
            Assert.Equal(new[] { 1, 0 }, stages.Select(s => s.Stage).ToArray());
            Assert.Equal(upper, stages[1].StartMass, 3);
        }

        [Fact]
        public void SpentRadialBoostersAreDroppedWithTheirDecouplers()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var tank = new FlowPart(2, "tank", -1, 0.5, Fuel(200));
            var engine = new FlowPart(3, "engine", 1, 1.0, None) { Engine = Engine(200, 320) };
            var radial = new FlowPart(4, "radial-decoupler", 1, 0.05, None) { IsDecoupler = true, DecouplesId = 2 };
            var booster = new FlowPart(5, "booster", 2, 1.5, Fuel(100)) { Engine = Engine(250, 250) };
            pod.Links.Add(2); tank.Links.AddRange(new uint[] { 1, 3, 4 }); engine.Links.Add(2); radial.Links.AddRange(new uint[] { 2, 5 }); booster.Links.Add(4);
            foreach (FlowPart p in new[] { pod, tank, engine }) { p.CrossFeed.AddRange(new uint[] { 1, 2, 3 }); }
            radial.CrossFeed.Add(4);
            booster.CrossFeed.Add(5);

            IReadOnlyList<StageDeltaV> stages = FlowSimulator.Estimate(new FlowVessel(3, new[] { pod, tank, engine, radial, booster }));

            double core = 1.0 + 0.5 + 1.0 + 200 * 2.222 * 0.005;
            Assert.Equal(new[] { 2, 1 }, stages.Select(s => s.Stage).ToArray());
            Assert.Equal(core, stages[1].StartMass, 3);
        }

        private static void Chain(params FlowPart[] parts)
        {
            for (int i = 0; i < parts.Length; i++)
            {
                if (i > 0) { parts[i].Links.Add(parts[i - 1].Id); }
                if (i < parts.Length - 1) { parts[i].Links.Add(parts[i + 1].Id); }
                parts[i].CrossFeed.AddRange(parts.Select(p => p.Id));
            }
        }

        [Fact]
        public void CrossfeedLetsAnEngineDrainATankItIsNotAttachedTo()
        {
            var core = new FlowPart(1, "core", -1, 2.0, Fuel(50)) { IsRoot = true };
            var engine = new FlowPart(2, "engine", 0, 1.0, None) { Engine = Engine(200, 340) };
            var booster = new FlowPart(3, "booster-tank", 0, 0.5, Fuel(300));
            core.Links.AddRange(new uint[] { 2, 3 }); engine.Links.Add(1); booster.Links.Add(1);
            engine.CrossFeed.AddRange(new uint[] { 1, 2 });
            var isolated = FlowSimulator.Estimate(new FlowVessel(1, new[] { core, engine, booster })).Sum(s => s.DeltaV);

            engine.CrossFeed.Add(3);
            var fed = FlowSimulator.Estimate(new FlowVessel(1, new[] { core, engine, booster })).Sum(s => s.DeltaV);

            Assert.True(fed > isolated * 1.5, $"{fed} vs {isolated}");
        }

        private static FlowPart[] OneEngine(FlowEngine engine)
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var tank = new FlowPart(2, "tank", -1, 0.5, Fuel(200));
            var part = new FlowPart(3, "engine", 0, 1.0, None) { Engine = engine };
            pod.Links.Add(2); tank.Links.AddRange(new uint[] { 1, 3 }); part.Links.Add(2);
            foreach (FlowPart p in new[] { pod, tank, part }) { p.CrossFeed.AddRange(new uint[] { 1, 2, 3 }); }
            return new[] { pod, tank, part };
        }

        private static FlowEngine Limited(double thrust, double isp, double limit, bool fires = true, double ispAtBody = 0) =>
            new FlowEngine(thrust, 0, isp, 9.80665, false, new[] { new FlowPropellant("LiquidFuel", 0.9, false, StagePriority), new FlowPropellant("Oxidizer", 1.1, false, StagePriority) }, limit, fires, ispAtBody);

        [Fact]
        public void AThrustLimiterCutsTheThrustAndStretchesTheBurnButKeepsTheDeltaV()
        {
            StageDeltaV full = Assert.Single(FlowSimulator.Estimate(new FlowVessel(0, OneEngine(Limited(200, 340, 1)))));
            StageDeltaV half = Assert.Single(FlowSimulator.Estimate(new FlowVessel(0, OneEngine(Limited(200, 340, 0.5)))));

            Assert.Equal(100, half.Thrust, 3);
            Assert.Equal(2 * full.BurnTime, half.BurnTime, 1);
            Assert.Equal(full.DeltaV, half.DeltaV, 0);
        }

        [Fact]
        public void AnEngineShutDownAddsNoThrustAndDrawsNoFuel()
        {
            FlowPart[] parts = OneEngine(Limited(200, 340, 1));
            var second = new FlowPart(4, "shut-engine", 0, 1.0, None) { Engine = Limited(500, 300, 1, fires: false) };
            second.Links.Add(2); parts[1].Links.Add(4);
            foreach (FlowPart p in parts) { p.CrossFeed.Add(4); }
            second.CrossFeed.AddRange(new uint[] { 1, 2, 3, 4 });

            StageDeltaV stage = Assert.Single(FlowSimulator.Estimate(new FlowVessel(0, parts.Concat(new[] { second }).ToArray())));

            Assert.Equal(200, stage.Thrust, 3);
        }

        [Fact]
        public void TheIspWhereItBurnsSetsTheThrustAndTheDeltaV()
        {
            StageDeltaV vacuum = Assert.Single(FlowSimulator.Estimate(new FlowVessel(0, OneEngine(Limited(200, 340, 1)))));
            StageDeltaV air = Assert.Single(FlowSimulator.Estimate(new FlowVessel(0, OneEngine(Limited(200, 340, 1, ispAtBody: 170)))));

            Assert.Equal(100, air.Thrust, 3);
            Assert.Equal(vacuum.DeltaV / 2, air.DeltaV, 0);
        }

        [Fact]
        public void BoostersRunningDryBeforeTheCoreAreASegmentOfTheirOwn()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, None) { IsRoot = true };
            var tank = new FlowPart(2, "tank", -1, 0.5, Fuel(400));
            var engine = new FlowPart(3, "engine", 1, 1.0, None) { Engine = Engine(60, 340) };
            var radial = new FlowPart(4, "radial-decoupler", 1, 0.05, None) { IsDecoupler = true, DecouplesId = 5 };
            var booster = new FlowPart(5, "booster", 1, 0.5, Fuel(60)) { Engine = Engine(200, 300) };
            pod.Links.Add(2); tank.Links.AddRange(new uint[] { 1, 3, 4 }); engine.Links.Add(2); radial.Links.AddRange(new uint[] { 2, 5 }); booster.Links.Add(4);
            foreach (FlowPart p in new[] { pod, tank, engine }) { p.CrossFeed.AddRange(new uint[] { 1, 2, 3 }); }
            radial.CrossFeed.Add(4);
            booster.CrossFeed.Add(5);
            var vessel = new FlowVessel(1, new[] { pod, tank, engine, radial, booster });

            IReadOnlyList<StageDeltaV> segments = FlowSimulator.Segments(vessel);

            Assert.Equal(new[] { 260.0, 60.0 }, segments.Select(s => Math.Round(s.Thrust)).ToArray());
            Assert.Equal(FlowSimulator.Estimate(vessel).Sum(s => s.DeltaV), segments.Sum(s => s.DeltaV), 3);
        }

        [Fact]
        public void AVesselWithoutEnginesHasNoStages()
        {
            var pod = new FlowPart(1, "pod", -1, 1.0, Fuel(10)) { IsRoot = true };
            Assert.Empty(FlowSimulator.Estimate(new FlowVessel(0, new[] { pod })));
        }
    }
}
