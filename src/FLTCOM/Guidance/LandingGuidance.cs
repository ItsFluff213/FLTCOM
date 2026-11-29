using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using FLTCOM.Core.AutoSystems;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Execution;
using UnityEngine;
using CoreVector = FLTCOM.Core.TwoBody.Vector3d;

namespace FLTCOM.Guidance
{
    /// <summary>
    /// Flies the descent after the deorbit burn: <see cref="LandingGuide"/> picks throttle and direction each physics
    /// frame (corrections, braking, touchdown), stock SAS holds the direction as <see cref="AttitudeSlew"/> walks toward it slowly enough for SAS to follow, parachutes are armed when the guide says
    /// it is safe, and <see cref="AutoStager"/> stages a spent engine. On touchdown it cuts the throttle and holds upright.
    /// </summary>
    public sealed class LandingGuidance : IGuidance
    {
        private const double Overtime = 900;
        private const double RowInterval = 0.5;

        /// <summary>Seconds between two readings of the stages' thrust and fuel, besides the reading at every staging.</summary>
        private const double StagesInterval = 5;

        private readonly Vessel _vessel;
        private readonly LandingGuide _guide;
        private readonly AutoStager _stager;
        private readonly SystemsPilot? _systems;
        private readonly double _deadline;
        private float _throttle;
        private bool _chutesArmed;
        private bool _hasChutes;
        private CoreVector? _attitude;
        private readonly SpinSettle _settle = new SpinSettle();
        private bool _settling;
        private readonly LandingBody _body;
        private readonly LandingTarget _target;
        private readonly double _targetAltitude;
        private readonly double _start;
        private readonly string _logName;
        private StreamWriter? _csv;
        private double _nextRow = double.NegativeInfinity;
        private LandingPhase _loggedPhase;
        private double? _warpUntil;
        private bool _warpEngaged;
        private bool _warpSpent;
        private readonly ITerrain _terrain;
        private bool _loggedTouchdown;
        private double _loggedFloor = double.NaN;
        private bool _loggedStopping;
        private bool _stood;
        private readonly CommandGuard _guard = new CommandGuard();
        private IReadOnlyList<ThrustStage> _stages = new ThrustStage[0];
        private int _stagesAt = int.MinValue;
        private double _stagesUt = double.NegativeInfinity;

        private LandingGuidance(Vessel vessel, LandingContext context, LandingTarget target, double deadline, bool autoSystems)
        {
            _vessel = vessel;
            _terrain = LandingReader.Terrain(vessel.mainBody);
            double safeSlope = LandingReader.SafeSlopeOf(vessel);
            double? deltaV = LandingReader.DeltaV(vessel);
            _guide = new LandingGuide(context.Body, target, context.TargetAltitude, context.DragArea, context.ChuteArea, context.ChuteDeployAltitude, LandingBriefing.CorrectionReserve,
                _terrain, safeSlope, deltaV);
            _stager = new AutoStager(vessel);
            _systems = autoSystems ? new SystemsPilot(vessel, AutoPhase.Descent, fairings: false) : null;
            _deadline = deadline;
            _body = context.Body;
            _target = target;
            _targetAltitude = context.TargetAltitude;
            _start = Planetarium.GetUniversalTime();
            _loggedPhase = _guide.Phase;
            _csv = PluginFiles.OpenFlightLog("descents", vessel.vesselName, out _logName);
            Write("# vessel: " + vessel.vesselName + ", body: " + vessel.mainBody.bodyName + ", " + target.Describe() + ", target altitude m: " + F(context.TargetAltitude));
            Write("t_s,phase,alt_m,agl_m,vspeed_ms,hspeed_ms,offset_m,miss_m,lat_deg,lon_deg,pred_lat_deg,pred_lon_deg,cmd_throttle,throttle,cmd_off_deg,lead_deg,settling,sas_braking,max_thrust_kN,mass_t,stage,spin_dps,floor_m,stopping");
            PluginFiles.Log("descent " + vessel.vesselName + ": " + target.Describe() + (target.Exact ? " (exact spot)" : "") + ", lands on up to " + F(safeSlope * UtilMath.Rad2Deg) + " deg, "
                + (deltaV is double dv ? F(dv) + " m/s" : "unknown") + " delta-v" + (_csv != null ? " [" + _logName + "]" : " [csv not written]"));
            ReadStages(_start, "at the start");
            _vessel.OnFlyByWire += Drive;
        }

        /// <summary>
        /// The thrust and the fuel of every stage still to burn, from the engines that will fire with their thrust limiters
        /// and the tanks they can draw on, which the braking plans its stop on; logged with the stop it makes from the
        /// speed now.
        /// </summary>
        private void ReadStages(double now, string? why)
        {
            CelestialBody body = _vessel.mainBody;
            double atmospheres = body.atmosphere ? body.GetPressure(0) * PhysicsGlobals.KpaToAtmospheres : 0;
            _stages = ThrustStage.FromFlow(VesselTasks.Segments(_vessel, atmospheres));
            _stagesAt = _vessel.currentStage;
            _stagesUt = now;
            if (why != null)
            {
                PluginFiles.Log("descent " + _vessel.vesselName + ": " + StopPlan(why));
            }
        }

        /// <summary>"brake plans on stages 3→2 (why): stage 3 215 kN, fuel 0.84 t, burns 12 s, 366 m/s; …; stop from 870 m/s takes 41200 m and 98 s".</summary>
        private string StopPlan(string why)
        {
            StagedThrust thrust = StagedThrust.Live(_stages, _vessel.totalMass * 1000, MaxThrust());
            return "brake plans on stages " + thrust.Sequence + " (" + why + "): " + thrust.Describe(_vessel.srfSpeed, _body.SurfaceGravity);
        }

        /// <summary>The descent guidance, or null when the vessel is not loaded.</summary>
        public static LandingGuidance? Create(Vessel vessel, LandingTarget target, PlannedBurn burn, bool autoSystems)
        {
            LandingContext? context = LandingReader.Context(vessel, target);
            return context == null ? null : new LandingGuidance(vessel, context, target, burn.StartUt + burn.Duration + Overtime, autoSystems);
        }

        public Vessel Vessel => _vessel;

        public double DeltaVDone { get; private set; }

        /// <summary>
        /// Coasting with the engines off: until the braking burn starts or the air is reached, and for a vessel on parachutes,
        /// until it slows toward the speed where they are armed.
        /// </summary>
        public double IdleUntil
        {
            get
            {
                if (_throttle > 0 || _guide.Phase != LandingPhase.Coast)
                {
                    return double.NegativeInfinity;
                }
                double now = Planetarium.GetUniversalTime();
                if (_guide.BrakeStartUt is double brake && brake > now)
                {
                    return brake;
                }
                bool slowing = _vessel.srfSpeed < 1.2 * LandingGuide.ChuteArmSpeed && _vessel.altitude < 0.6 * _vessel.mainBody.atmosphereDepth;
                return _hasChutes && !_chutesArmed && _vessel.mainBody.atmosphere && !slowing ? double.PositiveInfinity : double.NegativeInfinity;
            }
        }

        /// <summary>
        /// Warps on rails through the coast to <paramref name="lead"/> seconds before the braking burn, once per stretch of
        /// coast, so the vessel is back at real time with the time to turn and settle before the engine lights. A correction
        /// or the braking that comes sooner drops the warp through <see cref="WarpDriver.Allow"/>.
        /// </summary>
        public void WarpThroughCoast(double lead)
        {
            double now = Planetarium.GetUniversalTime();
            if (_guide.Phase != LandingPhase.Coast)
            {
                _warpSpent = false;
            }
            if (_warpUntil is double until)
            {
                if (TimeWarp.CurrentRateIndex > 0)
                {
                    _warpEngaged = true;
                }
                else if (_warpEngaged || now >= until)
                {
                    PluginFiles.Log("descent " + _vessel.vesselName + ": warp off at UT " + F(now) + " (asked for UT " + F(until) + "), " + _guide.Phase
                        + (_guide.BrakeStartUt is double at ? ", braking at UT " + F(at) : ""));
                    _warpUntil = null;
                    _warpEngaged = false;
                }
                return;
            }
            double brake = IdleUntil;
            if (_warpSpent || _settling || double.IsInfinity(brake) || brake - lead - now < Core.Execution.MissionRunner.WarpWorth)
            {
                return;
            }
            _warpSpent = true;
            _warpUntil = brake - lead;
            WarpDriver.WarpTo(brake - lead);
            PluginFiles.Log("descent " + _vessel.vesselName + ": warp on to UT " + F(brake - lead) + ", " + F(lead) + " s before braking at UT " + F(brake));
        }

        public string Note { get; private set; } = "";

        /// <summary>The latest predicted touchdown.</summary>
        public LandingPrediction? Prediction => _guide.Prediction;

        public DescentReading? Reading { get; private set; }

        /// <summary>
        /// One guidance tick. A tick that throws does not end the descent at once: mid-brake that is a certain crash. The
        /// last throttle and direction stay set for <see cref="CommandGuard.Grace"/> seconds while each failure is logged
        /// loudly, and only then is the throttle cut and control handed back.
        /// </summary>
        public GuidanceStatus Tick()
        {
            double now = Planetarium.GetUniversalTime();
            try
            {
                GuidanceStatus status = Step(now);
                if (_guard.Succeeded(now) is string recovered)
                {
                    PluginFiles.Log("descent " + _vessel.vesselName + ": " + recovered);
                }
                return status;
            }
            catch (Exception e)
            {
                (GuardVerdict verdict, string? line) = _guard.Fail(now, e);
                if (line != null)
                {
                    PluginFiles.Log("descent " + _vessel.vesselName + ": " + line);
                }
                return verdict == GuardVerdict.Hold
                    ? GuidanceStatus.Running
                    : Finish(GuidanceStatus.Failed, "guidance error for " + CommandGuard.Grace.ToString("0", CultureInfo.InvariantCulture) + " s, throttle cut: " + e.Message);
            }
        }

        private GuidanceStatus Step(double now)
        {
            if (now > _deadline)
            {
                return Finish(GuidanceStatus.Failed, "the descent took too long; phase " + _guide.Phase);
            }
            List<ModuleParachute> chutes = _vessel.parts.SelectMany(p => p.FindModulesImplementing<ModuleParachute>()).ToList();
            _hasChutes = chutes.Count > 0;
            bool open = chutes.Any(c => c.deploymentState == ModuleParachute.deploymentStates.SEMIDEPLOYED || c.deploymentState == ModuleParachute.deploymentStates.DEPLOYED);
            double ground = _vessel.mainBody.ocean ? Mathf.Max(0, (float)_vessel.terrainAltitude) : _vessel.terrainAltitude;
            if (_vessel.currentStage != _stagesAt)
            {
                ReadStages(now, "staged to " + _vessel.currentStage.ToString(CultureInfo.InvariantCulture));
            }
            else if (now - _stagesUt >= StagesInterval)
            {
                ReadStages(now, null);
            }
            var input = new LandingInput(
                now,
                InertialFrame.Position(_vessel),
                InertialFrame.Velocity(_vessel),
                _vessel.totalMass * 1000,
                MaxThrust(),
                InertialFrame.ToCore(_vessel.ReferenceTransform.up),
                ground,
                _vessel.LandedOrSplashed,
                open,
                _stages);
            if (!_stood && _guide.Touchdown == null && _guide.Phase != LandingPhase.Coast && LandingReader.LegsDown(_vessel))
            {
                _stood = true;
                _guide.Restand(LandingReader.SafeSlopeOf(_vessel));
            }
            LandingCommand command = _guide.Step(input);
            Reading = new DescentReading(_guide.Phase, _vessel.altitude - ground, _vessel.verticalSpeed, _guide.Miss, _guide.Clearance, _guide.Stopping, _guide.Touchdown);
            Record(now, input, command, ground);
            _systems?.Tick();
            if (command.ArmChutes && !_chutesArmed)
            {
                _chutesArmed = true;
                foreach (ModuleParachute chute in chutes.Where(c => c.deploymentState == ModuleParachute.deploymentStates.STOWED))
                {
                    chute.Deploy();
                }
                PluginFiles.Log("descent " + _vessel.vesselName + ": parachutes armed at " + _vessel.altitude.ToString("0") + " m, " + _vessel.srfSpeed.ToString("0") + " m/s");
            }
            if (command.Status == LandingStatus.Done)
            {
                _throttle = 0;
                CoreVector up = InertialFrame.Position(_vessel).Normalized;
                Steering.Hold(_vessel, InertialFrame.ToWorld(up));
                return Finish(GuidanceStatus.Done, Landed());
            }
            if (command.Status == LandingStatus.Failed)
            {
                return Finish(GuidanceStatus.Failed, _guide.Note ?? "the descent failed");
            }
            // A spent stage leaves no thrust, so the guide asks for none; the stager must still look, or the next engine never lights.
            bool thrustless = _throttle > 0 || input.MaxThrust <= 0 ? _stager.Tick(_chutesArmed) : false;
            double spin = _vessel.angularVelocity.magnitude * Mathf.Rad2Deg;
            if (_settle.Step(now, spin, _vessel.altitude - ground))
            {
                if (!_settling)
                {
                    _settling = true;
                    PluginFiles.Log("descent " + _vessel.vesselName + ": swinging at " + spin.ToString("0") + " deg/s " + (_vessel.altitude - ground).ToString("0") + " m up; engine off until it settles");
                }
                _throttle = 0;
                _attitude = input.Forward;
                // Stock SAS brakes a turn by itself; any rotation handed to it now would undo that.
                Steering.StabilityAssist(_vessel);
                return GuidanceStatus.Running;
            }
            if (_settling)
            {
                _settling = false;
                PluginFiles.Log("descent " + _vessel.vesselName + ": settled, steering again");
            }
            _throttle = (float)command.Throttle;
            if (command.Direction.Magnitude > 0)
            {
                _attitude = AttitudeSlew.Leash(AttitudeSlew.Toward(_attitude ?? input.Forward, command.Direction, TimeWarp.fixedDeltaTime), input.Forward);
                Steering.Track(_vessel, InertialFrame.ToWorld(_attitude.Value));
            }
            if (_throttle > 0 && thrustless && !open)
            {
                return Finish(GuidanceStatus.Failed, "no thrust left and nothing to stage, " + (_vessel.altitude / 1000).ToString("0.0") + " km up");
            }
            double mass = _vessel.totalMass;
            if (mass > 0)
            {
                double thrust = _vessel.parts.SelectMany(p => p.FindModulesImplementing<ModuleEngines>()).Sum(e => (double)e.finalThrust);
                DeltaVDone += thrust / mass * TimeWarp.fixedDeltaTime;
            }
            return GuidanceStatus.Running;
        }

        public void Stop()
        {
            _throttle = 0;
            CloseLog();
            _vessel.OnFlyByWire -= Drive;
            FlightInputHandler.state.mainThrottle = 0;
            _vessel.ctrlState.mainThrottle = 0;
        }

        private GuidanceStatus Finish(GuidanceStatus status, string note)
        {
            Note = note;
            Stop();
            return status;
        }

        /// <summary>Thrust of the engines that can fire now, in newtons, with their thrust limiters.</summary>
        private double MaxThrust() =>
            _vessel.parts.SelectMany(p => p.FindModulesImplementing<ModuleEngines>())
                .Where(e => e.EngineIgnited && !e.flameout && e.isOperational)
                .Sum(e => (double)e.maxThrust * e.thrustPercentage / 100) * 1000;

        /// <summary>
        /// One CSV row every <see cref="RowInterval"/> seconds, and a line in the log at each phase change: what the
        /// guide wanted against what the vessel did, so a landing that misses can be read back afterwards.
        /// </summary>
        private void Record(double now, LandingInput input, LandingCommand command, double ground)
        {
            double agl = _vessel.altitude - ground;
            CoreVector up = input.Position.Normalized;
            double offset = LandingAim.Horizontal(_body.Surface(_target.Latitude, _target.Longitude, _targetAltitude, now) - input.Position, up).Magnitude;
            if (_guide.Phase != _loggedPhase)
            {
                PluginFiles.Log("descent " + _vessel.vesselName + ": " + _loggedPhase + " -> " + _guide.Phase + " at " + agl.ToString("0") + " m up, " + _vessel.horizontalSrfSpeed.ToString("0") + " m/s across, " + offset.ToString("0") + " m from the target, predicted miss " + _guide.Miss.ToString("0") + " m");
                if (_loggedPhase == LandingPhase.Coast)
                {
                    PluginFiles.Log("descent " + _vessel.vesselName + ": " + StopPlan("braking starts"));
                }
                _loggedPhase = _guide.Phase;
            }
            double floor = _guide.Clearance?.Floor ?? double.NaN;
            if (double.IsNaN(floor) != double.IsNaN(_loggedFloor) || Math.Abs(floor - _loggedFloor) >= 100)
            {
                _loggedFloor = floor;
                PluginFiles.Log("descent " + _vessel.vesselName + ": " + (_guide.Clearance is Clearance c
                    ? c.Describe() + "; " + (offset / 1000).ToString("0.0") + " km from the target, " + agl.ToString("0") + " m up"
                    : "no high ground left between the vessel and the target"));
            }
            if (_guide.Stopping != _loggedStopping)
            {
                _loggedStopping = _guide.Stopping;
                PluginFiles.Log("descent " + _vessel.vesselName + ": " + (_guide.Stopping ? "too fast and low for the ground ahead, full-thrust stop" : "stop done, braking again") + " at "
                    + agl.ToString("0") + " m up, " + _vessel.horizontalSrfSpeed.ToString("0") + " m/s across, " + _vessel.verticalSpeed.ToString("0") + " m/s up, " + offset.ToString("0") + " m from the target");
            }
            if (_guide.Touchdown is TouchdownSpot spot && !_loggedTouchdown)
            {
                _loggedTouchdown = true;
                PluginFiles.Log("descent " + _vessel.vesselName + ": " + spot.Describe() + "; " + (_guide.DeltaVLeft is double left ? F(left) + " m/s" : "unknown") + " delta-v left");
            }
            if (_csv == null || now < _nextRow)
            {
                return;
            }
            _nextRow = now + RowInterval;
            LandingPrediction? p = _guide.Prediction;
            Write(string.Join(",",
                F(now - _start), _guide.Phase.ToString(), F(_vessel.altitude), F(agl), F(_vessel.verticalSpeed), F(_vessel.horizontalSrfSpeed), F(offset), F(_guide.Miss),
                F(_vessel.latitude), F(_vessel.longitude), p != null ? F(p.Latitude * UtilMath.Rad2Deg) : "", p != null ? F(p.Longitude * UtilMath.Rad2Deg) : "",
                F(command.Throttle), F(_throttle), command.Direction.Magnitude > 0 ? F(Degrees(input.Forward, command.Direction)) : "", _attitude is CoreVector a ? F(Degrees(input.Forward, a)) : "",
                _settling ? "1" : "0", Steering.Braking(_vessel) ? "1" : "0", F(input.MaxThrust / 1000), F(_vessel.totalMass), _vessel.currentStage.ToString(CultureInfo.InvariantCulture),
                F(_vessel.angularVelocity.magnitude * Mathf.Rad2Deg), double.IsNaN(floor) ? "" : F(floor), _guide.Stopping ? "1" : "0"));
        }

        /// <summary>Where it came down, measured now: the predicted miss stops updating once the final descent begins.</summary>
        private string Landed()
        {
            double lat = _vessel.latitude * UtilMath.Deg2Rad;
            double lon = _vessel.longitude * UtilMath.Deg2Rad;
            double fromTarget = SiteSurveyor.Distance(lat, lon, _target.Latitude, _target.Longitude, _body.Radius);
            double slope = SiteSurveyor.SpotSlope(_terrain, _body.Radius, lat, lon) * UtilMath.Rad2Deg;
            string aim = _guide.Touchdown is TouchdownSpot spot && spot.Choice != TouchdownChoice.Target
                ? ", " + SiteSurveyor.Distance(lat, lon, spot.Latitude, spot.Longitude, _body.Radius).ToString("0") + " m from the spot it picked"
                : "";
            string note = "landed " + fromTarget.ToString("0") + " m from the target" + aim + " on ground sloping " + slope.ToString("0.0") + " deg, at " + _vessel.srfSpeed.ToString("0.0") + " m/s; SAS holds upright";
            PluginFiles.Log("descent " + _vessel.vesselName + ": " + note);
            return note;
        }

        private void Write(string line)
        {
            if (_csv == null)
            {
                return;
            }
            try
            {
                _csv.WriteLine(line);
            }
            catch (IOException)
            {
                _csv = null;
            }
        }

        private void CloseLog()
        {
            try
            {
                _csv?.Dispose();
            }
            catch (IOException)
            {
            }
            _csv = null;
        }

        private static double Degrees(CoreVector a, CoreVector b) =>
            Math.Acos(Math.Max(-1, Math.Min(1, CoreVector.Dot(a.Normalized, b.Normalized)))) * UtilMath.Rad2Deg;

        private static string F(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);

        private void Drive(FlightCtrlState state)
        {
            state.mainThrottle = _throttle;
        }
    }
}
