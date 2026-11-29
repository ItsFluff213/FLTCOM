using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.Surface;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class ReliefTests
    {
        private static SurfaceRequest Ask(string body, params (uint Level, uint X, uint Y)[] tiles) =>
            new SurfaceRequest(body, tiles.Select(t => new ReliefTileKey(t.Level, t.X, t.Y)).ToArray());

        private static Func<string, Func<double, double, double>?> Slope(List<string>? asked = null) =>
            body =>
            {
                asked?.Add(body);
                return body == "Nowhere" ? null : (lat, lon) => lat * 100;
            };

        private static ReliefTile Finish(ReliefQueue queue, Func<string, Func<double, double, double>?> terrain)
        {
            ReliefTile? tile = null;
            for (int steps = 0; tile == null; steps++)
            {
                Assert.True(steps < 10000, "the queue never finished a tile");
                tile = queue.Step(terrain, () => true);
            }
            return tile;
        }

        [Fact]
        public void LevelZeroIsTwoTilesCoveringTheGlobe()
        {
            Assert.Equal(2u, ReliefGrid.Columns(0));
            Assert.Equal(1u, ReliefGrid.Rows(0));
            Assert.Equal((88.59375, -178.59375), ReliefGrid.Sample(0, 0, 0, 0, 0));
            Assert.Equal((-88.59375, 178.59375), ReliefGrid.Sample(0, 1, 0, 63, 63));
        }

        [Theory]
        [InlineData(0u, 2u, 0u)]
        [InlineData(3u, 0u, 8u)]
        [InlineData(8u, 0u, 0u)]
        public void TilesOffTheGridAreInvalid(uint level, uint x, uint y)
        {
            Assert.False(ReliefGrid.IsValid(level, x, y));
        }

        [Fact]
        public void HeightsSurviveTheWireWithinAQuantizationStep()
        {
            double[] heights = { -1200, 0, 350.5, 7061 };
            string text = ReliefGrid.Encode(heights, out double min, out double max);
            var tile = new ReliefTile("Mun", 0, 0, 0, 2, 2, min, max, text);

            Assert.Equal(-1200, min);
            Assert.Equal(7061, max);
            double step = (max - min) / ushort.MaxValue;
            Assert.All(heights.Zip(ReliefGrid.Decode(tile), (a, b) => Math.Abs(a - b)), error => Assert.True(error <= step));
        }

        [Fact]
        public void FlatGroundEncodesAsZeroSpan()
        {
            ReliefGrid.Encode(new double[] { 5, 5, double.NaN }, out double min, out double max);
            Assert.Equal(5, min);
            Assert.Equal(5, max);
        }

        [Fact]
        public void ATileIsSampledAcrossFramesNotInOne()
        {
            var queue = new ReliefQueue();
            Assert.Empty(queue.Request(Ask("Mun", (0, 0, 0))));

            int rowsGranted = 3;
            Assert.Null(queue.Step(Slope(), () => --rowsGranted > 0));
            Assert.Equal(1, queue.Waiting);

            ReliefTile tile = Finish(queue, Slope());
            Assert.Equal("Mun", tile.Body);
            Assert.Equal(64u, tile.Width);
            Assert.Equal(0, queue.Waiting);
            // Row 0 sits near the north pole, the last row near the south pole.
            Assert.InRange(tile.MaxAltitude, 8800, 8900);
            Assert.InRange(tile.MinAltitude, -8900, -8800);
        }

        [Fact]
        public void ASampledTileIsAnsweredAtOnceNextTime()
        {
            var queue = new ReliefQueue();
            queue.Request(Ask("Mun", (1, 2, 1)));
            ReliefTile first = Finish(queue, Slope());

            var ready = queue.Request(Ask("Mun", (1, 2, 1)));

            Assert.Same(first, Assert.Single(ready));
            Assert.Equal(0, queue.Waiting);
        }

        [Fact]
        public void ANewRequestReplacesTheQueueButFinishesTheTileInHand()
        {
            var queue = new ReliefQueue();
            queue.Request(Ask("Mun", (0, 0, 0), (0, 1, 0)));
            queue.Step(Slope(), () => false);

            queue.Request(Ask("Minmus", (0, 0, 0)));

            Assert.Equal("Mun", Finish(queue, Slope()).Body);
            Assert.Equal("Minmus", Finish(queue, Slope()).Body);
            Assert.Null(queue.Step(Slope(), () => true));
        }

        [Fact]
        public void BadTilesAndUnknownBodiesAreSkipped()
        {
            var queue = new ReliefQueue();
            queue.Request(Ask("Nowhere", (0, 0, 0), (0, 5, 0), (9, 0, 0)));

            Assert.Null(queue.Step(Slope(), () => true));
            Assert.Equal(0, queue.Waiting);
        }

        [Fact]
        public void OneRequestCannotQueueTheWholeBody()
        {
            var queue = new ReliefQueue();
            var every = new List<(uint, uint, uint)>();
            for (uint x = 0; x < 32; x++)
            {
                for (uint y = 0; y < 16; y++)
                {
                    every.Add((4, x, y));
                }
            }
            queue.Request(Ask("Kerbin", every.ToArray()));

            Assert.Equal(ReliefQueue.RequestLimit, queue.Waiting);
        }
    }

    public class ScanSatBridgeTests
    {
        public sealed class FakeBody
        {
        }

        /// <summary>Stands in for SCANsat.SCANUtil: the northern hemisphere east of the prime meridian is mapped.</summary>
        public static class WorkingUtil
        {
            public static int LastType { get; private set; }

            public static bool isCovered(double lon, double lat, FakeBody body, int SCANtype)
            {
                LastType = SCANtype;
                return lat > 0 && lon > 0;
            }
        }

        public static class RenamedUtil
        {
            public static bool IsCoveredNow(double lon, double lat, FakeBody body, int SCANtype) => true;
        }

        public static class BrokenUtil
        {
            public static bool isCovered(double lon, double lat, FakeBody body, int SCANtype) => throw new NullReferenceException("controller not ready");
        }

        private static (ScanSatBridge<FakeBody> Bridge, List<string> Log) Bridge(Type? util)
        {
            var log = new List<string>();
            var bridge = new ScanSatBridge<FakeBody>(name => name == "SCANsat.SCANUtil" ? util : null, log.Add);
            return (bridge, log);
        }

        private static bool Mapped(ScanCoverage coverage, double lat, double lon)
        {
            byte[] cells = Convert.FromBase64String(coverage.Cells);
            int i = (int)(89.5 - lat) * 360 + (int)(lon + 179.5);
            return (cells[i >> 3] & (1 << (i & 7))) != 0;
        }

        [Fact]
        public void WithoutScanSatTheBridgeIsOffAndSaysNothing()
        {
            var (bridge, log) = Bridge(null);

            Assert.False(bridge.Available);
            Assert.Null(bridge.Coverage(new FakeBody(), "Mun"));
            Assert.Empty(log);
        }

        [Fact]
        public void AScanSatWithoutTheMethodIsTreatedAsAbsent()
        {
            var (bridge, log) = Bridge(typeof(RenamedUtil));

            Assert.False(bridge.Available);
            Assert.Null(bridge.Coverage(new FakeBody(), "Mun"));
            Assert.Single(log);
        }

        [Fact]
        public void CoverageIsOneBitPerDegreeFromTheNorthPole()
        {
            var (bridge, _) = Bridge(typeof(WorkingUtil));

            ScanCoverage coverage = bridge.Coverage(new FakeBody(), "Mun")!;

            Assert.True(bridge.Available);
            Assert.Equal(ScanSatBridge<FakeBody>.Altimetry, WorkingUtil.LastType);
            Assert.Equal(360u, coverage.Width);
            Assert.Equal(180u, coverage.Height);
            Assert.Equal(0.25, coverage.Fraction);
            Assert.True(Mapped(coverage, 45.5, 90.5));
            Assert.False(Mapped(coverage, -45.5, 90.5));
            Assert.False(Mapped(coverage, 45.5, -90.5));
        }

        [Fact]
        public void AThrowingScanSatTurnsTheBridgeOffAfterOneLogLine()
        {
            var (bridge, log) = Bridge(typeof(BrokenUtil));
            Assert.True(bridge.Available);
            log.Clear();

            Assert.Null(bridge.Coverage(new FakeBody(), "Mun"));
            Assert.Null(bridge.Coverage(new FakeBody(), "Mun"));

            Assert.False(bridge.Available);
            Assert.Single(log);
        }

        [Fact]
        public void ALookupThatThrowsIsTreatedAsAbsent()
        {
            var log = new List<string>();
            var bridge = new ScanSatBridge<FakeBody>(_ => throw new BadImageFormatException("bad assembly"), log.Add);

            Assert.False(bridge.Available);
            Assert.Single(log);
        }

        [Fact]
        public void CoverageIsReadAtMostEveryFewSeconds()
        {
            var clock = new CoverageClock();
            int reads = 0;
            ScanCoverage Read()
            {
                reads++;
                return new ScanCoverage("Mun", 360, 180, 0, "");
            }

            clock.Get("Mun", 100, Read);
            clock.Get("Mun", 103, Read);
            clock.Get("Minmus", 103, Read);
            clock.Get("Mun", 100 + CoverageClock.IntervalSeconds, Read);

            Assert.Equal(3, reads);
        }
    }
}
