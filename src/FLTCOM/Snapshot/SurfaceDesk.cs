using System;
using System.Diagnostics;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.Surface;
using FLTCOM.Server;

namespace FLTCOM.Snapshot
{
    /// <summary>
    /// Answers the display's surface map: relief tiles sampled from the game's terrain a few milliseconds a frame, and
    /// SCANsat altimetry coverage when SCANsat is installed. Everything goes to every client; tiles are small and the
    /// display ignores tiles for a body it is not showing.
    /// </summary>
    internal sealed class SurfaceDesk
    {
        private const double FrameBudgetMs = 2.5;

        private readonly ReliefQueue _relief = new ReliefQueue();
        private readonly CoverageClock _coverage = new CoverageClock();
        private readonly ScanSatBridge<CelestialBody> _scanSat;

        public SurfaceDesk()
        {
            _scanSat = new ScanSatBridge<CelestialBody>(FindScanSatType, PluginFiles.Log);
        }

        /// <summary>True while SCANsat is installed and readable.</summary>
        public bool ScanSat => _scanSat.Available;

        public void Handle(SurfaceRequest request, HttpServer server)
        {
            foreach (ReliefTile tile in _relief.Request(request))
            {
                server.Send(tile, false);
            }
            CelestialBody? body = FlightGlobals.GetBodyByName(request.Body);
            if (body != null && _scanSat.Available)
            {
                ScanCoverage? coverage = _coverage.Get(request.Body, UnityEngine.Time.realtimeSinceStartup, () => _scanSat.Coverage(body, body.bodyName));
                if (coverage != null)
                {
                    server.Send(coverage, false);
                }
            }
        }

        /// <summary>Samples terrain for at most <see cref="FrameBudgetMs"/> and sends the tile it finishes.</summary>
        public void Update(HttpServer server)
        {
            if (_relief.Waiting == 0)
            {
                return;
            }
            var watch = Stopwatch.StartNew();
            ReliefTile? tile = _relief.Step(Terrain, () => watch.Elapsed.TotalMilliseconds < FrameBudgetMs);
            if (tile != null)
            {
                server.Send(tile, false);
            }
        }

        private static Func<double, double, double>? Terrain(string bodyName)
        {
            CelestialBody? body = FlightGlobals.GetBodyByName(bodyName);
            if (body == null)
            {
                return null;
            }
            if (body.pqsController == null)
            {
                return (lat, lon) => 0;
            }
            return (lat, lon) => body.TerrainAltitude(lat, lon, true);
        }

        private static Type? FindScanSatType(string fullName)
        {
            foreach (AssemblyLoader.LoadedAssembly loaded in AssemblyLoader.loadedAssemblies)
            {
                if (string.Equals(loaded.name, "SCANsat", StringComparison.OrdinalIgnoreCase) && loaded.assembly != null)
                {
                    return loaded.assembly.GetType(fullName, false);
                }
            }
            return null;
        }
    }
}
