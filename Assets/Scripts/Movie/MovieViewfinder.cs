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
    /// The Movie panel's screen: shows what the movie camera sees (the same render the camera
    /// path preview uses), with a bar showing how far through the movie it is. Field names
    /// match CameraPathPreviewScreen, so the screen can be cloned from that prefab.
    public class MovieViewfinder : MonoBehaviour
    {
        [SerializeField] private GameObject m_Mesh;
        [SerializeField] private Material m_UninitializedCameraMaterial;
        [SerializeField] private GameObject m_PauseIcon;
        [SerializeField] private GameObject m_PlayIcon;
        [SerializeField] private Collider m_ScrubBar;
        [SerializeField] private Transform m_ScrubBarCursor;
        [SerializeField] private Transform m_ScrubBarForeground;

        private Renderer m_Renderer;
        private bool m_ShowingCamera;

        void Awake()
        {
            m_Renderer = m_Mesh != null ? m_Mesh.GetComponent<Renderer>() : null;
            if (m_Renderer != null && m_UninitializedCameraMaterial != null)
            {
                m_Renderer.material = m_UninitializedCameraMaterial;
            }
        }

        void Update()
        {
            ScreenshotManager screen = SketchControlsScript.m_Instance?.CameraPathCaptureRig?.Manager;
            bool active = MovieDirector.IsActive && screen != null &&
                screen.LeftEyeMaterialRenderTextureExists;
            if (active != m_ShowingCamera && m_Renderer != null)
            {
                m_ShowingCamera = active;
                m_Renderer.material = active ? screen.LeftEyeMaterial : m_UninitializedCameraMaterial;
            }

            bool paused = active && MovieDirector.Instance.IsPaused;
            if (m_PlayIcon != null) m_PlayIcon.SetActive(paused);
            if (m_PauseIcon != null) m_PauseIcon.SetActive(false);
            if (m_ScrubBar != null) m_ScrubBar.gameObject.SetActive(active);
            if (active && MovieDirector.Instance.TotalSeconds > 0)
            {
                SetProgress((float)(MovieDirector.Instance.CurrentSeconds / MovieDirector.Instance.TotalSeconds));
            }
        }

        private void SetProgress(float zeroToOne)
        {
            zeroToOne = Mathf.Clamp01(zeroToOne);
            if (m_ScrubBarForeground != null)
            {
                Vector3 scale = m_ScrubBarForeground.localScale;
                scale.x = zeroToOne;
                m_ScrubBarForeground.localScale = scale;
                Vector3 position = m_ScrubBarForeground.localPosition;
                position.x = -0.5f + zeroToOne * 0.5f;
                m_ScrubBarForeground.localPosition = position;
            }
            if (m_ScrubBarCursor != null)
            {
                Vector3 position = m_ScrubBarCursor.localPosition;
                position.x = -0.5f + zeroToOne;
                m_ScrubBarCursor.localPosition = position;
            }
        }
    }
}
