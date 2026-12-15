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

using UnityEngine;

namespace TiltBrush.Movie
{
    /// The Movie Camera tool: the movie camera in your brush hand, used like the Camera tool.
    ///
    ///   Trigger (hold)   The camera follows your hand and the viewfinder shows that framing
    ///                    live; release to set the current shot's camera there.
    ///   Thumbstick / pad Swipe left / right for the previous / next shot (the viewfinder jumps
    ///                    to it), with the Camera tool's swipe hint and feel.
    ///   Menu button      Play / pause the movie.
    ///
    /// Created in code by SketchSurfacePanel (like a scene tool, it is a child of the sketch
    /// surface), so it needs no scene or prefab setup; its viewfinder is built here too.
    public class MovieTool : BaseTool
    {
        private const float kViewfinderWidth = 0.16f; // metres, 16:9

        private readonly ShotSwipe m_Swipe = new ShotSwipe(); // The Camera tool's swipe values.
        private bool m_Framing;
        private bool m_StartedPreview;
        private GameObject m_Viewfinder;
        private Renderer m_ViewfinderRenderer;

        public static MovieTool Create(Transform sketchSurface)
        {
            var go = new GameObject("MovieTool");
            go.transform.SetParent(sketchSurface, false);
            var tool = go.AddComponent<MovieTool>();
            tool.m_Type = ToolType.MovieTool;
            return tool;
        }

        /// The viewfinder quad, built the first time the tool is picked (controllers exist by
        /// then). It shows the capture camera's render, so it needs no material of its own.
        private void EnsureViewfinder()
        {
            if (m_Viewfinder != null) return;
            m_Viewfinder = GameObject.CreatePrimitive(PrimitiveType.Quad);
            m_Viewfinder.name = "MovieToolViewfinder";
            Destroy(m_Viewfinder.GetComponent<Collider>());
            m_ViewfinderRenderer = m_Viewfinder.GetComponent<Renderer>();
            m_ViewfinderRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_Viewfinder.SetActive(false);
            AttachViewfinder();
        }

        override protected void OnSwap()
        {
            AttachViewfinder();
        }

        private void AttachViewfinder()
        {
            if (m_Viewfinder == null) return;
            Transform hand = InputManager.Brush.Geometry.ToolAttachPoint;
            m_Viewfinder.transform.SetParent(hand, false);
            // Above the controller, facing the viewer like a camera's rear screen.
            m_Viewfinder.transform.localPosition = new Vector3(0, 0.07f, 0.02f);
            m_Viewfinder.transform.localRotation = Quaternion.identity;
            m_Viewfinder.transform.localScale = new Vector3(kViewfinderWidth, kViewfinderWidth * 9f / 16f, 1);
        }

        override public void EnableTool(bool bEnable)
        {
            base.EnableTool(bEnable);
            if (bEnable) EnsureViewfinder();
            if (m_Viewfinder != null) m_Viewfinder.SetActive(false); // Shown once live.
            m_Framing = false;
            if (MovieDirector.IsActive)
            {
                MovieDirector.Instance.ClearCameraOverride();
            }
            if (bEnable)
            {
                // Look at the current shot through the viewfinder.
                m_StartedPreview = !MovieDirector.IsActive;
                if (m_StartedPreview && !MovieVrActions.CueCurrentShot())
                {
                    m_StartedPreview = false;
                }
                InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.05f);
            }
            else if (m_StartedPreview && MovieDirector.IsActive &&
                MovieDirector.Instance.CurrentMode == MovieDirector.Mode.Preview)
            {
                MovieDirector.Instance.Stop();
                m_StartedPreview = false;
            }
        }

        override public void HideTool(bool bHide)
        {
            base.HideTool(bHide);
            if (m_Viewfinder != null && bHide) m_Viewfinder.SetActive(false);
        }

        override public void UpdateTool()
        {
            base.UpdateTool();
            if (m_ToolHidden || m_EatInput) return;

            UpdateViewfinder();

            // While a movie renders, the tool only watches.
            if (MovieDirector.IsActive && MovieDirector.Instance.CurrentMode != MovieDirector.Mode.Preview)
            {
                return;
            }

            // Menu button: play / pause.
            if (InputManager.m_Instance.GetCommandDown(InputManager.SketchCommands.MenuContextClick))
            {
                MovieVrActions.PlayPause();
            }

            // Trigger: frame the current shot with your hand.
            Transform hand = InputManager.m_Instance.GetBrushControllerAttachPoint();
            bool trigger = InputManager.m_Instance.GetCommand(InputManager.SketchCommands.Activate);
            if (trigger && !m_Framing)
            {
                if (MovieVrActions.CurrentShot == null)
                {
                    MovieVrActions.NewShotHere(onSelectedPath: false);
                }
                m_Framing = MovieVrActions.CurrentShot != null && MovieVrActions.CueCurrentShot();
            }
            if (m_Framing)
            {
                MovieDirector.Instance.SetCameraOverride(hand.position, hand.rotation);
                if (!trigger)
                {
                    m_Framing = false;
                    MovieDirector.Instance.ClearCameraOverride();
                    MovieVrActions.FrameCurrentShot(hand.position, hand.rotation);
                    InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.1f);
                }
                return; // No shot switching while framing.
            }

            UpdateShotSwipe();
        }

        /// Previous / next shot from the thumbstick or touchpad, as MultiCamTool switches styles.
        private void UpdateShotSwipe()
        {
            int step = m_Swipe.Update(
                InputManager.m_Instance.IsBrushScrollActive(),
                App.VrSdk.AnalogIsStick(InputManager.ControllerName.Brush),
                InputManager.m_Instance.GetBrushScrollAmount(),
                Time.deltaTime);
            if (step != 0)
            {
                MovieVrActions.StepShot(step);
                InputManager.m_Instance.TriggerHaptics(InputManager.ControllerName.Brush, 0.1f);
            }
        }

        private void UpdateViewfinder()
        {
            if (m_Viewfinder == null) return;
            var screen = SketchControlsScript.m_Instance.CameraPathCaptureRig.Manager;
            bool live = MovieDirector.IsActive && screen != null && screen.LeftEyeMaterialRenderTextureExists;
            if (live && m_ViewfinderRenderer.sharedMaterial != screen.LeftEyeMaterial)
            {
                m_ViewfinderRenderer.sharedMaterial = screen.LeftEyeMaterial;
            }
            if (m_Viewfinder.activeSelf != live)
            {
                m_Viewfinder.SetActive(live);
            }
        }

        override public void AssignControllerMaterials(InputManager.ControllerName controller)
        {
            if (controller == InputManager.ControllerName.Brush)
            {
                // The Camera tool's swipe hint: swipe for the previous / next shot.
                InputManager.Brush.Geometry.ShowMulticamSwipe(true);
            }
        }

        override public bool CanAdjustSize() => false;
        override public bool AllowsWidgetManipulation() => !m_Framing;
        override public bool AvailableDuringLoading() => false;

        override protected void OnDestroy()
        {
            base.OnDestroy();
            if (m_Viewfinder != null) Destroy(m_Viewfinder);
        }
    }
}
