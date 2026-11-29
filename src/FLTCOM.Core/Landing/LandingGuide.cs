// Ported from MechJeb2, https://github.com/MuMech/MechJeb2
// Source path: MechJeb2/LandingAutopilot/CourseCorrection.cs, CoastToDeceleration.cs, DecelerationBurn.cs,
// KillHorizontalVelocity.cs, FinalDescent.cs, modified for FLTCOM: one pure state machine with no KSP types, the
// horizontal kill folded into the final descent, which also steers onto the target.
// Original notice: Copyright (C) the MechJeb2 contributors. Licensed under the GNU General Public License version 3.
using System;
using System.Collections.Generic;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Landing
{
    public enum LandingPhase
    {
        Correct,
        Coast,
        Brake,
        Final,
        Landed,
    }

    public enum LandingStatus
    {
        Running,
        Done,
        Failed,
    }

    /// <summary>One tick of the vessel. Inertial core frame, SI units. Forward is where the engines push now.</summary>
    public sealed class LandingInput
    {
        /// <param name="stages">
        /// The stages the vessel will burn in turn, from the fuel flow: per stage its engines' thrust and the fuel they can
        /// draw. Without it the braking counts on the thrust now lasting as long as it needs.
        /// </param>
        public LandingInput(double ut, Vector3d position, Vector3d velocity, double mass, double maxThrust, Vector3d forward, double groundAltitude, bool landed, bool chutesOpen, IReadOnlyList<ThrustStage>? stages = null)
        {
            Stages = stages;
            Ut = ut;
            Position = position;
            Velocity = velocity;
            Mass = mass;
            MaxThrust = maxThrust;
            Forward = forward;
            GroundAltitude = groundAltitude;
            Landed = landed;
            ChutesOpen = chutesOpen;
        }

        public double Ut { get; }

        public Vector3d Position { get; }

        public Vector3d Velocity { get; }

        public double Mass { get; }

        public double MaxThrust { get; }

        public Vector3d Forward { get; }

        /// <summary>Terrain height above sea level under the vessel.</summary>
        public double GroundAltitude { get; }

        public bool Landed { get; }

        public bool ChutesOpen { get; }

        public IReadOnlyList<ThrustStage>? Stages { get; }
    }

    public readonly struct LandingCommand
    {
        public LandingCommand(double throttle, Vector3d direction, bool armChutes, LandingStatus status)
        {
            Throttle = throttle;
            Direction = direction;
            ArmChutes = armChutes;
            Status = status;
        }

        public double Throttle { get; }

        /// <summary>Unit vector, inertial, where the engines should push.</summary>
        public Vector3d Direction { get; }

        public bool ArmChutes { get; }

        public LandingStatus Status { get; }
    }

    /// <summary>
    /// Flies the descent after the deorbit burn: course correction, coast, braking burn on the speed policy, final descent
    /// onto the target, touchdown. Re-predicts the landing about once a second.
    /// </summary>
    public sealed class LandingGuide
    {
        public const double CorrectedMiss = 150;
        public const double RecorrectMiss = 1000;
        public const double TouchdownSpeed = 1;
        public const double ChuteArmSpeed = 250;
        private const double CorrectionTimeConstant = 2;
        private const double BrakeTimeConstant = 0.3;
        private const double MaxCorrectionDrag = 0.1;
        private const double SteerTimeConstant = 5;
        private const double MaxSteer = 0.2;
        private const double RestingPush = 0.25;

        /// <summary>Speed across the ground while flying to a touchdown spot the descent would not drift onto, m/s.</summary>
        public const double CruiseSpeed = 15;

        /// <summary>
        /// Height over the ground held on the way: 100 m leaves the climb time to catch ground rising under the vessel,
        /// even up a 20° hill at <see cref="CruiseSpeed"/>.
        /// </summary>
        public const double CruiseHeight = 100;

        /// <summary>
        /// Farthest the final descent flies to level ground, metres. 1.5 km at <see cref="CruiseSpeed"/> is 100 s of
        /// hover, about 160 m/s on the Mun: as much as a lander's margin usually holds.
        /// </summary>
        public const double MaxReach = 1500;

        /// <summary>Reach when the fuel is nearly gone: about what the final descent drifts anyway on its way down.</summary>
        public const double MinReach = 100;

        /// <summary>Reach when the delta-v left is unknown.</summary>
        public const double UnknownReach = 500;

        private const double MaxClimb = 8;

        /// <summary>
        /// Fastest the vessel may still cross the ground as the final descent begins, m/s: twice
        /// <see cref="CruiseSpeed"/>, which the final descent's sideways push of half the thrust takes off in seconds.
        /// Faster than that at the end of braking, the braking stops the vessel first.
        /// </summary>
        public const double FinalSpeed = 2 * CruiseSpeed;

        /// <summary>
        /// Height over the ground the straight path ahead must keep while a full-thrust stop would still be under way:
        /// a lander's legs and a bump the samples between miss.
        /// </summary>
        public const double StopClearance = 50;

        /// <summary>The stopping distance is stretched by this much for the time the nose takes to swing off the retrograde.</summary>
        private const double StopMargin = 1.1;

        /// <summary>Seconds of flight added to the stopping distance before the engine pushes where the stop wants.</summary>
        private const double StopLead = 1;

        /// <summary>Correction along the track, m/s, at which a braking that comes down short holds its height fully.</summary>
        private const double StretchCorrection = 20;

        private const double StretchTimeConstant = 5;
        private const double MaxStopClimb = 20;
        private const double LookInterval = 0.2;
        private const int LookSamples = 60;
        private const double MaxLook = 30_000;

        private readonly LandingBody _body;
        private readonly LandingTarget _target;
        private readonly double _targetAltitude;
        private readonly double _dragArea;
        private readonly double _chuteArea;
        private readonly double _chuteDeployAltitude;
        private readonly double _correctionBudget;
        private double _lastPrediction = double.NegativeInfinity;
        private double _lastUt = double.NaN;
        private readonly ITerrain _terrain;
        private double _safeSlope;
        private readonly double? _deltaV;
        private Vector3d _correction = new Vector3d(0, 0, 0);
        private bool _chutesArmed;
        private double _lastThrottle;
        private double _spent;
        private bool _arrived;
        private double _thrust = double.NaN;
        private double _lastLook = double.NegativeInfinity;
        private Ahead _ahead = Ahead.Open;

        /// <param name="terrain">
        /// The ground: read along the way to the target at each prediction, ahead of the vessel while it brakes, and as
        /// the final descent begins to pick where to touch down. Null reads level ground at the target's height.
        /// </param>
        /// <param name="safeSlope">Steepest ground this vessel lands on, radians: <see cref="SafeSlope"/>; NaN for <see cref="SafeSlope.Default"/>.</param>
        /// <param name="deltaV">Delta-v the vessel holds as the descent starts, m/s; null when unknown.</param>
        public LandingGuide(LandingBody body, LandingTarget target, double targetAltitude, double dragArea, double chuteArea, double chuteDeployAltitude, double correctionBudget,
            ITerrain? terrain = null, double safeSlope = double.NaN, double? deltaV = null)
        {
            _body = body;
            _target = target;
            _targetAltitude = targetAltitude;
            _dragArea = dragArea;
            _chuteArea = chuteArea;
            _chuteDeployAltitude = chuteDeployAltitude;
            _correctionBudget = correctionBudget;
            _terrain = terrain ?? new LevelTerrain(targetAltitude);
            _safeSlope = double.IsNaN(safeSlope) ? Landing.SafeSlope.Default : safeSlope;
            _deltaV = deltaV;
        }

        public LandingPhase Phase { get; private set; } = LandingPhase.Correct;

        public LandingPrediction? Prediction { get; private set; }

        /// <summary>Distance from the predicted landing to the target, metres; infinite while the descent does not reach the ground.</summary>
        public double Miss { get; private set; } = double.PositiveInfinity;

        public double CorrectionSpent { get; private set; }

        /// <summary>
        /// When the braking burn will begin if the vessel coasts on, from the latest prediction: the guide's own switch to
        /// <see cref="LandingPhase.Brake"/>, found on the coast's conic, or the top of the air. Null while the descent does not come down.
        /// </summary>
        public double? BrakeStartUt { get; private set; }

        /// <summary>The thrust the braking counts on as of the last step: the stages left, lined up with the vessel now.</summary>
        public StagedThrust Thrust { get; private set; } = StagedThrust.Constant(0, 0);

        public string? Note { get; private set; }

        /// <summary>Where the final descent puts the vessel down; null until it begins.</summary>
        public TouchdownSpot? Touchdown { get; private set; }

        /// <summary>High ground on the way to the target, read at the latest prediction; null when none stands in the way.</summary>
        public Clearance? Clearance { get; private set; }

        /// <summary>
        /// The braking has turned into a full-thrust stop that holds height or climbs: the ground ahead comes up before
        /// the vessel could stop, or the braking ends too fast for the final descent.
        /// </summary>
        public bool Stopping { get; private set; }

        /// <summary>
        /// Sets the steepest ground this vessel lands on, radians, read again once its legs are down; the final descent
        /// uses it when it picks the touchdown spot.
        /// </summary>
        public void Restand(double safeSlope) => _safeSlope = safeSlope;

        /// <summary>Delta-v left, m/s: what the vessel started with less what the guide has thrust since. Null when unknown.</summary>
        public double? DeltaVLeft => _deltaV - _spent;

        /// <summary>
        /// How far the final descent can fly to level ground, metres: hovering at <see cref="CruiseSpeed"/> costs gravity
        /// times the time aloft, plus speeding up and stopping, and the way down from <paramref name="agl"/> is paid
        /// first. A fifth of the delta-v stays in hand. Clamped to <see cref="MinReach"/> .. <see cref="MaxReach"/>.
        /// </summary>
        public static double Reach(double? deltaVLeft, double gravity, double agl)
        {
            if (deltaVLeft is not double left)
            {
                return UnknownReach;
            }
            double descent = gravity * (Math.Max(0, agl) / 3 + 15);
            double spare = 0.8 * left - descent - 2 * CruiseSpeed;
            return Math.Max(MinReach, Math.Min(MaxReach, CruiseSpeed * spare / gravity));
        }

        public double PredictionInterval { get; set; } = 1;

        public LandingCommand Step(LandingInput input)
        {
            double dt = double.IsNaN(_lastUt) ? 0 : Math.Max(0, input.Ut - _lastUt);
            _lastUt = input.Ut;
            Thrust = StagedThrust.Live(input.Stages, input.Mass, input.MaxThrust);
            var craft = new LandingCraft(input.Mass, _dragArea, input.MaxThrust, _chuteArea, _chuteDeployAltitude, 0, Thrust);
            Vector3d up = input.Position.Normalized;
            Vector3d air = _body.AirVelocity(input.Position, input.Velocity);
            double altitude = input.Position.Magnitude - _body.Radius;
            double agl = altitude - input.GroundAltitude;

            if (input.Landed || Phase == LandingPhase.Landed)
            {
                Phase = LandingPhase.Landed;
                return new LandingCommand(0, up, _chutesArmed, LandingStatus.Done);
            }
            if (craft.HasChutes && _body.AtmosphereHeight > 0 && air.Magnitude < ChuteArmSpeed && altitude < 0.5 * _body.AtmosphereHeight)
            {
                _chutesArmed = true;
            }
            _spent += _lastThrottle * craft.MaxAccel * dt;
            if (dt > 0 && _correction.Magnitude > 1e-6)
            {
                Vector3d aim = _correction.Normalized;
                double applied = Math.Min(_correction.Magnitude, Math.Max(0, Vector3d.Dot(input.Forward, aim) * _lastThrottle * craft.MaxAccel * dt));
                _correction -= aim * applied;
                if (Phase == LandingPhase.Correct)
                {
                    CorrectionSpent += _lastThrottle * craft.MaxAccel * dt;
                }
            }
            // A stage change brakes with other thrust from now on: plan with it at once, not a second later.
            bool restaged = !double.IsNaN(_thrust) && Math.Abs(input.MaxThrust - _thrust) > 0.05 * Math.Max(input.MaxThrust, _thrust);
            _thrust = input.MaxThrust;
            if (Phase != LandingPhase.Final && (restaged || input.Ut - _lastPrediction >= (Phase == LandingPhase.Correct ? PredictionInterval / 2 : PredictionInterval)))
            {
                Predict(input, craft);
            }
            if (Phase is LandingPhase.Correct or LandingPhase.Coast && Prediction is { Outcome: LandingOutcome.NoReentry })
            {
                Note = "the descent does not come down: the vessel stays in orbit";
                return Fail(up);
            }

            IDescentSpeedPolicy? policy = DescentRules.Policy(_body, craft, _targetAltitude, Clearance);
            double decelEnd = DescentRules.DecelerationEndAltitude(_body, craft, _targetAltitude, Clearance?.FloorAt(input.Position, input.Ut) ?? double.NegativeInfinity);
            double drag = 0.5 * _body.Density(altitude) * air.Magnitude * air.Magnitude * _dragArea / Math.Max(1, input.Mass);
            bool canCorrect = craft.MaxAccel > 0 && drag < MaxCorrectionDrag && !input.ChutesOpen && CorrectionSpent < _correctionBudget;
            if (Phase is LandingPhase.Coast or LandingPhase.Brake && policy != null && input.Ut - _lastLook >= LookInterval)
            {
                _lastLook = input.Ut;
                _ahead = Look(input, craft, air);
            }

            if (Phase is LandingPhase.Correct or LandingPhase.Coast && policy != null && (Braking(input.Position, air, input.Ut, policy, decelEnd) || _ahead.Close))
            {
                Phase = LandingPhase.Brake;
            }
            if (Phase == LandingPhase.Coast && canCorrect && Miss > RecorrectMiss && Prediction is { Landed: true })
            {
                Phase = LandingPhase.Correct;
            }
            if (Phase == LandingPhase.Correct && (!canCorrect || Miss < CorrectedMiss || Prediction is not { Landed: true }))
            {
                Phase = LandingPhase.Coast;
            }
            if (Phase == LandingPhase.Brake && policy != null)
            {
                bool low = altitude < decelEnd + 5;
                bool fast = LandingAim.Horizontal(air, up).Magnitude > FinalSpeed;
                if (_ahead.Close || (low && fast))
                {
                    Stopping = true;
                }
                else if (Stopping && _ahead.Clear && !(low && fast))
                {
                    Stopping = false;
                }
                if (low && !Stopping)
                {
                    Phase = LandingPhase.Final;
                }
            }
            if (Phase == LandingPhase.Coast && policy == null && agl < 2 * _chuteDeployAltitude)
            {
                Phase = LandingPhase.Final;
            }
            if (Phase == LandingPhase.Final && Touchdown == null)
            {
                Touchdown = SiteSurveyor.Touchdown(_terrain, _body.Radius, _body.Latitude(input.Position), _body.Longitude(input.Position, input.Ut), _target,
                    Reach(DeltaVLeft, Gravity(input.Position), agl), _safeSlope);
            }

            return Phase switch
            {
                LandingPhase.Correct => Correct(input, craft),
                // No thrust while braking is a stage between engines: coast on it rather than end the braking burn where the vessel is.
                LandingPhase.Brake => policy == null ? Hold(air, up) : Stopping ? Stop(input, craft, air, up) : Brake(input, craft, policy, air, up),
                LandingPhase.Final => Final(input, craft, air, up, agl),
                _ => Hold(air, up),
            };
        }

        private void Predict(LandingInput input, LandingCraft craft)
        {
            _lastPrediction = input.Ut;
            var state = new StateVector(input.Position, input.Velocity);
            Clearance = TerrainClearance.Survey(_terrain, _body, input.Position, input.Ut, _target, DescentRules.DecelerationEndAltitude(_body, craft, _targetAltitude));
            ReentrySettings settings = ReentrySettings.For(_body, craft, _targetAltitude, tolerance: 0.05, Clearance);
            Prediction = ReentryPredictor.Predict(_body, craft, state, input.Ut, settings);
            if (!Prediction.Landed)
            {
                Miss = double.PositiveInfinity;
                _correction = new Vector3d(0, 0, 0);
                BrakeStartUt = null;
                return;
            }
            BrakeStartUt = BrakeStart(state, input.Ut, craft, Prediction.FreefallEndUt);
            Vector3d miss = LandingAim.Miss(_body, Prediction, _target, _targetAltitude, input.Ut);
            Miss = miss.Magnitude;
            _correction = LandingAim.CourseCorrection(_body, craft, settings, state, input.Ut, miss, _target, _targetAltitude);
        }

        private LandingCommand Correct(LandingInput input, LandingCraft craft)
        {
            double size = _correction.Magnitude;
            if (size < 1e-6)
            {
                return Command(0, input.Forward);
            }
            Vector3d direction = _correction / size;
            double throttle = Vector3d.Dot(input.Forward, direction) > 0.97 ? Clamp(size / (craft.MaxAccel * CorrectionTimeConstant)) : 0;
            return Command(throttle, direction);
        }

        private LandingCommand Brake(LandingInput input, LandingCraft craft, IDescentSpeedPolicy policy, Vector3d air, Vector3d up)
        {
            Vector3d retro = air.Magnitude > 1e-3 ? air.Normalized * -1 : up;
            if (Vector3d.Dot(air, up) > 0)
            {
                return Command(0, retro);
            }
            double g = Gravity(input.Position);
            double sink = Math.Abs(Vector3d.Dot(air.Normalized, up));
            double speedError = air.Magnitude - policy.MaxAllowedSpeed(input.Position, air, input.Ut);
            double minAccel = -g * sink;
            double maxAccel = craft.MaxAccel - g * sink;
            double braking = maxAccel - minAccel > 0 ? Clamp((speedError / BrakeTimeConstant - minAccel) / (maxAccel - minAccel)) * craft.MaxAccel : 0;
            Vector3d side = LandingAim.Horizontal(_correction, up) / SteerTimeConstant;
            if (side.Magnitude > MaxSteer * craft.MaxAccel)
            {
                side = side.Normalized * (MaxSteer * craft.MaxAccel);
            }
            // Coming down short, after a stage left weaker thrust: hold height as well, which carries the vessel farther.
            Vector3d across = LandingAim.Horizontal(air, up);
            double shortBy = across.Magnitude > 1e-3 ? Vector3d.Dot(LandingAim.Horizontal(_correction, up), across.Normalized) : 0;
            double lift = Clamp(shortBy / StretchCorrection) * Math.Max(0, g - Vector3d.Dot(air, up) / StretchTimeConstant);
            Vector3d push = retro * braking + side + up * lift;
            Vector3d direction = Lean(retro, push, craft);
            double throttle = Vector3d.Dot(input.Forward, direction) < 0.75 ? 0 : Clamp(Vector3d.Dot(push, direction) / craft.MaxAccel);
            return Command(throttle, direction);
        }

        /// <summary>
        /// Full thrust against the motion across the ground, holding height, or climbing while the ground ahead stands
        /// within <see cref="StopClearance"/> of the vessel. Height comes first: a sink is arrested before the rest of
        /// the thrust brakes.
        /// </summary>
        private LandingCommand Stop(LandingInput input, LandingCraft craft, Vector3d air, Vector3d up)
        {
            double g = Gravity(input.Position);
            double altitude = input.Position.Magnitude - _body.Radius;
            Vector3d across = LandingAim.Horizontal(air, up);
            double climb = Math.Max(0, Math.Min(MaxStopClimb, (_ahead.Highest + StopClearance - altitude) / 4));
            double lift = Math.Max(0, Math.Min(craft.MaxAccel, (climb - Vector3d.Dot(air, up)) / 0.5 + g));
            double braking = Math.Min(across.Magnitude / BrakeTimeConstant, Math.Sqrt(Math.Max(0, craft.MaxAccel * craft.MaxAccel - lift * lift)));
            Vector3d push = across.Magnitude > 1e-3 ? up * lift - across.Normalized * braking : up * lift;
            if (push.Magnitude < 1e-6)
            {
                return Command(0, up);
            }
            Vector3d direction = push.Normalized;
            double aligned = Clamp((Vector3d.Dot(input.Forward, direction) - 0.5) / 0.4);
            return Command(Clamp(push.Magnitude / craft.MaxAccel) * aligned, direction);
        }

        /// <summary>
        /// The straight path ahead at the present velocity against the ground under it. It is close when it comes
        /// within <see cref="StopClearance"/> of the ground before a full-thrust stop would end, and clear when it stays
        /// above for half as far again, so a stop does not flicker on and off at the edge.
        /// </summary>
        private Ahead Look(LandingInput input, LandingCraft craft, Vector3d air)
        {
            double speed = air.Magnitude;
            if (speed < 1)
            {
                return Ahead.Open;
            }
            double reach = Math.Min(MaxLook, StopMargin * craft.Thrust.StopDistance(speed, Gravity(input.Position)) + StopLead * speed);
            double far = 1.5 * reach;
            int samples = (int)Math.Max(4, Math.Min(LookSamples, far / 25));
            double hit = double.PositiveInfinity;
            double highest = double.NegativeInfinity;
            for (int i = 1; i <= samples; i++)
            {
                double along = far * i / samples;
                Vector3d point = input.Position + air * (along / speed);
                double ground = _terrain.Height(_body.Latitude(point), _body.Longitude(point, input.Ut));
                if (along <= reach)
                {
                    highest = Math.Max(highest, ground);
                }
                if (point.Magnitude - _body.Radius < ground + StopClearance)
                {
                    hit = Math.Min(hit, along);
                }
            }
            return new Ahead(hit <= reach, hit > far, highest);
        }

        private readonly struct Ahead
        {
            public static readonly Ahead Open = new Ahead(false, true, double.NegativeInfinity);

            public Ahead(bool close, bool clear, double highest)
            {
                Close = close;
                Clear = clear;
                Highest = highest;
            }

            /// <summary>The path meets the ground before a stop would end.</summary>
            public bool Close { get; }

            public bool Clear { get; }

            /// <summary>Highest ground under the path within the stopping distance, metres above sea level.</summary>
            public double Highest { get; }
        }

        private LandingCommand Final(LandingInput input, LandingCraft craft, Vector3d air, Vector3d up, double agl)
        {
            if (craft.MaxAccel <= 0)
            {
                return Hold(air, up);
            }
            double g = Gravity(input.Position);
            double spare = Math.Max(0.1, craft.MaxAccel - g);
            Vector3d horizontal = LandingAim.Horizontal(air, up);
            TouchdownSpot spot = Touchdown!;
            Vector3d offset = LandingAim.Horizontal(_body.Surface(spot.Latitude, spot.Longitude, spot.Altitude, input.Ut) - input.Position, up);
            // Farther than the descent drifts on its way down: hold a cruise height over the ground and fly there first.
            // Once close it only descends, so a dip in the ground under it never starts the cruise again.
            _arrived |= offset.Magnitude <= 0.5 * Math.Max(0, agl) + SiteSurveyor.Footprint;
            bool travelling = !_arrived;
            Vector3d wanted = offset / 8;
            double cap = travelling ? CruiseSpeed : Math.Min(10, 0.3 * Math.Sqrt(Math.Max(0, agl)) + 0.5);
            if (wanted.Magnitude > cap)
            {
                wanted = wanted.Normalized * cap;
            }
            Vector3d sideways = (wanted - horizontal) / 2;
            double sideCap = 0.5 * craft.MaxAccel;
            if (sideways.Magnitude > sideCap)
            {
                sideways = sideways.Normalized * sideCap;
            }

            double sinkRate = Math.Max(TouchdownSpeed, Math.Min(Math.Max(0, agl) / 6, 0.6 * Math.Sqrt(2 * spare * Math.Max(0, agl))));
            if (horizontal.Magnitude > 3 && agl > 30)
            {
                sinkRate = Math.Min(sinkRate, 2);
            }
            if (travelling)
            {
                sinkRate = Math.Max(-MaxClimb, Math.Min(3, (agl - CruiseHeight) / 6));
            }
            double climb = Vector3d.Dot(air, up);
            double lift = Math.Max(0, (-sinkRate - climb) / 0.5 + g);
            Vector3d push = up * lift + sideways;
            Vector3d direction = Lean(up, push, craft);
            double aligned = Clamp((Vector3d.Dot(input.Forward, direction) - 0.5) / 0.4);
            return Command(Clamp(Vector3d.Dot(push, direction) / craft.MaxAccel) * aligned, direction);
        }

        /// <summary>
        /// Where to point for <paramref name="push"/>: the nose leaves <paramref name="rest"/> only as far as the push
        /// outweighs <see cref="RestingPush"/> of full thrust. Pointing along the bare push swings the vessel round
        /// whenever the push is near zero, because its direction is then the sign of a correction for a miss of a metre
        /// or two, which flips from one prediction to the next.
        /// </summary>
        private static Vector3d Lean(Vector3d rest, Vector3d push, LandingCraft craft) => (rest * (RestingPush * craft.MaxAccel) + push).Normalized;

        private LandingCommand Hold(Vector3d air, Vector3d up) =>
            Command(0, air.Magnitude > 1 ? air.Normalized * -1 : up);

        private LandingCommand Command(double throttle, Vector3d direction)
        {
            _lastThrottle = throttle;
            return new LandingCommand(throttle, direction, _chutesArmed, LandingStatus.Running);
        }

        private LandingCommand Fail(Vector3d up)
        {
            _lastThrottle = 0;
            return new LandingCommand(0, up, _chutesArmed, LandingStatus.Failed);
        }

        private double Gravity(Vector3d position) => _body.Mu / Vector3d.Dot(position, position);

        /// <summary>The coast ends and the braking burn begins: down to where the braking must end, or fast enough to near the speed limit.</summary>
        private bool Braking(Vector3d position, Vector3d air, double ut, IDescentSpeedPolicy? policy, double decelEnd) =>
            policy != null && (position.Magnitude - _body.Radius < decelEnd + 5 || air.Magnitude > 0.9 * policy.MaxAllowedSpeed(position, air, ut));

        /// <summary>
        /// The first moment on the coast from <paramref name="state"/> that <see cref="Braking"/> holds, or the air is reached:
        /// sampled along the conic to the predicted freefall end, then bisected.
        /// </summary>
        private double BrakeStart(StateVector state, double ut, LandingCraft craft, double freefallEndUt)
        {
            IDescentSpeedPolicy? policy = DescentRules.Policy(_body, craft, _targetAltitude, Clearance);
            bool Ends(double dt)
            {
                StateVector s = Kepler.Propagate(_body.Mu, state, dt);
                double decelEnd = DescentRules.DecelerationEndAltitude(_body, craft, _targetAltitude, Clearance?.FloorAt(s.Position, ut + dt) ?? double.NegativeInfinity);
                return s.Position.Magnitude - _body.Radius < _body.AtmosphereHeight || Braking(s.Position, _body.AirVelocity(s.Position, s.Velocity), ut + dt, policy, decelEnd);
            }
            double horizon = freefallEndUt - ut;
            if (horizon <= 0 || Ends(0))
            {
                return ut;
            }
            const int Samples = 200;
            double before = 0;
            for (int i = 1; i <= Samples; i++)
            {
                double dt = horizon * i / Samples;
                if (!Ends(dt))
                {
                    before = dt;
                    continue;
                }
                double after = dt;
                while (after - before > 0.1)
                {
                    double mid = 0.5 * (before + after);
                    if (Ends(mid))
                    {
                        after = mid;
                    }
                    else
                    {
                        before = mid;
                    }
                }
                return ut + after;
            }
            return freefallEndUt;
        }

        private static double Clamp(double x) => Math.Max(0, Math.Min(1, x));
    }
}
