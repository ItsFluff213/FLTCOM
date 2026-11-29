using System;
using System.Linq;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.Telemetry;
using Xunit;

namespace FLTCOM.Core.Tests
{
    public class CommsLinksTests
    {
        [Fact]
        public void TwoVesselsSharingARelayShowEachHopOnce()
        {
            // Probe 7 and probe 8 both reach home through relay 5; both paths share the relay's hop to the KSC.
            var links = CommsLinks.Merge(new (string?, string?, double)[]
            {
                ("vessel:7", "vessel:5", 0.6),
                ("vessel:5", "station:KSC", 0.9),
                ("vessel:8", "vessel:5", 0.4),
                ("vessel:5", "station:KSC", 0.9),
            });

            Assert.Equal(3, links.Count);
            Assert.Single(links, link => link.From == "station:KSC" && link.To == "vessel:5");
        }

        [Fact]
        public void AHopSeenBothWaysKeepsTheStrongerReading()
        {
            var links = CommsLinks.Merge(new (string?, string?, double)[] { ("vessel:1", "vessel:2", 0.3), ("vessel:2", "vessel:1", 0.7) });

            var link = Assert.Single(links);
            Assert.Equal(0.7, link.Strength);
        }

        [Fact]
        public void StrengthIsClampedToZeroToOne()
        {
            var links = CommsLinks.Merge(new (string?, string?, double)[] { ("vessel:1", "vessel:2", 1.4), ("vessel:3", "vessel:4", -0.2), ("vessel:5", "vessel:6", double.NaN) });

            Assert.Equal(new[] { 1.0, 0.0, 0.0 }, links.Select(link => link.Strength));
        }

        [Fact]
        public void HopsToNodesFltcomCannotNameAreDropped()
        {
            var links = CommsLinks.Merge(new (string?, string?, double)[] { ("vessel:1", null, 0.5), (null, "station:KSC", 0.5), ("vessel:2", "vessel:2", 0.5) });

            Assert.Empty(links);
        }

        [Fact]
        public void KeysNameVesselsAndStations()
        {
            Assert.Equal("vessel:42", CommsLinks.VesselKey(42));
            Assert.Equal("station:Kerbin: KSC", CommsLinks.StationKey("Kerbin: KSC"));
        }

        [Fact]
        public void AnUnsolvedNetworkKeepsTheLastLinksWhileVesselsAreHeldOnLink()
        {
            var last = new[] { new CommsLink("station:KSC", "vessel:1", 0.8) };

            Assert.Same(last, CommsLinks.Hold(Array.Empty<CommsLink>(), last, anyVesselLinked: true));
            Assert.Empty(CommsLinks.Hold(Array.Empty<CommsLink>(), last, anyVesselLinked: false));
            var fresh = new[] { new CommsLink("station:KSC", "vessel:2", 0.5) };
            Assert.Same(fresh, CommsLinks.Hold(fresh, last, anyVesselLinked: true));
        }
    }
}
