using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Planning
{
    /// <summary>One burn that puts an arrival from another sphere of influence down on a landing target.</summary>
    public sealed class LandingAimBurn
    {
        public LandingAimBurn(Patch at, Vector3d burn, LandingPrediction prediction, double miss)
        {
            At = at;
            Burn = burn;
            Prediction = prediction;
            Miss = miss;
        }

        /// <summary>Where and when the burn is made, before it.</summary>
        public Patch At { get; }

        /// <summary>Prograde, normal and radial, m/s.</summary>
        public Vector3d Burn { get; }

        /// <summary>The landing after the burn, braking included.</summary>
        public LandingPrediction Prediction { get; }

        /// <summary>Metres from the predicted landing to the target.</summary>
        public double Miss { get; }
    }

    public sealed class DirectLandingPlan
    {
        private DirectLandingPlan(string? error, IReadOnlyList<ImpulsiveBurn> leg, LandingAimBurn? aim, Encounter? arrival)
        {
            Error = error;
            Leg = leg;
            Aim = aim;
            Arrival = arrival;
        }

        public bool Ok => Error == null;

        public string? Error { get; }

        /// <summary>The burns that leave for the destination, before the aim.</summary>
        public IReadOnlyList<ImpulsiveBurn> Leg { get; }

        public LandingAimBurn? Aim { get; }

        /// <summary>The pass through the destination's sphere of influence after the aim.</summary>
        public Encounter? Arrival { get; }

        public static DirectLandingPlan Success(IReadOnlyList<ImpulsiveBurn> leg, LandingAimBurn aim, Encounter? arrival) => new DirectLandingPlan(null, leg, aim, arrival);

        public static DirectLandingPlan Failure(string error) => new DirectLandingPlan(error, Array.Empty<ImpulsiveBurn>(), null, null);
    }

    /// <summary>
    /// A landing straight from an orbit around another body: the transfer leaves as for a flyby, then one aim burn halfway to
    /// the destination's sphere of influence bends the pass down onto the target instead of round the body. Inside the sphere
    /// the descent guide's course corrections take up what the burns left over, and its braking flies the rest.
    /// </summary>
    public static class DirectLanding
    {
        public const string AimLabel = "landing aim";

        /// <summary>The aim burn waits this long after the burn before it, so that one is measured and the aim planned again first.</summary>
        public const double AimLead = 600;

        /// <summary>The aim gives up rather than shift the pass further than this.</summary>
        public const double MaxAimDeltaV = 1_000;

        /// <summary>Metres: the aim is good enough when its predicted landing is this close.</summary>
        public const double AimTolerance = 50;

        /// <summary>
        /// Metres: an aim that comes no closer than this still serves, because the descent's correction inside the sphere
        /// trims a miss of tens of kilometres for a few m/s.
        /// </summary>
        private const double TrimmableMiss = 2_000;

        /// <summary>Each pass moves the conic's aim point by the last predicted overshoot; a far target needs about ten.</summary>
        private const int AimPasses = 12;

        /// <summary>A target this close to the edge of the reachable cap, in radians, would need a grazing pass.</summary>
        private static readonly double EdgeMargin = Angles.ToRadians(10);

        /// <summary>
        /// Plans the leg and the aim from <paramref name="vessel"/>: from another body, a transfer to a flyby at the
        /// destination's low orbit height with its course correction replaced by the aim; on an open pass already inside the
        /// destination's sphere, the aim alone.
        /// </summary>
        public static DirectLandingPlan Plan(SolarSystem system, Patch vessel, LandingBody body, LandingCraft craft, LandingTarget target, double targetAltitude, double earliestUt)
        {
            string destination = body.Body.Name;
            if (vessel.Body == destination)
            {
                Patch here = PatchedConics.Coast(system, vessel, earliestUt);
                LandingAimBurn? near = Aim(system, here, body, craft, target, targetAltitude, out string? why);
                return near == null ? DirectLandingPlan.Failure(why!) : DirectLandingPlan.Success(Array.Empty<ImpulsiveBurn>(), near, null);
            }
            Patch after = PatchedConics.Coast(system, vessel, earliestUt);
            // Already on the way, after the transfer burn: only the aim is left.
            Encounter? pass = PatchedConics.Find(system, after, destination, after.Ut + 30 * KerbinTime.Day);
            var leg = new List<ImpulsiveBurn>();
            double legDeltaV = 0;
            if (pass == null)
            {
                TransferPlan transfer = TransferPlanner.Plan(system, vessel, destination, StandardOrbit.LowOrbitAltitude(body.Body), earliestUt, capture: false);
                if (!transfer.Plan.Ok)
                {
                    return DirectLandingPlan.Failure(transfer.Plan.Error!);
                }
                leg = transfer.Plan.Burns.Where(b => b.Label != TransferPlanner.CorrectionLabel).ToList();
                foreach (ImpulsiveBurn b in leg)
                {
                    after = TransferPlanner.AfterBurn(system, after, b);
                    legDeltaV += b.DeltaV;
                }
                pass = PatchedConics.Find(system, after, destination, after.Ut + 2 * (transfer.Arrival!.Value.Periapsis.Ut - after.Ut) + 1);
            }
            if (pass == null)
            {
                return DirectLandingPlan.Failure("the transfer misses " + destination + "'s sphere of influence");
            }
            double entryUt = pass.Value.Entry.Ut;
            double aimUt = entryUt - after.Ut > 2 * AimLead ? (after.Ut + entryUt) / 2 : entryUt + AimLead / 10;
            Patch at = PatchedConics.Coast(system, after, Math.Max(aimUt, after.Ut + AimLead / 10));
            LandingAimBurn? aim = Aim(system, at, body, craft.AfterBurn(legDeltaV), target, targetAltitude, out string? error);
            if (aim == null)
            {
                return DirectLandingPlan.Failure(error!);
            }
            Encounter? arrival = aim.At.Body == destination ? null : Targeting.After(system, aim.At, aim.Burn.X, aim.Burn.Y, aim.Burn.Z, destination, aim.Prediction.Ut + 1);
            return DirectLandingPlan.Success(leg, aim, arrival);
        }

        /// <summary>
        /// The burn at <paramref name="at"/> that lands on <paramref name="target"/>: a pass bent so its conic meets the ground over the
        /// target as the body will have turned by then, solved first on the B-plane and then on the predicted landing itself.
        /// Null, with the reason, when the target cannot be reached from this approach.
        /// </summary>
        public static LandingAimBurn? Aim(SolarSystem system, Patch at, LandingBody body, LandingCraft craft, LandingTarget target, double targetAltitude, out string? error)
        {
            string destination = body.Body.Name;
            double mu = body.Mu;
            double radius = body.Radius + targetAltitude;
            double horizon = at.Ut + 30 * KerbinTime.Day;
            Patch? Entry(Vector3d burn)
            {
                var after = new Patch(at.Body, Targeting.Apply(at.State, burn.X, burn.Y, burn.Z), at.Ut);
                return at.Body == destination ? after : PatchedConics.Find(system, after, destination, horizon)?.Entry;
            }
            // The braking has what the aiming burn leaves: the policy is made from the vessel after it, not before.
            LandingPrediction? Predict(Vector3d burn)
            {
                LandingCraft after = craft.AfterBurn(burn.Magnitude);
                return Entry(burn) is Patch entry && ReentryPredictor.Predict(body, after, entry.State, entry.Ut, ReentrySettings.For(body, after, targetAltitude, tolerance: 0.05)) is { Landed: true } p ? p : null;
            }

            Patch? start = Entry(new Vector3d(0, 0, 0));
            if (start == null)
            {
                error = "no pass through " + destination + "'s sphere of influence";
                return null;
            }
            if (BPlane.Frame(mu, start.Value.State) is not (Vector3d incoming, _, _))
            {
                error = "already in orbit around " + destination + "; land from orbit instead";
                return null;
            }
            double vInf2 = Vector3d.Dot(start.Value.State.Velocity, start.Value.State.Velocity) - 2 * mu / start.Value.State.Position.Magnitude;
            double arrival = Math.Sqrt(Math.Max(0, vInf2 + 2 * mu / (body.Radius + targetAltitude)));
            // No aim lands a pass the stages cannot stop, and the reason is theirs, not the aim's.
            if (LandingBriefing.ThrustBound(craft, arrival) && LandingBriefing.CannotStop(craft, arrival, body) is string unstoppable)
            {
                error = unstoppable;
                return null;
            }
            double reach = Sweep(mu, vInf2, radius, radius);
            double landingUt = start.Value.Ut + Math.Max(0, Kepler.TimeToPeriapsis(mu, start.Value.State));
            Vector3d site = body.Surface(target.Latitude, target.Longitude, targetAltitude, landingUt).Normalized;
            double theta = Math.Acos(Math.Max(-1, Math.Min(1, -Vector3d.Dot(incoming, site))));
            if (theta > reach - EdgeMargin)
            {
                Vector3d over = incoming * -1;
                error = "the target is round the far side of " + destination + " from this approach: the pass comes in over "
                    + LandingTarget.Coordinates(body.Latitude(over), body.Longitude(over, landingUt)) + " and reaches " + Briefing.F(Angles.ToDegrees(reach - EdgeMargin), "0")
                    + " deg from there, the target is " + Briefing.F(Angles.ToDegrees(theta), "0") + " deg away; pick a site nearer or land from orbit";
                return null;
            }
            // The braking carries the vessel on past where the conic meets the ground, and the body turns meanwhile: aim the
            // conic short of the target by what the last prediction overshot, until the predicted landing settles on it.
            var burn = new Vector3d(0, 0, 0);
            Vector3d aimAt = site;
            Vector3d? best = null;
            double bestMiss = double.PositiveInfinity;
            for (int pass = 0; pass < AimPasses && bestMiss >= AimTolerance; pass++)
            {
                Vector3d toward = aimAt;
                Vector3d? onPlane = Targeting.Steer(x => Entry(x) is Patch e ? Over(mu, e.State, toward, radius) : null, burn, 10, MaxAimDeltaV);
                if (onPlane == null)
                {
                    break;
                }
                burn = onPlane.Value;
                if (Predict(burn) is not LandingPrediction p)
                {
                    break;
                }
                landingUt = p.Ut;
                Vector3d landedAt = body.Surface(p.Latitude, p.Longitude, targetAltitude, p.Ut).Normalized;
                Vector3d siteThen = body.Surface(target.Latitude, target.Longitude, targetAltitude, p.Ut).Normalized;
                double miss = (siteThen - landedAt).Magnitude * radius;
                if (miss < bestMiss)
                {
                    best = burn;
                    bestMiss = miss;
                }
                aimAt = (aimAt + siteThen - landedAt).Normalized;
            }
            if (best == null)
            {
                error = "no burn under " + Briefing.F(MaxAimDeltaV, "0") + " m/s bends the pass down onto the target";
                return null;
            }
            burn = best.Value;
            Vector3d up = body.Surface(target.Latitude, target.Longitude, targetAltitude, landingUt).Normalized;
            Vector3d east = Vector3d.Cross(new Vector3d(0, 0, 1), up).Normalized;
            Vector3d north = Vector3d.Cross(up, east);
            (double, double)? Miss(Vector3d x)
            {
                if (Predict(x) is not LandingPrediction p)
                {
                    return null;
                }
                Vector3d m = LandingAim.Miss(body, p, target, targetAltitude, p.Ut);
                return (Vector3d.Dot(m, north), Vector3d.Dot(m, east));
            }
            Vector3d? landed = bestMiss < AimTolerance ? burn : Targeting.Steer(Miss, burn, AimTolerance, MaxAimDeltaV, iterations: 20);
            if (landed == null && bestMiss < TrimmableMiss)
            {
                landed = burn;
            }
            if (landed == null || Predict(landed.Value) is not LandingPrediction prediction)
            {
                error = "the pass comes down but no aim lands it on the target";
                return null;
            }
            error = null;
            return new LandingAimBurn(at, landed.Value, prediction, LandingAim.Miss(body, prediction, target, targetAltitude, prediction.Ut).Magnitude);
        }

        /// <summary>
        /// The angle, at the body's centre, from the direction the pass comes in from to where a conic of periapsis radius
        /// <paramref name="rp"/> first meets <paramref name="radius"/>: zero for a head-on fall, widest for a grazing pass.
        /// </summary>
        public static double Sweep(double mu, double vInf2, double rp, double radius)
        {
            double e = 1 + rp * vInf2 / mu;
            double p = rp * (1 + e);
            double meet = Math.Acos(Math.Max(-1, Math.Min(1, (p / radius - 1) / e)));
            return Math.Acos(-1 / e) - meet;
        }

        /// <summary>
        /// The B-plane miss of the pass from <paramref name="state"/> less that of a pass with the same approach whose conic meets
        /// <paramref name="radius"/> straight over <paramref name="site"/>, in the pass's own B-plane axes; null when the pass is closed.
        /// </summary>
        private static (double, double)? Over(double mu, StateVector state, Vector3d site, double radius)
        {
            if (BPlane.Frame(mu, state) is not (Vector3d incoming, Vector3d tAxis, Vector3d rAxis) || BPlane.Of(mu, state) is not BPlane now)
            {
                return null;
            }
            double vInf2 = now.ExcessSpeedSquared;
            double theta = Math.Min(Math.Acos(Math.Max(-1, Math.Min(1, -Vector3d.Dot(incoming, site)))), Sweep(mu, vInf2, radius, radius));
            Vector3d across = site - incoming * Vector3d.Dot(incoming, site);
            Vector3d side = across.Magnitude > 1e-6 ? across.Normalized : tAxis;
            double b = BPlane.ImpactParameter(mu, PeriapsisFor(mu, vInf2, radius, theta), vInf2);
            return (now.T - b * Vector3d.Dot(side, tAxis), now.R - b * Vector3d.Dot(side, rAxis));
        }

        /// <summary>The periapsis radius whose conic meets <paramref name="radius"/> <paramref name="theta"/> round from the approach.</summary>
        private static double PeriapsisFor(double mu, double vInf2, double radius, double theta)
        {
            double low = 0, high = radius;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (low + high);
                if (Sweep(mu, vInf2, mid, radius) < theta)
                {
                    low = mid;
                }
                else
                {
                    high = mid;
                }
            }
            return 0.5 * (low + high);
        }
    }
}
