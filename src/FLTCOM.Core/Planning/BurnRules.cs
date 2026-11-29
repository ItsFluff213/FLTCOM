using System;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Planning
{
    public enum CorrectionVerdict
    {
        /// <summary>The residual is small enough to fly as a trim burn inside the approved operation.</summary>
        FlyInside,
        /// <summary>The residual needs a new briefing and approval.</summary>
        NeedsBriefing,
    }

    public static class CorrectionRule
    {
        public const double Fraction = 0.01;
        public const double Floor = 2.0;

        public static double Threshold(double burnDeltaV) => Math.Max(Fraction * burnDeltaV, Floor);

        public static CorrectionVerdict Classify(double burnDeltaV, double residualDeltaV) =>
            residualDeltaV < Threshold(burnDeltaV) ? CorrectionVerdict.FlyInside : CorrectionVerdict.NeedsBriefing;
    }

    public enum TrimVerdict
    {
        /// <summary>Nothing worth a trim is left: the burn is done.</summary>
        Done,
        /// <summary>The trim flies inside the approved operation.</summary>
        Trim,
        /// <summary>The trim is too large to fly without a new briefing; the burn is done.</summary>
        NeedsBriefing,
        /// <summary>The path hits the ground and no trim inside the operation lights before it does.</summary>
        Impact,
    }

    /// <summary>What follows the last burn of a single-vessel operation, once the orbit it reached is planned again.</summary>
    public static class TrimRule
    {
        /// <summary>m/s. A residual under this is flying error, not worth a burn.</summary>
        public const double Floor = 0.5;

        /// <param name="planned">The delta-v of the operation's burns, which sets how large a trim may be.</param>
        /// <param name="trim">The orbit change planned again from where the burn left the vessel; null when that failed.</param>
        /// <param name="impact">Where the path reached drops under the safe floor; null when it stays up.</param>
        /// <param name="mayTrim">The operation has not flown a trim yet.</param>
        public static TrimVerdict Judge(double planned, Briefing? trim, ImpactCourse? impact, bool mayTrim)
        {
            bool fits = mayTrim && trim != null && trim.CanApprove && trim.Burns.Count > 0 && trim.RequiredDeltaV >= Floor;
            bool inside = fits && CorrectionRule.Classify(planned, trim!.RequiredDeltaV) == CorrectionVerdict.FlyInside;
            if (impact != null)
            {
                return inside && trim!.Burns[0].StartUt < impact.Ut ? TrimVerdict.Trim : TrimVerdict.Impact;
            }
            return inside ? TrimVerdict.Trim : fits ? TrimVerdict.NeedsBriefing : TrimVerdict.Done;
        }
    }

    public sealed class ReplanResult
    {
        private ReplanResult(OrbitPlan? plan, string? reason)
        {
            Plan = plan;
            Reason = reason;
        }

        /// <summary>The re-planned burns, or null when the operation is now Missed.</summary>
        public OrbitPlan? Plan { get; }

        public string? Reason { get; }

        public bool Missed => Plan == null;

        public static ReplanResult To(OrbitPlan plan) => new ReplanResult(plan, null);

        public static ReplanResult Miss(string reason) => new ReplanResult(null, reason);
    }

    public static class MissedBurn
    {
        /// <summary>Re-plans a missed change from the current orbit to the next window, or reports Missed when the delta-v no longer fits.</summary>
        public static ReplanResult Replan(OrbitChange change, OrbitElements orbit, CentralBody body, double availableDeltaV, double now)
        {
            OrbitPlan plan = OrbitPlanner.Plan(change, orbit, body, now + BriefingBuilder.Lead);
            if (!plan.Ok)
            {
                return ReplanResult.Miss(plan.Error!);
            }
            return plan.TotalDeltaV <= availableDeltaV
                ? ReplanResult.To(plan)
                : ReplanResult.Miss("the next window needs " + Briefing.F(plan.TotalDeltaV, "0.0") + " m/s but only " + Briefing.F(availableDeltaV, "0.0") + " m/s is left");
        }
    }
}
