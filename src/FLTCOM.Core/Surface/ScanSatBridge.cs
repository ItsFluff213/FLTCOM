using System;
using System.Reflection;
using FLTCOM.Core.Protocol;

namespace FLTCOM.Core.Surface
{
    /// <summary>
    /// The only place FLTCOM touches SCANsat, and only by reflection, so FLTCOM loads and runs the same without it. It
    /// binds SCANsat.SCANUtil.isCovered(double lon, double lat, CelestialBody, int type) once. A missing type or method,
    /// or any exception from SCANsat later, logs one line and turns the bridge off for the session, as if SCANsat were not
    /// installed.
    /// </summary>
    /// <typeparam name="TBody">CelestialBody in the game, a stand-in in tests.</typeparam>
    public sealed class ScanSatBridge<TBody>
        where TBody : class
    {
        public const string UtilType = "SCANsat.SCANUtil";

        /// <summary>SCANsat's AltimetryLoRes | AltimetryHiRes: either altimetry scan counts as mapped.</summary>
        public const int Altimetry = 3;

        public const int Width = 360;
        public const int Height = 180;

        private readonly Action<string> _log;
        private Func<double, double, TBody, int, bool>? _isCovered;

        /// <param name="findType">Looks a type up by full name in SCANsat's assembly; null when SCANsat is not loaded.</param>
        public ScanSatBridge(Func<string, Type?> findType, Action<string> log)
        {
            _log = log;
            try
            {
                Type? util = findType(UtilType);
                if (util == null)
                {
                    return;
                }
                MethodInfo? method = util.GetMethod(
                    "isCovered",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(double), typeof(double), typeof(TBody), typeof(int) },
                    null);
                if (method == null || method.ReturnType != typeof(bool))
                {
                    _log("SCANsat found, but SCANUtil.isCovered(double, double, CelestialBody, int) is missing; surface maps ignore SCANsat");
                    return;
                }
                _isCovered = (Func<double, double, TBody, int, bool>)Delegate.CreateDelegate(typeof(Func<double, double, TBody, int, bool>), method);
                _log("SCANsat found; surface maps show its altimetry coverage");
            }
            catch (Exception e)
            {
                _isCovered = null;
                _log("SCANsat found, but FLTCOM cannot read it (" + e.GetType().Name + ": " + e.Message + "); surface maps ignore SCANsat");
            }
        }

        public bool Available => _isCovered != null;

        /// <summary>Which degree cells of a body are mapped, or null when SCANsat is absent or just failed.</summary>
        public ScanCoverage? Coverage(TBody body, string bodyName)
        {
            var isCovered = _isCovered;
            if (isCovered == null)
            {
                return null;
            }
            try
            {
                var cells = new byte[Width * Height / 8];
                int mapped = 0;
                for (int row = 0; row < Height; row++)
                {
                    double lat = 89.5 - row;
                    for (int column = 0; column < Width; column++)
                    {
                        if (isCovered(-179.5 + column, lat, body, Altimetry))
                        {
                            int i = row * Width + column;
                            cells[i >> 3] |= (byte)(1 << (i & 7));
                            mapped++;
                        }
                    }
                }
                return new ScanCoverage(bodyName, Width, Height, (double)mapped / (Width * Height), Convert.ToBase64String(cells));
            }
            catch (Exception e)
            {
                _isCovered = null;
                Exception cause = e is TargetInvocationException { InnerException: { } inner } ? inner : e;
                _log("SCANsat failed while FLTCOM read coverage (" + cause.GetType().Name + ": " + cause.Message + "); surface maps ignore SCANsat from now on");
                return null;
            }
        }
    }
}
