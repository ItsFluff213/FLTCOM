using System;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Planning;
using FLTCOM.Core.Protocol;
using FLTCOM.Core.TwoBody;
using Xunit;
using LandingTarget = FLTCOM.Core.Landing.LandingTarget;
using TouchdownChoice = FLTCOM.Core.Landing.TouchdownChoice;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// The surface analyser: how it reads slope from terrain heights, how it measures level ground, and how it picks
    /// the landing spot (flatness first, then the nearest to the target, with room round a spot counting as distance saved).
    /// </summary>
    public class SiteSurveyTests
    {
        private const double Deg = Math.PI / 180;
        private const double Mun = 200_000;
        private const double Limit = 6 * Deg;

        /// <summary>Ground rising northward at <paramref name="degrees"/> everywhere.</summary>
        private static Terrain Tilted(double degrees) => new Terrain((lat, lon) => Math.Tan(degrees * Deg) * Mun * lat);

        /// <summary>Metres along the ground between two points.</summary>
        private static double Apart(double lat1, double lon1, double lat2, double lon2) =>
            Mun * Math.Acos(Math.Min(1, Math.Sin(lat1) * Math.Sin(lat2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Cos(lon1 - lon2)));

        /// <summary>A level disc of ground: its centre <paramref name="distance"/> metres from (0, 0) toward <paramref name="bearingDegrees"/>.</summary>
        private static (double Lat, double Lon, double Radius) Disc(double distance, double bearingDegrees, double radius)
        {
            (double lat, double lon) = SiteSurveyor.Offset(0, 0, distance, bearingDegrees * Deg, Mun);
            return (lat, lon, radius);
        }

        /// <summary>
        /// Hillside at <paramref name="degrees"/> everywhere except on the level <paramref name="discs"/>: the ground rises
        /// evenly from the rim of the nearest disc, so it is continuous and every disc lies in a hollow of its own.
        /// </summary>
        private static Terrain Hollows(double degrees, params (double Lat, double Lon, double Radius)[] discs) =>
            new Terrain((lat, lon) => Math.Tan(degrees * Deg) * discs.Min(d => Math.Max(0, Apart(lat, lon, d.Lat, d.Lon) - d.Radius)));

        private static bool Inside(SurveyedSpot spot, (double Lat, double Lon, double Radius) disc) =>
            Apart(spot.Latitude, spot.Longitude, disc.Lat, disc.Lon) <= disc.Radius - SiteSurveyor.Footprint;

        [Fact]
        public void LevelGroundIsFlatAndTheTargetIsKept()
        {
            SiteSurvey survey = SiteSurveyor.Survey(new Terrain((lat, lon) => 1234), Mun, 0.1, 0.2, Limit);

            Assert.Equal(0, survey.Slope, 9);
            Assert.False(survey.Steep);
            Assert.Null(survey.FlatSpot);
            Assert.Equal(SpotChoice.RoomyRadius, survey.Target.Room);
            Assert.Empty(survey.Warnings("v1"));
            Assert.EndsWith("; landing on the target", survey.Reason(false));
            Assert.InRange(survey.Samples, 1, 20_000);
        }

        [Theory]
        [InlineData(3)]
        [InlineData(10)]
        [InlineData(25)]
        public void AnEvenSlopeReadsAsItsAngle(double degrees)
        {
            Assert.Equal(degrees * Deg, SiteSurveyor.PointSlope(Tilted(degrees), Mun, 0.05, -1.2), 4);
            Assert.Equal(degrees * Deg, SiteSurveyor.SpotSlope(Tilted(degrees), Mun, 0.05, -1.2), 4);
        }

        [Fact]
        public void ASlopeJustUnderTheLimitPassesAndJustOverWarns()
        {
            Assert.False(SiteSurveyor.Survey(Tilted(5.9), Mun, 0, 0, Limit).Steep);
            Assert.True(SiteSurveyor.Survey(Tilted(6.1), Mun, 0, 0, Limit).Steep);
        }

        [Fact]
        public void ASteepRiseWithinTheFootprintMakesAFlatPointSteep()
        {
            // Level for 12 m north of the target, then a 20° bank: the point itself reads flat, the footprint does not.
            var bank = new Terrain((lat, lon) => Math.Max(0, Mun * lat - 12) * Math.Tan(20 * Deg));

            Assert.Equal(0, SiteSurveyor.PointSlope(bank, Mun, 0, 0), 9);
            Assert.Equal(20 * Deg, SiteSurveyor.SpotSlope(bank, Mun, 0, 0), 3);
        }

        [Fact]
        public void FlatnessComesFirstAGentlerButStillSteepSpotNearbyLoses()
        {
            // The target on a 12° hillside. 400 m north lies a broad 7° shelf, gentler than the target but over the 6° limit;
            // 1.2 km south a level hollow 300 m in radius. The level hollow wins although it is three times as far.
            var hollow = Disc(1_200, 180, 300);
            (double shelfLat, double shelfLon) = SiteSurveyor.Offset(0, 0, 400, 0, Mun);
            Terrain hollows = Hollows(12, hollow);
            var ground = new Terrain((lat, lon) =>
                Apart(lat, lon, shelfLat, shelfLon) < 350 ? 500 + Math.Tan(7 * Deg) * Mun * lat : hollows.Height(lat, lon));

            SiteSurvey survey = SiteSurveyor.Survey(ground, Mun, 0, 0, Limit);

            Assert.True(survey.Steep);
            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(survey.FlatSpot);
            Assert.True(Inside(pick, hollow), Describe(pick));
            Assert.InRange(pick.Slope, 0, Limit);
            Assert.Equal("S", SiteSurveyor.Compass(pick.Bearing));
        }

        [Fact]
        public void OfTwoRoomyHollowsTheNearerWins()
        {
            // Both hollows are 400 m in radius, wider than room counts for; the northern one is 700 m nearer.
            var north = Disc(800, 0, 400);
            var south = Disc(1_500, 180, 400);

            SiteSurvey survey = SiteSurveyor.Survey(Hollows(10, north, south), Mun, 0, 0, Limit);

            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(survey.FlatSpot);
            Assert.True(Inside(pick, north), Describe(pick));
            Assert.Equal(SpotChoice.RoomyRadius, pick.Room, 0);
            // Not the rim nearest the target but a step inside it, where the full room counts.
            Assert.InRange(pick.Distance, 400 + SpotChoice.RoomyRadius - 100, 400 + SpotChoice.RoomyRadius + 100);
        }

        [Fact]
        public void ABiggerLevelAreaWinsOverANearerCrampedOneWithinTheDetour()
        {
            // A cramped hollow 120 m in radius 300 m east, and a wide one whose rim lies 250 m west: its roomy inside, about
            // 400 m out, beats the cramped centre because 150 m of room is worth 300 m and the cramped one has under 100.
            var cramped = Disc(300, 90, 120);
            var wide = Disc(850, 270, 600);

            SiteSurvey survey = SiteSurveyor.Survey(Hollows(10, cramped, wide), Mun, 0, 0, Limit);

            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(survey.FlatSpot);
            Assert.True(Inside(pick, wide), Describe(pick));
            Assert.InRange(pick.Distance, 300, 300 + SpotChoice.MaxDetour);
            Assert.True(pick.Area > Math.PI * 600 * 600 * 0.8, Describe(pick));
            SurveyedSpot passedOver = Assert.IsType<SurveyedSpot>(survey.Nearest);
            Assert.True(passedOver.Distance < pick.Distance, Describe(passedOver));
            Assert.True(passedOver.Room < pick.Room, Describe(passedOver));
            Assert.Contains("; nearer level ground ", survey.Reason(true));
        }

        [Fact]
        public void ABiggerLevelAreaBeyondTheDetourLosesToTheNearerCrampedOne()
        {
            // The same hollows, the wide one's rim now 1.2 km west: too far for its room to make up.
            var cramped = Disc(500, 90, 120);
            var wide = Disc(1_800, 270, 600);

            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(SiteSurveyor.Survey(Hollows(10, cramped, wide), Mun, 0, 0, Limit).FlatSpot);

            Assert.True(Inside(pick, cramped), Describe(pick));
        }

        [Fact]
        public void ALevelButCrampedTargetGivesWayToRoomierGroundNextToIt()
        {
            // The target sits in a level hollow 30 m in radius, just wider than the touchdown footprint; wide level ground
            // begins 50 m north. Its roomy inside 200 m out beats the target's 20 m of room.
            var target = (Lat: 0.0, Lon: 0.0, Radius: 30.0);
            var wide = Disc(650, 0, 600);

            SiteSurvey survey = SiteSurveyor.Survey(Hollows(10, target, wide), Mun, 0, 0, Limit);

            Assert.False(survey.Steep);
            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(survey.FlatSpot);
            Assert.True(Inside(pick, wide), Describe(pick));
            Assert.True(survey.Target.Room < pick.Room);
            Assert.Contains("the target has only", survey.Reason(true));
        }

        [Fact]
        public void NoFlatGroundInReachSaysSoAndOffersNothing()
        {
            SiteSurvey survey = SiteSurveyor.Survey(Tilted(12), Mun, 0.3, 1.1, Limit);

            Assert.True(survey.Steep);
            Assert.Null(survey.FlatSpot);
            Assert.Equal("landing site slopes 12.0° (over 6.0°): the lander may tip or slide; nothing flatter than 6.0° within 3 km", Assert.Single(survey.Warnings("v1")).Text);
            Assert.EndsWith("nothing level within 3 km", survey.Reason(false));
            Assert.InRange(survey.Samples, 1, 20_000);
        }

        [Fact]
        public void ASteepTargetMovesTheLandingToThePickUnlessTheExactSpotWasAsked()
        {
            var hollow = Disc(1_000, 90, 300);
            SiteSurvey survey = SiteSurveyor.Survey(Hollows(10, hollow), Mun, 0, 0, Limit);
            SurveyedSpot pick = Assert.IsType<SurveyedSpot>(survey.FlatSpot);

            OrbitChange moved = LandingBriefing.AimAt(OrbitChange.Land(LandingTarget.At(0, 0)), survey, out bool aimed);
            OrbitChange kept = LandingBriefing.AimAt(OrbitChange.Land(LandingTarget.At(0, 0, exact: true)), survey, out bool keptAimed);

            Assert.True(aimed);
            Assert.Equal((pick.Latitude, pick.Longitude), (moved.Landing!.Latitude, moved.Landing.Longitude));
            Assert.False(keptAimed);
            Assert.Equal((0.0, 0.0), (kept.Landing!.Latitude, kept.Landing.Longitude));
            Assert.True(kept.Landing.Exact);

            Contingency movedNote = Assert.Single(survey.Warnings("v1", aimedAtFlatSpot: true));
            Assert.Equal(Severity.Amber, movedNote.Severity);
            Assert.StartsWith("landing moved: target slopes 10.0°, over the 6.0° this lander stands on; aiming at level ground ", movedNote.Text);
            Assert.EndsWith(" E", movedNote.Text.Split('(')[0].TrimEnd());
            Contingency keptNote = Assert.Single(survey.Warnings("v1"));
            Assert.StartsWith("landing site slopes 10.0° (over 6.0°): the lander may tip or slide; level ground (", keptNote.Text);
            Assert.EndsWith(": use flat spot", keptNote.Text);
        }

        [Fact]
        public void TheWireCarriesTheCheckThePickAndTheRule()
        {
            var target = new SurveyedSpot(0.1, 0.2, 9 * Deg, 0, 0, 0, 0);
            var spot = new SurveyedSpot(0.11, 0.21, 2 * Deg, 1500, 1.0, 150, 420_000);
            var survey = new SiteSurvey(target, Limit, spot, null, 99);

            SiteCheck check = survey.Wire(aimedAtFlatSpot: true);

            Assert.Equal((0.1, 0.2, 9 * Deg), (check.Latitude, check.Longitude, check.Slope));
            Assert.Equal((Limit, SiteSurveyor.Footprint, SiteSurveyor.SearchRadius), (check.Limit, check.Footprint, check.SearchRadius));
            Assert.Equal((0.11, 0.21, 2 * Deg, 1500.0, 1.0, 150.0, 420_000.0),
                (check.FlatSpot!.Latitude, check.FlatSpot.Longitude, check.FlatSpot.Slope, check.FlatSpot.Distance, check.FlatSpot.Bearing, check.FlatSpot.Room, check.FlatSpot.Area));
            Assert.True(check.AimedAtFlatSpot);
            Assert.Equal("target slopes 9.0°, over the 6.0° this lander stands on; aiming at level ground 1.5 km NE (2.0°, level 150 m or more round, 0.42 km² of level ground)", check.Reason);
            Assert.Equal("ground steeper than 6.0° is out; of the rest the nearest wins, each metre of level ground round a spot counting 2 m nearer, up to 150 m of room (300 m)", check.Rule);
            Assert.False(new SiteSurvey(target, Limit, null, null, 36).Wire(aimedAtFlatSpot: true).AimedAtFlatSpot);
            Assert.Null(new SiteSurvey(target, Limit, null, null, 36).Wire().FlatSpot);
        }

        [Theory]
        // Equal room: the nearer wins.
        [InlineData(400, 150, 800, 150, true)]
        // 100 m farther with 100 m more room: the roomier wins.
        [InlineData(400, 50, 500, 150, false)]
        // 350 m farther: more than the 300 m room can be worth.
        [InlineData(400, 0, 750, 150, true)]
        // Room past 150 m counts for nothing more.
        [InlineData(400, 150, 450, 900, true)]
        public void TheScoreTradesDistanceForRoom(double nearDistance, double nearRoom, double farDistance, double farRoom, bool nearWins) =>
            Assert.Equal(nearWins, SpotChoice.Score(nearDistance, nearRoom) < SpotChoice.Score(farDistance, farRoom));

        [Fact]
        public void ATargetOnAPoleSurveysWithoutBlowingUp()
        {
            SiteSurvey survey = SiteSurveyor.Survey(Tilted(2), Mun, Math.PI / 2, 0, Limit);

            Assert.False(double.IsNaN(survey.Slope));
            Assert.InRange(survey.Slope, 0, 3 * Deg);
        }

        [Fact]
        public void OffsetWalksAlongTheGround()
        {
            (double lat, double lon) = SiteSurveyor.Offset(0.2, 3.1, 1000, Math.PI / 2, Mun);

            Assert.Equal(1000, Apart(0.2, 3.1, lat, lon), 6);
            Assert.InRange(lon, -Math.PI, Math.PI);
            Assert.Equal(0.2 + 1000 / Mun, SiteSurveyor.Offset(0.2, 3.1, 1000, 0, Mun).Latitude, 12);
        }

        [Theory]
        [InlineData(0, "N")]
        [InlineData(44, "NE")]
        [InlineData(90, "E")]
        [InlineData(181, "S")]
        [InlineData(-90, "W")]
        [InlineData(350, "N")]
        public void CompassNamesTheNearestPoint(double degrees, string name) =>
            Assert.Equal(name, SiteSurveyor.Compass(degrees * Deg));

        [Theory]
        // A 2 m square stance, centre of mass 2 m up: tips at atan(1 / 2) = 26.6°, half is 13.3°, capped at 8°.
        [InlineData(new[] { -1.0, -1, 1, -1, 1, 1, -1, 1 }, 2, 8)]
        // A 1 m square, 4 m up: tips at atan(0.5 / 4) = 7.1°, half is 3.6°.
        [InlineData(new[] { -0.5, -0.5, 0.5, -0.5, 0.5, 0.5, -0.5, 0.5 }, 4, 3.56)]
        // Three feet 2 m out, 6 m up: the nearest edge is 1 m off, atan(1 / 6) = 9.5°, half is 4.7°.
        [InlineData(new[] { 2.0, 0, -1, 1.7320508, -1, -1.7320508 }, 6, 4.73)]
        // The same square with the centre of mass 0.8 m off centre: 0.2 m to the near edge, atan(0.1) / 2 = 2.9°.
        [InlineData(new[] { -1.8, -1, 0.2, -1, 0.2, 1, -1.8, 1 }, 2, 2.86)]
        // Centre of mass outside the feet, or feet in a line, or two feet: no stance to read.
        [InlineData(new[] { 1.0, -1, 3, -1, 3, 1, 1, 1 }, 2, 5)]
        [InlineData(new[] { -1.0, 0, 0, 0, 1, 0 }, 2, 5)]
        [InlineData(new[] { -1.0, 0, 1, 0 }, 2, 5)]
        public void TheSafeSlopeIsHalfTheTippingAngle(double[] coordinates, double height, double degrees)
        {
            var feet = new (double X, double Y)[coordinates.Length / 2];
            for (int i = 0; i < feet.Length; i++)
            {
                feet[i] = (coordinates[2 * i], coordinates[2 * i + 1]);
            }

            Assert.Equal(degrees, Angles.ToDegrees(SafeSlope.Of(feet, height)), 2);
        }

        [Fact]
        public void AStanceWithNoHeightOrNoWidthGetsTheDefault()
        {
            Assert.Equal(SafeSlope.Default, SafeSlope.For(0, 2));
            Assert.Equal(SafeSlope.Default, SafeSlope.For(1, 0));
            Assert.Equal(SafeSlope.Default, SafeSlope.For(double.NaN, 2));
        }

        [Fact]
        public void ALevelTargetInReachIsKept()
        {
            (double lat, double lon) = SiteSurveyor.Offset(0, 0, 300, 0, Mun);

            TouchdownSpot spot = SiteSurveyor.Touchdown(Terrain.Level(800), Mun, lat, lon, LandingTarget.At(0, 0), 500, Limit);

            Assert.Equal(TouchdownChoice.Target, spot.Choice);
            Assert.Equal((0.0, 0.0, 800.0), (spot.Latitude, spot.Longitude, spot.Altitude));
            Assert.Equal(300, spot.FromVessel, 6);
        }

        [Fact]
        public void ASteepTargetAskedForExactlyIsKept()
        {
            TouchdownSpot spot = SiteSurveyor.Touchdown(Tilted(12), Mun, 0, 0, LandingTarget.At(0, 0, exact: true), 500, Limit);

            Assert.Equal(TouchdownChoice.Target, spot.Choice);
            Assert.Equal(12 * Deg, spot.Slope, 4);
        }

        [Fact]
        public void ASteepTargetDivertsToLevelGroundInReach()
        {
            // A 10° hillside with a level hollow 200 m in radius centred 500 m east of the target, the vessel over the target.
            var hollow = Disc(500, 90, 200);

            TouchdownSpot spot = SiteSurveyor.Touchdown(Hollows(10, hollow), Mun, 0, 0, LandingTarget.At(0, 0), 1000, Limit);

            Assert.Equal(TouchdownChoice.Level, spot.Choice);
            Assert.InRange(spot.Slope, 0, Limit);
            Assert.InRange(Apart(spot.Latitude, spot.Longitude, hollow.Lat, hollow.Lon), 0, hollow.Radius - SiteSurveyor.Footprint);
            Assert.True(spot.Room > SiteSurveyor.Footprint);
            Assert.StartsWith("diverting to level ground: slope 0.0° (limit 6.0°), target slope 10.0°, level ", spot.Describe());
            Assert.EndsWith(" from the target, reach 1.0 km; " + spot.Samples + " terrain samples", spot.Describe());
        }

        [Fact]
        public void TheFinalDescentAlsoPrefersTheRoomierHollowInReach()
        {
            // Within a 1.5 km reach: a cramped hollow 300 m east, a wide one with its rim 120 m west.
            var cramped = Disc(300, 90, 70);
            var wide = Disc(720, 270, 600);

            TouchdownSpot spot = SiteSurveyor.Touchdown(Hollows(10, cramped, wide), Mun, 0, 0, LandingTarget.At(0, 0), 1500, Limit);

            Assert.Equal(TouchdownChoice.Level, spot.Choice);
            Assert.InRange(Apart(spot.Latitude, spot.Longitude, wide.Lat, wide.Lon), 0, wide.Radius - SiteSurveyor.Footprint);
        }

        [Fact]
        public void ALevelTargetOutOfReachGetsTheLevelGroundNearestIt()
        {
            (double lat, double lon) = SiteSurveyor.Offset(0, 0, 2000, Math.PI, Mun);

            TouchdownSpot spot = SiteSurveyor.Touchdown(Terrain.Level(0), Mun, lat, lon, LandingTarget.At(0, 0), 500, Limit);

            // Toward the target, but short of the edge of the reach: ground beyond the reach was not read, so it does not
            // count as room, and a spot a little inside the edge has more level ground round it that is known.
            Assert.Equal(TouchdownChoice.Level, spot.Choice);
            Assert.InRange(spot.FromVessel, 300, 500);
            Assert.Equal(2000, spot.FromVessel + spot.FromTarget, 0);
        }

        [Fact]
        public void NothingLevelInReachLandsOnTheLeastSteepGround()
        {
            // 14° at the vessel, easing westward but never under 12°.
            var bowl = new Terrain((lat, lon) => Mun * Mun * lon * lon * 0.00002 + Math.Tan(8 * Deg) * Mun * lon + Math.Tan(12 * Deg) * Mun * lat);

            TouchdownSpot spot = SiteSurveyor.Touchdown(bowl, Mun, 0, 0, LandingTarget.At(0, 0), 300, Limit);

            Assert.Equal(TouchdownChoice.Least, spot.Choice);
            Assert.InRange(spot.Slope, Limit, spot.TargetSlope);
            Assert.InRange(spot.Samples, 1, 8000);
            Assert.StartsWith("nothing level within reach, landing on the least steep ground: slope ", spot.Describe());
        }

        private static string Describe(SurveyedSpot spot) =>
            $"{spot.Distance:0} m {SiteSurveyor.Compass(spot.Bearing)} at {Angles.ToDegrees(spot.Slope):0.0} deg, room {spot.Room:0} m, area {spot.Area:0} m2, score {spot.Score:0}";
    }
}
