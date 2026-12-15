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
using System.Linq;

namespace TiltBrush.FrameAnimation
{
    /// A time on an anchor of an animation path: the object arrives there at `Arrive` and
    /// leaves at `Leave` (equal for no hold). Times are story seconds.
    public struct PathTimeKey
    {
        public double PathT;
        public double Arrive;
        public double Leave;

        public PathTimeKey(double pathT, double arrive, double leave)
        {
            PathT = pathT;
            Arrive = arrive;
            Leave = Math.Max(arrive, leave);
        }

        public PathTimeKey(double pathT, double time) : this(pathT, time, time) { }
    }

    /// What clicking an anchor with the Time Anchor tool does, given the playhead time `now`:
    /// an untimed anchor (or one timed later than now) is reached now; clicking an anchor
    /// again later makes the object hold there until now.
    public static class AnchorTimeRule
    {
        public static (double arrive, double? leave) Click(double? arrive, double? leave, double now)
        {
            if (!arrive.HasValue || now <= arrive.Value + 1e-6)
            {
                return (now, null);
            }
            return (arrive.Value, now);
        }
    }

    /// Where an object is along its path at any story time, from timed anchors.
    ///
    /// Each timed anchor pins when the object is there. Between two timed anchors the object
    /// covers the stretch in exactly the time between them, so its speed is worked out
    /// automatically; speed knots only shape that stretch (slower where they are slow), never
    /// moving the arrival times. Before the first time the object waits at its first anchor
    /// (start now), during a hold it waits at the anchor, and after the last time it stays
    /// at its last anchor (stop now).
    ///
    /// The path's ends get the clip's start and end times unless they are timed themselves,
    /// so a path with no timed anchors moves exactly as before: fitted to its clip.
    ///
    /// Kept free of UnityEngine so it can be unit tested anywhere.
    public sealed class TimedPathMotion
    {
        private readonly double[] m_T;
        private readonly double[] m_Pace; // Cumulative distance / speed along the samples.
        private readonly List<PathTimeKey> m_Keys;

        public IReadOnlyList<PathTimeKey> Keys => m_Keys;
        public double StartSeconds => m_Keys[0].Leave;
        public double EndSeconds => m_Keys[m_Keys.Count - 1].Arrive;

        private TimedPathMotion(double[] t, double[] pace, List<PathTimeKey> keys)
        {
            m_T = t;
            m_Pace = pace;
            m_Keys = keys;
        }

        /// `t`, `distance` and `speed` are samples along the path, as for PathSpeedTiming.
        /// `keys` may be empty and in any order; keys outside the path are ignored. Times that
        /// go backwards along the path are clamped forward so the object never reverses.
        public static TimedPathMotion Build(
            IReadOnlyList<double> t, IReadOnlyList<double> distance, IReadOnlyList<double> speed,
            double minSpeed, IEnumerable<PathTimeKey> keys, double clipStartSeconds,
            double clipEndSeconds)
        {
            if (t == null || distance == null || speed == null) throw new ArgumentNullException();
            int n = t.Count;
            if (n < 2 || distance.Count != n || speed.Count != n)
            {
                throw new ArgumentException("Need at least 2 samples, with equal-length lists.");
            }
            if (!(minSpeed > 0)) throw new ArgumentOutOfRangeException(nameof(minSpeed));

            var ts = new double[n];
            var pace = new double[n];
            for (int i = 0; i < n; i++)
            {
                ts[i] = t[i];
                if (i > 0)
                {
                    double ds = Math.Max(0, distance[i] - distance[i - 1]);
                    pace[i] = pace[i - 1] + ds * 0.5 * (1.0 / Math.Max(speed[i - 1], minSpeed) +
                                                        1.0 / Math.Max(speed[i], minSpeed));
                }
            }

            double first = ts[0], last = ts[n - 1];
            const double kSameKnot = 1e-6;
            var sorted = (keys ?? Enumerable.Empty<PathTimeKey>())
                .Where(k => k.PathT >= first - kSameKnot && k.PathT <= last + kSameKnot &&
                    !double.IsNaN(k.Arrive))
                .OrderBy(k => k.PathT)
                .ToList();
            var result = new List<PathTimeKey>();
            if (sorted.Count == 0 || sorted[0].PathT > first + kSameKnot)
            {
                result.Add(new PathTimeKey(first, clipStartSeconds));
            }
            foreach (var k in sorted)
            {
                var key = new PathTimeKey(Math.Max(first, Math.Min(last, k.PathT)), k.Arrive, k.Leave);
                if (result.Count > 0 && Math.Abs(result[result.Count - 1].PathT - key.PathT) <= kSameKnot)
                {
                    result[result.Count - 1] = key; // A timed anchor replaces the implied one.
                    continue;
                }
                result.Add(key);
            }
            if (result[result.Count - 1].PathT < last - kSameKnot)
            {
                result.Add(new PathTimeKey(last, Math.Max(clipEndSeconds, result[result.Count - 1].Leave)));
            }

            // Never go back in time along the path.
            for (int i = 1; i < result.Count; i++)
            {
                double floor = result[i - 1].Leave;
                if (result[i].Arrive < floor)
                {
                    result[i] = new PathTimeKey(result[i].PathT, floor, Math.Max(floor, result[i].Leave));
                }
            }
            return new TimedPathMotion(ts, pace, result);
        }

        /// Path parameter at `seconds` of story time.
        public double PathTAt(double seconds)
        {
            if (double.IsNaN(seconds) || seconds <= m_Keys[0].Leave)
            {
                return m_Keys[0].PathT;
            }
            for (int i = 1; i < m_Keys.Count; i++)
            {
                PathTimeKey a = m_Keys[i - 1], b = m_Keys[i];
                if (seconds >= b.Arrive)
                {
                    if (seconds <= b.Leave)
                    {
                        // Holding at b, or jumping on past anchors timed at this same moment.
                        int j = i;
                        while (j + 1 < m_Keys.Count && m_Keys[j + 1].Arrive <= seconds) j++;
                        return m_Keys[j].PathT;
                    }
                    continue;
                }
                // Travelling from a to b.
                double span = b.Arrive - a.Leave;
                if (span <= 0) return b.PathT;
                double f = (seconds - a.Leave) / span;
                double paceA = PaceAt(a.PathT), paceB = PaceAt(b.PathT);
                if (paceB <= paceA)
                {
                    return a.PathT + f * (b.PathT - a.PathT);
                }
                return TAtPace(paceA + f * (paceB - paceA), a.PathT, b.PathT);
            }
            return m_Keys[m_Keys.Count - 1].PathT;
        }

        /// True while the object is travelling (not waiting to start, holding or stopped).
        public bool IsMovingAt(double seconds)
        {
            for (int i = 1; i < m_Keys.Count; i++)
            {
                if (seconds > m_Keys[i - 1].Leave && seconds < m_Keys[i].Arrive) return true;
            }
            return false;
        }

        private double PaceAt(double t)
        {
            int hi = Array.BinarySearch(m_T, t);
            if (hi >= 0) return m_Pace[hi];
            hi = ~hi;
            if (hi <= 0) return m_Pace[0];
            if (hi >= m_T.Length) return m_Pace[m_T.Length - 1];
            int lo = hi - 1;
            double f = (t - m_T[lo]) / (m_T[hi] - m_T[lo]);
            return m_Pace[lo] + f * (m_Pace[hi] - m_Pace[lo]);
        }

        private double TAtPace(double pace, double tMin, double tMax)
        {
            int lo = 0, hi = m_Pace.Length - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) / 2;
                if (m_Pace[mid] <= pace) lo = mid; else hi = mid;
            }
            double span = m_Pace[hi] - m_Pace[lo];
            double f = span > 0 ? (pace - m_Pace[lo]) / span : 0;
            double t = m_T[lo] + f * (m_T[hi] - m_T[lo]);
            return Math.Max(tMin, Math.Min(tMax, t));
        }
    }
}
