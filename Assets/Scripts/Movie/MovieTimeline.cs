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

namespace TiltBrush.Movie
{
    /// What the movie shows at one moment.
    public struct MovieMoment
    {
        public bool HasShot;
        public int ShotIndex;
        public MovieShot Shot;
        /// Seconds since this shot started.
        public double ShotSeconds;
        /// 0 at the start of the shot, 1 at its end.
        public double ShotProgress;
        /// Story (animation) time, in seconds.
        public double StorySeconds;
    }

    /// Layers a shot turns on and off. Layers in neither set are left as they are.
    public sealed class ShotLayerVisibility
    {
        public readonly HashSet<int> Shown = new HashSet<int>();
        public readonly HashSet<int> Hidden = new HashSet<int>();
    }

    /// Resolves a shot list into what is on screen at any time. Immutable snapshot of the
    /// model: build a new one after editing shots.
    public sealed class MovieTimeline
    {
        // Shot boundaries land on exact frame times (n / fps); tolerate rounding.
        private const double kEpsilon = 1e-9;

        private readonly List<MovieShot> m_Shots;
        private readonly double[] m_ShotStart;
        private readonly double[] m_StoryStart;
        private readonly HashSet<int> m_AllSetLayers;
        private readonly Dictionary<int, MovieSet> m_Sets;

        public double TotalSeconds { get; }
        public int ShotCount => m_Shots.Count;

        /// `animationFps` converts JumpToFrame frames into seconds.
        public MovieTimeline(MovieModel model, double animationFps)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            if (!(animationFps > 0)) throw new ArgumentOutOfRangeException(nameof(animationFps));

            m_Shots = model.Shots.ToList();
            m_Sets = new Dictionary<int, MovieSet>();
            foreach (var set in model.Sets)
            {
                m_Sets[set.Id] = set;
            }
            m_AllSetLayers = new HashSet<int>(model.Sets.SelectMany(s => s.Layers));

            int n = m_Shots.Count;
            m_ShotStart = new double[n];
            m_StoryStart = new double[n];
            var setLastStoryEnd = new Dictionary<int, double>();
            double movieTime = 0;
            double previousStoryEnd = 0;
            for (int i = 0; i < n; i++)
            {
                MovieShot shot = m_Shots[i];
                double duration = Math.Max(0, shot.DurationSeconds);
                double story;
                switch (shot.TimeMode)
                {
                    case CutTimeMode.JumpToFrame:
                        story = Math.Max(0, shot.JumpToFrame) / animationFps;
                        break;
                    case CutTimeMode.ResumeSets:
                        // The first of the shot's sets that has been on screen before decides;
                        // a set never seen before simply continues.
                        story = previousStoryEnd;
                        foreach (int setId in shot.Sets)
                        {
                            if (setLastStoryEnd.TryGetValue(setId, out double last))
                            {
                                story = last;
                                break;
                            }
                        }
                        break;
                    default:
                        story = previousStoryEnd;
                        break;
                }
                m_ShotStart[i] = movieTime;
                m_StoryStart[i] = story;
                movieTime += duration;
                previousStoryEnd = story + duration;
                if (duration > 0)
                {
                    foreach (int setId in shot.Sets)
                    {
                        setLastStoryEnd[setId] = previousStoryEnd;
                    }
                }
            }
            TotalSeconds = movieTime;
        }

        public double ShotStartSeconds(int shotIndex) => m_ShotStart[shotIndex];
        public double ShotStoryStartSeconds(int shotIndex) => m_StoryStart[shotIndex];

        /// What is on screen `movieSeconds` into the movie. Times before the start show the
        /// first frame; times after the end hold the last frame. A cut happens exactly at a
        /// shot's start time: that frame already belongs to the new shot.
        public MovieMoment At(double movieSeconds)
        {
            var moment = new MovieMoment();
            int index = -1;
            for (int i = 0; i < m_Shots.Count; i++)
            {
                if (m_Shots[i].DurationSeconds <= 0)
                {
                    continue; // Never on screen.
                }
                if (index < 0 || m_ShotStart[i] <= movieSeconds + kEpsilon)
                {
                    index = i;
                }
                else
                {
                    break;
                }
            }
            if (index < 0)
            {
                return moment;
            }

            MovieShot shot = m_Shots[index];
            double duration = shot.DurationSeconds;
            double local = Math.Min(Math.Max(0, movieSeconds - m_ShotStart[index]), duration);
            if (local < kEpsilon)
            {
                local = 0;
            }
            moment.HasShot = true;
            moment.ShotIndex = index;
            moment.Shot = shot;
            moment.ShotSeconds = local;
            moment.ShotProgress = local / duration;
            moment.StorySeconds = m_StoryStart[index] + local;
            return moment;
        }

        /// Which layers the shot shows and hides: its sets' layers are shown, other sets'
        /// layers hidden, then the shot's own overrides are applied.
        public ShotLayerVisibility LayersFor(MovieShot shot)
        {
            var result = new ShotLayerVisibility();
            foreach (int setId in shot.Sets)
            {
                if (m_Sets.TryGetValue(setId, out var set))
                {
                    result.Shown.UnionWith(set.Layers);
                }
            }
            foreach (int layer in m_AllSetLayers)
            {
                if (!result.Shown.Contains(layer))
                {
                    result.Hidden.Add(layer);
                }
            }
            foreach (int layer in shot.HideLayers)
            {
                result.Shown.Remove(layer);
                result.Hidden.Add(layer);
            }
            foreach (int layer in shot.ShowLayers)
            {
                result.Hidden.Remove(layer);
                result.Shown.Add(layer);
            }
            return result;
        }
    }
}
