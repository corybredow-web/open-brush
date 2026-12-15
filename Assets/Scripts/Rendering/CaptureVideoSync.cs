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

using System.Linq;
using UnityEngine;

namespace TiltBrush
{
    /// Keeps imported videos frame-accurate during offline and 360 (ODS) renders.
    ///
    /// Each captured frame, every playing video is moved to exactly the frame for the capture
    /// time (AnimationCaptureClock), so a render shows the same video frames every time and
    /// stays in step with animation and camera paths. When a video frame is still decoding:
    ///   - the in-app offline recorder skips capturing and holds game time (Time.timeScale = 0)
    ///     until it is ready, so nothing else moves either;
    ///   - the ODS driver waits before rendering the frame.
    /// Real-time recordings are left alone: they cannot pause without losing audio sync.
    public static class CaptureVideoSync
    {
        private static bool s_Active;
        private static readonly CaptureHoldState s_Hold = new CaptureHoldState();
        private static int s_EvaluatedFrame = -1;
        private static bool s_CaptureThisFrame = true;
        private static bool s_TimeHeld;
        private static float s_TimeScaleBeforeHold = 1f;

        public static bool IsActive => s_Active;

        public static void Begin()
        {
            if (s_Active)
            {
                return;
            }
            s_Active = true;
            s_Hold.Reset();
            s_EvaluatedFrame = -1;
            s_CaptureThisFrame = true;
        }

        public static void End()
        {
            if (!s_Active)
            {
                return;
            }
            SetTimeHeld(false);
            foreach (var video in ReferenceVideo.LivePlayers.ToArray())
            {
                video.EndCaptureStepping(resumePlayback: true);
            }
            if (s_Hold.TimeoutCount > 0)
            {
                Debug.LogWarning(
                    $"Video capture: {s_Hold.TimeoutCount} frame(s) were captured before an imported " +
                    "video frame finished decoding.");
            }
            s_Active = false;
        }

        /// For recorders that run once per Unity frame at a fixed capture framerate. Returns
        /// whether this frame may be captured; if not, game time is held so the next frame shows
        /// the same moment. Evaluated once per Unity frame, so it is safe to call from several
        /// places in the same frame.
        public static bool ShouldCaptureThisFrame()
        {
            if (!s_Active)
            {
                return true;
            }
            if (Time.frameCount == s_EvaluatedFrame)
            {
                return s_CaptureThisFrame;
            }
            s_EvaluatedFrame = Time.frameCount;
            bool ready = StepVideos(FrameAnimation.AnimationCaptureClock.Seconds);
            s_CaptureThisFrame = s_Hold.Evaluate(ready, Time.realtimeSinceStartupAsDouble);
            SetTimeHeld(!s_CaptureThisFrame);
            return s_CaptureThisFrame;
        }

        /// For renderers that step their own frames (ODS). Moves videos to `seconds` and returns
        /// whether every video frame is ready to render; call again for the same frame until it
        /// returns true. Does not touch Time.timeScale.
        public static bool ReadyForExplicitFrame(double seconds)
        {
            Begin();
            bool ready = StepVideos(seconds);
            return s_Hold.Evaluate(ready, Time.realtimeSinceStartupAsDouble);
        }

        private static bool StepVideos(double seconds)
        {
            bool allReady = true;
            foreach (var video in ReferenceVideo.LivePlayers.ToArray())
            {
                // Videos that finish loading after capture starts are picked up here.
                video.BeginCaptureStepping();
                // Not short-circuited: every video should start seeking this frame.
                allReady &= video.StepToCaptureTime(seconds);
            }
            return allReady;
        }

        private static void SetTimeHeld(bool held)
        {
            if (held == s_TimeHeld)
            {
                return;
            }
            s_TimeHeld = held;
            if (held)
            {
                s_TimeScaleBeforeHold = Time.timeScale;
                Time.timeScale = 0f;
            }
            else
            {
                Time.timeScale = s_TimeScaleBeforeHold;
            }
        }
    }
} // namespace TiltBrush
