using System;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Landing
{
    /// <summary>
    /// The high ground between the vessel and the target that the descent could come down onto, read along the great
    /// circle between them, and how high the braking must end to clear it at each distance from the target. The braking
    /// descends all the way, so ending it over the highest ground still ahead keeps the whole burn above the ground;
    /// once a ridge is behind, the end drops back toward the target.
    /// </summary>
    public sealed class Clearance
    {
        private readonly LandingBody _body;
        private readonly LandingTarget _target;
        private readonly double _spacing;
        private readonly double[] _floors;

        internal Clearance(LandingBody body, LandingTarget target, double spacing, double[] floors, double ground, double latitude, double longitude, double fromTarget)
        {
            _body = body;
            _target = target;
            _spacing = spacing;
            _floors = floors;
            Ground = ground;
            Latitude = latitude;
            Longitude = longitude;
            FromTarget = fromTarget;
        }

        /// <summary>Height above sea level of the highest of that ground.</summary>
        public double Ground { get; }

        /// <summary>Where it is, radians.</summary>
        public double Latitude { get; }

        public double Longitude { get; }

        /// <summary>Its distance before the target, metres along the ground.</summary>
        public double FromTarget { get; }

        public int Samples => _floors.Length;

        internal double Radius => _body.Radius;

        /// <summary>Altitude above sea level the braking ends above while that ground is still ahead.</summary>
        public double Floor => Ground + TerrainClearance.Margin;

        /// <summary>
        /// Altitude above sea level the braking ends above at <paramref name="position"/> (inertial, at
        /// <paramref name="ut"/>): <see cref="TerrainClearance.Margin"/> over the highest ground between there and the
        /// target, or negative infinity when none of it stands in the way.
        /// </summary>
        public double FloorAt(Vector3d position, double ut)
        {
            double distance = SiteSurveyor.Distance(_target.Latitude, _target.Longitude, _body.Latitude(position), _body.Longitude(position, ut), _body.Radius);
            return _floors[(int)Math.Min(_floors.Length - 1, Math.Ceiling(distance / _spacing))];
        }

        public string Describe() =>
            "braking ends at least " + Planning.Briefing.F(Floor, "0") + " m up to clear " + Planning.Briefing.F(Ground, "0") + " m ground "
            + SiteSurvey.Distance(FromTarget) + " before the target, at " + LandingTarget.Coordinates(Latitude, Longitude) + " (" + Samples + " terrain samples)";
    }

    public static class TerrainClearance
    {
        /// <summary>
        /// Height the braking ends above the highest ground: the same 200 m it ends above a level target, where the
        /// final descent takes over. It also covers peaks narrower than the 50 m between samples.
        /// </summary>
        public const double Margin = 200;

        private const int MaxSamples = 400;
        private const double MinSpacing = 50;

        /// <summary>
        /// Reads the ground from the target back to the vessel at <paramref name="position"/>, or returns null when
        /// none of it stands in the way. Ground stands in the way when, with <see cref="Margin"/>, it rises above half
        /// the straight line from the vessel down to <paramref name="end"/>, the altitude above sea level the braking
        /// ends at over level ground. The descent comes down above that line, so half of it leaves room for a path
        /// that sags, while a peak far back under the coast, passed kilometres up, does not hold the braking high.
        /// </summary>
        public static Clearance? Survey(ITerrain terrain, LandingBody body, Vector3d position, double ut, LandingTarget target, double end)
        {
            double latitude = body.Latitude(position);
            double longitude = body.Longitude(position, ut);
            double altitude = position.Magnitude - body.Radius;
            double length = SiteSurveyor.Distance(target.Latitude, target.Longitude, latitude, longitude, body.Radius);
            int steps = Math.Max(1, Math.Min(MaxSamples, (int)Math.Ceiling(length / MinSpacing)));
            var floors = new double[steps + 1];
            double highest = double.NegativeInfinity;
            (double Latitude, double Longitude, double FromTarget) peak = default;
            for (int i = 0; i <= steps; i++)
            {
                double share = (double)i / steps;
                (double lat, double lon) = Along(target.Latitude, target.Longitude, latitude, longitude, share);
                double ground = terrain.Height(lat, lon);
                if (ground + Margin > end + 0.5 * (altitude - end) * share && ground > highest)
                {
                    highest = ground;
                    peak = (lat, lon, share * length);
                }
                floors[i] = highest + Margin;
            }
            return double.IsNegativeInfinity(highest) ? null : new Clearance(body, target, Math.Max(1, length / steps), floors, highest, peak.Latitude, peak.Longitude, peak.FromTarget);
        }

        /// <summary>The point <paramref name="share"/> of the way along the great circle from the first point to the second, radians.</summary>
        private static (double Latitude, double Longitude) Along(double lat1, double lon1, double lat2, double lon2, double share)
        {
            double x1 = Math.Cos(lat1) * Math.Cos(lon1), y1 = Math.Cos(lat1) * Math.Sin(lon1), z1 = Math.Sin(lat1);
            double x2 = Math.Cos(lat2) * Math.Cos(lon2), y2 = Math.Cos(lat2) * Math.Sin(lon2), z2 = Math.Sin(lat2);
            double angle = Math.Acos(Math.Max(-1, Math.Min(1, x1 * x2 + y1 * y2 + z1 * z2)));
            if (angle < 1e-12)
            {
                return (lat1, lon1);
            }
            double a = Math.Sin((1 - share) * angle) / Math.Sin(angle);
            double b = Math.Sin(share * angle) / Math.Sin(angle);
            double x = a * x1 + b * x2, y = a * y1 + b * y2, z = a * z1 + b * z2;
            return (Math.Atan2(z, Math.Sqrt(x * x + y * y)), Math.Atan2(y, x));
        }
    }
}
