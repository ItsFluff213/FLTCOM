using System;

namespace FLTCOM.Core.Cinematics
{
    /// <summary>Where the stock flight camera sits: heading and pitch in degrees of its own frame, distance in meters.</summary>
    public readonly struct CameraPose
    {
        public CameraPose(double heading, double pitch, double distance)
        {
            Heading = heading;
            Pitch = pitch;
            Distance = distance;
        }

        public double Heading { get; }

        public double Pitch { get; }

        public double Distance { get; }
    }

    /// <summary>One frame of the game as the director sees it.</summary>
    public readonly struct CinematicInput
    {
        /// <param name="now">Real seconds, so shots keep their pace at any warp.</param>
        /// <param name="activity">The phase the runner's action names; the director adds touchdown itself.</param>
        /// <param name="viewReady">The flight camera shows the active vessel: no map view, no IVA.</param>
        /// <param name="playerInput">The player touched the camera or switched vessel this frame.</param>
        /// <param name="current">Where the camera is now.</param>
        /// <param name="noseHeading">The nose's heading in the camera's frame, NaN when the nose points straight up or down it.</param>
        /// <param name="travelHeading">The surface velocity's heading in the camera's frame, NaN when the vessel barely moves across it.</param>
        /// <param name="vesselRadius">Meters.</param>
        public CinematicInput(double now, CinematicPhase activity, bool landed, bool viewReady, bool playerInput, CameraPose current, double noseHeading, double travelHeading, double vesselRadius)
        {
            Now = now;
            Activity = activity;
            Landed = landed;
            ViewReady = viewReady;
            PlayerInput = playerInput;
            Current = current;
            NoseHeading = noseHeading;
            TravelHeading = travelHeading;
            VesselRadius = vesselRadius;
        }

        public double Now { get; }

        public CinematicPhase Activity { get; }

        public bool Landed { get; }

        public bool ViewReady { get; }

        public bool PlayerInput { get; }

        public CameraPose Current { get; }

        public double NoseHeading { get; }

        public double TravelHeading { get; }

        public double VesselRadius { get; }
    }

    public enum DirectorState
    {
        Off,
        Rolling,
        Paused,
    }

    /// <summary>
    /// Films what FLTCOM does with the stock flight camera. Each phase plays its shots in turn, each held for its time,
    /// cut or eased into from wherever the camera was. The player always wins: camera input, map view, IVA or a vessel
    /// switch pauses the director at once, and it rolls again after <see cref="ResumeQuiet"/> seconds without any.
    /// A shot latches its anchor heading and the vessel's size when it starts, so staging or a wobbling nose never jerks
    /// the camera mid-shot.
    /// </summary>
    public sealed class CinematicDirector
    {
        /// <summary>Long enough to look around and let go without the camera snatching the view back mid-thought.</summary>
        public const double ResumeQuiet = 8;

        /// <summary>A new phase must last this long before the camera follows, so a runner flicking between actions for a frame never restarts a shot.</summary>
        public const double PhaseSettle = 1;

        /// <summary>Turning on or resuming always glides from where the player left the camera.</summary>
        public const double StartEase = 3;

        private CinematicPhase _phase;
        private CinematicPhase _pending;
        private double _pendingSince;
        private int _index;
        private Shot? _shot;
        private double _shotStart;
        private double _ease;
        private CameraPose _from;
        private double _anchor;
        private double _radius;
        private double? _resumeAt;

        public DirectorState State { get; private set; }

        public Shot? CurrentShot => State == DirectorState.Rolling ? _shot : null;

        public CinematicPhase Phase => _phase;

        /// <summary>
        /// Turns the director on, or off from rolling or paused. Returns whether it is on. Turned on, it rolls as soon as
        /// the flight camera shows the vessel and the player keeps off the camera.
        /// </summary>
        public bool Toggle()
        {
            State = State == DirectorState.Off ? DirectorState.Paused : DirectorState.Off;
            _shot = null;
            _resumeAt = double.NegativeInfinity;
            return State != DirectorState.Off;
        }

        /// <summary>The pose to give the camera this frame, or null to leave it to the player.</summary>
        public CameraPose? Tick(in CinematicInput input)
        {
            if (State == DirectorState.Off)
            {
                return null;
            }
            if (!input.ViewReady || input.PlayerInput)
            {
                State = DirectorState.Paused;
                _shot = null;
                _resumeAt = null;
                return null;
            }
            if (State == DirectorState.Paused)
            {
                _resumeAt ??= input.Now + ResumeQuiet;
                if (input.Now < _resumeAt.Value)
                {
                    return null;
                }
                State = DirectorState.Rolling;
            }

            CinematicPhase target = Resolve(input.Activity, input.Landed, _phase);
            if (target != _pending)
            {
                _pending = target;
                _pendingSince = input.Now;
            }
            if (_shot == null)
            {
                _phase = target;
                Begin(input, 0, StartEase);
            }
            else if (target != _phase && input.Now - _pendingSince >= PhaseSettle)
            {
                _phase = target;
                Begin(input, 0, null);
            }
            else if (input.Now - _shotStart >= _shot.Hold)
            {
                Begin(input, (_index + 1) % ShotBook.For(_phase).Length, null);
            }
            return Pose(input.Now);
        }

        /// <summary>A landing's descent turns into touchdown once the vessel is down, and stays there until it lifts off or FLTCOM flies it again.</summary>
        private static CinematicPhase Resolve(CinematicPhase activity, bool landed, CinematicPhase shown)
        {
            bool afterDescent = activity == CinematicPhase.Descent
                || (activity == CinematicPhase.Idle && (shown == CinematicPhase.Descent || shown == CinematicPhase.Touchdown));
            return landed && afterDescent ? CinematicPhase.Touchdown : activity;
        }

        private void Begin(in CinematicInput input, int index, double? ease)
        {
            _index = index;
            _shot = ShotBook.For(_phase)[index];
            _shotStart = input.Now;
            _ease = ease ?? _shot.Ease;
            _from = input.Current;
            _radius = Math.Max(input.VesselRadius, 1);
            double preferred = _shot.Anchor == ShotAnchor.Nose ? input.NoseHeading : input.TravelHeading;
            double other = _shot.Anchor == ShotAnchor.Nose ? input.TravelHeading : input.NoseHeading;
            _anchor = !double.IsNaN(preferred) ? preferred
                : !double.IsNaN(other) ? other
                : input.Current.Heading - _shot.Heading;
        }

        private CameraPose Pose(double now)
        {
            Shot shot = _shot!;
            double age = now - _shotStart;
            double k = Smooth(age / shot.Hold);
            var target = new CameraPose(
                Wrap(_anchor + shot.Heading + shot.HeadingRate * age),
                Lerp(shot.PitchFrom, shot.PitchTo, k),
                Lerp(shot.DistanceFrom, shot.DistanceTo, k) * _radius);
            if (age >= _ease)
            {
                return target;
            }
            double e = Smooth(age / _ease);
            return new CameraPose(
                Wrap(_from.Heading + Wrap(target.Heading - _from.Heading) * e),
                Lerp(_from.Pitch, target.Pitch, e),
                Lerp(_from.Distance, target.Distance, e));
        }

        private static double Smooth(double t)
        {
            double x = Math.Max(0, Math.Min(1, t));
            return x * x * (3 - 2 * x);
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        /// <summary>Degrees into (-180, 180].</summary>
        public static double Wrap(double degrees)
        {
            double d = degrees % 360;
            return d > 180 ? d - 360 : d <= -180 ? d + 360 : d;
        }
    }
}
