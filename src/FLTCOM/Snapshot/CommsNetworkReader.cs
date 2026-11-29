using System;
using System.Collections.Generic;
using CommNet;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.Telemetry;

namespace FLTCOM.Snapshot
{
    /// <summary>
    /// Reads the hops of every vessel's CommNet control path and the ground stations they end at. Stations do not move
    /// on their body, so they are looked up again only every <see cref="StationRefreshSeconds"/>.
    /// </summary>
    internal sealed class CommsNetworkReader
    {
        private const float StationRefreshSeconds = 30;

        private IReadOnlyList<CommsLink> _lastLinks = Array.Empty<CommsLink>();
        private List<GroundStation> _stations = new List<GroundStation>();
        private float _stationsReadAt = float.NegativeInfinity;

        /// <summary>Null when CommNet is off in the game's settings.</summary>
        public CommsNetwork? Read(bool anyVesselLinked)
        {
            if (!CommNetScenario.CommNetEnabled)
            {
                _lastLinks = Array.Empty<CommsLink>();
                return null;
            }
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now - _stationsReadAt > StationRefreshSeconds || _stations.Count == 0 && now - _stationsReadAt > 2)
            {
                _stationsReadAt = now;
                _stations = Stations();
            }

            var known = new HashSet<string>();
            foreach (GroundStation station in _stations)
            {
                known.Add(station.Id);
            }
            var nodes = new Dictionary<CommNode, string>();
            foreach (global::Vessel vessel in FlightGlobals.Vessels)
            {
                CommNode? node = vessel != null ? vessel.connection?.Comm : null;
                if (node != null)
                {
                    nodes[node] = CommsLinks.VesselKey(vessel!.persistentId);
                }
            }

            string? Key(CommNode? node)
            {
                if (node == null)
                {
                    return null;
                }
                if (nodes.TryGetValue(node, out string? vessel))
                {
                    return vessel;
                }
                string station = CommsLinks.StationKey(node.name);
                return node.isHome && known.Contains(station) ? station : null;
            }

            var hops = new List<(string?, string?, double)>();
            foreach (global::Vessel vessel in FlightGlobals.Vessels)
            {
                CommNetVessel? connection = vessel != null ? vessel.connection : null;
                if (connection == null || !connection.IsConnectedHome || connection.ControlPath == null)
                {
                    continue;
                }
                foreach (CommLink link in connection.ControlPath)
                {
                    hops.Add((Key(link.start), Key(link.end), link.signalStrength));
                }
            }

            _lastLinks = CommsLinks.Hold(CommsLinks.Merge(hops), _lastLinks, anyVesselLinked);
            return new CommsNetwork(_stations, _lastLinks);
        }

        private static List<GroundStation> Stations()
        {
            var stations = new List<GroundStation>();
            var seen = new HashSet<string>();
            foreach (CommNetHome home in UnityEngine.Object.FindObjectsOfType<CommNetHome>())
            {
                if (home == null || string.IsNullOrEmpty(home.nodeName))
                {
                    continue;
                }
                CelestialBody? body = home.GetComponentInParent<CelestialBody>() ?? FlightGlobals.GetHomeBody();
                if (body == null)
                {
                    continue;
                }
                UnityEngine.Transform where = home.nodeTransform != null ? home.nodeTransform : home.transform;
                Vector3d position = where.position;
                double latitude = body.GetLatitude(position);
                double longitude = body.GetLongitude(position);
                longitude = ((longitude + 180) % 360 + 360) % 360 - 180;
                var station = new GroundStation(
                    CommsLinks.StationKey(home.nodeName),
                    string.IsNullOrEmpty(home.displaynodeName) ? home.nodeName : KSP.Localization.Localizer.Format(home.displaynodeName),
                    body.bodyName,
                    latitude * Math.PI / 180,
                    longitude * Math.PI / 180,
                    body.GetAltitude(position));
                if (seen.Add(station.Id))
                {
                    stations.Add(station);
                }
            }
            return stations;
        }
    }
}
