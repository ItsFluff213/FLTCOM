using System;
using System.Linq;
using FLTCOM.Core.Execution;
using UnityEngine;

namespace FLTCOM.Execution
{
    /// <summary>Notices when the player takes the vessel back (the stock Abort group, held pilot input, or the HALT hotkey, Alt+H) or the vessel spins out of hand.</summary>
    internal static class ControlRelease
    {
        public const string Banner = ">> AUTONOMOUS CONTROL RELEASED <<";

        public static bool HaltPressed() =>
            (Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.H);

        /// <summary>
        /// This frame as <see cref="ReleaseRule"/> reads it. Stock input adds trim to pitch, yaw and roll, so trim is
        /// taken off again: a trimmed vessel is not a pilot at the stick. Translation counts only with RCS on, since
        /// without it the keys move nothing.
        /// </summary>
        public static ControlSample Sample(Vessel vessel)
        {
            FlightCtrlState input = FlightInputHandler.state;
            double attitude = Math.Max(Math.Abs(input.pitch - input.pitchTrim), Math.Max(Math.Abs(input.yaw - input.yawTrim), Math.Abs(input.roll - input.rollTrim)));
            double translation = vessel.ActionGroups[KSPActionGroup.RCS] ? Math.Max(Math.Abs(input.X), Math.Max(Math.Abs(input.Y), Math.Abs(input.Z))) : 0;
            return new ControlSample(Time.realtimeSinceStartup, Math.Max(attitude, translation), vessel.ActionGroups[KSPActionGroup.Abort], vessel.angularVelocity.magnitude * Mathf.Rad2Deg);
        }

        public static void Show() => ScreenMessages.PostScreenMessage(Banner, 6f, ScreenMessageStyle.UPPER_CENTER);

        /// <summary>
        /// The name of another autopilot steering the vessel, or null. MechJeb hooks every vessel with a MechJeb part even
        /// while idle, so it counts only while its attitude or rover controller is enabled.
        /// </summary>
        public static string? OtherPilot(Vessel vessel)
        {
            if (MechJebSteers(vessel))
            {
                return "MechJeb";
            }
            Delegate?[] hooks = { vessel.OnFlyByWire, vessel.OnAutopilotUpdate, vessel.OnPreAutopilotUpdate, vessel.OnPostAutopilotUpdate };
            bool kos = hooks
                .Where(h => h != null)
                .SelectMany(h => h!.GetInvocationList())
                .Any(d => (d.Method.DeclaringType?.Assembly.GetName().Name ?? "").StartsWith("kOS", StringComparison.OrdinalIgnoreCase));
            return kos ? "kOS" : null;
        }

        private static readonly string[] MechJebControllers = { "Attitude", "Rover" };

        private static Vessel? _coresOf;
        private static int _coresPartCount;
        private static PartModule[] _cores = new PartModule[0];

        /// <summary>The check runs every physics frame while FLTCOM flies, so the MechJeb modules are found again only when the vessel changes.</summary>
        private static bool MechJebSteers(Vessel vessel)
        {
            if (vessel != _coresOf || vessel.parts.Count != _coresPartCount)
            {
                _coresOf = vessel;
                _coresPartCount = vessel.parts.Count;
                _cores = vessel.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "MechJebCore").ToArray();
            }
            return _cores.Any(core => core != null && MechJebControllers.Any(name => Enabled(core.GetType().GetField(name)?.GetValue(core))));
        }

        private static bool Enabled(object? controller) =>
            controller?.GetType().GetProperty("Enabled")?.GetValue(controller, null) is true;
    }
}
