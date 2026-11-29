using System;
using FLTCOM.Core.Landing;

namespace FLTCOM.Core.Tests
{
    /// <summary>Terrain from a height function of latitude and longitude, radians to metres.</summary>
    internal sealed class Terrain : ITerrain
    {
        private readonly Func<double, double, double> _height;

        public Terrain(Func<double, double, double> height)
        {
            _height = height;
        }

        public double Height(double latitude, double longitude) => _height(latitude, longitude);

        public static Terrain Level(double height) => new Terrain((lat, lon) => height);
    }
}
