using System;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Landing
{
    /// <summary>
    /// Walks an attitude command toward the direction guidance wants by the shortest arc, slowly enough that stock SAS
    /// stays in its holding mode. KSP 1.12's VesselSAS.CheckDamping, every physics frame, checks the vessel's turn rate
    /// on each axis; past <see cref="StockDampingRate"/> it drops the locked rotation for the vessel's own, resets its
    /// controllers and only brakes the turn. A lock moved while the vessel turns faster than that is fought every frame:
    /// SAS answers with full torque and no braking, overshoots, and the swing grows.
    /// </summary>
    public static class AttitudeSlew
    {
        /// <summary>Radians per second; stock SAS switches to braking above this on any axis.</summary>
        public const double StockDampingRate = 0.1;

        /// <summary>Radians per second, under <see cref="StockDampingRate"/> so following the command never trips it.</summary>
        public const double MaxRate = 4 * Math.PI / 180;

        /// <summary>Radians: how far the command may run ahead of where the vessel points.</summary>
        public const double MaxLead = 3 * Math.PI / 180;

        /// <summary>
        /// Stock SAS is braking a turn (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/> are the vessel's
        /// angular velocity in radians per second in its own frame) and must be left to finish before it is given a new
        /// rotation to hold.
        /// </summary>
        public static bool SasBraking(double x, double y, double z) =>
            Math.Abs(x) > StockDampingRate || Math.Abs(y) > StockDampingRate || Math.Abs(z) > StockDampingRate;

        /// <summary>
        /// The command pulled back to within <see cref="MaxLead"/> of where the vessel points. A vessel that lags its
        /// command makes SAS push with everything it has, overshoot and swing back, and the swing grows under thrust.
        /// </summary>
        public static Vector3d Leash(Vector3d command, Vector3d pointing)
        {
            Vector3d a = pointing.Normalized;
            double off = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(a, command.Normalized))));
            return off <= MaxLead ? command.Normalized : Toward(a, command, MaxLead / MaxRate);
        }

        public static Vector3d Toward(Vector3d from, Vector3d to, double dt)
        {
            Vector3d a = from.Normalized;
            Vector3d b = to.Normalized;
            double off = Math.Acos(Math.Max(-1, Math.Min(1, Vector3d.Dot(a, b))));
            double most = MaxRate * dt;
            if (off <= most)
            {
                return b;
            }
            Vector3d axis = Vector3d.Cross(a, b);
            if (axis.Magnitude < 1e-9)
            {
                axis = Vector3d.Cross(a, Math.Abs(a.Z) < 0.9 ? new Vector3d(0, 0, 1) : new Vector3d(1, 0, 0));
            }
            return Vector3d.Rotate(a, axis.Normalized, most).Normalized;
        }
    }
}
