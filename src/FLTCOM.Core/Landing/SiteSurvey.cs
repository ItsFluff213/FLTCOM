using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Landing
{
    /// <summary>Ground height above sea level in metres at a latitude and an east-positive longitude, both in radians.</summary>
    public interface ITerrain
    {
        double Height(double latitude, double longitude);
    }

    /// <summary>
    /// A spot the survey looked at. Angles in radians; distance and bearing are from the target, the bearing clockwise
    /// from north. Room and area say how much level ground there is round the spot.
    /// </summary>
    public sealed class SurveyedSpot
    {
        public SurveyedSpot(double latitude, double longitude, double slope, double distance, double bearing, double room, double area)
        {
            Latitude = latitude;
            Longitude = longitude;
            Slope = slope;
            Distance = distance;
            Bearing = bearing;
            Room = room;
            Area = area;
        }

        public double Latitude { get; }

        public double Longitude { get; }

        /// <summary>Steepest ground within <see cref="SiteSurveyor.Footprint"/> of the spot, radians from the horizontal.</summary>
        public double Slope { get; }

        /// <summary>Metres along the ground from the target.</summary>
        public double Distance { get; }

        public double Bearing { get; }

        /// <summary>
        /// Radius of the level ground round the spot, metres: how far it is to the nearest ground steeper than the limit,
        /// counted up to <see cref="SpotChoice.RoomyRadius"/>. Zero on a steep spot.
        /// </summary>
        public double Room { get; }

        /// <summary>Square metres of the one stretch of level ground the spot lies in, as far as the survey read; zero on a steep spot.</summary>
        public double Area { get; }

        /// <summary>The score <see cref="SpotChoice"/> ranks the spot by; lower is better.</summary>
        public double Score => SpotChoice.Score(Distance, Room);
    }

    /// <summary>
    /// How the landing spot is chosen, the same in the briefing and in the final descent.
    /// <list type="number">
    /// <item>Flatness first: a spot steeper than the vessel stands on (<see cref="SafeSlope"/>) is never picked while a
    /// level one is in reach. Only when none is does the least steep ground win.</item>
    /// <item>Of the level spots, the nearest to the target wins, except that level ground round a spot counts as
    /// distance saved: each metre of room is worth <see cref="RoomWorth"/> metres, up to <see cref="RoomyRadius"/> of room.
    /// So a spot in the middle of a wide flat area beats a cramped one up to <see cref="MaxDetour"/> nearer, and among
    /// spots that are all roomy the nearest wins.</item>
    /// <item>On equal scores the flatter spot wins, then the nearer.</item>
    /// </list>
    /// </summary>
    public static class SpotChoice
    {
        /// <summary>Room beyond which more level ground counts for nothing, metres: a crater floor 300 m across.</summary>
        public const double RoomyRadius = 150;

        /// <summary>Metres of extra distance one metre of room is worth.</summary>
        public const double RoomWorth = 2;

        /// <summary>The farthest a roomier spot may lie beyond a cramped one and still win, metres.</summary>
        public const double MaxDetour = RoomWorth * RoomyRadius;

        public static double Score(double distance, double room) => distance - RoomWorth * Math.Min(Math.Max(0, room), RoomyRadius);

        /// <summary>The rule in words, for the briefing.</summary>
        public static string Rule(double limit) =>
            "ground steeper than " + SiteSurvey.Degrees(limit) + " is out; of the rest the nearest wins, each metre of level ground round a spot counting "
            + Briefing.F(RoomWorth, "0") + " m nearer, up to " + Briefing.F(RoomyRadius, "0") + " m of room (" + Briefing.F(MaxDetour, "0") + " m)";
    }

    /// <summary>How flat a landing target is, how much level ground lies round it, and the spot the plan should aim at instead when there is a better one.</summary>
    public sealed class SiteSurvey
    {
        public SiteSurvey(SurveyedSpot target, double limit, SurveyedSpot? flatSpot, SurveyedSpot? nearest, int samples)
        {
            Target = target;
            Limit = limit;
            FlatSpot = flatSpot;
            Nearest = nearest;
            Samples = samples;
        }

        /// <summary>The target itself, at distance zero.</summary>
        public SurveyedSpot Target { get; }

        public double Latitude => Target.Latitude;

        public double Longitude => Target.Longitude;

        /// <summary>Steepest ground within <see cref="SiteSurveyor.Footprint"/> of the target, radians.</summary>
        public double Slope => Target.Slope;

        /// <summary>Steepest ground this vessel lands on, radians: see <see cref="SafeSlope"/>.</summary>
        public double Limit { get; }

        public bool Steep => Slope > Limit;

        /// <summary>
        /// The spot <see cref="SpotChoice"/> picks when it is not the target: level ground near a steep target, or roomier
        /// level ground near a cramped one. Null when the target itself wins, or when nothing level lies within
        /// <see cref="SiteSurveyor.SearchRadius"/>.
        /// </summary>
        public SurveyedSpot? FlatSpot { get; }

        /// <summary>The nearest level spot, when it is neither the target nor <see cref="FlatSpot"/>: the one the pick passed over for room.</summary>
        public SurveyedSpot? Nearest { get; }

        /// <summary>Terrain heights read, so the cost of a survey can be checked.</summary>
        public int Samples { get; }

        /// <summary>
        /// Why the plan lands where it does, in one line: the target's ground, the pick and what it beat.
        /// <paramref name="aimedAtFlatSpot"/> says the plan moved to <see cref="FlatSpot"/>; otherwise it keeps the target.
        /// </summary>
        public string Reason(bool aimedAtFlatSpot)
        {
            string target = Steep
                ? "target slopes " + Degrees(Slope) + ", over the " + Degrees(Limit) + " this lander stands on"
                : "target is level (" + Degrees(Slope) + ", limit " + Degrees(Limit) + "), " + RoomText(Target);
            if (FlatSpot == null)
            {
                return Steep
                    ? target + "; nothing level within " + Briefing.F(SiteSurveyor.SearchRadius / 1000, "0") + " km"
                    : target + "; landing on the target";
            }
            string spot = Distance(FlatSpot.Distance) + " " + SiteSurveyor.Compass(FlatSpot.Bearing) + " (" + Degrees(FlatSpot.Slope) + ", " + RoomText(FlatSpot) + ")";
            string text = target + (aimedAtFlatSpot ? "; aiming at level ground " : "; better level ground ") + spot;
            if (Nearest != null)
            {
                text += "; nearer level ground " + Distance(Nearest.Distance) + " " + SiteSurveyor.Compass(Nearest.Bearing) + " has only " + Briefing.F(Nearest.Room, "0") + " m of room";
            }
            else if (!Steep)
            {
                text += "; the target has only " + Briefing.F(Target.Room, "0") + " m of room";
            }
            return text + (aimedAtFlatSpot ? string.Empty : "; landing on the exact spot as asked");
        }

        /// <summary>
        /// The amber lines for the briefing: one that explains a move off the target, or one that warns of a steep target
        /// the plan still lands on. Nothing for a level target the pick keeps.
        /// </summary>
        public IEnumerable<Contingency> Warnings(string vesselId, bool aimedAtFlatSpot = false)
        {
            if (aimedAtFlatSpot && FlatSpot != null)
            {
                yield return new Contingency(Severity.Amber, vesselId, "landing moved: " + Reason(true));
                yield break;
            }
            if (!Steep)
            {
                yield break;
            }
            yield return new Contingency(Severity.Amber, vesselId, "landing site slopes " + Degrees(Slope) + " (over " + Degrees(Limit) + "): the lander may tip or slide; "
                + (FlatSpot == null
                    ? "nothing flatter than " + Degrees(Limit) + " within " + Briefing.F(SiteSurveyor.SearchRadius / 1000, "0") + " km"
                    : "level ground (" + Degrees(FlatSpot.Slope) + ") " + Distance(FlatSpot.Distance) + " " + SiteSurveyor.Compass(FlatSpot.Bearing) + ": use flat spot"));
        }

        public SiteCheck Wire(bool aimedAtFlatSpot = false) =>
            new SiteCheck(Latitude, Longitude, Slope, Limit, SiteSurveyor.Footprint, SiteSurveyor.SearchRadius, Target.Room, Target.Area,
                FlatSpot == null ? null : new FlatSpot(FlatSpot.Latitude, FlatSpot.Longitude, FlatSpot.Slope, FlatSpot.Distance, FlatSpot.Bearing, FlatSpot.Room, FlatSpot.Area),
                aimedAtFlatSpot && FlatSpot != null, Reason(aimedAtFlatSpot && FlatSpot != null), SpotChoice.Rule(Limit));

        internal static string RoomText(SurveyedSpot spot) =>
            "level " + (spot.Room >= SpotChoice.RoomyRadius ? Briefing.F(SpotChoice.RoomyRadius, "0") + " m or more" : Briefing.F(spot.Room, "0") + " m") + " round, "
            + AreaText(spot.Area) + " of level ground";

        internal static string AreaText(double squareMetres) =>
            squareMetres >= 100_000 ? Briefing.F(squareMetres / 1e6, "0.00") + " km²" : Briefing.F(squareMetres / 1000, "0") + "k m²";

        internal static string Degrees(double radians) => Briefing.F(Angles.ToDegrees(radians), "0.0") + "°";

        internal static string Distance(double metres) => metres < 1000 ? Briefing.F(metres, "0") + " m" : Briefing.F(metres / 1000, "0.0") + " km";
    }

    /// <summary>
    /// The steepest ground a vessel may land on, from its stance. It tips once the ground leans past
    /// atan(edge / height), where edge is the shortest way from the centre of mass, dropped onto the ground, to the
    /// edge of the polygon its feet span, and height is the centre of mass above the feet. The allowed slope is half
    /// that, because the vessel touches down still drifting a little and bounces on its suspension, and the survey's
    /// samples, <see cref="SiteSurveyor.Baseline"/> m apart, miss rocks and dips smaller than that.
    /// </summary>
    public static class SafeSlope
    {
        /// <summary>
        /// Never more than 8°, however wide the stance: past that a lander slides on its feet before it tips, and the
        /// legs on the downhill side compress further, leaning it more than the ground does.
        /// </summary>
        public static readonly double Max = Angles.ToRadians(8);

        /// <summary>5° when the stance cannot be read (no legs, fewer than three feet, the centre of mass outside them).</summary>
        public static readonly double Default = Angles.ToRadians(5);

        /// <summary>Half the tipping angle of a stance, capped at <see cref="Max"/>; <see cref="Default"/> for a stance that does not stand.</summary>
        public static double For(double edge, double height)
        {
            if (!(edge > 0) || !(height > 0) || double.IsInfinity(edge) || double.IsInfinity(height))
            {
                return Default;
            }
            return Math.Min(Max, Math.Atan(edge / height) / 2);
        }

        /// <summary>
        /// The safe slope of feet at <paramref name="feet"/>, metres in the ground plane with the centre of mass dropped
        /// onto it at the origin, and the centre of mass <paramref name="height"/> metres above them.
        /// </summary>
        public static double Of(IReadOnlyList<(double X, double Y)> feet, double height) => For(Edge(feet) ?? 0, height);

        /// <summary>
        /// Shortest distance from the origin to the edge of the convex hull of <paramref name="feet"/>; null when the
        /// feet span no area or the origin lies outside it.
        /// </summary>
        public static double? Edge(IReadOnlyList<(double X, double Y)> feet)
        {
            List<(double X, double Y)> hull = Hull(feet);
            if (hull.Count < 3)
            {
                return null;
            }
            double nearest = double.PositiveInfinity;
            for (int i = 0; i < hull.Count; i++)
            {
                (double ax, double ay) = hull[i];
                (double bx, double by) = hull[(i + 1) % hull.Count];
                double length = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
                // Counter-clockwise hull: the origin is inside when it lies left of every edge.
                double inside = ((bx - ax) * (0 - ay) - (by - ay) * (0 - ax)) / length;
                if (inside <= 0)
                {
                    return null;
                }
                nearest = Math.Min(nearest, inside);
            }
            return nearest;
        }

        /// <summary>Andrew's monotone chain, counter-clockwise, collinear points dropped.</summary>
        private static List<(double X, double Y)> Hull(IReadOnlyList<(double X, double Y)> points)
        {
            List<(double X, double Y)> sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            if (sorted.Count < 3)
            {
                return sorted;
            }
            var hull = new List<(double X, double Y)>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = hull.Count;
                foreach ((double X, double Y) p in sorted)
                {
                    while (hull.Count >= start + 2 && Cross(hull[hull.Count - 2], hull[hull.Count - 1], p) <= 0)
                    {
                        hull.RemoveAt(hull.Count - 1);
                    }
                    hull.Add(p);
                }
                hull.RemoveAt(hull.Count - 1);
                sorted.Reverse();
            }
            return hull;
        }

        private static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
    }

    /// <summary>Why the final descent lands where it does.</summary>
    public enum TouchdownChoice
    {
        /// <summary>The target: level, in reach and the best by <see cref="SpotChoice"/>, or the player asked for the exact spot.</summary>
        Target,

        /// <summary>Level ground in reach that <see cref="SpotChoice"/> ranks above the target.</summary>
        Level,

        /// <summary>Nothing level in reach: the least steep spot.</summary>
        Least,
    }

    /// <summary>Where the final descent puts the vessel down, chosen once as it begins. Angles in radians, distances in metres along the ground.</summary>
    public sealed class TouchdownSpot
    {
        public TouchdownSpot(TouchdownChoice choice, double latitude, double longitude, double altitude, double slope, double targetSlope, double fromVessel, double fromTarget,
            double reach, double limit, double room, double area, int samples)
        {
            Choice = choice;
            Latitude = latitude;
            Longitude = longitude;
            Altitude = altitude;
            Slope = slope;
            TargetSlope = targetSlope;
            FromVessel = fromVessel;
            FromTarget = fromTarget;
            Reach = reach;
            Limit = limit;
            Room = room;
            Area = area;
            Samples = samples;
        }

        public TouchdownChoice Choice { get; }

        public double Latitude { get; }

        public double Longitude { get; }

        /// <summary>Ground height there above sea level.</summary>
        public double Altitude { get; }

        public double Slope { get; }

        public double TargetSlope { get; }

        public double FromVessel { get; }

        public double FromTarget { get; }

        public double Reach { get; }

        public double Limit { get; }

        /// <summary>Radius of level ground round the spot, metres, as <see cref="SurveyedSpot.Room"/>.</summary>
        public double Room { get; }

        /// <summary>Square metres of the stretch of level ground the spot lies in.</summary>
        public double Area { get; }

        public int Samples { get; }

        public string Describe() =>
            Choice switch
            {
                TouchdownChoice.Target => "landing on the target",
                TouchdownChoice.Level => "diverting to level ground",
                _ => "nothing level within reach, landing on the least steep ground",
            }
            + ": slope " + SiteSurvey.Degrees(Slope) + " (limit " + SiteSurvey.Degrees(Limit) + "), target slope " + SiteSurvey.Degrees(TargetSlope)
            + (Choice == TouchdownChoice.Least ? string.Empty : ", level " + Briefing.F(Room, "0") + " m round, " + SiteSurvey.AreaText(Area))
            + "; " + SiteSurvey.Distance(FromVessel) + " from the vessel, " + SiteSurvey.Distance(FromTarget) + " from the target, reach " + SiteSurvey.Distance(Reach)
            + "; " + Samples + " terrain samples";
    }

    /// <summary>
    /// Reads the ground around a landing target from terrain heights. The slope at a point comes from central
    /// differences <see cref="Baseline"/> metres either side, north-south and east-west; a spot's slope is the steepest
    /// of those at the spot and on a ring <see cref="Footprint"/> metres round it, since the final descent puts the
    /// lander down somewhere in that circle, not on the exact point. A grid of such points around the target shows
    /// which ground is level and how the level ground hangs together, and <see cref="SpotChoice"/> picks from it.
    /// </summary>
    public static class SiteSurveyor
    {
        /// <summary>Radius round a spot whose ground has to be flat: the touchdown scatter of the final descent.</summary>
        public const double Footprint = 20;

        /// <summary>Half the spacing of the height samples behind one slope reading, metres: about a lander's stance.</summary>
        public const double Baseline = 5;

        /// <summary>How far from the target the briefing's survey looks, metres.</summary>
        public const double SearchRadius = 3000;

        /// <summary>Grid spacing of the briefing's survey, metres: about 2 900 points, 12 000 height samples.</summary>
        public const double SurveyCell = 100;

        /// <summary>Finest grid spacing of the final descent's survey, metres.</summary>
        public const double MinTouchdownCell = 25;

        /// <summary>
        /// Grid points from the vessel to the edge of its reach in the final descent: 16 keeps one survey near 5 500
        /// height samples, a single physics frame's worth, whatever the reach.
        /// </summary>
        public const int TouchdownCells = 16;

        private const int FootprintPoints = 8;

        /// <summary>Most spots whose footprint is read before the pick gives up on the level grid points.</summary>
        private const int MaxFootprintChecks = 40;

        /// <summary>
        /// Surveys a target on a body of <paramref name="radius"/> metres for a vessel that stands on up to
        /// <paramref name="limit"/>: the target's ground, and the spot <see cref="SpotChoice"/> picks within
        /// <see cref="SearchRadius"/> when it is better than the target.
        /// </summary>
        public static SiteSurvey Survey(ITerrain terrain, double radius, double latitude, double longitude, double limit)
        {
            var counted = new CountingTerrain(terrain);
            var map = LevelMap.Read(counted, radius, latitude, longitude, SearchRadius, SurveyCell, limit);
            double slope = SpotSlope(counted, radius, latitude, longitude);
            SurveyedSpot target = map.Spot(latitude, longitude, slope, latitude, longitude, limit);
            var candidates = new List<SurveyedSpot>();
            if (slope <= limit)
            {
                candidates.Add(target);
            }
            candidates.AddRange(map.LevelPoints(latitude, longitude, (lat, lon) => Distance(latitude, longitude, lat, lon, radius) <= SearchRadius));
            (SurveyedSpot? pick, SurveyedSpot? nearest) = Pick(counted, radius, candidates, target, limit);
            bool moved = pick != null && !ReferenceEquals(pick, target);
            return new SiteSurvey(target, limit, moved ? pick : null, moved && nearest != null && !ReferenceEquals(nearest, pick) && !ReferenceEquals(nearest, target) ? nearest : null, counted.Samples);
        }

        /// <summary>
        /// Where the final descent should land a vessel now over (<paramref name="latitude"/>, <paramref name="longitude"/>)
        /// that can fly <paramref name="reach"/> metres: the target when <paramref name="target"/> asks for the exact spot
        /// and it is in reach; otherwise the spot in reach <see cref="SpotChoice"/> ranks best, the target among them when
        /// it is level; otherwise the least steep spot in reach.
        /// </summary>
        public static TouchdownSpot Touchdown(ITerrain terrain, double radius, double latitude, double longitude, LandingTarget target, double reach, double limit)
        {
            var counted = new CountingTerrain(terrain);
            double targetSlope = SpotSlope(counted, radius, target.Latitude, target.Longitude);
            double toTarget = Distance(latitude, longitude, target.Latitude, target.Longitude, radius);
            double cell = Math.Max(MinTouchdownCell, reach / TouchdownCells);
            TouchdownSpot Spot(TouchdownChoice choice, SurveyedSpot spot) =>
                new TouchdownSpot(choice, spot.Latitude, spot.Longitude, counted.Height(spot.Latitude, spot.Longitude), spot.Slope, targetSlope,
                    Distance(latitude, longitude, spot.Latitude, spot.Longitude, radius), spot.Distance, reach, limit, spot.Room, spot.Area, counted.Samples);
            bool targetInReach = toTarget <= reach;
            if (targetInReach && target.Exact)
            {
                return Spot(TouchdownChoice.Target, new SurveyedSpot(target.Latitude, target.Longitude, targetSlope, 0, 0, 0, 0));
            }

            var map = LevelMap.Read(counted, radius, latitude, longitude, reach, cell, limit);
            bool InReach(double lat, double lon) => Distance(latitude, longitude, lat, lon, radius) <= reach;
            SurveyedSpot targetSpot = map.Spot(target.Latitude, target.Longitude, targetSlope, target.Latitude, target.Longitude, limit);
            var candidates = new List<SurveyedSpot>();
            if (targetInReach && targetSlope <= limit)
            {
                candidates.Add(targetSpot);
            }
            candidates.AddRange(map.LevelPoints(target.Latitude, target.Longitude, InReach));
            (SurveyedSpot? pick, _) = Pick(counted, radius, candidates, targetSpot, limit);
            if (pick != null)
            {
                return Spot(ReferenceEquals(pick, targetSpot) ? TouchdownChoice.Target : TouchdownChoice.Level, pick);
            }

            (double Lat, double Lon) least = map.LeastSteep(InReach) ?? (latitude, longitude);
            double leastSlope = SpotSlope(counted, radius, least.Lat, least.Lon);
            if (targetInReach && targetSlope <= leastSlope)
            {
                least = (target.Latitude, target.Longitude);
                leastSlope = targetSlope;
            }
            return Spot(TouchdownChoice.Least, new SurveyedSpot(least.Lat, least.Lon, leastSlope, Distance(least.Lat, least.Lon, target.Latitude, target.Longitude, radius),
                Bearing(target.Latitude, target.Longitude, least.Lat, least.Lon), 0, 0));
        }

        /// <summary>
        /// Ranks <paramref name="candidates"/> by <see cref="SpotChoice"/> and reads footprints down the ranking until one
        /// is level; that one is the pick. Also returns the nearest level candidate, to say what the pick passed over.
        /// </summary>
        private static (SurveyedSpot? Pick, SurveyedSpot? Nearest) Pick(ITerrain terrain, double radius, List<SurveyedSpot> candidates, SurveyedSpot target, double limit)
        {
            SurveyedSpot? Checked(SurveyedSpot spot)
            {
                if (ReferenceEquals(spot, target))
                {
                    return spot.Slope <= limit ? spot : null;
                }
                double slope = SpotSlope(terrain, radius, spot.Latitude, spot.Longitude);
                return slope <= limit ? new SurveyedSpot(spot.Latitude, spot.Longitude, slope, spot.Distance, spot.Bearing, Math.Max(Footprint, spot.Room), Math.Max(Math.PI * Footprint * Footprint, spot.Area)) : null;
            }

            SurveyedSpot? pick = null;
            int checks = 0;
            foreach (SurveyedSpot spot in candidates.OrderBy(s => s.Score).ThenBy(s => s.Slope).ThenBy(s => s.Distance))
            {
                if (checks++ >= MaxFootprintChecks)
                {
                    break;
                }
                pick = Checked(spot);
                if (pick != null)
                {
                    break;
                }
            }
            if (pick == null)
            {
                return (null, null);
            }
            SurveyedSpot? nearest = null;
            checks = 0;
            foreach (SurveyedSpot spot in candidates.Where(s => s.Distance < pick.Distance).OrderBy(s => s.Distance))
            {
                if (checks++ >= MaxFootprintChecks / 4)
                {
                    break;
                }
                nearest = Checked(spot);
                if (nearest != null)
                {
                    break;
                }
            }
            // Checked hands the target back as the same object, so callers can tell it from a grid point on the same spot.
            return (pick, nearest);
        }

        /// <summary>Slope of the ground at one point, radians from the horizontal.</summary>
        public static double PointSlope(ITerrain terrain, double radius, double latitude, double longitude) => PointReading(terrain, radius, latitude, longitude).Slope;

        /// <summary>Slope at one point and the mean of the four heights behind it.</summary>
        internal static (double Slope, double Height) PointReading(ITerrain terrain, double radius, double latitude, double longitude)
        {
            (double nLat, double nLon) = Offset(latitude, longitude, Baseline, 0, radius);
            (double sLat, double sLon) = Offset(latitude, longitude, Baseline, Math.PI, radius);
            (double eLat, double eLon) = Offset(latitude, longitude, Baseline, Math.PI / 2, radius);
            (double wLat, double wLon) = Offset(latitude, longitude, Baseline, -Math.PI / 2, radius);
            double n = terrain.Height(nLat, nLon), s = terrain.Height(sLat, sLon), e = terrain.Height(eLat, eLon), w = terrain.Height(wLat, wLon);
            double north = (n - s) / (2 * Baseline);
            double east = (e - w) / (2 * Baseline);
            return (Math.Atan(Math.Sqrt(north * north + east * east)), (n + s + e + w) / 4);
        }

        /// <summary>Steepest point slope at the spot and on the footprint ring round it.</summary>
        public static double SpotSlope(ITerrain terrain, double radius, double latitude, double longitude)
        {
            double steepest = PointSlope(terrain, radius, latitude, longitude);
            for (int i = 0; i < FootprintPoints; i++)
            {
                (double lat, double lon) = Offset(latitude, longitude, Footprint, Angles.TwoPi * i / FootprintPoints, radius);
                steepest = Math.Max(steepest, PointSlope(terrain, radius, lat, lon));
            }
            return steepest;
        }

        /// <summary>
        /// The point <paramref name="distance"/> metres along the ground from a start, on a great circle leaving at
        /// <paramref name="bearing"/> (clockwise from north). A start on a pole is moved a hair off it, where north
        /// still means something.
        /// </summary>
        public static (double Latitude, double Longitude) Offset(double latitude, double longitude, double distance, double bearing, double radius)
        {
            const double PoleMargin = 1e-7;
            double lat = Math.Max(-Math.PI / 2 + PoleMargin, Math.Min(Math.PI / 2 - PoleMargin, latitude));
            double delta = distance / radius;
            double sinLat = Math.Sin(lat) * Math.Cos(delta) + Math.Cos(lat) * Math.Sin(delta) * Math.Cos(bearing);
            double lat2 = Math.Asin(Math.Max(-1, Math.Min(1, sinLat)));
            double lon2 = longitude + Math.Atan2(Math.Sin(bearing) * Math.Sin(delta) * Math.Cos(lat), Math.Cos(delta) - Math.Sin(lat) * Math.Sin(lat2));
            return (lat2, Math.Atan2(Math.Sin(lon2), Math.Cos(lon2)));
        }

        /// <summary>Metres along the ground between two points, by the haversine formula.</summary>
        public static double Distance(double lat1, double lon1, double lat2, double lon2, double radius)
        {
            double a = Math.Sin((lat2 - lat1) / 2);
            double b = Math.Sin((lon2 - lon1) / 2);
            double h = a * a + Math.Cos(lat1) * Math.Cos(lat2) * b * b;
            return 2 * radius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
        }

        /// <summary>Initial bearing of the great circle from the first point to the second, radians clockwise from north, 0 to 2π.</summary>
        public static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            double y = Math.Sin(lon2 - lon1) * Math.Cos(lat2);
            double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(lon2 - lon1);
            return Angles.Wrap(Math.Atan2(y, x));
        }

        /// <summary>Eight-point compass name of a bearing in radians, clockwise from north.</summary>
        public static string Compass(double bearing)
        {
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            int index = (int)Math.Round(Angles.Wrap(bearing) / (Math.PI / 4)) % names.Length;
            return names[index];
        }

        private sealed class CountingTerrain : ITerrain
        {
            private readonly ITerrain _inner;

            public CountingTerrain(ITerrain inner)
            {
                _inner = inner;
            }

            public int Samples { get; private set; }

            public double Height(double latitude, double longitude)
            {
                Samples++;
                return _inner.Height(latitude, longitude);
            }
        }
    }

    /// <summary>
    /// A square grid of slope readings round a centre, <c>cell</c> metres apart east and north, read out to
    /// <c>extent</c> metres. A point is level when its own slope is within the limit and the height step to each
    /// neighbour is too, so a cliff between two level points still splits them. Level points that touch north, south,
    /// east or west form one stretch of level ground. Ground outside the grid is not known, so it counts as steep: room
    /// and area are never more than the survey saw.
    /// </summary>
    internal sealed class LevelMap
    {
        private readonly double _radius;
        private readonly double _latitude;
        private readonly double _longitude;
        private readonly double _cell;
        private readonly int _k;
        private readonly int _size;
        private readonly bool[] _known;
        private readonly bool[] _level;
        private readonly double[] _slope;
        private readonly double[] _lat;
        private readonly double[] _lon;
        private readonly int[] _region;
        private readonly List<double> _regionArea = new List<double>();

        private LevelMap(double radius, double latitude, double longitude, double cell, int k)
        {
            _radius = radius;
            _latitude = latitude;
            _longitude = longitude;
            _cell = cell;
            _k = k;
            _size = 2 * k + 1;
            int n = _size * _size;
            _known = new bool[n];
            _level = new bool[n];
            _slope = new double[n];
            _lat = new double[n];
            _lon = new double[n];
            _region = new int[n];
        }

        public static LevelMap Read(ITerrain terrain, double radius, double latitude, double longitude, double extent, double cell, double limit)
        {
            int k = Math.Max(1, (int)Math.Ceiling(extent / cell - 1e-9));
            var map = new LevelMap(radius, latitude, longitude, cell, k);
            var height = new double[map._size * map._size];
            for (int j = -k; j <= k; j++)
            {
                for (int i = -k; i <= k; i++)
                {
                    double east = i * cell, north = j * cell;
                    double distance = Math.Sqrt(east * east + north * north);
                    if (distance > extent + cell / 2)
                    {
                        continue;
                    }
                    int at = map.Index(i, j);
                    (double lat, double lon) = SiteSurveyor.Offset(latitude, longitude, distance, Math.Atan2(east, north), radius);
                    (double slope, double h) = SiteSurveyor.PointReading(terrain, radius, lat, lon);
                    map._known[at] = true;
                    map._slope[at] = slope;
                    map._lat[at] = lat;
                    map._lon[at] = lon;
                    height[at] = h;
                }
            }
            double step = Math.Tan(limit) * cell;
            for (int j = -k; j <= k; j++)
            {
                for (int i = -k; i <= k; i++)
                {
                    int at = map.Index(i, j);
                    if (!map._known[at] || map._slope[at] > limit)
                    {
                        continue;
                    }
                    bool level = true;
                    foreach ((int di, int dj) in Neighbours)
                    {
                        int ni = i + di, nj = j + dj;
                        if (map.Inside(ni, nj) && map._known[map.Index(ni, nj)] && Math.Abs(height[map.Index(ni, nj)] - height[at]) > step)
                        {
                            level = false;
                        }
                    }
                    map._level[at] = level;
                }
            }
            map.Label();
            return map;
        }

        private static readonly (int, int)[] Neighbours = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        /// <summary>A spot at (<paramref name="lat"/>, <paramref name="lon"/>) with the given footprint slope, measured from the target; room and area are zero when it is steep.</summary>
        public SurveyedSpot Spot(double lat, double lon, double slope, double targetLat, double targetLon, double limit)
        {
            double distance = SiteSurveyor.Distance(targetLat, targetLon, lat, lon, _radius);
            double bearing = distance > 0 ? SiteSurveyor.Bearing(targetLat, targetLon, lat, lon) : 0;
            if (slope > limit)
            {
                return new SurveyedSpot(lat, lon, slope, distance, bearing, 0, 0);
            }
            (double east, double north) = Local(lat, lon);
            int i = (int)Math.Round(east / _cell), j = (int)Math.Round(north / _cell);
            double area = Inside(i, j) && _level[Index(i, j)] ? _regionArea[_region[Index(i, j)] - 1] : 0;
            return new SurveyedSpot(lat, lon, slope, distance, bearing, Math.Max(SiteSurveyor.Footprint, Room(east, north)), Math.Max(Math.PI * SiteSurveyor.Footprint * SiteSurveyor.Footprint, area));
        }

        /// <summary>The level grid points <paramref name="within"/> allows, measured from the target; their slope is the point slope until a footprint is read.</summary>
        public IEnumerable<SurveyedSpot> LevelPoints(double targetLat, double targetLon, Func<double, double, bool> within)
        {
            for (int j = -_k; j <= _k; j++)
            {
                for (int i = -_k; i <= _k; i++)
                {
                    int at = Index(i, j);
                    if (!_level[at] || !within(_lat[at], _lon[at]) || SiteSurveyor.Distance(targetLat, targetLon, _lat[at], _lon[at], _radius) <= SiteSurveyor.Footprint)
                    {
                        continue;
                    }
                    double distance = SiteSurveyor.Distance(targetLat, targetLon, _lat[at], _lon[at], _radius);
                    yield return new SurveyedSpot(_lat[at], _lon[at], _slope[at], distance, distance > 0 ? SiteSurveyor.Bearing(targetLat, targetLon, _lat[at], _lon[at]) : 0,
                        Room(i * _cell, j * _cell), _regionArea[_region[at] - 1]);
                }
            }
        }

        /// <summary>The grid point with the least point slope that <paramref name="within"/> allows, or null when there is none.</summary>
        public (double Lat, double Lon)? LeastSteep(Func<double, double, bool> within)
        {
            (double Lat, double Lon)? best = null;
            double least = double.PositiveInfinity;
            for (int at = 0; at < _known.Length; at++)
            {
                if (_known[at] && _slope[at] < least && within(_lat[at], _lon[at]))
                {
                    least = _slope[at];
                    best = (_lat[at], _lon[at]);
                }
            }
            return best;
        }

        /// <summary>
        /// Metres from a point, east and north of the centre, to the nearest ground that is not level (or not read),
        /// less half a cell since the edge lies between grid points; at most <see cref="SpotChoice.RoomyRadius"/>.
        /// </summary>
        private double Room(double east, double north)
        {
            int reach = (int)Math.Ceiling((SpotChoice.RoomyRadius + _cell) / _cell) + 1;
            int ci = (int)Math.Round(east / _cell), cj = (int)Math.Round(north / _cell);
            double nearest = double.PositiveInfinity;
            for (int j = cj - reach; j <= cj + reach; j++)
            {
                for (int i = ci - reach; i <= ci + reach; i++)
                {
                    if (Inside(i, j) && _level[Index(i, j)])
                    {
                        continue;
                    }
                    double de = i * _cell - east, dn = j * _cell - north;
                    nearest = Math.Min(nearest, Math.Sqrt(de * de + dn * dn));
                }
            }
            return Math.Max(0, Math.Min(SpotChoice.RoomyRadius, nearest - _cell / 2));
        }

        /// <summary>East and north of the centre, metres, on the same azimuthal projection the grid was read on.</summary>
        private (double East, double North) Local(double lat, double lon)
        {
            double distance = SiteSurveyor.Distance(_latitude, _longitude, lat, lon, _radius);
            double bearing = SiteSurveyor.Bearing(_latitude, _longitude, lat, lon);
            return (distance * Math.Sin(bearing), distance * Math.Cos(bearing));
        }

        /// <summary>Numbers each stretch of level ground from 1 and adds up its area.</summary>
        private void Label()
        {
            var queue = new Queue<int>();
            for (int start = 0; start < _level.Length; start++)
            {
                if (!_level[start] || _region[start] != 0)
                {
                    continue;
                }
                _regionArea.Add(0);
                int id = _regionArea.Count;
                int count = 0;
                _region[start] = id;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int at = queue.Dequeue();
                    count++;
                    int i = at % _size - _k, j = at / _size - _k;
                    foreach ((int di, int dj) in Neighbours)
                    {
                        int ni = i + di, nj = j + dj;
                        if (!Inside(ni, nj))
                        {
                            continue;
                        }
                        int next = Index(ni, nj);
                        if (_level[next] && _region[next] == 0)
                        {
                            _region[next] = id;
                            queue.Enqueue(next);
                        }
                    }
                }
                _regionArea[id - 1] = count * _cell * _cell;
            }
        }

        private bool Inside(int i, int j) => i >= -_k && i <= _k && j >= -_k && j <= _k;

        private int Index(int i, int j) => (j + _k) * _size + (i + _k);
    }
}

namespace FLTCOM.Core.Landing
{
    /// <summary>Ground at one height everywhere: what the descent assumes when the game cannot read the terrain.</summary>
    public sealed class LevelTerrain : ITerrain
    {
        private readonly double _height;

        public LevelTerrain(double height)
        {
            _height = height;
        }

        public double Height(double latitude, double longitude) => _height;
    }
}
