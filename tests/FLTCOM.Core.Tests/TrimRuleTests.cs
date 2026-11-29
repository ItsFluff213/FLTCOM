using System.Collections.Generic;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Planning;
using Xunit;

namespace FLTCOM.Core.Tests
{
    /// <summary>
    /// After the last burn. The moon goon's finishing burn of 1001 m/s ended at Pe 58.7 km, and the impact alarm fired
    /// before any trim was planned, so the trim that LaunchBriefing.Restart counts on never flew.
    /// </summary>
    public class TrimRuleTests
    {
        private const double Planned = 1_001;
        private const double ImpactUt = 1_000;

        private static readonly ImpactCourse Falling = new ImpactCourse("Kerbin", 58_686, 70_000, ImpactUt);

        private static Briefing Trim(double deltaV, double startUt, bool approvable = true) =>
            new Briefing("Hollow Condor", "launch", new[] { new PlannedBurn("v", "periapsis to 75 km", startUt + 2, startUt, 4, deltaV, 0, 0) }, deltaV, 2_000, 0.9,
                new List<BriefedStage>(), approvable ? new List<Contingency>() : new List<Contingency> { new Contingency(Severity.Red, "v", "short of delta-v") });

        [Fact]
        public void AnImpactCourseIsSavedByASmallTrimThatLightsFirst() =>
            Assert.Equal(TrimVerdict.Trim, TrimRule.Judge(Planned, Trim(8, ImpactUt - 60), Falling, mayTrim: true));

        [Fact]
        public void ATrimThatLightsAfterThePathDropsIntoTheAirCannotSaveIt() =>
            Assert.Equal(TrimVerdict.Impact, TrimRule.Judge(Planned, Trim(8, ImpactUt + 1), Falling, mayTrim: true));

        [Fact]
        public void ATrimTooLargeToFlyWithoutABriefingLeavesTheAlarm() =>
            Assert.Equal(TrimVerdict.Impact, TrimRule.Judge(Planned, Trim(40, ImpactUt - 60), Falling, mayTrim: true));

        [Fact]
        public void ASecondTrimIsNotFlown() =>
            Assert.Equal(TrimVerdict.Impact, TrimRule.Judge(Planned, Trim(8, ImpactUt - 60), Falling, mayTrim: false));

        [Fact]
        public void ATrimThatCannotBeApprovedLeavesTheAlarm() =>
            Assert.Equal(TrimVerdict.Impact, TrimRule.Judge(Planned, Trim(8, ImpactUt - 60, approvable: false), Falling, mayTrim: true));

        [Fact]
        public void WithoutAnImpactASmallResidualIsTrimmed() =>
            Assert.Equal(TrimVerdict.Trim, TrimRule.Judge(Planned, Trim(8, ImpactUt + 500), null, mayTrim: true));

        [Fact]
        public void WithoutAnImpactALargeResidualNeedsABriefing() =>
            Assert.Equal(TrimVerdict.NeedsBriefing, TrimRule.Judge(Planned, Trim(40, ImpactUt), null, mayTrim: true));

        [Fact]
        public void FlyingErrorUnderTheFloorIsLeftAlone() =>
            Assert.Equal(TrimVerdict.Done, TrimRule.Judge(Planned, Trim(0.3, ImpactUt), null, mayTrim: true));
    }
}
