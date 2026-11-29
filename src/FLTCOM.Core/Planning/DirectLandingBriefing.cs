using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Propulsion;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Planning
{
    /// <summary>What a direct landing costs against capturing into a low orbit first, and how fast it comes in.</summary>
    public sealed class DirectApproach
    {
        public DirectApproach(string body, double arrivalSpeed, double deltaV, double? captureDeltaV)
        {
            Body = body;
            ArrivalSpeed = arrivalSpeed;
            DeltaV = deltaV;
            CaptureDeltaV = captureDeltaV;
        }

        public string Body { get; }

        /// <summary>m/s at the target's height on the aimed pass, before braking: what the braking burn takes off.</summary>
        public double ArrivalSpeed { get; }

        /// <summary>The whole direct landing: leaving, the aim, the braking and the descent reserves.</summary>
        public double DeltaV { get; }

        /// <summary>A transfer into low orbit, a deorbit and the same descent from there; null when that cannot be planned.</summary>
        public double? CaptureDeltaV { get; }
    }

    /// <summary>
    /// Briefs a landing straight from an orbit around another body: the transfer burns, the landing aim halfway, and the
    /// descent from the sphere entry, which the landing guidance flies like any other.
    /// </summary>
    public static class DirectLandingBriefing
    {
        private const double DescentLead = 5;

        internal static Briefing Build(string operationName, OrbitChange change, IReadOnlyList<VesselTask> tasks, double now, double surfaceGravity, List<Contingency> contingencies)
        {
            string destination = change.Destination!;
            LandingTarget target = change.Landing!;
            if (tasks.Count != 1)
            {
                return Refuse(operationName, change, contingencies, tasks.Count > 0 ? tasks[0].VesselId : string.Empty, "a landing flies one vessel at a time");
            }
            VesselTask task = tasks[0];
            if (task.System == null || task.Trajectory == null)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "the solar system was not read; cannot plan a direct landing");
            }
            if (task.LaunchSite != null)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "launch to orbit first; a direct landing leaves from orbit");
            }
            if (task.Landing is not LandingContext context || context.Body.Body.Name != destination)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "no landing data for " + destination);
            }
            if (target.Site != LandingSiteKind.Custom)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "the launch pad and the runway are on the home planet; pick coordinates on " + destination);
            }
            LandingBody body = context.Body;
            // Straight in, the vessel meets the air faster than the body's escape speed, and FLTCOM models neither the heat
            // nor what lift and chutes do at that speed: a capture orbit first is the only landing it can promise.
            if (body.AtmosphereHeight > 0)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, destination + " has an atmosphere: a direct landing would hit it at over "
                    + Briefing.F(Math.Sqrt(2 * body.Mu / (body.Radius + body.AtmosphereHeight)), "0") + " m/s and FLTCOM does not model entry heating; transfer into orbit first, then land");
            }
            LandingCraft craft = LandingBriefing.Craft(task, context);
            if (craft.MaxAccel <= 0)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "no engine: " + destination + " has no air, so only the engine can brake for touchdown");
            }
            double twr = LandingBriefing.BestTwr(craft, body);
            if (twr < LandingBriefing.MinTwr)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "thrust-to-weight " + Briefing.F(twr, "0.00") + " on " + destination + " is too low to brake for touchdown");
            }

            double earliest = now + BriefingBuilder.Lead + 30;
            DirectLandingPlan plan = DirectLanding.Plan(task.System, task.Trajectory.Value, body, craft, target, context.TargetAltitude, earliest);
            if (!plan.Ok)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, plan.Error!);
            }
            LandingAimBurn aim = plan.Aim!;
            LandingPrediction prediction = aim.Prediction;
            var impulses = plan.Leg.Append(new ImpulsiveBurn(DirectLanding.AimLabel, aim.At.Ut, aim.Burn.X, aim.Burn.Y, aim.Burn.Z, body: aim.At.Body)).ToList();
            double reserves = LandingBriefing.CorrectionReserve + LandingBriefing.TouchdownReserve(body, craft, context.TargetAltitude, chutes: false);
            double descent = prediction.DeltaVExpended + reserves;
            var demands = impulses.Select(b => new BurnDemand(b.DeltaV, null)).Append(new BurnDemand(descent, null)).ToList();
            StageAllocation allocation = StageAllocation.Allocate(task.Stages, demands);
            var burns = new List<PlannedBurn>();
            double end = now;
            for (int i = 0; i < impulses.Count; i++)
            {
                ImpulsiveBurn b = impulses[i];
                BurnTiming timing = BurnTiming.Compute(task.Stages, allocation.Burns[i].Start, b.DeltaV);
                burns.Add(new PlannedBurn(task.VesselId, b.Label, b.NodeUt, b.NodeUt - timing.TimeToHalf, timing.Duration, b.Prograde, b.Normal, b.Radial, orbitAfter: b.OrbitAfter, body: b.Body));
                end = b.NodeUt - timing.TimeToHalf + timing.Duration;
            }
            double descentStart = Math.Max(end + DescentLead, plan.Arrival?.Entry.Ut ?? end + DescentLead);
            burns.Add(new PlannedBurn(task.VesselId, LandingBriefing.DescentLabel, descentStart, descentStart, Math.Max(0, prediction.Ut - descentStart), descent, 0, 0, body: destination));

            StateVector after = Targeting.Apply(aim.At.State, aim.Burn.X, aim.Burn.Y, aim.Burn.Z);
            StateVector inside = plan.Arrival?.Entry.State ?? after;
            double arrival = Math.Sqrt(Math.Max(0, Vector3d.Dot(inside.Velocity, inside.Velocity) - 2 * body.Mu / inside.Position.Magnitude + 2 * body.Mu / (body.Radius + context.TargetAltitude)));
            double need = impulses.Sum(b => b.DeltaV) + descent;
            double? capture = CaptureThenLand(task, body, craft, target, context.TargetAltitude, earliest, reserves);

            double have = task.AvailableDeltaV;
            double margin = (have - need) / need;
            double shortBy = Math.Max(allocation.Uncovered, need - have);
            LandingCraft descending = craft.AfterBurn(impulses.Sum(b => b.DeltaV));
            Contingency? stop = LandingBriefing.Stopping(task.VesselId, descending, prediction, arrival, body);
            if (stop?.Severity == Severity.Red && (shortBy <= 0 || LandingBriefing.ThrustBound(descending, arrival)))
            {
                return Refuse(operationName, change, contingencies, task.VesselId, stop.Text);
            }
            if (LandingBriefing.WeakTouchdown(descending, prediction.DeltaVExpended, body, destination) is string weak)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, weak);
            }
            if (shortBy > 0)
            {
                contingencies.Add(new Contingency(Severity.Red, task.VesselId, "short of delta-v by " + Briefing.F(shortBy, "0.0") + " m/s to land directly"));
            }
            else
            {
                if (stop != null)
                {
                    contingencies.Add(stop);
                }
                if (margin < BriefingBuilder.MarginFloor)
                {
                    contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "delta-v margin " + Briefing.F(margin * 100, "0.0") + " % is thin for a landing"));
                }
            }
            if (capture is double viaOrbit && viaOrbit < need)
            {
                contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "capturing into low orbit first and landing from there costs " + Briefing.F(viaOrbit, "0")
                    + " m/s, " + Briefing.F(need - viaOrbit, "0") + " less than landing directly"));
            }
            if (aim.Miss > LandingBriefing.WarnMiss)
            {
                contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "predicted miss " + Briefing.F(aim.Miss / 1000, "0.0") + " km; corrections inside " + destination + "'s sphere close it"));
            }
            if (burns[0].StartUt < now)
            {
                contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "\"" + burns[0].Label + "\" should already have started; brief again for the next window"));
            }
            var stages = allocation.Stages.Select(u => new BriefedStage(task.VesselId, u, surfaceGravity)).ToList();
            return new Briefing(operationName, change.Describe(), burns, need, have, margin, stages, contingencies, landing: prediction,
                approach: new DirectApproach(destination, arrival, need, capture));
        }

        /// <summary>The same landing flown the long way: a transfer into the standard low orbit, then a deorbit from it.</summary>
        private static double? CaptureThenLand(VesselTask task, LandingBody body, LandingCraft craft, LandingTarget target, double targetAltitude, double earliest, double reserves)
        {
            TransferPlan transfer = TransferPlanner.Plan(task.System!, task.Trajectory!.Value, body.Body.Name, StandardOrbit.LowOrbitAltitude(body.Body), earliest);
            if (!transfer.Plan.Ok || transfer.Plan.Final is not OrbitElements low || transfer.Plan.Burns.Count == 0)
            {
                return null;
            }
            double captured = transfer.Plan.TotalDeltaV;
            LandingPlan land = LandingPlanner.Plan(body, craft.AfterBurn(captured), low, target, targetAltitude, transfer.Plan.Burns[transfer.Plan.Burns.Count - 1].NodeUt + 60);
            return land.Ok ? captured + land.DeorbitDeltaV + land.Prediction!.DeltaVExpended + reserves : null;
        }

        private static Briefing Refuse(string operationName, OrbitChange change, List<Contingency> contingencies, string vesselId, string text)
        {
            contingencies.Add(new Contingency(Severity.Red, vesselId, text));
            return new Briefing(operationName, change.Describe(), Array.Empty<PlannedBurn>(), 0, 0, double.PositiveInfinity, Array.Empty<BriefedStage>(), contingencies);
        }
    }
}
