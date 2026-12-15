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

namespace TiltBrush.FrameAnimation
{
    /// Drives animation playback from the video capture clock instead of wall-clock time.
    ///
    /// Offline and 360 (ODS) renders take far longer than real time per frame, so a
    /// wall-clock-driven timeline would skip or race ahead in the exported video. While a
    /// capture is active, the animation plays from frame 0 at capture start, and its time is
    /// either Unity game time (deterministic when Time.captureFramerate is set by the video
    /// recorder) or an explicit per-frame time pushed by the ODS driver.
    public static class AnimationCaptureClock
    {
        private static bool s_Active;
        private static float s_StartGameTime;
        private static double? s_ExplicitSeconds;

        public static bool IsActive => s_Active;

        /// Game-time seconds since BeginGameTime, ignoring any explicit animation time.
        /// For a movie render this is movie time, while Seconds is story time.
        public static double CaptureSeconds => (double)(Time.time - s_StartGameTime);

        /// Seconds of animation time elapsed since the capture started.
        public static double Seconds =>
            s_ExplicitSeconds ?? (double)(Time.time - s_StartGameTime);

        /// Start following Unity game time. Used by the in-app video recorder, which sets
        /// Time.captureFramerate for offline renders so each frame advances exactly 1/fps.
        public static void BeginGameTime()
        {
            s_Active = true;
            s_ExplicitSeconds = null;
            s_StartGameTime = Time.time;
        }

        /// Set the animation time directly. Used by renderers that step frames themselves.
        public static void SetExplicit(double seconds)
        {
            s_Active = true;
            s_ExplicitSeconds = seconds;
        }

        public static void End()
        {
            s_Active = false;
            s_ExplicitSeconds = null;
        }
    }
} // namespace TiltBrush.FrameAnimation
