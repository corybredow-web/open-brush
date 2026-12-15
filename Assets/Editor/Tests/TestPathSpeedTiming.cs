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
using NUnit.Framework;
using TiltBrush.FrameAnimation;

namespace TiltBrush.Tests
{
    internal class TestPathSpeedTiming
    {
        // A straight path, t from 0 to `segments`, one unit of distance per unit of t,
        // sampled `perSegment` times per segment, with speed given as a function of t.
        private static PathSpeedTiming Straight(int segments, int perSegment, Func<double, double> speedAt)
        {
            var t = new List<double>();
            var d = new List<double>();
            var v = new List<double>();
            int n = segments * perSegment;
            for (int i = 0; i <= n; i++)
            {
                double ti = i / (double)perSegment;
                t.Add(ti);
                d.Add(ti);
                v.Add(speedAt(ti));
            }
            return PathSpeedTiming.Build(t, d, v, minSpeed: 0.05);
        }

        [Test]
        public void StartsAtStartAndEndsExactlyAtEnd()
        {
            var timing = Straight(4, 32, _ => 1.0);
            Assert.AreEqual(0.0, timing.PathTAt(0), 1e-12);
            Assert.AreEqual(4.0, timing.PathTAt(1), 1e-12);
            Assert.AreEqual(0.0, timing.PathTAt(-0.5), 1e-12);
            Assert.AreEqual(4.0, timing.PathTAt(1.5), 1e-12);
            Assert.AreEqual(0.0, timing.PathTAt(double.NaN), 1e-12);
        }

        [Test]
        public void ConstantSpeedMovesEvenlyByDistance()
        {
            var timing = Straight(4, 32, _ => 3.0);
            for (int i = 0; i <= 100; i++)
            {
                Assert.AreEqual(4.0 * i / 100.0, timing.PathTAt(i / 100.0), 1e-9);
            }
        }

        [Test]
        public void SlowHalfTakesLongerThanFastHalf()
        {
            // First half at speed 1, second half at speed 3: first half takes 3x as long,
            // so it uses 3/4 of the clip.
            var timing = Straight(2, 400, t => t < 1 ? 1.0 : 3.0);
            Assert.AreEqual(1.0, timing.PathTAt(0.75), 0.01);
            Assert.Less(timing.PathTAt(0.5), 1.0);
        }

        [Test]
        public void ScalingAllSpeedsDoesNotChangeTiming()
        {
            // Fit-to-clip: only relative speeds matter, so the clip always lands on the same frame.
            var slow = Straight(3, 50, t => 1 + t);
            var fast = Straight(3, 50, t => 10 * (1 + t));
            for (int i = 0; i <= 50; i++)
            {
                Assert.AreEqual(slow.PathTAt(i / 50.0), fast.PathTAt(i / 50.0), 1e-9);
            }
        }

        [Test]
        public void AlwaysMovesForwardAndIsRepeatable()
        {
            var timing = Straight(5, 40, t => 0.2 + Math.Abs(Math.Sin(t * 2)));
            var again = Straight(5, 40, t => 0.2 + Math.Abs(Math.Sin(t * 2)));
            double previous = -1;
            for (int i = 0; i <= 1000; i++)
            {
                double p = i / 1000.0;
                double t = timing.PathTAt(p);
                Assert.GreaterOrEqual(t, previous);
                Assert.AreEqual(t, again.PathTAt(p), 0.0);
                previous = t;
            }
        }

        [Test]
        public void ZeroOrNegativeSpeedIsClampedSoObjectNeverStops()
        {
            var timing = Straight(2, 100, t => t < 1 ? 0.0 : -5.0);
            // Clamped to the same minimum everywhere: even motion.
            Assert.AreEqual(1.0, timing.PathTAt(0.5), 1e-9);
        }

        [Test]
        public void ZeroLengthPathMovesEvenlyThroughT()
        {
            var t = new List<double> { 0, 0.5, 1 };
            var d = new List<double> { 0, 0, 0 };
            var v = new List<double> { 1, 1, 1 };
            var timing = PathSpeedTiming.Build(t, d, v, 0.05);
            Assert.AreEqual(0.5, timing.PathTAt(0.5), 1e-12);
        }

        [Test]
        public void RejectsBadInput()
        {
            Assert.Throws<ArgumentException>(() =>
                PathSpeedTiming.Build(new[] { 0.0 }, new[] { 0.0 }, new[] { 1.0 }, 0.05));
            Assert.Throws<ArgumentException>(() =>
                PathSpeedTiming.Build(new[] { 0.0, 1 }, new[] { 0.0 }, new[] { 1.0, 1 }, 0.05));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                PathSpeedTiming.Build(new[] { 0.0, 1 }, new[] { 0.0, 1 }, new[] { 1.0, 1 }, 0));
        }
    }
}
