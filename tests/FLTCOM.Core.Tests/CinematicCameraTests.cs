using System;
using FLTCOM.Core.Cinematics;
using FLTCOM.Core.Execution;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class CinematicCameraTests
    {
        private const double Frame = 1.0 / 60;
        private const double Radius = 10;

        private static readonly CameraPose PlayerView = new CameraPose(30, 10, 50);

        private static CinematicInput At(double now, CinematicPhase activity, bool landed = false, bool viewReady = true, bool playerInput = false, CameraPose? current = null, double nose = 0, double travel = 0, double radius = Radius) =>
            new CinematicInput(now, activity, landed, viewReady, playerInput, current ?? PlayerView, nose, travel, radius);

        private static CinematicDirector Rolling(CinematicPhase activity, double now = 0, double nose = 0, double travel = 0)
        {
            var director = new CinematicDirector();
            director.Toggle();
            director.Tick(At(now, activity, nose: nose, travel: travel));
            return director;
        }

        /// <summary>Ticks at 60 Hz from <paramref name="from"/> up to and including <paramref name="to"/>, returning the last pose.</summary>
        private static CameraPose? Run(CinematicDirector director, double from, double to, Func<double, CinematicInput> input)
        {
            CameraPose? pose = null;
            int frames = (int)Math.Round((to - from) / Frame);
            for (int i = 0; i <= frames; i++)
            {
                pose = director.Tick(input(from + i * Frame));
            }
            return pose;
        }

        private static void Same(CameraPose expected, CameraPose? actual)
        {
            Assert.NotNull(actual);
            Assert.Equal(0, CinematicDirector.Wrap(expected.Heading - actual!.Value.Heading), 6);
            Assert.Equal(expected.Pitch, actual.Value.Pitch, 6);
            Assert.Equal(expected.Distance, actual.Value.Distance, 6);
        }

        [Fact]
        public void TheModeIsOffUntilToggledAndLeavesTheCameraAlone()
        {
            var director = new CinematicDirector();
            Assert.Equal(DirectorState.Off, director.State);
            Assert.Null(director.Tick(At(0, CinematicPhase.Burn)));
        }

        [Fact]
        public void TurningOnGlidesFromWhereThePlayerLeftTheCamera()
        {
            var director = new CinematicDirector();
            Assert.True(director.Toggle());

            Same(PlayerView, director.Tick(At(0, CinematicPhase.Coast)));
            Assert.Equal(DirectorState.Rolling, director.State);
            Assert.Equal("slow orbit", director.CurrentShot!.Name);

            Shot shot = director.CurrentShot;
            double t = CinematicDirector.StartEase;
            double k = t / shot.Hold;
            double smooth = k * k * (3 - 2 * k);
            var settled = new CameraPose(shot.Heading + shot.HeadingRate * t, shot.PitchFrom + (shot.PitchTo - shot.PitchFrom) * smooth, Radius * (shot.DistanceFrom + (shot.DistanceTo - shot.DistanceFrom) * smooth));
            Same(settled, director.Tick(At(t, CinematicPhase.Coast)));
        }

        [Fact]
        public void TogglingAgainHandsTheCameraBack()
        {
            CinematicDirector director = Rolling(CinematicPhase.Coast);
            Assert.False(director.Toggle());
            Assert.Null(director.Tick(At(1, CinematicPhase.Coast)));
        }

        [Fact]
        public void EachShotHoldsForItsTimeThenTheNextFollowsAndThePhaseLoops()
        {
            CinematicDirector director = Rolling(CinematicPhase.Burn);
            Shot[] burn = ShotBook.For(CinematicPhase.Burn);
            Assert.Same(burn[0], director.CurrentShot);

            Run(director, Frame, burn[0].Hold - Frame, t => At(t, CinematicPhase.Burn));
            Assert.Same(burn[0], director.CurrentShot);
            Run(director, burn[0].Hold, burn[0].Hold, t => At(t, CinematicPhase.Burn));
            Assert.Same(burn[1], director.CurrentShot);
            double second = burn[0].Hold + burn[1].Hold;
            Run(director, burn[0].Hold + Frame, second - Frame, t => At(t, CinematicPhase.Burn));
            Assert.Same(burn[1], director.CurrentShot);
            director.Tick(At(second + 1e-6, CinematicPhase.Burn));
            Assert.Same(burn[0], director.CurrentShot);
        }

        [Fact]
        public void IgnitionCutsToASideProfileOfTheThrustAxisOnceThePhaseSettles()
        {
            const double nose = 40;
            CinematicDirector director = Rolling(CinematicPhase.Coast, nose: nose, travel: nose);
            Run(director, Frame, 6 - Frame, t => At(t, CinematicPhase.Coast, nose: nose, travel: nose));

            Run(director, 6, 6 + CinematicDirector.PhaseSettle - Frame, t => At(t, CinematicPhase.Burn, nose: nose));
            Assert.Equal("slow orbit", director.CurrentShot!.Name);

            CameraPose? cut = director.Tick(At(6 + CinematicDirector.PhaseSettle + 1e-6, CinematicPhase.Burn, nose: nose));
            Shot side = ShotBook.For(CinematicPhase.Burn)[0];
            Assert.Equal("side profile", director.CurrentShot!.Name);
            Assert.Equal(0, side.Ease);
            Same(new CameraPose(nose + 90, side.PitchFrom, side.DistanceFrom * Radius), cut);
        }

        [Fact]
        public void APhaseThatFlickersForAFrameNeverRestartsTheShot()
        {
            CinematicDirector director = Rolling(CinematicPhase.Coast);
            Run(director, Frame, 5, t => At(t, CinematicPhase.Coast));
            Run(director, 5 + Frame, 5 + 0.5, t => At(t, CinematicPhase.Burn));
            Run(director, 5.5 + Frame, 8, t => At(t, CinematicPhase.Coast));
            Assert.Equal(CinematicPhase.Coast, director.Phase);
            Assert.Equal("slow orbit", director.CurrentShot!.Name);
        }

        [Fact]
        public void CameraInputHandsBackAtOnceAndTheModeResumesAfterEightQuietSeconds()
        {
            CinematicDirector director = Rolling(CinematicPhase.Burn);
            Run(director, Frame, 3, t => At(t, CinematicPhase.Burn));

            Assert.Null(director.Tick(At(3 + Frame, CinematicPhase.Burn, playerInput: true)));
            Assert.Equal(DirectorState.Paused, director.State);

            Assert.Null(Run(director, 3 + 2 * Frame, 9, t => At(t, CinematicPhase.Burn)));
            Assert.Null(director.Tick(At(9 + Frame, CinematicPhase.Burn, playerInput: true)));
            double quietFrom = 9 + 2 * Frame;
            Assert.Null(Run(director, quietFrom, quietFrom + CinematicDirector.ResumeQuiet - 2 * Frame, t => At(t, CinematicPhase.Burn)));
            Assert.Equal(DirectorState.Paused, director.State);

            var moved = new CameraPose(-120, 30, 80);
            Same(moved, director.Tick(At(quietFrom + CinematicDirector.ResumeQuiet, CinematicPhase.Burn, current: moved)));
            Assert.Equal(DirectorState.Rolling, director.State);
        }

        [Fact]
        public void MapViewOrIvaPausesUntilTheFlightViewHasBeenBackForEightSeconds()
        {
            CinematicDirector director = Rolling(CinematicPhase.Coast);
            Assert.Null(Run(director, Frame, 20, t => At(t, CinematicPhase.Coast, viewReady: false)));
            Assert.Equal(DirectorState.Paused, director.State);
            Assert.Null(Run(director, 20 + Frame, 20 + CinematicDirector.ResumeQuiet - 2 * Frame, t => At(t, CinematicPhase.Coast)));
            Assert.NotNull(director.Tick(At(20 + CinematicDirector.ResumeQuiet + 0.1, CinematicPhase.Coast)));
        }

        [Fact]
        public void TurnedOnInTheFlightViewItRollsAtOnceButTurnedOnInMapViewItWaitsLikeAnyPause()
        {
            var director = new CinematicDirector();
            director.Toggle();
            Assert.NotNull(director.Tick(At(0, CinematicPhase.Coast)));

            var inMap = new CinematicDirector();
            inMap.Toggle();
            Assert.Null(inMap.Tick(At(0, CinematicPhase.Coast, viewReady: false)));
            Assert.Null(inMap.Tick(At(1, CinematicPhase.Coast)));
            Assert.NotNull(inMap.Tick(At(1 + CinematicDirector.ResumeQuiet, CinematicPhase.Coast)));
        }

        [Fact]
        public void ALandingTurnsIntoTouchdownAndStaysThereAfterTheOperationEnds()
        {
            CinematicDirector director = Rolling(CinematicPhase.Descent);
            Run(director, Frame, 10, t => At(t, CinematicPhase.Descent));
            Run(director, 10 + Frame, 12, t => At(t, CinematicPhase.Descent, landed: true));
            Assert.Equal(CinematicPhase.Touchdown, director.Phase);
            Assert.Equal("pull-back orbit", director.CurrentShot!.Name);

            Run(director, 12 + Frame, 40, t => At(t, CinematicPhase.Idle, landed: true));
            Assert.Equal(CinematicPhase.Touchdown, director.Phase);

            Run(director, 40 + Frame, 42, t => At(t, CinematicPhase.Idle));
            Assert.Equal(CinematicPhase.Idle, director.Phase);
        }

        [Fact]
        public void AVesselOnThePadWaitingForNothingGetsTheIdleShotNotTouchdown()
        {
            CinematicDirector director = Rolling(CinematicPhase.Idle);
            Run(director, Frame, 5, t => At(t, CinematicPhase.Idle, landed: true));
            Assert.Equal(CinematicPhase.Idle, director.Phase);
        }

        [Fact]
        public void TheDescentTrailsBehindTheTravelDirectionWiderThanABurn()
        {
            const double travel = -70;
            CinematicDirector director = Rolling(CinematicPhase.Descent, nose: 110, travel: travel);
            Shot trailing = ShotBook.For(CinematicPhase.Descent)[0];
            CameraPose? pose = Run(director, Frame, CinematicDirector.StartEase, t => At(t, CinematicPhase.Descent, nose: 110, travel: travel));
            Assert.Equal(0, CinematicDirector.Wrap(pose!.Value.Heading - (travel + trailing.Heading)), 6);
            Assert.True(trailing.DistanceFrom > ShotBook.For(CinematicPhase.Burn)[0].DistanceFrom * 2);
        }

        [Fact]
        public void TheAscentOpensLookingUpAtTheRocket()
        {
            Shot opening = ShotBook.For(CinematicPhase.Ascent)[0];
            Assert.True(opening.PitchFrom < 0 && opening.PitchTo < 0);
        }

        [Fact]
        public void WithNoHeadingToAnchorOnTheShotStartsWhereTheCameraLooks()
        {
            var director = new CinematicDirector();
            director.Toggle();
            var start = At(0, CinematicPhase.Idle, nose: double.NaN, travel: double.NaN);
            director.Tick(start);
            CameraPose? pose = director.Tick(At(CinematicDirector.StartEase, CinematicPhase.Idle, nose: double.NaN, travel: double.NaN));
            Shot shot = director.CurrentShot!;
            Assert.Equal(0, CinematicDirector.Wrap(pose!.Value.Heading - (PlayerView.Heading + shot.HeadingRate * CinematicDirector.StartEase)), 6);
        }

        [Fact]
        public void StagingMidShotDoesNotJerkTheDistance()
        {
            CinematicDirector director = Rolling(CinematicPhase.Burn);
            CameraPose? before = Run(director, Frame, 4, t => At(t, CinematicPhase.Burn, radius: Radius));
            CameraPose? after = director.Tick(At(4 + Frame, CinematicPhase.Burn, radius: Radius / 3));
            Assert.Equal(before!.Value.Distance, after!.Value.Distance, 0);
        }

        [Fact]
        public void AWholeMissionMovesSmoothlyExceptAtDeliberateCuts()
        {
            CinematicDirector director = Rolling(CinematicPhase.Ascent);
            (double until, CinematicPhase activity, bool landed)[] script =
            {
                (60, CinematicPhase.Ascent, false),
                (100, CinematicPhase.Coast, false),
                (130, CinematicPhase.Burn, false),
                (200, CinematicPhase.Coast, false),
                (250, CinematicPhase.Descent, false),
                (255, CinematicPhase.Descent, true),
                (320, CinematicPhase.Idle, true),
            };
            CameraPose? last = null;
            int cuts = 0;
            Shot? shot = null;
            double now = 0;
            foreach ((double until, CinematicPhase activity, bool landed) in script)
            {
                for (; now < until; now += Frame)
                {
                    double heading = now * 0.5;
                    CameraPose? pose = director.Tick(At(now, activity, landed, current: last ?? PlayerView, nose: heading, travel: heading));
                    Assert.NotNull(pose);
                    bool cut = !ReferenceEquals(director.CurrentShot, shot) && director.CurrentShot!.Ease == 0;
                    shot = director.CurrentShot;
                    if (last != null && !cut)
                    {
                        Assert.True(Math.Abs(CinematicDirector.Wrap(pose!.Value.Heading - last.Value.Heading)) < 3, "heading jumped at " + now);
                        Assert.True(Math.Abs(pose.Value.Pitch - last.Value.Pitch) < 1, "pitch jumped at " + now);
                        Assert.True(Math.Abs(pose.Value.Distance - last.Value.Distance) < 0.02 * Math.Max(pose.Value.Distance, last.Value.Distance), "distance jumped at " + now);
                    }
                    cuts += cut ? 1 : 0;
                    last = pose;
                }
            }
            Assert.True(cuts >= 2);
            Assert.Equal(CinematicPhase.Touchdown, director.Phase);
        }

        [Fact]
        public void TickingAllocatesNothing()
        {
            CinematicDirector director = Rolling(CinematicPhase.Coast);
            Run(director, Frame, 60, t => At(t, t < 30 ? CinematicPhase.Coast : CinematicPhase.Burn));
            var input = new CinematicInput[3600];
            for (int i = 0; i < input.Length; i++)
            {
                double t = 60 + i * Frame;
                input[i] = At(t, i < 1800 ? CinematicPhase.Burn : CinematicPhase.Descent, playerInput: i == 900);
            }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < input.Length; i++)
            {
                director.Tick(input[i]);
            }
            Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        }

        [Theory]
        [InlineData(RunnerActionKind.Fly, LaunchBriefing.AscentLabel, CinematicPhase.Ascent)]
        [InlineData(RunnerActionKind.Coast, LaunchBriefing.AscentLabel, CinematicPhase.Ascent)]
        [InlineData(RunnerActionKind.Fly, LandingBriefing.DescentLabel, CinematicPhase.Descent)]
        [InlineData(RunnerActionKind.Align, LandingBriefing.DescentLabel, CinematicPhase.Descent)]
        [InlineData(RunnerActionKind.Warp, LandingBriefing.DescentLabel, CinematicPhase.Coast)]
        [InlineData(RunnerActionKind.Fly, "raise", CinematicPhase.Burn)]
        [InlineData(RunnerActionKind.Align, "raise", CinematicPhase.Coast)]
        [InlineData(RunnerActionKind.Warp, "raise", CinematicPhase.Coast)]
        [InlineData(RunnerActionKind.Background, "raise", CinematicPhase.Idle)]
        [InlineData(RunnerActionKind.Await, "raise", CinematicPhase.Idle)]
        public void TheRunnersActionNamesThePhase(RunnerActionKind kind, string label, CinematicPhase phase)
        {
            var burn = new PlannedBurn("v1", label, 100, 90, 20, 50, 0, 0);
            Assert.Equal(phase, ShotBook.PhaseOf(kind, burn));
        }

        [Fact]
        public void NothingToDoIsIdle()
        {
            Assert.Equal(CinematicPhase.Idle, ShotBook.PhaseOf(RunnerActionKind.Idle, null));
        }
    }
}
