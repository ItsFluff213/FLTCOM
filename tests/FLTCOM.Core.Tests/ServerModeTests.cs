using System.Collections.Generic;
using FLTCOM.Core.Execution;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Scheduling;
using Xunit;

namespace FLTCOM.Core.Tests
{
    /// <summary>On a multiplayer server FLTCOM flies only the ship the player flies.</summary>
    public class ServerModeTests
    {
        private const string Ship = "ship";

        private static ActiveView OnServer(GameScene scene, string? active) =>
            new ActiveView(scene, active, ActiveVesselCondition.StableOrbit, false, shared: true);

        private static MissionRunner Approved(double startUt = 1000)
        {
            var runner = new MissionRunner();
            var burn = new PlannedBurn(Ship, "circularize", startUt + 10, startUt, 20, 50, 0, 0);
            runner.AddBriefed("op-1", "Quiet Heron", OrbitChange.Circularize(), new Briefing("Op", "circularize", new[] { burn }, 50, 500, 450, new List<BriefedStage>(), new List<Contingency>()));
            Assert.Null(runner.Approve("op-1", "Quiet Heron", uplink: true));
            return runner;
        }

        private static MissionRunner ApprovedGroup()
        {
            var runner = new MissionRunner();
            var burns = new[]
            {
                new PlannedBurn("a", "phase a", 10_010, 10_000, 20, 10, 0, 0),
                new PlannedBurn("b", "phase b", 20_010, 20_000, 20, 10, 0, 0),
            };
            runner.AddBriefed("op-1", "Even Ring", OrbitChange.Spread(700_000), new Briefing("Op", "spread", burns, 40, 500, 0.9, new List<BriefedStage>(), new List<Contingency>()));
            Assert.Null(runner.Approve("op-1", "Even Ring", uplink: true));
            return runner;
        }

        [Theory]
        [InlineData(GameScene.Flight, "station")]
        [InlineData(GameScene.SpaceCenter, null)]
        public void ASwitchIsAskedAndHappensOnlyAfterYes(GameScene scene, string? active)
        {
            MissionRunner runner = Approved();
            ActiveView view = OnServer(scene, active);

            Assert.Equal(RunnerActionKind.Idle, runner.Next(0, view).Kind);
            Prompt prompt = Assert.Single(runner.Prompts);
            Assert.Equal(PromptKind.Switch, prompt.Kind);
            Assert.Contains("on a server", prompt.Text);

            runner.Answer(prompt.Id, accept: true);
            Assert.Equal(RunnerActionKind.Switch, runner.Next(1, view).Kind);
        }

        [Fact]
        public void TheShipYouFlyIsFlownAsAlone()
        {
            MissionRunner runner = Approved(startUt: 1000);
            ActiveView view = OnServer(GameScene.Flight, Ship);

            Assert.Equal(RunnerActionKind.Fly, runner.Next(1000, view).Kind);
            Assert.Equal(StepState.Executing, runner.Find("op-1")!.State);
        }

        [Fact]
        public void AGroupHoldsInsteadOfBurningInTheBackground()
        {
            MissionRunner runner = ApprovedGroup();

            Assert.Equal(RunnerActionKind.Idle, runner.Next(10_000, OnServer(GameScene.Flight, "station")).Kind);

            Assert.Equal(StepState.Hold, runner.Find("op-1")!.State);
            Assert.Contains("on a server", runner.NoteOf("op-1"));
            Assert.Empty(runner.Prompts);
        }

        [Fact]
        public void ABackgroundBurnUnderWayHoldsWhenAServerConnects()
        {
            MissionRunner runner = ApprovedGroup();
            var alone = new ActiveView(GameScene.Flight, "station", ActiveVesselCondition.StableOrbit, false);
            Assert.Equal(RunnerActionKind.Background, runner.Next(10_000, alone).Kind);
            Assert.Equal(StepState.Executing, runner.Find("op-1")!.State);

            Assert.Equal(RunnerActionKind.Idle, runner.Next(10_001, OnServer(GameScene.Flight, "station")).Kind);

            Assert.Equal(StepState.Hold, runner.Find("op-1")!.State);
        }
    }
}
