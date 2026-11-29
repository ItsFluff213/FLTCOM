using System;
using System.Collections.Generic;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.TwoBody;
using LandingPrediction = FLTCOM.Core.Landing.LandingPrediction;
using LandingTarget = FLTCOM.Core.Landing.LandingTarget;

namespace FLTCOM.Core.Telemetry
{
    /// <summary>A waypoint as the game holds it, in degrees. Custom ones the player placed; the rest come from contracts.</summary>
    public readonly struct WaypointSighting
    {
        public WaypointSighting(string key, string name, string body, double latitudeDeg, double longitudeDeg, bool isCustom)
        {
            Key = key;
            Name = name;
            Body = body;
            LatitudeDeg = latitudeDeg;
            LongitudeDeg = longitudeDeg;
            IsCustom = isCustom;
        }

        public string Key { get; }
        public string Name { get; }
        public string Body { get; }
        public double LatitudeDeg { get; }
        public double LongitudeDeg { get; }
        public bool IsCustom { get; }
    }

    /// <summary>A landed or splashed vessel, in degrees.</summary>
    public readonly struct GroundedVessel
    {
        public GroundedVessel(uint id, string name, VesselType type, string body, double latitudeDeg, double longitudeDeg)
        {
            Id = id;
            Name = name;
            Type = type;
            Body = body;
            LatitudeDeg = latitudeDeg;
            LongitudeDeg = longitudeDeg;
        }

        public uint Id { get; }
        public string Name { get; }
        public VesselType Type { get; }
        public string Body { get; }
        public double LatitudeDeg { get; }
        public double LongitudeDeg { get; }
    }

    /// <summary>Turns what the game marks on its surfaces into the wire's marker list, in a stable order.</summary>
    public static class SurfaceMarkers
    {
        public const string LaunchPadId = "site:launchPad";
        public const string RunwayId = "site:runway";

        /// <summary>Coordinates are rounded to a micro-radian (under a meter on Kerbin) so a resting vessel's jitter is not a change.</summary>
        private const int Places = 6;

        private static readonly HashSet<VesselType> NotLandmarks = new HashSet<VesselType>
        {
            VesselType.Debris, VesselType.SpaceObject, VesselType.DroppedPart,
            VesselType.DeployedScienceController, VesselType.DeployedSciencePart, VesselType.DeployedGroundPart,
        };

        public static List<SurfaceMarker> Collect(string? homeBody, IEnumerable<WaypointSighting> waypoints, IEnumerable<GroundedVessel> vessels)
        {
            var markers = new List<SurfaceMarker>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            void Add(string id, string name, SurfaceMarkerKind kind, string body, double latitude, double longitude)
            {
                if (ids.Add(id))
                {
                    markers.Add(new SurfaceMarker(id, string.IsNullOrWhiteSpace(name) ? kind.ToString() : name.Trim(), kind, body, Latitude(latitude), Longitude(longitude)));
                }
            }

            if (homeBody != null)
            {
                Add(LaunchPadId, "KSC Launch Pad", SurfaceMarkerKind.Site, homeBody, LandingTarget.LaunchPad.Latitude, LandingTarget.LaunchPad.Longitude);
                Add(RunwayId, "KSC Runway", SurfaceMarkerKind.Site, homeBody, LandingTarget.Runway.Latitude, LandingTarget.Runway.Longitude);
            }
            foreach (WaypointSighting waypoint in waypoints)
            {
                SurfaceMarkerKind kind = waypoint.IsCustom ? SurfaceMarkerKind.Waypoint : SurfaceMarkerKind.Contract;
                Add((waypoint.IsCustom ? "waypoint:" : "contract:") + waypoint.Key, waypoint.Name, kind, waypoint.Body, Angles.ToRadians(waypoint.LatitudeDeg), Angles.ToRadians(waypoint.LongitudeDeg));
            }
            foreach (GroundedVessel vessel in vessels)
            {
                if (NotLandmarks.Contains(vessel.Type))
                {
                    continue;
                }
                bool flag = vessel.Type == VesselType.Flag;
                Add((flag ? "flag:" : "vessel:") + vessel.Id, vessel.Name, flag ? SurfaceMarkerKind.Flag : SurfaceMarkerKind.Vessel, vessel.Body, Angles.ToRadians(vessel.LatitudeDeg), Angles.ToRadians(vessel.LongitudeDeg));
            }
            markers.Sort(Order);
            return markers;
        }

        public static bool Same(IReadOnlyList<SurfaceMarker> a, IReadOnlyList<SurfaceMarker> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }
            for (int i = 0; i < a.Count; i++)
            {
                SurfaceMarker x = a[i];
                SurfaceMarker y = b[i];
                if (x.Id != y.Id || x.Name != y.Name || x.Kind != y.Kind || x.Body != y.Body || x.Latitude != y.Latitude || x.Longitude != y.Longitude)
                {
                    return false;
                }
            }
            return true;
        }

        private static int Order(SurfaceMarker a, SurfaceMarker b)
        {
            int byKind = KindRank(a.Kind).CompareTo(KindRank(b.Kind));
            if (byKind != 0)
            {
                return byKind;
            }
            int byName = string.CompareOrdinal(a.Name, b.Name);
            return byName != 0 ? byName : string.CompareOrdinal(a.Id, b.Id);
        }

        private static int KindRank(SurfaceMarkerKind kind) => kind switch
        {
            SurfaceMarkerKind.Site => 0,
            SurfaceMarkerKind.Waypoint => 1,
            SurfaceMarkerKind.Contract => 2,
            SurfaceMarkerKind.Flag => 3,
            _ => 4,
        };

        private static double Latitude(double radians) => Math.Round(Math.Max(-Math.PI / 2, Math.Min(Math.PI / 2, radians)), Places);

        /// <summary>East-positive, in (-π, π].</summary>
        private static double Longitude(double radians)
        {
            double wrapped = Angles.Wrap(radians);
            return Math.Round(wrapped > Math.PI ? wrapped - Angles.TwoPi : wrapped, Places);
        }
    }

    /// <summary>
    /// Decides when a fleet snapshot carries the marker list: when it changed, and every <see cref="RefreshEvery"/>
    /// snapshots so a display that connected since still gets it. Otherwise null, and the display keeps what it has.
    /// </summary>
    public sealed class MarkerFeed
    {
        public const int RefreshEvery = 10;

        private IReadOnlyList<SurfaceMarker>? _sent;
        private int _since;

        public MarkerList? Next(IReadOnlyList<SurfaceMarker> markers)
        {
            if (_sent != null && ++_since < RefreshEvery && SurfaceMarkers.Same(_sent, markers))
            {
                return null;
            }
            _sent = markers;
            _since = 0;
            return new MarkerList(markers);
        }
    }

    /// <summary>What a landing waypoint marks: the target the player picked, or where the craft is predicted to touch down.</summary>
    public enum LandingMarkKind
    {
        Target,
        Touchdown,
    }

    /// <summary>A stock waypoint FLTCOM places for a landing. Angles in radians. An operation has at most one mark of each kind.</summary>
    public sealed class LandingMark : IEquatable<LandingMark>
    {
        public LandingMark(string operationId, string name, string body, double latitude, double longitude, LandingMarkKind kind = LandingMarkKind.Target)
        {
            OperationId = operationId;
            Name = name;
            Body = body;
            Latitude = latitude;
            Longitude = longitude;
            Kind = kind;
        }

        public string OperationId { get; }
        public string Name { get; }
        public string Body { get; }
        public double Latitude { get; }
        public double Longitude { get; }
        public LandingMarkKind Kind { get; }

        /// <summary>True for the other mark's slot: the same operation and kind, wherever it is.</summary>
        public bool SameSlot(LandingMark other) => OperationId == other.OperationId && Kind == other.Kind;

        public bool Equals(LandingMark? other) =>
            other != null && SameSlot(other) && Name == other.Name && Body == other.Body && Latitude == other.Latitude && Longitude == other.Longitude;

        public override bool Equals(object? obj) => Equals(obj as LandingMark);

        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(OperationId) * 31 + (int)Kind;
    }

    /// <summary>A placed mark to move in place, and where to.</summary>
    public sealed class LandingMarkMove
    {
        public LandingMarkMove(LandingMark from, LandingMark to)
        {
            From = from;
            To = to;
        }

        public LandingMark From { get; }
        public LandingMark To { get; }
    }

    /// <summary>
    /// Which landing waypoints to place, move and take away. Only marks FLTCOM placed itself are ever moved or taken
    /// away, so a waypoint the player or a contract made is never touched.
    /// </summary>
    public static class LandingWaypointPlan
    {
        /// <summary>
        /// How far a predicted touchdown has to drift before its waypoint follows, radians of arc: 20 m on the Mun,
        /// 60 m on Kerbin. Below it the waypoint stays put rather than twitching with every new prediction.
        /// </summary>
        public const double MoveAngle = 1e-4;

        private const string Prefix = "FLTCOM ";
        private const string TouchdownSuffix = " touchdown";

        /// <summary>The waypoint name for an operation's target, so the player can tell it on the map and the navball.</summary>
        public static string NameFor(string codename) => Prefix + codename + " landing";

        /// <summary>The waypoint name for an operation's predicted touchdown.</summary>
        public static string TouchdownNameFor(string codename) => Prefix + codename + TouchdownSuffix;

        /// <summary>True for a touchdown waypoint's name. Those move every few seconds, so the marker feed leaves them out.</summary>
        public static bool IsTouchdownName(string name) =>
            name.StartsWith(Prefix, StringComparison.Ordinal) && name.EndsWith(TouchdownSuffix, StringComparison.Ordinal);

        /// <summary>
        /// One target mark per approved landing that has not finished, and a touchdown mark beside it once
        /// <paramref name="touchdownOf"/> has a prediction that lands. The pad and the runway are on the home body; a
        /// custom target, and any touchdown, is on the body the vessel is at, which <paramref name="bodyOfVessel"/>
        /// gives, or null when unknown.
        /// </summary>
        public static List<LandingMark> Wanted(IEnumerable<Operation> operations, string? homeBody, Func<string, string?> bodyOfVessel, Func<string, LandingPrediction?>? touchdownOf = null)
        {
            var marks = new List<LandingMark>();
            foreach (Operation op in operations)
            {
                LandingTarget? target = op.Change.Landing;
                if (op.Change.Kind != OrbitChangeKind.Land || target == null || op.VesselIds.Count == 0 || StepMachine.IsEditable(op.State) || StepMachine.IsTerminal(op.State))
                {
                    continue;
                }
                string? vesselBody = bodyOfVessel(op.VesselIds[0]);
                string? body = target.Site == LandingSiteKind.Custom ? vesselBody : homeBody;
                if (body != null)
                {
                    marks.Add(new LandingMark(op.Id, NameFor(op.Codename), body, target.Latitude, target.Longitude));
                }
                LandingPrediction? touchdown = touchdownOf?.Invoke(op.Id);
                if (touchdown != null && touchdown.Landed && vesselBody != null)
                {
                    marks.Add(new LandingMark(op.Id, TouchdownNameFor(op.Codename), vesselBody, touchdown.Latitude, touchdown.Longitude, LandingMarkKind.Touchdown));
                }
            }
            return marks;
        }

        /// <summary>
        /// What to change so the placed marks match the wanted ones. A wanted mark whose slot already holds a placed
        /// mark of the same name and body is a move when it lies more than <see cref="MoveAngle"/> away, and nothing
        /// otherwise; any other difference takes the placed mark away and places the wanted one.
        /// </summary>
        public static (List<LandingMark> Add, List<LandingMark> Remove, List<LandingMarkMove> Move) Diff(IEnumerable<LandingMark> wanted, IEnumerable<LandingMark> placed)
        {
            var have = new List<LandingMark>(placed);
            var add = new List<LandingMark>();
            var remove = new List<LandingMark>();
            var move = new List<LandingMarkMove>();
            var kept = new HashSet<LandingMark>();
            foreach (LandingMark mark in wanted)
            {
                LandingMark? old = have.Find(m => m.SameSlot(mark));
                if (old == null || old.Name != mark.Name || old.Body != mark.Body)
                {
                    add.Add(mark);
                    continue;
                }
                kept.Add(old);
                if (Arc(old, mark) > MoveAngle)
                {
                    move.Add(new LandingMarkMove(old, mark));
                }
            }
            foreach (LandingMark mark in have)
            {
                if (!kept.Contains(mark))
                {
                    remove.Add(mark);
                }
            }
            return (add, remove, move);
        }

        /// <summary>Angle between two marks seen from the body's centre, radians.</summary>
        private static double Arc(LandingMark a, LandingMark b)
        {
            double cos = Math.Sin(a.Latitude) * Math.Sin(b.Latitude) + Math.Cos(a.Latitude) * Math.Cos(b.Latitude) * Math.Cos(a.Longitude - b.Longitude);
            double sin = Math.Sqrt(Math.Pow(Math.Cos(b.Latitude) * Math.Sin(a.Longitude - b.Longitude), 2)
                + Math.Pow(Math.Cos(a.Latitude) * Math.Sin(b.Latitude) - Math.Sin(a.Latitude) * Math.Cos(b.Latitude) * Math.Cos(a.Longitude - b.Longitude), 2));
            return Math.Atan2(sin, cos);
        }
    }
}
