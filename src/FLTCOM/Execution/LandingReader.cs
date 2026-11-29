using System;
using System.Collections.Generic;
using System.Linq;
using FLTCOM.Core.Landing;
using FLTCOM.Guidance;
using UnityEngine;

namespace FLTCOM.Execution
{
    /// <summary>
    /// Reads what the landing planner needs from a loaded vessel and its body: drag area from the stock drag cubes,
    /// parachute area from their deployed cubes, a density table sampled from the stock atmosphere, and where the body
    /// has turned. Keeps the latest predicted touchdown per operation for the display.
    /// </summary>
    internal static class LandingReader
    {
        private const int DensitySamples = 71;
        private const float DescentMach = 0.5f;

        private static readonly Dictionary<string, LandingPrediction> Touchdowns = new Dictionary<string, LandingPrediction>();

        public static LandingPrediction? Touchdown(string operationId) => Touchdowns.TryGetValue(operationId, out LandingPrediction p) ? p : null;

        private static readonly Dictionary<string, DescentReading> Descents = new Dictionary<string, DescentReading>();

        public static DescentReading? Descent(string operationId) => Descents.TryGetValue(operationId, out DescentReading d) ? d : null;

        public static void Predicted(string operationId, LandingPrediction? prediction)
        {
            if (prediction != null && prediction.Landed)
            {
                Touchdowns[operationId] = prediction;
            }
        }

        public static void Descending(string operationId, LandingGuidance descent)
        {
            Predicted(operationId, descent.Prediction);
            if (descent.Reading is DescentReading reading)
            {
                Descents[operationId] = reading;
            }
        }

        /// <summary>
        /// How flat the ground is at a custom landing target, with a flat spot nearby when it is not. Null for the pad
        /// and the runway, which are flat by construction, and for a body without terrain.
        /// </summary>
        public static SiteSurvey? Survey(CelestialBody body, LandingTarget target, double limit)
        {
            if (target.Site != LandingSiteKind.Custom || body.pqsController == null)
            {
                return null;
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            SiteSurvey survey = SiteSurveyor.Survey(new BodyTerrain(body), body.Radius, target.Latitude, target.Longitude, limit);
            PluginFiles.Log("landing site on " + body.bodyName + ": slope " + Deg(survey.Slope) + " deg, limit " + Deg(limit) + " deg"
                + "; " + survey.Reason(survey.FlatSpot != null && !target.Exact)
                + "; " + survey.Samples + " terrain samples in " + watch.ElapsedMilliseconds + " ms");
            return survey;
        }

        /// <summary>The ground as the final descent reads it.</summary>
        public static ITerrain Terrain(CelestialBody body) => new BodyTerrain(body);

        /// <summary>Delta-v the vessel holds now in vacuum, m/s, from the fuel flow simulation; null when it cannot be read.</summary>
        public static double? DeltaV(Vessel vessel)
        {
            double total = VesselTasks.Stages(vessel).Sum(s => s.DeltaV);
            return total > 0 && !double.IsNaN(total) && !double.IsInfinity(total) ? total : (double?)null;
        }

        /// <summary>
        /// Steepest ground this vessel lands on, radians (<see cref="SafeSlope"/>), from where its legs touch and where
        /// its centre of mass sits. A foot is the lowest point of a leg's colliders along the vessel's up axis, the
        /// direction it thrusts on the way down. Folded legs sit higher than they stand, up to above the centre of mass, so
        /// they are not read: the default holds until <see cref="LegsDown"/>.
        /// </summary>
        public static double SafeSlopeOf(Vessel vessel)
        {
            if (!vessel.loaded)
            {
                return SafeSlope.Default;
            }
            if (!LegsDown(vessel))
            {
                PluginFiles.Log("stance " + vessel.vesselName + ": legs folded, which shifts the feet; landing on up to " + Deg(SafeSlope.Default) + " deg until they are down");
                return SafeSlope.Default;
            }
            Vector3 up = vessel.ReferenceTransform.up;
            Vector3 com = vessel.CoMD;
            Vector3 across = Vector3.Cross(up, Mathf.Abs(Vector3.Dot(up, Vector3.right)) < 0.9f ? Vector3.right : Vector3.forward).normalized;
            Vector3 along = Vector3.Cross(up, across);
            var feet = new List<(double X, double Y)>();
            double lowest = double.PositiveInfinity;
            foreach (Part part in vessel.parts.Where(p => p.FindModuleImplementing<ModuleWheelBase>() != null))
            {
                if (Foot(part, up) is Vector3 foot)
                {
                    Vector3 from = foot - com;
                    feet.Add((Vector3.Dot(from, across), Vector3.Dot(from, along)));
                    lowest = Math.Min(lowest, Vector3.Dot(from, up));
                }
            }
            double height = -lowest;
            double slope = feet.Count >= 3 && height > 0 ? SafeSlope.Of(feet, height) : SafeSlope.Default;
            double? edge = SafeSlope.Edge(feet);
            PluginFiles.Log("stance " + vessel.vesselName + ": " + feet.Count + " feet, centre of mass " + (feet.Count > 0 ? height.ToString("0.00") : "?") + " m up, "
                + (edge is double e && height > 0 ? e.ToString("0.00") + " m from the edge, tips at " + Deg(Math.Atan(e / height)) + " deg" : "no stance read")
                + "; lands on up to " + Deg(slope) + " deg");
            return slope;
        }

        /// <summary>Every leg or wheel that folds is fully out.</summary>
        public static bool LegsDown(Vessel vessel) =>
            vessel.parts.SelectMany(p => p.FindModulesImplementing<ModuleWheels.ModuleWheelDeployment>()).All(w => Math.Abs(w.position - w.deployedPosition) < 0.01f);

        /// <summary>The lowest point of a part's solid colliders along <paramref name="up"/>; null when none can be measured.</summary>
        private static Vector3? Foot(Part part, Vector3 up)
        {
            Vector3 below = part.transform.position - up * 1000;
            Vector3? lowest = null;
            foreach (Collider collider in part.GetComponentsInChildren<Collider>(false))
            {
                // ClosestPoint measures boxes, spheres, capsules and convex meshes; wheel colliders are rays, not shapes.
                if (!collider.enabled || collider.isTrigger || collider is WheelCollider || collider is MeshCollider { convex: false })
                {
                    continue;
                }
                Vector3 point = collider.ClosestPoint(below);
                if ((point - part.transform.position).magnitude > 50)
                {
                    continue;
                }
                if (lowest == null || Vector3.Dot(point, up) < Vector3.Dot(lowest.Value, up))
                {
                    lowest = point;
                }
            }
            return lowest;
        }

        private static string Deg(double radians) => (radians * UtilMath.Rad2Deg).ToString("0.0");

        /// <summary>The game's terrain height, never below the sea on a body with an ocean, where a lander floats.</summary>
        private sealed class BodyTerrain : ITerrain
        {
            private readonly CelestialBody _body;

            public BodyTerrain(CelestialBody body)
            {
                _body = body;
            }

            public double Height(double latitude, double longitude)
            {
                if (_body.pqsController == null)
                {
                    return 0;
                }
                double height = _body.TerrainAltitude(latitude * UtilMath.Rad2Deg, longitude * UtilMath.Rad2Deg, true);
                return _body.ocean ? Math.Max(0, height) : height;
            }
        }

        /// <summary>The landing data of a loaded vessel; null for an unloaded one, whose drag cubes are not built.</summary>
        public static LandingContext? Context(Vessel vessel, LandingTarget target, CelestialBody? on = null)
        {
            if (!vessel.loaded)
            {
                return null;
            }
            CelestialBody body = on ?? vessel.mainBody;
            double now = Planetarium.GetUniversalTime();
            LandingBody landingBody = Body(body, now);
            double dragArea = DragArea(vessel);
            (double chuteArea, double deployAltitude) = Chutes(vessel);
            double targetAltitude = new BodyTerrain(body).Height(target.Latitude, target.Longitude);
            // Both from the landing body: a direct landing is briefed while the vessel still orbits another body, whose
            // position and longitude say nothing of this one's frame.
            double frameLongitude = landingBody.Longitude(InertialFrame.ToCore(vessel.CoMD - body.position), now) * UtilMath.Rad2Deg;
            double gameLongitude = ((body.GetLongitude(vessel.CoMD) % 360) + 540) % 360 - 180;
            PluginFiles.Log("landing " + vessel.vesselName + ": drag area " + dragArea.ToString("0.00") + " m2, chutes " + chuteArea.ToString("0") + " m2 open at " + deployAltitude.ToString("0") + " m, target altitude " + targetAltitude.ToString("0") + " m; frame longitude " + frameLongitude.ToString("0.000") + " vs game " + gameLongitude.ToString("0.000") + " over " + body.bodyName);
            return new LandingContext(landingBody, vessel.totalMass * 1000, dragArea, chuteArea, deployAltitude, targetAltitude, body.isHomeWorld,
                body.pqsController == null ? null : new BodyTerrain(body));
        }

        public static LandingBody Body(CelestialBody body, double ut)
        {
            Core.TwoBody.Vector3d zero = InertialFrame.ToCore(body.GetWorldSurfacePosition(0, 0, 0) - body.position);
            double meridian = Math.Atan2(zero.Y, zero.X);
            Atmosphere? atmosphere = null;
            if (body.atmosphere && body.atmosphereDepth > 0)
            {
                var density = new double[DensitySamples];
                for (int i = 0; i < DensitySamples; i++)
                {
                    double altitude = body.atmosphereDepth * i / (DensitySamples - 1);
                    density[i] = body.GetDensity(body.GetPressure(altitude), body.GetTemperature(altitude));
                }
                atmosphere = new Atmosphere(body.atmosphereDepth, density);
            }
            return new LandingBody(VesselTasks.Body(body), body.rotationPeriod, meridian, ut, atmosphere);
        }

        /// <summary>
        /// Drag area times drag coefficient, m², with the air coming from below as it does on a tail-first descent.
        /// Stock drag is q · AreaDrag · DragCubeMultiplier · DragMultiplier, so this is the area the core's ½ρv²·A needs.
        /// </summary>
        private static double DragArea(Vessel vessel)
        {
            Vector3 flowFrom = vessel.transform.up;
            double sum = 0;
            foreach (Part part in vessel.parts)
            {
                if (part.DragCubes == null || part.ShieldedFromAirstream)
                {
                    continue;
                }
                Vector3 local = part.partTransform.InverseTransformDirection(flowFrom);
                part.DragCubes.SetDrag(local, DescentMach);
                sum += part.DragCubes.AreaDrag;
            }
            return sum * PhysicsGlobals.DragCubeMultiplier * PhysicsGlobals.DragMultiplier;
        }

        /// <summary>Total open-canopy drag area of the stowed or armed parachutes, and the lowest height they open at.</summary>
        private static (double Area, double DeployAltitude) Chutes(Vessel vessel)
        {
            double area = 0;
            double deploy = double.PositiveInfinity;
            foreach (Part part in vessel.parts)
            {
                ModuleParachute? chute = part.FindModuleImplementing<ModuleParachute>();
                if (chute == null || chute.deploymentState == ModuleParachute.deploymentStates.CUT || part.DragCubes == null)
                {
                    continue;
                }
                DragCube? open = part.DragCubes.Cubes.FirstOrDefault(c => c.Name == "DEPLOYED");
                if (open == null)
                {
                    continue;
                }
                double best = 0;
                for (int face = 0; face < 6; face++)
                {
                    best = Math.Max(best, open.Area[face] * open.Drag[face]);
                }
                area += best;
                deploy = Math.Min(deploy, chute.deployAltitude);
            }
            return (area * PhysicsGlobals.DragCubeMultiplier * PhysicsGlobals.DragMultiplier, double.IsInfinity(deploy) ? 1000 : deploy);
        }
    }
}
