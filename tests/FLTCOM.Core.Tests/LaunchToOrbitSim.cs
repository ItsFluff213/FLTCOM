using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.AutoSystems;
using FLTCOM.Core.Execution;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Propulsion;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Tests
{
    /// <summary>One sim stage in firing order. Thrust in newtons, masses in kilograms.</summary>
    internal sealed class SimStage
    {
        public SimStage(double thrustVac, double ispSea, double ispVac, double fuel, double dropped)
        {
            ThrustVac = thrustVac;
            IspSea = ispSea;
            IspVac = ispVac;
            Fuel = fuel;
            Dropped = dropped;
        }

        public double ThrustVac { get; }

        public double IspSea { get; }

        public double IspVac { get; }

        public double Fuel { get; set; }

        /// <summary>Dry mass this stage leaves behind when it separates.</summary>
        public double Dropped { get; }

        public SimStage Copy() => new SimStage(ThrustVac, IspSea, IspVac, Fuel, Dropped);
    }

    internal sealed class SimVessel
    {
        public SimVessel(string name, double payload, double dragArea, double slewRate, params SimStage[] stages)
        {
            Name = name;
            Payload = payload;
            DragArea = dragArea;
            SlewRate = slewRate;
            Stages = stages;
        }

        public string Name { get; }

        /// <summary>Mass left when every stage is gone, kilograms.</summary>
        public double Payload { get; }

        /// <summary>Drag coefficient times reference area, square metres.</summary>
        public double DragArea { get; }

        /// <summary>The fastest the vessel turns, degrees per second of physics time.</summary>
        public double SlewRate { get; }

        public IReadOnlyList<SimStage> Stages { get; }
    }

    /// <summary>
    /// A game clock that jumps ahead of physics. Every <see cref="Every"/> seconds of clock time in the air (every
    /// <see cref="EveryInVacuum"/> above it) the universal time leaps by <see cref="Size"/> seconds while the vessel
    /// stays where it was, as Luna Multiplayer's time sync does when the client runs slower than the server.
    /// </summary>
    internal sealed class ClockJumps
    {
        public ClockJumps(double every, double size, double? everyInVacuum = null)
        {
            Every = every;
            Size = size;
            EveryInVacuum = everyInVacuum ?? every;
        }

        public double Every { get; }

        public double EveryInVacuum { get; }

        public double Size { get; }
    }

    internal sealed class SimResult
    {
        public double AscentApoapsis { get; set; }

        public double AscentPeriapsis { get; set; }

        public double Periapsis { get; set; }

        public double Apoapsis { get; set; }

        public double PlannedDeltaV { get; set; }

        public double BurnDeltaV { get; set; }

        public double BurnSeconds { get; set; }

        public double IgnitionBeforeNode { get; set; }

        public double Lag { get; set; }

        public string Note { get; set; } = "";

        public List<string> Trace { get; } = new List<string>();

        public override string ToString() =>
            "ascent Ap " + (AscentApoapsis / 1000).ToString("0.0") + " km Pe " + (AscentPeriapsis / 1000).ToString("0") + " km; planned " + PlannedDeltaV.ToString("0") + " m/s, flown "
            + BurnDeltaV.ToString("0") + " m/s in " + BurnSeconds.ToString("0") + " s (ignition " + IgnitionBeforeNode.ToString("0") + " s before the node, clock lag " + Lag.ToString("0.0")
            + " s); " + Note + "; final Pe " + (Periapsis / 1000).ToString("0.0") + " km Ap " + (Apoapsis / 1000).ToString("0.0") + " km";
    }

    /// <summary>
    /// Headless launch to orbit around Kerbin. It drives the real Core <see cref="AscentGuide"/> up through the air,
    /// plans the finishing burn the way the plugin's Runner.AfterAscent does (<see cref="BriefingBuilder.Build"/> on a
    /// <see cref="VesselTask"/> made from the sim state), and flies that burn with a port of the plugin's
    /// src/FLTCOM/Guidance/NodeExecutor.cs. A launch's in-plane burn steers on <see cref="ShapeBurn"/> from the live
    /// state, as the plugin does; any other burn flies a KSP-style maneuver node: the node's next patch is fixed when
    /// the node is made, and the remaining burn is that patch's velocity at the node time minus the vessel orbit's.
    /// Staging uses the Core <see cref="StagingRule"/>. The vessel turns at a limited rate, as stock SAS does.
    /// </summary>
    internal static class LaunchToOrbitSim
    {
        public static readonly CentralBody Kerbin = new CentralBody("Kerbin", 3.5316e12, 600_000, 70_000, 6_767, 84_159_286, KerbinDay);

        private const double KerbinDay = 21_549.425;
        private const double G0 = 9.80665;
        private const double Dt = 0.02;
        private const double PadAltitude = 70;
        private const double SeaLevelDensity = 1.225;

        /// <summary>
        /// Kerbin air density in kg/m3 against altitude, read back from the dynamic pressure and surface speed the ascent
        /// recorder logged on the moon goon flights (evidence-2026-11-27). Interpolated in log space, falling to zero at 70 km.
        /// </summary>
        private static readonly (double Altitude, double Density)[] Air =
        {
            (0, 1.225), (2_633, 0.808), (5_241, 0.579), (7_947, 0.398), (10_744, 0.243), (13_588, 0.141), (16_548, 0.0794),
            (19_104, 0.0476), (22_023, 0.0269), (24_574, 0.0164), (27_490, 0.00931), (30_305, 0.00539), (33_151, 0.00322),
            (35_969, 0.00194), (38_558, 0.00125), (41_518, 0.00080), (44_405, 0.00053), (47_236, 0.00034), (50_029, 0.00022),
            (52_739, 0.00014), (55_382, 0.00009), (58_053, 0.00006), (60_659, 0.00003), (70_000, 0),
        };

        public static double Density(double altitude)
        {
            if (altitude <= 0)
            {
                return SeaLevelDensity;
            }
            for (int i = 1; i < Air.Length; i++)
            {
                if (altitude < Air[i].Altitude)
                {
                    (double a0, double d0) = Air[i - 1];
                    (double a1, double d1) = Air[i];
                    double f = (altitude - a0) / (a1 - a0);
                    return d1 <= 0 ? d0 * (1 - f) : d0 * Math.Pow(d1 / d0, f);
                }
            }
            return 0;
        }
        private const double InverseRotationAltitude = 100_000;
        private const double StageDelay = 0.5;
        private static readonly double KscLatitude = Angles.ToRadians(-0.0972);

        // NodeExecutor constants, src/FLTCOM/Guidance/NodeExecutor.cs.
        private const double Tolerance = 0.1;
        private const double FinalPhase = 1.5;
        private const double IgniteAngle = 5;
        private const double CutAngle = 15;

        public static SimResult Fly(SimVessel design, LaunchTarget target, ClockJumps? jumps = null)
        {
            var sim = new State(design, jumps);
            var result = new SimResult();
            double mu = Kerbin.GravParameter;

            var site = new LaunchSite(KscLatitude, Angles.ToRadians(30), PadAltitude, KerbinDay, 0);
            LaunchPlane plane = LaunchWindow.Find(site, target.Inclination, target.Lan, 0);
            LaunchSite pad = site.At(plane.LaunchUt);
            sim.Ut = plane.LaunchUt;
            sim.R = pad.Position(Kerbin.Radius);
            sim.V = pad.Velocity(Kerbin.Radius);
            sim.Attitude = sim.R.Normalized;
            var guide = new AscentGuide(Kerbin, target, plane, pad.RotationRate, PadAltitude);

            while (true)
            {
                Require(sim.Ut < plane.LaunchUt + 1200, "the ascent never left the air");
                AscentCommand cmd = guide.Step(new AscentInput(sim.Ut, sim.Altitude, sim.DynamicPressure, sim.StateVector));
                if (cmd.Phase == AscentPhase.Done)
                {
                    break;
                }
                sim.Step(cmd.Throttle, Enu.At(sim.R).FromLocal(cmd.Direction).Normalized, true);
            }

            OrbitElements reached = OrbitElements.FromState(mu, sim.StateVector, sim.Ut);
            result.AscentApoapsis = reached.ApoapsisRadius - Kerbin.Radius;
            result.AscentPeriapsis = reached.PeriapsisRadius - Kerbin.Radius;
            result.Trace.Add("ascent done at " + (sim.Altitude / 1000).ToString("0.0") + " km, " + sim.StagesLeft + " stages left, mass " + (sim.Mass / 1000).ToString("0.00") + " t, max q " + (sim.MaxDynamicPressure / 1000).ToString("0.0") + " kPa, " + sim.Speed.ToString("0") + " m/s, clock lag " + sim.Lag.ToString("0") + " s");

            var task = new VesselTask("sim", design.Name, Kerbin, reached, sim.Budget(), new List<int?> { null });
            Briefing plan = BriefingBuilder.Build(design.Name, OrbitChange.Launch(target), new[] { task }, sim.Ut);
            Require(plan.Burns.Count > 0, "no finishing burn planned: " + string.Join("; ", plan.Contingencies.Select(c => c.Text)));
            PlannedBurn burn = plan.Burns[0];
            result.PlannedDeltaV = plan.RequiredDeltaV;
            result.IgnitionBeforeNode = burn.NodeUt - burn.StartUt;
            result.Trace.Add("planned " + burn.Label + ": node T+" + (burn.NodeUt - sim.Ut).ToString("0.0") + " s, start T+" + (burn.StartUt - sim.Ut).ToString("0.0") + " s, " + burn.Duration.ToString("0.0") + " s, prograde " + burn.Prograde.ToString("0.0") + " m/s");

            double lagStart = sim.Lag;
            Node? node = null;
            bool burning = false;
            bool holding = false;
            Vector3d initialDirection = default;
            double initialDeltaV = 0;
            double deadline = 0;
            double ignitionUt = 0;
            double done = 0;
            double alignFrom = burn.StartUt - IgnitionTiming.TurnFloor;
            (double Periapsis, double Apoapsis)? shape = ShapeBurn.Target(burn);
            while (true)
            {
                Require(sim.Altitude > 0, "crashed during the finishing burn");
                if (sim.Ut < alignFrom)
                {
                    sim.Step(0, sim.Attitude, false);
                    continue;
                }
                node ??= new Node(mu, sim, burn);
                Vector3d burnVector = shape is { } aim ? ShapeBurn.VelocityToGain(mu, aim.Periapsis, aim.Apoapsis, sim.StateVector) : node.BurnVector(sim);
                if (sim.Ut < burn.StartUt)
                {
                    sim.Step(0, burnVector.Normalized, false);
                    continue;
                }
                if (!burning)
                {
                    burning = true;
                    ignitionUt = sim.Ut;
                    initialDirection = burnVector.Normalized;
                    initialDeltaV = burnVector.Magnitude;
                    deadline = sim.Ut + 2 * burn.Duration + 60;
                }
                double remaining = burnVector.Magnitude;
                done = Math.Max(0, initialDeltaV - remaining);
                if (remaining < Tolerance || Vector3d.Dot(burnVector, initialDirection) < 0)
                {
                    result.Note = "burn complete, " + remaining.ToString("0.00") + " m/s left";
                    break;
                }
                if (sim.Ut > deadline)
                {
                    result.Note = "burn overran its time with " + remaining.ToString("0.0") + " m/s left";
                    break;
                }
                double acceleration = sim.MaxAcceleration;
                if (acceleration <= 0)
                {
                    Require(sim.StagesLeft > 1, "no thrust left with " + remaining.ToString("0.0") + " m/s to go");
                    sim.Step(1, holding ? sim.Attitude : burnVector.Normalized, true);
                    continue;
                }
                if (!holding && remaining < acceleration * FinalPhase)
                {
                    holding = true;
                }
                double angle = Angles.ToDegrees(Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(sim.Attitude, burnVector.Normalized)))));
                if (holding && Vector3d.Dot(burnVector, sim.Attitude) < Tolerance)
                {
                    result.Note = "burn complete, " + remaining.ToString("0.00") + " m/s left";
                    break;
                }
                double pointing = holding || angle < IgniteAngle ? 1 : angle < CutAngle && done > 0 ? 0.3 : 0;
                double throttle = pointing * Math.Max(0.02, Math.Min(1, remaining / (acceleration * FinalPhase)));
                sim.Step(throttle, holding ? sim.Attitude : burnVector.Normalized, throttle > 0);
            }

            OrbitElements final = OrbitElements.FromState(mu, sim.StateVector, sim.Ut);
            result.Periapsis = final.PeriapsisRadius - Kerbin.Radius;
            result.Apoapsis = final.ApoapsisRadius - Kerbin.Radius;
            result.BurnDeltaV = sim.DeltaVSince(ignitionUt);
            result.BurnSeconds = sim.Ut - ignitionUt;
            result.Lag = sim.Lag - lagStart;
            return result;
        }

        private static void Require(bool condition, string why)
        {
            if (!condition)
            {
                throw new InvalidOperationException(why);
            }
        }

        /// <summary>A KSP maneuver node: the planned next patch is fixed when the node is placed.</summary>
        private sealed class Node
        {
            private readonly double _mu;
            private readonly double _ut;
            private readonly Vector3d _target;

            public Node(double mu, State sim, PlannedBurn burn)
            {
                _mu = mu;
                _ut = burn.NodeUt;
                StateVector at = Kepler.Propagate(mu, sim.StateVector, _ut - sim.Ut);
                _target = at.Velocity + at.Prograde * burn.Prograde + at.Normal * burn.Normal + at.RadialOut * burn.Radial;
            }

            /// <summary>ManeuverNode.GetBurnVector: the next patch's velocity at the node time minus the vessel orbit's.</summary>
            public Vector3d BurnVector(State sim) => _target - Kepler.Propagate(_mu, sim.StateVector, _ut - sim.Ut).Velocity;
        }

        private sealed class State
        {
            private readonly SimVessel _design;
            private readonly List<SimStage> _stages;
            private readonly ClockJumps? _jumps;
            private readonly List<(double Ut, double DeltaV)> _deltaV = new List<(double, double)>();
            private int _current;
            private double _stageAt = double.NaN;
            private double _nextJump;
            private double _deltaVTotal;

            public State(SimVessel design, ClockJumps? jumps)
            {
                _design = design;
                _stages = design.Stages.Select(s => s.Copy()).ToList();
                _jumps = jumps;
                Mass = design.Payload + _stages.Sum(s => s.Fuel + s.Dropped);
                _nextJump = jumps?.Every ?? double.PositiveInfinity;
            }

            public double Ut { get; set; }

            public Vector3d R { get; set; }

            public Vector3d V { get; set; }

            public Vector3d Attitude { get; set; }

            public double Mass { get; private set; }

            /// <summary>Seconds the clock has run ahead of physics.</summary>
            public double Lag { get; private set; }

            private double _physicsTime;

            public int StagesLeft => _stages.Count - _current;

            public StateVector StateVector => new StateVector(R, V);

            public double Altitude => R.Magnitude - Kerbin.Radius;

            private Vector3d Omega => new Vector3d(0, 0, Angles.TwoPi / KerbinDay);

            /// <summary>Static pressure in atmospheres, taken as proportional to density, for the engines' Isp.</summary>
            private double Pressure => Density(Altitude) / SeaLevelDensity;

            private Vector3d Surface => V - Vector3d.Cross(Omega, R);

            public double DynamicPressure => 0.5 * Density(Altitude) * Vector3d.Dot(Surface, Surface);

            public double MaxDynamicPressure { get; private set; }

            public double Speed => Surface.Magnitude;

            private SimStage? Burning => _current < _stages.Count && _stages[_current].Fuel > 0 ? _stages[_current] : null;

            /// <summary>NodeExecutor.MaxAcceleration: rated thrust of the lit engines over the mass.</summary>
            public double MaxAcceleration => Burning is SimStage s ? s.ThrustVac / Mass : 0;

            public double DeltaVSince(double ut) => _deltaVTotal - _deltaV.Where(p => p.Ut <= ut).Select(p => p.DeltaV).DefaultIfEmpty(0).Last();

            /// <summary>The vacuum stage figures the plugin reads with FlowSimulator, in tonnes and kilonewtons.</summary>
            public IReadOnlyList<StageDeltaV> Budget()
            {
                var list = new List<StageDeltaV>();
                double mass = Mass;
                for (int i = _current; i < _stages.Count; i++)
                {
                    SimStage s = _stages[i];
                    double end = mass - s.Fuel;
                    double flow = s.ThrustVac / (s.IspVac * G0);
                    if (s.Fuel > 0)
                    {
                        list.Add(new StageDeltaV(_stages.Count - 1 - i, mass / 1000, end / 1000, s.ThrustVac / 1000, s.IspVac * G0 * Math.Log(mass / end), s.Fuel / flow));
                    }
                    mass = end - s.Dropped;
                }
                return list;
            }

            /// <summary>One physics tick: turn toward <paramref name="wanted"/>, stage, thrust along the nose, fall, drag.</summary>
            public void Step(double throttle, Vector3d wanted, bool staging)
            {
                Attitude = Slew(Attitude, wanted, Angles.ToRadians(_design.SlewRate) * Dt);
                if (staging)
                {
                    Stage();
                }

                double altitude = Altitude;
                double pressure = Pressure;
                Vector3d surface = Surface;
                double q = DynamicPressure;
                MaxDynamicPressure = Math.Max(MaxDynamicPressure, q);
                double thrust = 0;
                double flow = 0;
                if (Burning is SimStage s)
                {
                    double isp = s.IspVac + (s.IspSea - s.IspVac) * Math.Min(1, pressure);
                    flow = Math.Min(throttle * s.ThrustVac / (s.IspVac * G0), s.Fuel / Dt);
                    thrust = flow * isp * G0;
                    s.Fuel -= flow * Dt;
                }
                Vector3d gravity = R * (-Kerbin.GravParameter / Math.Pow(R.Magnitude, 3));
                Vector3d drag = surface.Magnitude > 0 ? surface.Normalized * (-q * _design.DragArea / Mass) : new Vector3d(0, 0, 0);
                Vector3d accel = Attitude * (thrust / Mass) + gravity + drag;
                if (altitude <= PadAltitude + 0.5 && Vector3d.Dot(accel, R.Normalized) + Vector3d.Dot(Omega, Omega) * R.Magnitude <= 0)
                {
                    accel = Vector3d.Cross(Omega, Vector3d.Cross(Omega, R));
                }
                V += accel * Dt;
                R += V * Dt;
                _deltaVTotal += thrust / Mass * Dt;
                _deltaV.Add((Ut, _deltaVTotal));
                Mass -= flow * Dt;
                Ut += Dt;
                _physicsTime += Dt;

                if (_physicsTime + Lag >= _nextJump && _jumps != null)
                {
                    Jump(_jumps.Size);
                    _nextJump += Altitude < Kerbin.AtmosphereHeight ? _jumps.Every : _jumps.EveryInVacuum;
                }
            }

            /// <summary>
            /// The clock leaps while the vessel stands still in the game's frame. Below the inverse-rotation altitude that
            /// frame turns with Kerbin, so the inertial state turns with it.
            /// </summary>
            private void Jump(double seconds)
            {
                Ut += seconds;
                Lag += seconds;
                if (Altitude < InverseRotationAltitude)
                {
                    double turn = Omega.Z * seconds;
                    var axis = new Vector3d(0, 0, 1);
                    R = Vector3d.Rotate(R, axis, turn);
                    V = Vector3d.Rotate(V, axis, turn);
                    Attitude = Vector3d.Rotate(Attitude, axis, turn);
                }
            }

            /// <summary>The plugin AutoStager: Core StagingRule on the stage's engines, after a short cooldown.</summary>
            private void Stage()
            {
                if (_current >= _stages.Count)
                {
                    return;
                }
                bool flamedOut = _stages[_current].Fuel <= 0;
                var view = new StagingView(flamedOut ? 0 : 1, 0, flamedOut ? 1 : 0, false, false, _current + 1 < _stages.Count);
                if (!StagingRule.ShouldStage(view))
                {
                    _stageAt = double.NaN;
                    return;
                }
                if (double.IsNaN(_stageAt))
                {
                    _stageAt = _physicsTime + StageDelay;
                    return;
                }
                if (_physicsTime >= _stageAt)
                {
                    Mass -= _stages[_current].Dropped + Math.Max(0, _stages[_current].Fuel);
                    _current++;
                    _stageAt = double.NaN;
                }
            }

            private static Vector3d Slew(Vector3d from, Vector3d to, double maxAngle)
            {
                double angle = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(from, to))));
                if (angle <= maxAngle)
                {
                    return to;
                }
                Vector3d axis = Vector3d.Cross(from, to);
                if (axis.Magnitude < 1e-12)
                {
                    return from;
                }
                return Vector3d.Rotate(from, axis.Normalized, maxAngle).Normalized;
            }
        }
    }
}
