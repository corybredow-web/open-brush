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

using System;

namespace TiltBrush
{
    /// Pure timing rules for frame-accurate video during offline and 360 capture.
    /// Kept free of UnityEngine so it can be unit tested anywhere.
    public static class CaptureVideoTiming
    {
        // Guards against seconds * frameRate landing a hair below a whole frame
        // (for example 1/30 * 30 = 0.99999999).
        private const double kFrameEpsilon = 1e-6;

        /// Index of the video frame to show `seconds` after capture start. Videos that were
        /// playing restart from their first frame when capture starts, so a render shows the
        /// same video frames every time it is made.
        public static long FrameAt(double seconds, double frameRate, long frameCount, bool loop)
        {
            if (frameRate <= 0 || frameCount <= 0 || double.IsNaN(seconds) || seconds <= 0)
            {
                return 0;
            }
            long frame = (long)Math.Floor(seconds * frameRate + kFrameEpsilon);
            if (loop)
            {
                return frame % frameCount;
            }
            return Math.Min(frame, frameCount - 1);
        }
    }

    /// Decides, once per captured frame, whether the recorder may capture or must hold
    /// game time until every video has decoded the frame it was asked for. A frame that
    /// never arrives (a broken decoder, say) is given up on after a timeout, so a render
    /// can't hang forever.
    public sealed class CaptureHoldState
    {
        public const double kDefaultTimeoutSeconds = 5.0;

        private readonly double m_TimeoutSeconds;
        private bool m_Holding;
        private double m_HoldStartRealtime;

        public CaptureHoldState(double timeoutSeconds = kDefaultTimeoutSeconds)
        {
            m_TimeoutSeconds = timeoutSeconds;
        }

        public bool IsHolding => m_Holding;

        /// Number of frames captured without their video frame because decoding timed out.
        public int TimeoutCount { get; private set; }

        /// True when the last Evaluate gave up waiting and allowed capture anyway.
        public bool LastEvaluateTimedOut { get; private set; }

        /// Returns true if this frame may be captured.
        public bool Evaluate(bool framesReady, double realtimeNow)
        {
            LastEvaluateTimedOut = false;
            if (framesReady)
            {
                m_Holding = false;
                return true;
            }
            if (!m_Holding)
            {
                m_Holding = true;
                m_HoldStartRealtime = realtimeNow;
                return false;
            }
            if (realtimeNow - m_HoldStartRealtime >= m_TimeoutSeconds)
            {
                m_Holding = false;
                TimeoutCount++;
                LastEvaluateTimedOut = true;
                return true;
            }
            return false;
        }

        public void Reset()
        {
            m_Holding = false;
            TimeoutCount = 0;
            LastEvaluateTimedOut = false;
        }
    }
}
