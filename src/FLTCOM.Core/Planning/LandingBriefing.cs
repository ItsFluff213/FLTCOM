using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Core.Missions;
using FLTCOM.Core.Propulsion;
using FLTCOM.Core.TwoBody;

namespace FLTCOM.Core.Planning
{
    /// <summary>
    /// Briefs a landing: a deorbit burn timed and aimed so the predicted descent falls on the target, then the descent
    /// itself (corrections, braking, touchdown) as one pseudo-burn that the landing guidance flies.
    /// </summary>
    public static class LandingBriefing
    {
        public const string DeorbitLabel = "deorbit";
        public const string DescentLabel = "descent";

        /// <summary>Delta-v held back for course corrections during the descent.</summary>
        public const double CorrectionReserve = 20;

        /// <summary>Thrust-to-weight on the target body below which braking cannot be trusted.</summary>
        public const double MinTwr = 1.1;

        /// <summary>Predicted miss above which the briefing warns; corrections in flight close smaller ones.</summary>
        public const double WarnMiss = 500;

        private const double DescentLead = 5;

        /// <summary>
        /// m/s at the ground past which the predicted descent has not stopped: the stages run dry or push too weakly before
        /// it ends. A descent that stops meets the ground at a few m/s in the prediction.
        /// </summary>
        public const double MaxPredictedTouchdown = 10;

        public static bool IsDescent(PlannedBurn burn) => burn.Label == DescentLabel;

        internal static Briefing Build(string operationName, OrbitChange change, IReadOnlyList<VesselTask> tasks, double now, double surfaceGravity, List<Contingency> contingencies)
        {
            LandingTarget target = change.Landing!;
            if (tasks.Count != 1)
            {
                return Refuse(operationName, change, contingencies, tasks.Count > 0 ? tasks[0].VesselId : string.Empty, "a landing flies one vessel at a time");
            }
            VesselTask task = tasks[0];
            if (task.Landing is not LandingContext context)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "no landing data for this vessel");
            }
            if (target.Site != LandingSiteKind.Custom && !context.HomeBody)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "the launch pad and the runway are on the home planet; pick coordinates on " + task.Body.Name);
            }
            LandingBody body = context.Body;
            LandingCraft craft = Craft(task, context);
            bool chutes = craft.HasChutes && body.AtmosphereHeight > 0;
            bool powered = craft.MaxAccel > 0;
            if (!powered && !chutes)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "no engine and no parachutes: the vessel would crash");
            }
            double twr = BestTwr(craft, body);
            if (!chutes && twr < MinTwr)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, "thrust-to-weight " + Briefing.F(twr, "0.00") + " on " + task.Body.Name + " is too low to brake for touchdown");
            }

            LandingPlan plan = LandingPlanner.Plan(body, craft, task.Orbit, target, context.TargetAltitude, now + BriefingBuilder.Lead + 30);
            if (!plan.Ok)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, plan.Error!);
            }
            Clearance? clearance = powered && context.Terrain != null ? HighGround(context.Terrain, body, craft, task.Orbit, plan, target, context.TargetAltitude) : null;
            if (clearance != null)
            {
                LandingPlan cleared = LandingPlanner.Plan(body, craft, task.Orbit, target, context.TargetAltitude, now + BriefingBuilder.Lead + 30, clearance);
                if (cleared.Ok)
                {
                    plan = cleared;
                    contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "high ground on the approach: " + clearance.Describe()));
                }
            }
            LandingPrediction prediction = plan.Prediction!;
            double descent = powered ? prediction.DeltaVExpended + CorrectionReserve + TouchdownReserve(body, craft, context.TargetAltitude, chutes) : 0;
            var demands = new List<BurnDemand> { new BurnDemand(plan.DeorbitDeltaV, null), new BurnDemand(descent, null) };
            StageAllocation allocation = StageAllocation.Allocate(task.Stages, demands);
            BurnTiming deorbit = BurnTiming.Compute(task.Stages, allocation.Burns[0].Start, plan.DeorbitDeltaV);
            double deorbitStart = Math.Max(now, plan.BurnUt - deorbit.TimeToHalf);
            double descentStart = deorbitStart + deorbit.Duration + DescentLead;
            var burns = new List<PlannedBurn>
            {
                new PlannedBurn(task.VesselId, DeorbitLabel, plan.BurnUt, deorbitStart, deorbit.Duration, plan.Prograde, plan.Normal, plan.Radial, expected: Deorbited(task.Orbit, plan)),
                new PlannedBurn(task.VesselId, DescentLabel, descentStart, descentStart, Math.Max(0, prediction.Ut - descentStart), descent, 0, 0),
            };

            double need = plan.DeorbitDeltaV + descent;
            double have = task.AvailableDeltaV;
            double margin = need > 0 ? (have - need) / need : double.PositiveInfinity;
            double shortBy = Math.Max(allocation.Uncovered, need - have);
            LandingCraft descending = craft.AfterBurn(plan.DeorbitDeltaV);
            double brakeSpeed = Coast(task.Orbit, plan, prediction.FreefallEndUt);
            Contingency? stop = powered && !chutes ? Stopping(task.VesselId, descending, prediction, brakeSpeed, body) : null;
            if (stop?.Severity == Severity.Red && (shortBy <= 0 || ThrustBound(descending, brakeSpeed)))
            {
                return Refuse(operationName, change, contingencies, task.VesselId, stop.Text);
            }
            if (powered && !chutes && WeakTouchdown(descending, prediction.DeltaVExpended, body, task.Body.Name) is string weak)
            {
                return Refuse(operationName, change, contingencies, task.VesselId, weak);
            }
            if (shortBy > 0)
            {
                contingencies.Add(new Contingency(Severity.Red, task.VesselId, "abort: short of delta-v by " + Briefing.F(shortBy, "0.0") + " m/s to land; the vessel stays in orbit"));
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
            if (plan.Miss > WarnMiss)
            {
                contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "predicted miss " + Briefing.F(plan.Miss / 1000, "0.0") + " km; corrections during the descent close it"));
            }
            if (!powered)
            {
                contingencies.Add(new Contingency(Severity.Amber, task.VesselId, "no engine: the parachutes alone set the touchdown speed"));
            }
            var stages = allocation.Stages.Select(u => new BriefedStage(task.VesselId, u, surfaceGravity)).ToList();
            return new Briefing(operationName, change.Describe(), burns, need, have, margin, stages, contingencies, landing: prediction);
        }

        /// <summary>
        /// The vessel as the descent sees it, in SI units: the stages give thrust in kN and mass in t, the context the mass
        /// in kg. Its thrust is every stage in firing order, each with its engines and the fuel they draw.
        /// </summary>
        public static LandingCraft Craft(VesselTask task, LandingContext context)
        {
            IReadOnlyList<ThrustStage> stages = ThrustStage.FromFlow(task.Stages);
            if (stages.Count == 0)
            {
                return new LandingCraft(context.Mass, context.DragArea, 0, context.ChuteArea, context.ChuteDeployAltitude);
            }
            return new LandingCraft(context.Mass, context.DragArea, stages[0].Thrust, context.ChuteArea, context.ChuteDeployAltitude, stages[0].ExhaustVelocity, StagedThrust.Of(stages));
        }

        /// <summary>
        /// Whether the stages can stop the descent from <paramref name="speed"/>. Red when they cannot: full thrust on each
        /// in turn to its last drop of fuel, paying the surface gravity every second of it, takes off less than the speed,
        /// so no braking however early stops it. Amber when they can but the prediction, which brakes straight against the
        /// velocity, still meets the ground fast: it overstates the gravity a weak engine pays, and the guide flying the
        /// descent brakes earlier, but the operator should watch the first stop plan in the log. Null when both stop it.
        /// <paramref name="craft"/> is the vessel as the descent begins, after every burn before it.
        /// </summary>
        /// <summary>
        /// The best thrust-to-weight on the body any stage of the stack reaches, at the mass it lights at. A weak stage
        /// that lights heavy may still hand the touchdown to a strong one, so the gate before planning asks only whether
        /// some stage could hover; <see cref="TouchdownTwr"/> asks it of the stage that will be burning at the ground.
        /// </summary>
        internal static double BestTwr(LandingCraft craft, LandingBody body) =>
            (craft.Thrust.Unlimited || craft.Thrust.Stages.Count == 0 ? craft.MaxAccel : craft.Thrust.Stages.Max(s => s.Thrust / s.StartMass)) / body.SurfaceGravity;

        /// <summary>
        /// The stage burning once the descent has spent <paramref name="spent"/> m/s, and its thrust-to-weight on the body at
        /// the mass it lights at (or the descent starts at, if it is burning then): the stage that lands the vessel must
        /// hover from the moment it takes over, however light it is by the ground. Null without a stage plan, or when the
        /// stages are dry by then (the stop check gives that reason).
        /// </summary>
        internal static (double Twr, int Stage)? TouchdownTwr(LandingCraft descending, double spent, LandingBody body)
        {
            if (descending.Thrust.Unlimited)
            {
                return null;
            }
            StagedThrust rest = descending.Thrust.After(spent);
            if (rest.Stages.Count == 0)
            {
                return null;
            }
            ThrustStage lit = descending.Thrust.Stages.First(s => s.Stage == rest.Stages[0].Stage);
            return (lit.Thrust / lit.StartMass / body.SurfaceGravity, lit.Stage);
        }

        /// <summary>The refusal when the stage burning at touchdown is too weak to land under control, null otherwise.</summary>
        internal static string? WeakTouchdown(LandingCraft descending, double spent, LandingBody body, string where) =>
            TouchdownTwr(descending, spent, body) is (double twr, int stage) && twr < MinTwr
                ? "thrust-to-weight " + Briefing.F(twr, "0.00") + " on " + where + " at touchdown, on stage " + stage + ", is too low to land under control"
                : null;

        /// <summary>
        /// The stages hold the delta-v to take off the speed in empty space, so a stop they cannot make is for want of
        /// thrust against gravity: that, not the delta-v the prediction ran short of while falling, is the reason to give.
        /// </summary>
        internal static bool ThrustBound(LandingCraft craft, double speed) => craft.Thrust.DeltaV >= speed;

        internal static Contingency? Stopping(string vesselId, LandingCraft craft, LandingPrediction prediction, double speed, LandingBody body)
        {
            if (CannotStop(craft, speed, body) is string why)
            {
                return new Contingency(Severity.Red, vesselId, why);
            }
            if (prediction.TouchdownSpeed > MaxPredictedTouchdown)
            {
                return new Contingency(Severity.Amber, vesselId, "the predicted descent meets the ground at " + Briefing.F(prediction.TouchdownSpeed, "0") + " m/s, " + StopPlan(craft, speed, body)
                    + "; the guide brakes earlier than the prediction, watch the stop plan in the log");
            }
            return null;
        }

        /// <summary>The refusal when full thrust on every stage in turn, against the surface gravity, takes off less than <paramref name="speed"/>; null when it stops.</summary>
        internal static string? CannotStop(LandingCraft craft, double speed, LandingBody body) =>
            speed > craft.Thrust.Capacity(body.SurfaceGravity)
                ? "abort: the stages cannot stop the descent, " + StopPlan(craft, speed, body) + "; more thrust or more fuel in the descent stages lands it"
                : null;

        private static string StopPlan(LandingCraft craft, double speed, LandingBody body) =>
            "braking on stages " + craft.Thrust.Sequence + ": " + craft.Thrust.Describe(speed, body.SurfaceGravity);

        /// <summary>Speed at <paramref name="ut"/> on the coast after the deorbit burn, m/s.</summary>
        private static double Coast(OrbitElements orbit, LandingPlan plan, double ut)
        {
            StateVector at = DeorbitedState(orbit, plan);
            return double.IsNaN(ut) || ut <= plan.BurnUt ? at.Velocity.Magnitude : Kepler.Propagate(orbit.Mu, at, ut - plan.BurnUt).Velocity.Magnitude;
        }

        /// <summary>Gravity paid while the final descent sinks slowly from the end of braking to the ground.</summary>
        internal static double TouchdownReserve(LandingBody body, LandingCraft craft, double targetAltitude, bool chutes)
        {
            double height = DescentRules.DecelerationEndAltitude(body, craft, targetAltitude) - targetAltitude;
            double seconds = height / 5 + 10;
            return (chutes ? 0.3 : 1) * body.SurfaceGravity * seconds;
        }

        /// <summary>
        /// Moves a landing to the spot the surface analyser picks (<see cref="SiteSurvey.FlatSpot"/>), unless the request
        /// asked for the exact spot or the analyser kept the target. <paramref name="aimed"/> says it moved.
        /// </summary>
        public static OrbitChange AimAt(OrbitChange change, SiteSurvey? survey, out bool aimed)
        {
            aimed = false;
            if (change.Kind != OrbitChangeKind.Land || change.Landing is not LandingTarget target || target.Exact || survey?.FlatSpot is not SurveyedSpot spot)
            {
                return change;
            }
            aimed = true;
            return change.WithLanding(LandingTarget.At(spot.Latitude, spot.Longitude));
        }

        /// <summary>High ground between where the planned braking starts and the target, which the guide will clear in flight.</summary>
        private static Clearance? HighGround(ITerrain terrain, LandingBody body, LandingCraft craft, OrbitElements orbit, LandingPlan plan, LandingTarget target, double targetAltitude)
        {
            double brakeUt = plan.Prediction!.FreefallEndUt;
            if (double.IsNaN(brakeUt) || brakeUt <= plan.BurnUt)
            {
                return null;
            }
            StateVector start = Kepler.Propagate(orbit.Mu, DeorbitedState(orbit, plan), brakeUt - plan.BurnUt);
            return TerrainClearance.Survey(terrain, body, start.Position, brakeUt, target, DescentRules.DecelerationEndAltitude(body, craft, targetAltitude));
        }

        /// <summary>The orbit the deorbit burn leaves, for the burn's check; none when it falls straight down.</summary>
        private static OrbitElements? Deorbited(OrbitElements orbit, LandingPlan plan)
        {
            StateVector after = DeorbitedState(orbit, plan);
            return OrbitElements.Closes(orbit.Mu, after) ? OrbitElements.FromState(orbit.Mu, after, plan.BurnUt) : null;
        }

        private static StateVector DeorbitedState(OrbitElements orbit, LandingPlan plan)
        {
            StateVector at = orbit.StateAt(plan.BurnUt);
            Vector3d velocity = at.Velocity + at.Prograde * plan.Prograde + at.Normal * plan.Normal + at.RadialOut * plan.Radial;
            return new StateVector(at.Position, velocity);
        }

        private static Briefing Refuse(string operationName, OrbitChange change, List<Contingency> contingencies, string vesselId, string text)
        {
            contingencies.Add(new Contingency(Severity.Red, vesselId, text));
            return new Briefing(operationName, change.Describe(), Array.Empty<PlannedBurn>(), 0, 0, double.PositiveInfinity, Array.Empty<BriefedStage>(), contingencies);
        }
    }
}
