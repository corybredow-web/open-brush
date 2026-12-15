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
using System.Collections.Generic;

namespace TiltBrush.FrameAnimation
{
    /// Speed-knot timing for an object moving along an animation path, fitted to its clip.
    ///
    /// Built from samples taken along the path: the path parameter t, the distance travelled
    /// so far, and the speed-knot speed there. The time to cover each stretch is distance /
    /// speed, so slow parts take longer and fast parts are quicker, exactly as for camera
    /// paths. That time is then scaled so the whole path takes exactly the clip's length: the
    /// object always reaches the end of its path on the clip's last moment, which keeps
    /// timing locked to the timeline (for example, to a beat in music).
    ///
    /// Kept free of UnityEngine so it can be unit tested anywhere.
    public sealed class PathSpeedTiming
    {
        private readonly double[] m_T;
        private readonly double[] m_Time; // Normalized 0..1 travel time at each sample.

        private PathSpeedTiming(double[] t, double[] time)
        {
            m_T = t;
            m_Time = time;
        }

        /// `t` must be non-decreasing, `distance` cumulative and non-decreasing, and all three
        /// lists the same length (at least 2). Speeds below `minSpeed` are clamped to it, as the
        /// camera does, so the object never stops dead.
        public static PathSpeedTiming Build(
            IReadOnlyList<double> t, IReadOnlyList<double> distance, IReadOnlyList<double> speed,
            double minSpeed)
        {
            if (t == null || distance == null || speed == null)
            {
                throw new ArgumentNullException();
            }
            int n = t.Count;
            if (n < 2 || distance.Count != n || speed.Count != n)
            {
                throw new ArgumentException("Need at least 2 samples, with equal-length lists.");
            }
            if (!(minSpeed > 0))
            {
                throw new ArgumentOutOfRangeException(nameof(minSpeed));
            }

            var ts = new double[n];
            var time = new double[n];
            double total = 0;
            for (int i = 0; i < n; i++)
            {
                ts[i] = t[i];
                if (i > 0)
                {
                    double ds = Math.Max(0, distance[i] - distance[i - 1]);
                    // Trapezoid rule on 1/speed: average pace over the stretch.
                    double pace = 0.5 * (1.0 / Math.Max(speed[i - 1], minSpeed) +
                                         1.0 / Math.Max(speed[i], minSpeed));
                    total += ds * pace;
                }
                time[i] = total;
            }

            if (total <= 0)
            {
                // Zero-length path: fall back to moving evenly through t.
                for (int i = 0; i < n; i++)
                {
                    time[i] = i / (double)(n - 1);
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    time[i] /= total;
                }
            }
            return new PathSpeedTiming(ts, time);
        }

        /// Path parameter t to show at `progress` (0 = clip start, 1 = clip end).
        public double PathTAt(double progress)
        {
            if (double.IsNaN(progress) || progress <= 0)
            {
                return m_T[0];
            }
            if (progress >= 1)
            {
                return m_T[m_T.Length - 1];
            }
            // Last sample whose normalized time is <= progress.
            int lo = 0, hi = m_Time.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (m_Time[mid] <= progress)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid;
                }
            }
            double span = m_Time[hi] - m_Time[lo];
            double f = span > 0 ? (progress - m_Time[lo]) / span : 0;
            return m_T[lo] + f * (m_T[hi] - m_T[lo]);
        }
    }
}
