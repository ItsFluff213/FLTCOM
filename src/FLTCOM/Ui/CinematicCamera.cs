using System;
using FLTCOM.Core.Cinematics;
using FLTCOM.Core.Execution;
using FLTCOM.Execution;
using UnityEngine;

namespace FLTCOM.Ui
{
    /// <summary>
    /// Films FLTCOM's launches, burns and landings by moving the stock flight camera: heading, pitch and distance only,
    /// never detached or reparented. Alt+P turns it on and off. Any camera input, map view, IVA or a vessel switch hands
    /// the camera back at once; it rolls again after <see cref="CinematicDirector.ResumeQuiet"/> seconds without any.
    /// </summary>
    [KSPAddon(KSPAddon.Startup.Flight, false)]
    public sealed class CinematicCamera : MonoBehaviour
    {
        private const float MessageSeconds = 4f;

        /// <summary>Lives across flight scenes, so a revert or a scene change keeps the mode as the player left it.</summary>
        private static readonly CinematicDirector Director = new CinematicDirector();

        private Vessel? _vessel;
        private Shot? _shot;

        public void Update()
        {
            if ((Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt)) && Input.GetKeyDown(KeyCode.P))
            {
                Toggle();
            }
            FlightCamera camera = FlightCamera.fetch;
            Vessel vessel = FlightGlobals.ActiveVessel;
            if (Director.State == DirectorState.Off || camera == null || vessel == null)
            {
                _vessel = null;
                return;
            }
            bool switched = _vessel != null && _vessel != vessel;
            _vessel = vessel;

            RunnerAction action = Runner.LastAction;
            Quaternion toFrame = Quaternion.Inverse(camera.getReferenceFrame());
            Vector3 travel = vessel.srf_velocity;
            float size = Mathf.Max(vessel.vesselSize.x, Mathf.Max(vessel.vesselSize.y, vessel.vesselSize.z));
            var input = new CinematicInput(
                Time.realtimeSinceStartup,
                ShotBook.PhaseOf(action.Kind, action.Burn),
                vessel.LandedOrSplashed,
                ViewReady(camera),
                switched || CameraInput(),
                new CameraPose(FlightCamera.CamHdg * Mathf.Rad2Deg, FlightCamera.CamPitch * Mathf.Rad2Deg, camera.Distance),
                Heading(toFrame * vessel.transform.up),
                travel.sqrMagnitude < 1 ? double.NaN : Heading(toFrame * travel),
                size > 1 ? size / 2 : 2.5);

            DirectorState was = Director.State;
            CameraPose? pose = Director.Tick(input);
            if (was == DirectorState.Rolling && Director.State == DirectorState.Paused)
            {
                ScreenMessages.PostScreenMessage("Cinematic camera paused; it rolls again after 8 s without camera input. Alt+P turns it off.", MessageSeconds, ScreenMessageStyle.UPPER_CENTER);
            }
            if (pose is CameraPose shot)
            {
                Apply(camera, shot);
            }
        }

        private static void Toggle()
        {
            bool on = Director.Toggle();
            PluginFiles.Log("cinematic camera " + (on ? "on" : "off"));
            ScreenMessages.PostScreenMessage(on ? "Cinematic camera on. Alt+P turns it off." : "Cinematic camera off", MessageSeconds, ScreenMessageStyle.UPPER_CENTER);
        }

        /// <summary>A cut moves the distance at once; otherwise the stock camera's own zoom smoothing glides it.</summary>
        private void Apply(FlightCamera camera, CameraPose pose)
        {
            FlightCamera.CamHdg = (float)(pose.Heading * Mathf.Deg2Rad);
            FlightCamera.CamPitch = Mathf.Clamp((float)(pose.Pitch * Mathf.Deg2Rad), camera.minPitch, camera.maxPitch);
            float distance = Mathf.Clamp((float)pose.Distance, camera.minDistance, camera.maxDistance);
            Shot? shot = Director.CurrentShot;
            if (shot != _shot && shot != null && shot.Ease == 0)
            {
                camera.SetDistanceImmediate(distance);
            }
            else
            {
                camera.SetDistance(distance);
            }
            _shot = shot;
        }

        private static bool ViewReady(FlightCamera camera) =>
            !MapView.MapIsEnabled
            && CameraManager.Instance != null
            && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Flight
            && camera.targetMode == FlightCamera.TargetMode.Vessel;

        /// <summary>Every way the stock game lets the player move the flight camera: mouse drag and wheel, the camera keys, and a joystick's camera axes.</summary>
        private static bool CameraInput() =>
            Input.GetMouseButton(1) || Input.GetMouseButton(2) || Input.mouseScrollDelta.y != 0
            || GameSettings.CAMERA_ORBIT_UP.GetKey() || GameSettings.CAMERA_ORBIT_DOWN.GetKey()
            || GameSettings.CAMERA_ORBIT_LEFT.GetKey() || GameSettings.CAMERA_ORBIT_RIGHT.GetKey()
            || GameSettings.ZOOM_IN.GetKey() || GameSettings.ZOOM_OUT.GetKey()
            || GameSettings.SCROLL_VIEW_UP.GetKey() || GameSettings.SCROLL_VIEW_DOWN.GetKey()
            || GameSettings.CAMERA_RESET.GetKey() || GameSettings.CAMERA_NEXT.GetKey() || GameSettings.CAMERA_MOUSE_TOGGLE.GetKey()
            || GameSettings.AXIS_CAMERA_HDG.GetAxis() != 0 || GameSettings.AXIS_CAMERA_PITCH.GetAxis() != 0;

        /// <summary>
        /// Degrees in the camera's frame, where heading 0 looks along the frame's forward axis. NaN when the direction
        /// runs nearly along the frame's up axis and so has no heading worth framing a shot on.
        /// </summary>
        private static double Heading(Vector3 local)
        {
            float across = Mathf.Sqrt(local.x * local.x + local.z * local.z);
            return across < 0.25f * local.magnitude ? double.NaN : Math.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        }
    }
}
