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
using UnityEngine;

namespace TiltBrush.FrameAnimation
{
    /// Where along its animation path an animated layer is, for a given point in its clip.
    public static class AnimationPathTiming
    {
        // Samples per path segment when measuring distance and speed. Plenty for smooth
        // motion; a 20-knot path is ~1000 cheap spline evaluations.
        private const int kSamplesPerSegment = 48;

        // Timings are rebuilt at most once per Unity frame per path, so edits to knots and
        // speed knots show up immediately without any change tracking.
        private static readonly Dictionary<CameraPath, PathSpeedTiming> s_FrameCache =
            new Dictionary<CameraPath, PathSpeedTiming>();
        private static readonly Dictionary<CameraPath, TimedPathMotion> s_TimedCache =
            new Dictionary<CameraPath, TimedPathMotion>();
        private static int s_CacheFrame = -1;

        public static bool HasTimedAnchors(CameraPath path) =>
            path.PositionKnots != null && path.PositionKnots.Any(k => k != null && k.IsTimed);

        /// Path parameter at `storySeconds` for a path with timed anchors (see
        /// TimedPathMotion); its untimed ends take the clip's start and end times.
        public static float GetTimedPathT(CameraPath path, double storySeconds,
                                          double clipStartSeconds, double clipEndSeconds)
        {
            int lastKnot = path.NumPositionKnots - 1;
            if (lastKnot <= 0)
            {
                return 0;
            }
            RefreshCacheFrame();
            if (!s_TimedCache.TryGetValue(path, out var motion))
            {
                Sample(path, lastKnot, out var t, out var distance, out var speed);
                var keys = new List<PathTimeKey>();
                for (int i = 0; i <= lastKnot; i++)
                {
                    var knot = path.PositionKnots[i];
                    if (knot != null && knot.ArriveSeconds.HasValue)
                    {
                        double arrive = knot.ArriveSeconds.Value;
                        keys.Add(new PathTimeKey(i, arrive, knot.LeaveSeconds ?? arrive));
                    }
                }
                motion = TimedPathMotion.Build(t, distance, speed, CameraPathSpeedKnot.kMinSpeed,
                    keys, clipStartSeconds, clipEndSeconds);
                s_TimedCache[path] = motion;
            }
            return (float)motion.PathTAt(storySeconds);
        }

        private static void RefreshCacheFrame()
        {
            if (s_CacheFrame != Time.frameCount)
            {
                s_FrameCache.Clear();
                s_TimedCache.Clear();
                s_CacheFrame = Time.frameCount;
            }
        }

        /// Path parameter for `progress` through the clip (0 = start, 1 = end).
        /// Without speed knots this is the original behaviour: equal time per segment.
        /// With speed knots, speed varies like a camera path's, fitted to the clip.
        public static float GetPathT(CameraPath path, float progress)
        {
            int lastKnot = path.NumPositionKnots - 1;
            if (lastKnot <= 0)
            {
                return 0;
            }
            progress = Mathf.Clamp01(progress);
            if (path.SpeedKnots == null || path.SpeedKnots.Count == 0)
            {
                return progress * lastKnot;
            }
            return (float)GetTiming(path, lastKnot).PathTAt(progress);
        }

        /// Path parameter for `progress`, always moving by speed: even speed along the path
        /// when there are no speed knots. Used for movie cameras.
        public static float GetPathTBySpeed(CameraPath path, float progress)
        {
            int lastKnot = path.NumPositionKnots - 1;
            if (lastKnot <= 0)
            {
                return 0;
            }
            return (float)GetTiming(path, lastKnot).PathTAt(Mathf.Clamp01(progress));
        }

        private static PathSpeedTiming GetTiming(CameraPath path, int lastKnot)
        {
            RefreshCacheFrame();
            if (s_FrameCache.TryGetValue(path, out var cached))
            {
                return cached;
            }
            Sample(path, lastKnot, out var t, out var distance, out var speed);
            var timing = PathSpeedTiming.Build(t, distance, speed, CameraPathSpeedKnot.kMinSpeed);
            s_FrameCache[path] = timing;
            return timing;
        }

        private static void Sample(CameraPath path, int lastKnot, out List<double> t,
                                   out List<double> distance, out List<double> speed)
        {
            int count = lastKnot * kSamplesPerSegment + 1;
            t = new List<double>(count);
            distance = new List<double>(count);
            speed = new List<double>(count);
            Vector3 previous = Vector3.zero;
            double travelled = 0;
            for (int i = 0; i < count; i++)
            {
                float ti = i / (float)kSamplesPerSegment;
                var pathT = new PathT(ti);
                Vector3 position = path.GetPosition(pathT);
                if (i > 0)
                {
                    travelled += Vector3.Distance(previous, position);
                }
                previous = position;
                t.Add(ti);
                distance.Add(travelled);
                speed.Add(path.GetSpeed(pathT));
            }
        }
    }
}
