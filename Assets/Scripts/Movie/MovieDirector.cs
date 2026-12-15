// Copyright 2026 The Open Brush Authors
//
// Licensed under the Apache License, Version 2.0 (the "License");
// you may not use this file except in compliance with the License.
// You may obtain a copy of the License at
//
//      http://www.apache.org/licenses/LICENSE-2.0
//
// Unless required by applicable law or agreed to in writing, software
// distributed under the License is distributed on an "AS IS" BASIS,
// WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
// See the License for the specific language governing permissions and
// limitations under the License.
//
// Movie-making and animation video export features by Cory Bredow and Claude.

using System.Collections.Generic;
using System.Linq;
using TiltBrush.FrameAnimation;
using UnityEngine;

namespace TiltBrush.Movie
{
    /// Plays the shot list: previews it in the app, renders it to a flat video, or steps it
    /// for a 360 (ODS) render. Every frame it applies the current shot: which sets are on
    /// screen, story (animation) time, and the camera.
    ///
    /// Layer visibility is changed with the same calls the layer panel uses, so the director
    /// remembers each layer's own visibility, restores it when the movie stops, and saves
    /// write the original values while a movie is playing.
    public class MovieDirector : MonoBehaviour
    {
        public enum Mode
        {
            Idle,
            Preview,
            RenderVideo,
            Render360,
        }

        private static MovieDirector s_Instance;

        public static MovieDirector Instance
        {
            get
            {
                if (s_Instance == null)
                {
                    s_Instance = new GameObject("MovieDirector").AddComponent<MovieDirector>();
                }
                return s_Instance;
            }
        }

        public static bool IsActive => s_Instance != null && s_Instance.m_Mode != Mode.Idle;

        private Mode m_Mode = Mode.Idle;
        private MovieTimeline m_Timeline;
        private double m_PreviewStartGameTime;
        private double m_PreviewFromSeconds;
        private int m_LastShotIndex = -1;
        private bool m_RenderStarting;
        private bool m_Paused;
        private double m_PausedAt;
        private bool m_StandIn;
        private TrTransform m_PoseBeforeStandIn;
        private Vector3 m_StandInAnchor;
        private Quaternion m_StandInFacing;
        private bool m_HaveCameraWorld;
        private Vector3 m_CameraWorldPosition;
        private Quaternion m_CameraWorldRotation;
        private ShotLayerVisibility m_ShotLayers;
        private MovieSoundtrack m_Soundtrack;

        void Awake()
        {
            m_Soundtrack = gameObject.AddComponent<MovieSoundtrack>();
        }
        private readonly Dictionary<int, bool> m_OriginalVisibility = new Dictionary<int, bool>();

        public Mode CurrentMode => m_Mode;
        public double TotalSeconds => m_Timeline?.TotalSeconds ?? 0;
        public double CurrentSeconds { get; private set; }
        public MovieMoment CurrentMoment { get; private set; }

        private static AnimationUI_Manager Animation => App.Scene?.animationUI_manager;
        private static CameraPathCaptureRig Rig => SketchControlsScript.m_Instance?.CameraPathCaptureRig;

        // ------------------------------------------------------------------------------------ //
        // Starting and stopping
        // ------------------------------------------------------------------------------------ //

        /// Plays the movie in the app from `fromSeconds`. Returns false if there are no shots
        /// or something else is recording.
        public bool Play(double fromSeconds = 0)
        {
            if (m_Mode != Mode.Preview && (VideoRecorderUtils.IsCapturing || !Begin(Mode.Preview)))
            {
                return false;
            }
            m_Paused = false;
            m_PreviewFromSeconds = System.Math.Max(0, System.Math.Min(fromSeconds, TotalSeconds));
            m_PreviewStartGameTime = Time.time;
            ApplyAt(m_PreviewFromSeconds);
            return true;
        }

        /// True while previewing but held on one moment (after Cue, Pause, or at the end).
        public bool IsPaused => m_Mode == Mode.Preview && m_Paused;

        /// Shows the movie held at `movieSeconds` (camera, sets, story time), starting a paused
        /// preview if needed: used to look at a shot through the viewfinder or stand in it.
        public bool Cue(double movieSeconds)
        {
            if (m_Mode != Mode.Preview && (VideoRecorderUtils.IsCapturing || !Begin(Mode.Preview)))
            {
                return false;
            }
            m_Paused = true;
            m_PausedAt = System.Math.Max(0, System.Math.Min(movieSeconds, TotalSeconds));
            m_Soundtrack.StopPreview();
            ApplyAt(m_PausedAt);
            ApplyStandIn();
            return true;
        }

        public void Pause()
        {
            if (m_Mode == Mode.Preview && !m_Paused)
            {
                Cue(CurrentSeconds);
            }
        }

        /// Plays on from where a paused preview is held (from the start once it has ended).
        public bool Resume()
        {
            if (!IsPaused)
            {
                return Play(0);
            }
            return Play(m_PausedAt >= TotalSeconds - 1e-6 ? 0 : m_PausedAt);
        }

        /// Movie time at which a shot starts, or null.
        public double? ShotStartSeconds(int shotIndex)
        {
            var model = MovieManager.Instance.Model;
            var anim = Animation;
            if (shotIndex < 0 || shotIndex >= model.Shots.Count || anim == null) return null;
            var timeline = m_Timeline ?? new MovieTimeline(model, Mathf.Max(1, anim.FramesPerSecond));
            return timeline.ShotStartSeconds(shotIndex);
        }

        // ------------------------------------------------------------------------------------ //
        // Stand in the camera (360 view)
        // ------------------------------------------------------------------------------------ //
        // While on, the scene is placed so the movie camera is exactly at the viewer's head,
        // facing the way they faced when it was switched on. Looking around then shows what a
        // 360 render from that camera captures. The scene's own pose is restored afterwards.

        public bool StandingInCamera => m_StandIn;

        public bool SetStandInCamera(bool on)
        {
            if (on == m_StandIn)
            {
                return true;
            }
            if (!on)
            {
                m_StandIn = false;
                App.Scene.Pose = m_PoseBeforeStandIn;
                return true;
            }
            if (m_Mode == Mode.RenderVideo || m_Mode == Mode.Render360)
            {
                return false;
            }
            if (m_Mode != Mode.Preview && !Cue(0))
            {
                return false;
            }
            Transform head = App.VrSdk.GetVrCamera().transform;
            m_PoseBeforeStandIn = App.Scene.Pose;
            m_StandInAnchor = head.position;
            Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up);
            m_StandInFacing = forward.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                : Quaternion.identity;
            m_StandIn = true;
            ApplyStandIn();
            return true;
        }

        private void ApplyStandIn()
        {
            if (!m_StandIn || !m_HaveCameraWorld)
            {
                return;
            }
            TrTransform scene = App.Scene.Pose;
            // The camera in scene space, from its world pose under the current scene pose.
            TrTransform camera = scene.inverse * TrTransform.TR(m_CameraWorldPosition, m_CameraWorldRotation);
            Quaternion rotation = m_StandInFacing * Quaternion.Inverse(camera.rotation);
            Vector3 translation = m_StandInAnchor - rotation * (camera.translation * scene.scale);
            App.Scene.Pose = TrTransform.TRS(translation, rotation, scene.scale);
            // The camera now sits at the viewer's head; keep the viewfinder in step.
            m_CameraWorldPosition = m_StandInAnchor;
            m_CameraWorldRotation = m_StandInFacing;
            Rig?.SetMovieCameraPose(m_StandInAnchor, m_StandInFacing);
        }

        /// Renders the movie to a flat video file, offline (frame-exact, slower than real
        /// time), with the capture rig's camera and the user's video settings.
        public bool RenderVideo()
        {
            var rig = Rig;
            if (rig == null || VideoRecorderUtils.IsCapturing || !Begin(Mode.RenderVideo))
            {
                return false;
            }
            // The rig camera was just switched on; like CameraPathCaptureRig.RecordPath, give
            // it a frame before capturing.
            m_RenderStarting = true;
            StartCoroutine(StartRenderNextFrame(rig));
            return true;
        }

        private System.Collections.IEnumerator StartRenderNextFrame(CameraPathCaptureRig rig)
        {
            ApplyAt(0);
            yield return null;
            m_RenderStarting = false;
            if (m_Mode != Mode.RenderVideo)
            {
                yield break; // Stopped while starting.
            }
            bool started = VideoRecorderUtils.StartVideoCapture(
                MultiCamTool.GetSaveName(MultiCamStyle.Video),
                rig.Manager.GetComponent<VideoRecorder>(),
                usdPathSerializer: null,
                offlineRender: true);
            if (!started)
            {
                End();
                yield break;
            }
            ApplyAt(0);
        }

        private void FinishRender()
        {
            string path = VideoRecorderUtils.ActiveCaptureFilePath;
            VideoRecorder recorder = VideoRecorderUtils.ActiveVideoRecording;
            bool frameSequence = VideoRecorderUtils.IsUsingStillFrameFallback;
            double totalSeconds = TotalSeconds;
            VideoRecorderUtils.StopVideoCapture(saveCapture: true);
            OutputWindowScript.ReportFileSaved("Movie rendered!", path,
                OutputWindowScript.InfoCardSpawnPos.Brush);
            if (!frameSequence && MovieSoundtrack.SoundtrackPath() != null)
            {
                // Runs after this director goes idle: it waits for the file to be written.
                StartCoroutine(m_Soundtrack.AddToRenderedVideo(recorder, path, totalSeconds));
            }
        }

        /// For the 360 renderer (OdsDriver), which steps frames itself. Returns false if the
        /// sketch has no shots, in which case the ODS render behaves as before.
        public bool Begin360Render()
        {
            return Begin(Mode.Render360);
        }

        /// Shows the movie at `movieSeconds` for a 360 render: applies sets and story time and
        /// returns the camera pose (world space) and story time for that frame.
        public bool Apply360Frame(double movieSeconds, out Vector3 position, out Quaternion rotation,
                                  out double storySeconds)
        {
            position = Vector3.zero;
            rotation = Quaternion.identity;
            storySeconds = movieSeconds;
            if (m_Mode != Mode.Render360 || !ApplyAt(movieSeconds, applyRigCamera: false))
            {
                return false;
            }
            storySeconds = CurrentMoment.StorySeconds;
            GetCameraPose(CurrentMoment, out position, out rotation, out _);
            ApplyFollow(CurrentMoment.Shot, ref position, ref rotation);
            return true;
        }

        /// Picks up edits made while previewing (from the editor page, or Cut Here): the shot
        /// list is re-read and the current moment re-applied at the same movie time.
        public void RefreshFromModel()
        {
            if (m_Mode != Mode.Preview || m_Timeline == null)
            {
                return;
            }
            var anim = Animation;
            var model = MovieManager.Instance.Model;
            if (anim == null || model.Shots.Count == 0)
            {
                Stop();
                return;
            }
            m_Timeline = new MovieTimeline(model, Mathf.Max(1, anim.FramesPerSecond));
            m_LastShotIndex = -1;
            if (m_Paused)
            {
                m_PausedAt = System.Math.Min(m_PausedAt, TotalSeconds);
            }
            ApplyAt(System.Math.Min(CurrentSeconds, TotalSeconds));
            ApplyStandIn();
        }

        /// Cut Here: while previewing, the current shot ends at this moment, so the next shot
        /// starts now. Returns the shot's new length, or null when not previewing a shot.
        public double? CutHere()
        {
            if (m_Mode != Mode.Preview || !CurrentMoment.HasShot)
            {
                return null;
            }
            MovieShot shot = MovieManager.Instance.Model.FindShot(CurrentMoment.Shot.Id);
            if (shot == null)
            {
                return null;
            }
            shot.DurationSeconds = System.Math.Max(0.01, CurrentMoment.ShotSeconds);
            MovieManager.Instance.MarkEdited(); // Refreshes the playing timeline.
            return shot.DurationSeconds;
        }

        /// Stops preview or rendering and restores layer visibility and animation. A video
        /// render that is stopped early keeps what was captured so far.
        public void Stop()
        {
            m_HasCameraOverride = false;
            if (m_Mode == Mode.Idle)
            {
                return;
            }
            if (m_Mode == Mode.RenderVideo && VideoRecorderUtils.IsCapturing)
            {
                FinishRender();
            }
            End();
        }

        private bool Begin(Mode mode)
        {
            if (m_Mode != Mode.Idle)
            {
                Stop();
            }
            var model = MovieManager.Instance.Model;
            var anim = Animation;
            if (model.Shots.Count == 0 || anim == null)
            {
                return false;
            }
            m_Timeline = new MovieTimeline(model, Mathf.Max(1, anim.FramesPerSecond));
            if (m_Timeline.TotalSeconds <= 0)
            {
                m_Timeline = null;
                return false;
            }
            m_OriginalVisibility.Clear();
            if (anim.Timeline != null)
            {
                foreach (var track in anim.Timeline)
                {
                    m_OriginalVisibility[track.Id] = track.Visible;
                }
            }
            m_LastShotIndex = -1;
            m_Mode = mode;
            Rig?.SetMovieControl(mode != Mode.Render360);
            return true;
        }

        private void End()
        {
            if (m_StandIn)
            {
                SetStandInCamera(false);
            }
            m_Mode = Mode.Idle;
            m_Paused = false;
            m_HaveCameraWorld = false;
            m_RenderStarting = false;
            m_Soundtrack?.StopPreview();
            foreach (var kv in m_OriginalVisibility)
            {
                SetLayerVisible(kv.Key, kv.Value);
            }
            m_OriginalVisibility.Clear();
            m_LastShotIndex = -1;
            m_ShotLayers = null;
            m_LayerCentres.Clear();
            m_Timeline = null;
            Rig?.SetMovieControl(false);
            if (!VideoRecorderUtils.IsCapturing)
            {
                AnimationCaptureClock.End();
                Animation?.ApplyCaptureTimeNow();
            }
        }

        // ------------------------------------------------------------------------------------ //
        // Per frame
        // ------------------------------------------------------------------------------------ //

        void Update()
        {
            switch (m_Mode)
            {
                case Mode.Preview:
                {
                    if (m_Paused)
                    {
                        ApplyAt(m_PausedAt);
                        ApplyStandIn();
                        break;
                    }
                    double t = m_PreviewFromSeconds + (Time.time - m_PreviewStartGameTime);
                    if (t >= TotalSeconds)
                    {
                        // Hold the last frame; Stop leaves the movie.
                        Cue(TotalSeconds);
                        return;
                    }
                    ApplyAt(t);
                    ApplyStandIn();
                    m_Soundtrack.SyncPreview(t);
                    break;
                }
                case Mode.RenderVideo:
                {
                    if (m_RenderStarting)
                    {
                        return;
                    }
                    if (!VideoRecorderUtils.IsCapturing)
                    {
                        // Cancelled from elsewhere (the video button, say).
                        End();
                        return;
                    }
                    // Game time advances exactly one frame per capture (and holds while
                    // imported videos decode), so this lands on every frame time in order.
                    double t = AnimationCaptureClock.CaptureSeconds;
                    if (t >= TotalSeconds - 1e-6)
                    {
                        FinishRender();
                        End();
                        return;
                    }
                    ApplyAt(t);
                    break;
                }
            }
        }

        private bool ApplyAt(double movieSeconds, bool applyRigCamera = true)
        {
            if (m_Timeline == null)
            {
                return false;
            }
            MovieMoment moment = m_Timeline.At(movieSeconds);
            if (!moment.HasShot)
            {
                return false;
            }
            CurrentSeconds = movieSeconds;
            CurrentMoment = moment;

            if (moment.ShotIndex != m_LastShotIndex)
            {
                // A cut: switch sets and takes.
                m_LastShotIndex = moment.ShotIndex;
                ShotLayerVisibility layers = m_Timeline.LayersFor(moment.Shot);
                m_ShotLayers = layers;
                foreach (int key in layers.Hidden)
                {
                    SetLayerVisible(key, false);
                }
                foreach (int key in layers.Shown)
                {
                    SetLayerVisible(key, true);
                }
            }

            AnimationCaptureClock.SetExplicit(moment.StorySeconds);
            Animation?.ApplyCaptureTimeNow();
            ApplyAppearances(Animation?.StorySeconds ?? moment.StorySeconds);

            if (applyRigCamera)
            {
                var rig = Rig;
                if (rig != null)
                {
                    GetCameraPose(moment, out Vector3 position, out Quaternion rotation, out float? fov);
                    ApplyFollow(moment.Shot, ref position, ref rotation);
                    if (m_HasCameraOverride)
                    {
                        position = m_OverridePosition;
                        rotation = m_OverrideRotation;
                    }
                    m_HaveCameraWorld = true;
                    m_CameraWorldPosition = position;
                    m_CameraWorldRotation = rotation;
                    rig.SetMovieCameraPose(position, rotation);
                    if (fov.HasValue)
                    {
                        rig.SetFov(fov.Value);
                    }
                }
            }
            return true;
        }

        /// Hide now / show now keys, at the same story time the animation is showing.
        private void ApplyAppearances(double storySeconds)
        {
            var model = MovieManager.Instance.Model;
            if (model.Appearances.Count == 0)
            {
                return;
            }
            foreach (int layer in model.Appearances.Select(a => a.Layer).Distinct())
            {
                if (m_ShotLayers != null && m_ShotLayers.Hidden.Contains(layer))
                {
                    continue; // Its set is off screen in this shot.
                }
                bool? keyed = model.AppearanceAt(layer, storySeconds);
                bool visible = keyed ??
                    ((m_ShotLayers != null && m_ShotLayers.Shown.Contains(layer)) ||
                     (m_OriginalVisibility.TryGetValue(layer, out bool own) && own));
                SetLayerVisible(layer, visible);
            }
        }

        // ------------------------------------------------------------------------------------ //
        // Camera and layers
        // ------------------------------------------------------------------------------------ //

        /// World-space camera pose for a moment of a shot. Fixed poses are stored in scene
        /// space so they move with the scene.
        public static void GetCameraPose(MovieMoment moment, out Vector3 position,
                                         out Quaternion rotation, out float? fov)
        {
            MovieShot shot = moment.Shot;
            fov = shot.FixedFov > 0 ? shot.FixedFov : (float?)null;
            if (shot.Camera == ShotCameraKind.Path)
            {
                var widget = MovieManager.Instance.CameraPathForKey(shot.CameraPath);
                if (widget != null && widget.Path.NumPositionKnots > 1)
                {
                    CameraPath path = widget.Path;
                    float t = AnimationPathTiming.GetPathTBySpeed(path, (float)moment.ShotProgress);
                    var pathT = new PathT(t);
                    position = path.GetPosition(pathT);
                    if (path.RotationKnots.Count > 0)
                    {
                        rotation = path.GetRotation(pathT);
                    }
                    else
                    {
                        // No rotation knots: look where the camera is going.
                        float ahead = Mathf.Min(t + 0.05f, path.NumPositionKnots - 1);
                        float behind = Mathf.Max(ahead - 0.1f, 0);
                        Vector3 direction = path.GetPosition(new PathT(ahead)) -
                            path.GetPosition(new PathT(behind));
                        rotation = direction.sqrMagnitude > 1e-10f
                            ? Quaternion.LookRotation(direction.normalized, App.Scene.Pose.rotation * Vector3.up)
                            : App.Scene.Pose.rotation;
                    }
                    fov = path.GetFov(pathT);
                    return;
                }
            }
            TrTransform world = App.Scene.Pose * ToTrTransform(shot.FixedPose);
            position = world.translation;
            rotation = world.rotation;
        }

        // While the Movie Camera tool frames a shot, the camera follows the hand instead.
        private bool m_HasCameraOverride;
        private Vector3 m_OverridePosition;
        private Quaternion m_OverrideRotation;

        public void SetCameraOverride(Vector3 position, Quaternion rotation)
        {
            m_HasCameraOverride = true;
            m_OverridePosition = position;
            m_OverrideRotation = rotation;
        }

        public void ClearCameraOverride()
        {
            m_HasCameraOverride = false;
        }

        // Followed layers' content centres, in their own canvas space; measured once per movie.
        private readonly Dictionary<CanvasScript, Vector3> m_LayerCentres =
            new Dictionary<CanvasScript, Vector3>();

        /// Rides the camera along with the shot's followed layer, and turns it toward the layer
        /// if asked. The layer's animation has already been applied for this frame.
        private void ApplyFollow(MovieShot shot, ref Vector3 position, ref Quaternion rotation)
        {
            var anim = Animation;
            if (shot.FollowLayer < 0 || anim == null)
            {
                return;
            }
            int track = MovieManager.Instance.TrackIndexForLayerKey(shot.FollowLayer);
            if (!anim.TryGetAnimatedMotion(track, out TrTransform motion))
            {
                return;
            }
            TrTransform scene = App.Scene.Pose;
            TrTransform camera = scene * (motion * (scene.inverse * TrTransform.TR(position, rotation)));
            position = camera.translation;
            rotation = camera.rotation;

            if (shot.LookAtFollowed)
            {
                CanvasScript canvas = anim.GetTimelineCanvas(track, anim.FrameOn);
                if (canvas != null)
                {
                    if (!m_LayerCentres.TryGetValue(canvas, out Vector3 centre))
                    {
                        centre = canvas.GetCanvasBoundingBox(includeWidgets: true).center;
                        m_LayerCentres[canvas] = centre;
                    }
                    Vector3 direction = canvas.Pose.MultiplyPoint(centre) - position;
                    if (direction.sqrMagnitude > 1e-10f)
                    {
                        rotation = Quaternion.LookRotation(direction.normalized, scene.rotation * Vector3.up);
                    }
                }
            }
        }

        public static TrTransform ToTrTransform(ShotPose pose)
        {
            if (pose == null)
            {
                return TrTransform.identity;
            }
            var rotation = new Quaternion(pose.RX, pose.RY, pose.RZ, pose.RW);
            if (rotation.x == 0 && rotation.y == 0 && rotation.z == 0 && rotation.w == 0)
            {
                rotation = Quaternion.identity;
            }
            return TrTransform.TR(new Vector3(pose.PX, pose.PY, pose.PZ), rotation.normalized);
        }

        /// Scene-space pose for a world-space camera transform (for "use this view" in shots).
        public static ShotPose PoseFromWorld(Vector3 position, Quaternion rotation)
        {
            TrTransform scene = App.Scene.Pose.inverse * TrTransform.TR(position, rotation);
            Quaternion r = scene.rotation.normalized;
            return new ShotPose
            {
                PX = scene.translation.x, PY = scene.translation.y, PZ = scene.translation.z,
                RX = r.x, RY = r.y, RZ = r.z, RW = r.w,
            };
        }

        private static void SetLayerVisible(int layerKey, bool visible)
        {
            var anim = Animation;
            int track = MovieManager.Instance.TrackIndexForLayerKey(layerKey);
            if (anim == null || track < 0 || anim.Timeline[track].Visible == visible)
            {
                return;
            }
            CanvasScript canvas = anim.GetTimelineCanvas(track, anim.FrameOn);
            if (canvas == null)
            {
                anim.SetTrackVisibility(track, visible);
            }
            else if (visible)
            {
                App.Scene.ShowLayer(canvas);
            }
            else
            {
                App.Scene.HideLayer(canvas);
            }
        }

        /// The visibility to save for a layer: its own, not the movie's, while a movie plays.
        public static bool VisibilityForSave(int trackId, bool current)
        {
            if (IsActive && s_Instance.m_OriginalVisibility.TryGetValue(trackId, out bool original))
            {
                return original;
            }
            return current;
        }
    }
}
