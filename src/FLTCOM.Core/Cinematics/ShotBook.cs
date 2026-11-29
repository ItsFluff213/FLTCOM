using FLTCOM.Core.Execution;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;

namespace FLTCOM.Core.Cinematics
{
    /// <summary>What FLTCOM is doing with the vessel on screen, as the cinematic camera films it.</summary>
    public enum CinematicPhase
    {
        Idle,
        Ascent,
        Burn,
        Coast,
        Descent,
        Touchdown,
    }

    /// <summary>The direction a shot's heading is measured from.</summary>
    public enum ShotAnchor
    {
        /// <summary>The way the vessel's nose points: a burn's thrust axis.</summary>
        Nose,
        /// <summary>The way the vessel moves over the ground.</summary>
        Travel,
    }

    /// <summary>
    /// One camera move: where the stock flight camera sits around the vessel while the shot holds. Heading 0 looks along
    /// the anchor from behind the vessel and 90 looks across it from its side; positive pitch looks down from above.
    /// Distances count vessel radii, so a shot frames a probe and a heavy lifter alike.
    /// </summary>
    public sealed class Shot
    {
        public Shot(string name, ShotAnchor anchor, double heading, double headingRate, double pitchFrom, double pitchTo, double distanceFrom, double distanceTo, double hold, double ease)
        {
            Name = name;
            Anchor = anchor;
            Heading = heading;
            HeadingRate = headingRate;
            PitchFrom = pitchFrom;
            PitchTo = pitchTo;
            DistanceFrom = distanceFrom;
            DistanceTo = distanceTo;
            Hold = hold;
            Ease = ease;
        }

        public string Name { get; }

        public ShotAnchor Anchor { get; }

        /// <summary>Degrees from the anchor when the shot starts.</summary>
        public double Heading { get; }

        /// <summary>Degrees per real second the camera circles the vessel.</summary>
        public double HeadingRate { get; }

        public double PitchFrom { get; }

        public double PitchTo { get; }

        public double DistanceFrom { get; }

        public double DistanceTo { get; }

        /// <summary>Real seconds the shot lasts before the next one.</summary>
        public double Hold { get; }

        /// <summary>Real seconds the camera glides from the last shot into this one; 0 cuts.</summary>
        public double Ease { get; }
    }

    /// <summary>The shots for each phase, played in order and then from the start again.</summary>
    public static class ShotBook
    {
        private static readonly Shot[] Idle =
        {
            new Shot("lazy orbit", ShotAnchor.Nose, 30, 2, 15, 20, 5, 5.5, 24, 5),
        };

        private static readonly Shot[] Ascent =
        {
            new Shot("low angle", ShotAnchor.Nose, 150, 1.5, -12, -6, 3, 4.5, 9, 0),
            new Shot("chase", ShotAnchor.Travel, 0, 0, 12, 16, 4, 6, 9, 3),
            new Shot("climbing orbit", ShotAnchor.Travel, 90, 4, 5, 20, 8, 12, 12, 4),
        };

        private static readonly Shot[] Burn =
        {
            new Shot("side profile", ShotAnchor.Nose, 90, 0, 4, 6, 3.5, 3, 9, 0),
            new Shot("rear quarter", ShotAnchor.Nose, 200, 1.5, 14, 18, 4, 5, 8, 3),
        };

        private static readonly Shot[] Coast =
        {
            new Shot("slow orbit", ShotAnchor.Travel, 0, 3, 20, 25, 6, 7, 15, 5),
            new Shot("high orbit", ShotAnchor.Travel, 120, 2.5, 40, 34, 8, 8, 12, 5),
        };

        private static readonly Shot[] Descent =
        {
            new Shot("wide trailing", ShotAnchor.Travel, 0, 0, 25, 18, 10, 12, 10, 4),
            new Shot("low side", ShotAnchor.Travel, 100, -1, -4, 2, 6, 6, 8, 3),
        };

        private static readonly Shot[] Touchdown =
        {
            new Shot("pull-back orbit", ShotAnchor.Nose, 45, 3, 8, 22, 4, 12, 18, 2),
            new Shot("settled orbit", ShotAnchor.Nose, 100, 3, 22, 22, 12, 12, 30, 0),
        };

        public static Shot[] For(CinematicPhase phase) => phase switch
        {
            CinematicPhase.Ascent => Ascent,
            CinematicPhase.Burn => Burn,
            CinematicPhase.Coast => Coast,
            CinematicPhase.Descent => Descent,
            CinematicPhase.Touchdown => Touchdown,
            _ => Idle,
        };

        /// <summary>
        /// The phase the runner's next action puts the vessel in. A launch counts from the pad countdown on and a landing
        /// from the coast to its descent, so the camera is in place before the engines light.
        /// </summary>
        public static CinematicPhase PhaseOf(RunnerActionKind kind, PlannedBurn? burn)
        {
            if (burn == null)
            {
                return CinematicPhase.Idle;
            }
            bool near = kind == RunnerActionKind.Fly || kind == RunnerActionKind.Coast || kind == RunnerActionKind.Align;
            if (near && LaunchBriefing.IsAscent(burn))
            {
                return CinematicPhase.Ascent;
            }
            if (near && LandingBriefing.IsDescent(burn))
            {
                return CinematicPhase.Descent;
            }
            switch (kind)
            {
                case RunnerActionKind.Fly:
                    return CinematicPhase.Burn;
                case RunnerActionKind.Coast:
                case RunnerActionKind.Align:
                case RunnerActionKind.Warp:
                case RunnerActionKind.Switch:
                case RunnerActionKind.Replan:
                    return CinematicPhase.Coast;
                default:
                    return CinematicPhase.Idle;
            }
        }
    }
}
