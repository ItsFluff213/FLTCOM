using System;
using System.Globalization;

namespace FLTCOM.Core.Planning
{
    /// <summary>One moment of the ascent, in SI units unless the name says otherwise.</summary>
    public readonly struct AscentSample
    {
        public AscentSample(
            double ut, AscentPhase phase, double altitude, double surfaceSpeed, double verticalSpeed, double mach,
            double dynamicPressure, double angleOfAttack, double commandOffAirflow, double steeringError, double pitch,
            double throttle, double twr, double mass, int stage, double control, double spinRate)
        {
            Ut = ut;
            Phase = phase;
            Altitude = altitude;
            SurfaceSpeed = surfaceSpeed;
            VerticalSpeed = verticalSpeed;
            Mach = mach;
            DynamicPressure = dynamicPressure;
            AngleOfAttack = angleOfAttack;
            CommandOffAirflow = commandOffAirflow;
            SteeringError = steeringError;
            Pitch = pitch;
            Throttle = throttle;
            Twr = twr;
            Mass = mass;
            Stage = stage;
            Control = control;
            SpinRate = spinRate;
        }

        public double Ut { get; }
        public AscentPhase Phase { get; }
        public double Altitude { get; }
        public double SurfaceSpeed { get; }
        public double VerticalSpeed { get; }
        public double Mach { get; }

        /// <summary>Pa.</summary>
        public double DynamicPressure { get; }

        /// <summary>Degrees between the nose and the surface velocity.</summary>
        public double AngleOfAttack { get; }

        /// <summary>Degrees between the commanded direction and the surface velocity: what the guide asked for.</summary>
        public double CommandOffAirflow { get; }

        /// <summary>Degrees between the nose and the commanded direction: whether SAS keeps up.</summary>
        public double SteeringError { get; }

        /// <summary>Degrees of the nose above the local horizon.</summary>
        public double Pitch { get; }

        /// <summary>0 to 1, commanded.</summary>
        public double Throttle { get; }

        /// <summary>Current thrust over weight at local gravity.</summary>
        public double Twr { get; }

        /// <summary>Tonnes.</summary>
        public double Mass { get; }

        public int Stage { get; }

        /// <summary>0 to 1, the larger of the pitch and yaw input SAS applies. 1 is out of authority.</summary>
        public double Control { get; }

        /// <summary>Degrees per second.</summary>
        public double SpinRate { get; }
    }

    /// <summary>
    /// Decides which ascent samples are worth a CSV row and keeps the numbers a one-line summary needs. A row comes
    /// every second, every 0.2 s while the vessel is unstable, and on the samples where instability starts or ends.
    /// </summary>
    public sealed class AscentRecorder
    {
        public const double UnstableAngle = 10;
        public const double UnstablePressure = 1000;
        private const double CalmInterval = 1;
        private const double UnstableInterval = 0.2;
        private const double Slack = 1e-6;

        private bool _started;
        private double _start;
        private double _lastWritten;
        private bool _unstable;

        private bool _hasMaxQ;
        private AscentSample _maxQ;
        private bool _hasMaxAoa;
        private AscentSample _maxAoa;
        private double _maxControl;
        private bool _hasFirstUnstable;
        private AscentSample _firstUnstable;

        public static string Header =>
            "t_s,phase,alt_m,speed_ms,vspeed_ms,mach,q_kPa,aoa_deg,cmd_off_air_deg,steer_err_deg,pitch_deg,throttle,twr,mass_t,stage,control,spin_dps";

        public bool Add(AscentSample s)
        {
            bool unstable = IsUnstable(s);
            bool first = !_started;
            if (first)
            {
                _started = true;
                _start = s.Ut;
            }
            if (!_hasMaxQ || s.DynamicPressure > _maxQ.DynamicPressure)
            {
                _maxQ = s;
                _hasMaxQ = true;
            }
            if (!_hasMaxAoa || s.AngleOfAttack > _maxAoa.AngleOfAttack)
            {
                _maxAoa = s;
                _hasMaxAoa = true;
            }
            _maxControl = Math.Max(_maxControl, s.Control);
            if (unstable && !_hasFirstUnstable)
            {
                _firstUnstable = s;
                _hasFirstUnstable = true;
            }

            bool changed = unstable != _unstable;
            _unstable = unstable;
            double interval = unstable ? UnstableInterval : CalmInterval;
            if (!first && !changed && s.Ut - _lastWritten < interval - Slack)
            {
                return false;
            }
            _lastWritten = s.Ut;
            return true;
        }

        public string Row(AscentSample s) => Format(s, _started ? _start : s.Ut);

        public string Summary(string vesselName)
        {
            if (!_hasMaxQ)
            {
                return "ascent log " + vesselName + ": no samples";
            }
            string text = "ascent log " + vesselName
                + ": max q " + F(_maxQ.DynamicPressure / 1000, "0.0") + " kPa at " + F(_maxQ.Altitude / 1000, "0.0") + " km, " + F(_maxQ.SurfaceSpeed, "0") + " m/s"
                + "; max AoA " + F(_maxAoa.AngleOfAttack, "0.0") + " deg at " + F(_maxAoa.Altitude / 1000, "0.0") + " km, q " + F(_maxAoa.DynamicPressure / 1000, "0.0") + " kPa"
                + "; max control " + F(_maxControl, "0.00");
            return text + (_hasFirstUnstable
                ? "; first unstable at t+" + F(_firstUnstable.Ut - _start, "0.0") + " s, " + F(_firstUnstable.Altitude / 1000, "0.0") + " km, " + F(_firstUnstable.SurfaceSpeed, "0") + " m/s, q " + F(_firstUnstable.DynamicPressure / 1000, "0.0") + " kPa"
                : "; stayed stable");
        }

        private static bool IsUnstable(AscentSample s) => s.AngleOfAttack > UnstableAngle && s.DynamicPressure > UnstablePressure;

        private static string F(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

        private static string Format(AscentSample s, double start) => string.Join(",",
            F(s.Ut - start, "0.00"),
            s.Phase.ToString(),
            F(s.Altitude, "0"),
            F(s.SurfaceSpeed, "0.0"),
            F(s.VerticalSpeed, "0.0"),
            F(s.Mach, "0.00"),
            F(s.DynamicPressure / 1000, "0.00"),
            F(s.AngleOfAttack, "0.0"),
            F(s.CommandOffAirflow, "0.0"),
            F(s.SteeringError, "0.0"),
            F(s.Pitch, "0.0"),
            F(s.Throttle, "0.00"),
            F(s.Twr, "0.00"),
            F(s.Mass, "0.00"),
            s.Stage.ToString(CultureInfo.InvariantCulture),
            F(s.Control, "0.00"),
            F(s.SpinRate, "0.0"));
    }
}
