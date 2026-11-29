// Ported from MechJeb2, https://github.com/MuMech/MechJeb2
// Source path: MechJeb2/MechJebModuleLandingAutopilot.cs (SafeDescentSpeedPolicy, PoweredCoastDescentSpeedPolicy,
// DecelerationEndAltitude, UseAtmosphereToBrake), modified for FLTCOM: SI units, no KSP types.
// Original notice: Copyright (C) the MechJeb2 contributors. Licensed under the GNU General Public License version 3.
using System;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Landing
{
    /// <summary>The fastest the vessel may move at a point and still stop before the ground.</summary>
    public interface IDescentSpeedPolicy
    {
        /// <param name="position">Inertial, at <paramref name="ut"/>.</param>
        /// <param name="spent">Delta-v burnt since the policy was made, m/s: a stop later in the braking has only the stages left.</param>
        double MaxAllowedSpeed(Vector3d position, Vector3d surfaceVelocity, double ut, double spent = 0);
    }

    /// <summary>
    /// The max safe speed for a full-thrust stop above the ground, with a 10 % speed margin, flown on the stages the
    /// vessel will have while it stops, each with its own thrust and fuel: see <see cref="StagedThrust.MaxSpeed(double, double, double)"/>.
    /// </summary>
    public sealed class SafeDescentSpeedPolicy : IDescentSpeedPolicy
    {
        private readonly double _terrainRadius;
        private readonly double _g;
        private readonly StagedThrust _thrust;
        private readonly Clearance? _clearance;

        /// <param name="clearance">High ground on the way, which raises the end above <paramref name="terrainRadius"/> while it is ahead.</param>
        public SafeDescentSpeedPolicy(double terrainRadius, double g, StagedThrust thrust, Clearance? clearance = null)
        {
            _terrainRadius = terrainRadius;
            _g = g;
            _thrust = thrust;
            _clearance = clearance;
        }

        public double MaxAllowedSpeed(Vector3d position, Vector3d surfaceVelocity, double ut, double spent = 0)
        {
            double altitude = position.Magnitude - DescentRules.EndRadius(_terrainRadius, _clearance, position, ut);
            double speed = surfaceVelocity.Magnitude;
            double sinDown = speed > 1e-9 ? -Vector3d.Dot(surfaceVelocity, position.Normalized) / speed : 1;
            return 0.9 * _thrust.After(spent).MaxSpeed(Math.Max(0, altitude), _g, sinDown);
        }
    }

    /// <summary>Coast through the air, then brake below the end of the deceleration with 80 % of what the stages take off by the ground.</summary>
    public sealed class PoweredCoastDescentSpeedPolicy : IDescentSpeedPolicy
    {
        private readonly double _terrainRadius;
        private readonly double _g;
        private readonly StagedThrust _thrust;
        private readonly Clearance? _clearance;

        public PoweredCoastDescentSpeedPolicy(double terrainRadius, double g, StagedThrust thrust, Clearance? clearance = null)
        {
            _terrainRadius = terrainRadius;
            _g = g;
            _thrust = thrust;
            _clearance = clearance;
        }

        public double MaxAllowedSpeed(Vector3d position, Vector3d surfaceVelocity, double ut, double spent = 0)
        {
            double end = DescentRules.EndRadius(_terrainRadius, _clearance, position, ut);
            if (end < position.Magnitude)
            {
                return double.MaxValue;
            }
            double vSpeed = Vector3d.Dot(surfaceVelocity, position.Normalized);
            double toF = (vSpeed + Math.Sqrt(vSpeed * vSpeed + 2 * _g * (position.Magnitude - end))) / _g;
            return 0.8 * Math.Max(0, _thrust.After(spent).SpeedOff(toF, _g));
        }
    }

    /// <summary>Where braking ends and which speed policy brakes, from the vessel and the air at the landing site.</summary>
    public static class DescentRules
    {
        private const double MinAtmosphereDecelerationEnd = 50;
        private const double VacuumDecelerationEnd = 200;

        /// <summary>The distance over which drag slows the vessel at the landing site, in metres.</summary>
        public static double DragLength(LandingBody body, LandingCraft craft, double landingAltitude, bool chutes)
        {
            double density = body.Density(landingAltitude);
            double area = craft.DragArea + (chutes ? craft.ChuteArea : 0);
            return density <= 0 || area <= 0 ? double.MaxValue : craft.Mass / (0.5 * density * area);
        }

        /// <summary>The air is thick enough to slow the vessel to near its terminal speed before the ground.</summary>
        public static bool UseAtmosphereToBrake(LandingBody body, LandingCraft craft, double landingAltitude) =>
            body.AtmosphereHeight > 0 && DragLength(body, craft, landingAltitude, chutes: true) < 0.7 * body.AtmosphereHeight;

        /// <summary>
        /// Altitude above sea level where the braking burn ends and the final descent begins, never below
        /// <paramref name="floor"/>: what <see cref="Clearance"/> asks over high ground between the vessel and the target.
        /// </summary>
        public static double DecelerationEndAltitude(LandingBody body, LandingCraft craft, double landingAltitude, double floor = double.NegativeInfinity)
        {
            if (!UseAtmosphereToBrake(body, craft, landingAltitude))
            {
                return Math.Max(floor, VacuumDecelerationEnd + landingAltitude);
            }
            return Math.Max(floor, Math.Max(1.1 * DragLength(body, craft, landingAltitude, chutes: true), MinAtmosphereDecelerationEnd) + landingAltitude);
        }

        /// <summary>The braking policy, or null for a vessel without thrust.</summary>
        public static IDescentSpeedPolicy? Policy(LandingBody body, LandingCraft craft, double landingAltitude, Clearance? clearance = null)
        {
            if (craft.MaxAccel <= 0)
            {
                return null;
            }
            double end = body.Radius + DecelerationEndAltitude(body, craft, landingAltitude);
            return UseAtmosphereToBrake(body, craft, landingAltitude)
                ? new PoweredCoastDescentSpeedPolicy(end, body.SurfaceGravity, craft.Thrust, clearance)
                : new SafeDescentSpeedPolicy(end, body.SurfaceGravity, craft.Thrust, clearance);
        }

        internal static double EndRadius(double radius, Clearance? clearance, Vector3d position, double ut) =>
            clearance == null ? radius : Math.Max(radius, clearance.Radius + clearance.FloorAt(position, ut));
    }
}
