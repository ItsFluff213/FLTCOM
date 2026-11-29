using System;
using FLTCOM.Core.Missions;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Execution
{
    /// <summary>
    /// Closed-loop steering for a launch's finishing burns, which shape the orbit in its own plane. A stock maneuver
    /// node matches the planned velocity at a fixed node time, so a burn that runs late, or a game clock that jumps
    /// ahead of the vessel (Luna Multiplayer's time sync), ends on a tilted orbit with nothing left on the node. This
    /// rule asks only where the vessel is now: the velocity that puts it, from here, on an orbit of the planned size and
    /// shape. It never looks at the clock.
    /// </summary>
    public static class ShapeBurn
    {
        /// <summary>A burn with less normal thrust than this share of its delta-v stays in the plane it starts in.</summary>
        private const double PlaneShare = 0.01;

        /// <summary>
        /// The apsides, metres from the body's centre, a launch burn flies to: the orbit the plan expects after it.
        /// Null for a burn that turns the plane, ends round another body, or has no orbit planned after it, which then
        /// flies its maneuver node.
        /// </summary>
        public static (double Periapsis, double Apoapsis)? Target(PlannedBurn burn)
        {
            OrbitElements? after = burn.Expected ?? burn.OrbitAfter;
            if (after == null || burn.Body != null || Math.Abs(burn.Normal) > PlaneShare * burn.DeltaV)
            {
                return null;
            }
            return (after.PeriapsisRadius, after.ApoapsisRadius);
        }

        /// <summary>
        /// The velocity to gain now. Where the vessel is, an orbit with the target's angular momentum and energy flies
        /// at h / r across the radius and climbs or sinks at what the energy leaves; between the target's apsides that
        /// is the target orbit itself. Outside them no orbit of that shape passes here, so the radial speed asked for
        /// is zero: the vessel's height becomes an apsis and the angular momentum still matches.
        /// </summary>
        public static Vector3d VelocityToGain(double mu, double periapsisRadius, double apoapsisRadius, StateVector now)
        {
            double a = (periapsisRadius + apoapsisRadius) / 2;
            double e = (apoapsisRadius - periapsisRadius) / (apoapsisRadius + periapsisRadius);
            double h = Math.Sqrt(mu * a * (1 - e * e));
            Vector3d r = now.Position;
            double radius = r.Magnitude;
            Vector3d up = r / radius;
            Vector3d across = Vector3d.Cross(Vector3d.Cross(r, now.Velocity).Normalized, up);
            double climb = Vector3d.Dot(now.Velocity, up);
            double speed = h / radius;
            double radial2 = mu * (2 / radius - 1 / a) - speed * speed;
            double radial = radial2 > 0 ? Math.Sqrt(radial2) * (climb < 0 ? -1 : 1) : 0;
            return up * radial + across * speed - now.Velocity;
        }
    }
}
