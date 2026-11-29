using System;
using FLTCOM.Core.Protocol;

namespace FLTCOM.Core.Surface
{
    /// <summary>
    /// The relief tile pyramid. Level L splits a body into 2^(L+1) columns and 2^L rows of square tiles of
    /// <see cref="TileSize"/> samples, so level 0 is two tiles covering the globe. x counts east from 180 W, y south
    /// from the north pole. Samples sit at cell centres, in degrees.
    /// </summary>
    public static class ReliefGrid
    {
        public const int TileSize = 64;
        public const uint MaxLevel = 7;

        public static uint Columns(uint level) => 2u << (int)level;

        public static uint Rows(uint level) => 1u << (int)level;

        public static bool IsValid(uint level, uint x, uint y) => level <= MaxLevel && x < Columns(level) && y < Rows(level);

        /// <summary>Latitude and longitude, in degrees, of sample (column, row) of a tile.</summary>
        public static (double LatitudeDeg, double LongitudeDeg) Sample(uint level, uint x, uint y, int column, int row)
        {
            double lon = -180 + (x + (column + 0.5) / TileSize) * 360.0 / Columns(level);
            double lat = 90 - (y + (row + 0.5) / TileSize) * 180.0 / Rows(level);
            return (lat, lon);
        }

        /// <summary>Quantizes heights between their lowest and highest into little-endian uint16, base64.</summary>
        public static string Encode(double[] heights, out double minAltitude, out double maxAltitude)
        {
            minAltitude = double.PositiveInfinity;
            maxAltitude = double.NegativeInfinity;
            foreach (double h in heights)
            {
                if (!double.IsNaN(h) && !double.IsInfinity(h))
                {
                    minAltitude = Math.Min(minAltitude, h);
                    maxAltitude = Math.Max(maxAltitude, h);
                }
            }
            if (minAltitude > maxAltitude)
            {
                minAltitude = 0;
                maxAltitude = 0;
            }

            double span = maxAltitude - minAltitude;
            var bytes = new byte[heights.Length * 2];
            for (int i = 0; i < heights.Length; i++)
            {
                double h = heights[i];
                double t = span > 0 && !double.IsNaN(h) && !double.IsInfinity(h) ? (h - minAltitude) / span : 0;
                int q = (int)Math.Round(Math.Max(0, Math.Min(1, t)) * ushort.MaxValue);
                bytes[2 * i] = (byte)(q & 0xff);
                bytes[2 * i + 1] = (byte)(q >> 8);
            }
            return Convert.ToBase64String(bytes);
        }

        /// <summary>The heights a tile carries, back in meters.</summary>
        public static double[] Decode(ReliefTile tile)
        {
            byte[] bytes = Convert.FromBase64String(tile.Heights);
            var heights = new double[bytes.Length / 2];
            double span = tile.MaxAltitude - tile.MinAltitude;
            for (int i = 0; i < heights.Length; i++)
            {
                int q = bytes[2 * i] | (bytes[2 * i + 1] << 8);
                heights[i] = tile.MinAltitude + span * q / ushort.MaxValue;
            }
            return heights;
        }
    }
}
