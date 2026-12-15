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
    internal class TestTimedPathMotion
    {
        // A straight path through anchors 0..segments, one unit of distance per unit of t.
        private static TimedPathMotion Path(int segments, Func<double, double> speedAt,
                                            IEnumerable<PathTimeKey> keys, double clipStart = 0,
                                            double clipEnd = 10, int perSegment = 200)
        {
            var t = new List<double>();
            var d = new List<double>();
            var v = new List<double>();
            for (int i = 0; i <= segments * perSegment; i++)
            {
                double ti = i / (double)perSegment;
                t.Add(ti);
                d.Add(ti);
                v.Add(speedAt(ti));
            }
            return TimedPathMotion.Build(t, d, v, 0.05, keys, clipStart, clipEnd);
        }

        // The pitch: anchor 0 glove, 1 release, 2 bat, 3 top of the fly ball, 4 the window.
        private static readonly PathTimeKey[] Pitch =
        {
            new PathTimeKey(0, 0.0, 1.0),   // in the glove until the windup ends
            new PathTimeKey(1, 1.5),        // released
            new PathTimeKey(2, 2.0),        // "he swings"
            new PathTimeKey(3, 4.0),        // "it is going and going"
            new PathTimeKey(4, 7.25),       // "OH NO": the window
        };

        [Test]
        public void ArrivesAtEveryTimedAnchorExactly()
        {
            var ball = Path(4, _ => 1, Pitch);
            Assert.AreEqual(1.0, ball.PathTAt(1.5), 1e-9);
            Assert.AreEqual(2.0, ball.PathTAt(2.0), 1e-9);
            Assert.AreEqual(3.0, ball.PathTAt(4.0), 1e-9);
            Assert.AreEqual(4.0, ball.PathTAt(7.25), 1e-9);
        }

        [Test]
        public void WaitsToStartHoldsAndStops()
        {
            var ball = Path(4, _ => 1, Pitch);
            Assert.AreEqual(0.0, ball.PathTAt(-2), 1e-12);   // before the movie
            Assert.AreEqual(0.0, ball.PathTAt(0.9), 1e-12);  // still in the glove
            Assert.IsFalse(ball.IsMovingAt(0.9));
            Assert.IsTrue(ball.IsMovingAt(1.2));
            Assert.AreEqual(4.0, ball.PathTAt(9), 1e-12);    // came to rest
            Assert.IsFalse(ball.IsMovingAt(9));
            Assert.AreEqual(1.0, ball.StartSeconds, 0);
            Assert.AreEqual(7.25, ball.EndSeconds, 0);
        }

        [Test]
        public void SpeedBetweenTimedAnchorsIsCalculated()
        {
            var ball = Path(4, _ => 1, Pitch);
            // Glove to release: one unit in 0.5 s; bat to sky: one unit in 2 s.
            Assert.AreEqual(0.5, ball.PathTAt(1.25), 1e-9);
            Assert.AreEqual(2.5, ball.PathTAt(3.0), 1e-9);
        }

        [Test]
        public void SpeedKnotsShapeAStretchWithoutMovingItsTimes()
        {
            // Slow first half of the long fly (speed 1), fast second half (speed 3).
            var ball = Path(4, t => t > 3 && t < 3.5 ? 1 : (t >= 3.5 && t <= 4 ? 3 : 1), Pitch);
            Assert.AreEqual(3.0, ball.PathTAt(4.0), 1e-9);
            Assert.AreEqual(4.0, ball.PathTAt(7.25), 1e-9);
            // The slow half takes 3/4 of the 3.25 s stretch.
            Assert.AreEqual(3.5, ball.PathTAt(4.0 + 0.75 * 3.25), 0.01);
        }

        [Test]
        public void UntimedPathMovesFittedToItsClipAsBefore()
        {
            Func<double, double> speed = t => 0.5 + t;
            var motion = Path(3, speed, new PathTimeKey[0], clipStart: 2, clipEnd: 6);
            var t2 = new List<double>(); var d2 = new List<double>(); var v2 = new List<double>();
            for (int i = 0; i <= 600; i++) { double ti = i / 200.0; t2.Add(ti); d2.Add(ti); v2.Add(speed(ti)); }
            var fit = PathSpeedTiming.Build(t2, d2, v2, 0.05);
            for (int i = 0; i <= 40; i++)
            {
                double progress = i / 40.0;
                Assert.AreEqual(fit.PathTAt(progress), motion.PathTAt(2 + 4 * progress), 1e-9);
            }
        }

        [Test]
        public void UntimedEndAnchorsUseTheClipTimes()
        {
            var motion = Path(2, _ => 1, new[] { new PathTimeKey(1, 3) }, clipStart: 1, clipEnd: 9);
            Assert.AreEqual(0.0, motion.PathTAt(1), 1e-12);
            Assert.AreEqual(1.0, motion.PathTAt(3), 1e-9);
            Assert.AreEqual(1.5, motion.PathTAt(6), 1e-9);
            Assert.AreEqual(2.0, motion.PathTAt(9), 1e-12);
        }

        [Test]
        public void TimesThatGoBackwardsAreClampedSoItNeverReverses()
        {
            var motion = Path(3, _ => 1, new[]
            {
                new PathTimeKey(0, 1), new PathTimeKey(1, 5), new PathTimeKey(2, 3), new PathTimeKey(3, 6),
            });
            double previous = -1;
            for (int i = 0; i <= 80; i++)
            {
                double t = motion.PathTAt(i / 10.0);
                Assert.GreaterOrEqual(t, previous);
                previous = t;
            }
            Assert.AreEqual(2.0, motion.PathTAt(5.0), 1e-9); // jumped straight past the late anchor
        }

        [Test]
        public void KeysOffThePathAndUnsortedKeysAreHandled()
        {
            var motion = Path(2, _ => 1, new[]
            {
                new PathTimeKey(2, 4), new PathTimeKey(9, 1), new PathTimeKey(0, 0), new PathTimeKey(-3, 2),
            });
            Assert.AreEqual(2, motion.Keys.Count); // the anchors at 0 and 2; the others are off the path
            Assert.AreEqual(1.0, motion.PathTAt(2), 1e-9);
        }

        [Test]
        public void SameTimeOnTwoAnchorsJumps()
        {
            var motion = Path(2, _ => 1, new[] { new PathTimeKey(0, 1), new PathTimeKey(1, 1), new PathTimeKey(2, 3) });
            Assert.AreEqual(1.0, motion.PathTAt(1.0001), 1e-3);
        }

        [Test]
        public void EveryRenderFrameIsRepeatable()
        {
            var a = Path(4, t => 1 + Math.Sin(t), Pitch);
            var b = Path(4, t => 1 + Math.Sin(t), Pitch);
            for (int f = 0; f < 300; f++)
            {
                Assert.AreEqual(a.PathTAt(f / 30.0), b.PathTAt(f / 30.0), 0.0);
            }
        }

        [Test]
        public void TimeAnchorClicksSetArrivalThenHold()
        {
            var first = AnchorTimeRule.Click(null, null, 1.0);          // reach the glove at 1.0
            Assert.AreEqual(1.0, first.arrive, 0);
            Assert.IsNull(first.leave);
            var hold = AnchorTimeRule.Click(first.arrive, first.leave, 2.5); // click again later
            Assert.AreEqual(1.0, hold.arrive, 0);
            Assert.AreEqual(2.5, hold.leave.Value, 0);
            var moved = AnchorTimeRule.Click(1.0, 2.5, 0.5);             // earlier: re-time it
            Assert.AreEqual(0.5, moved.arrive, 0);
            Assert.IsNull(moved.leave);
            var same = AnchorTimeRule.Click(1.0, null, 1.0);             // same moment again
            Assert.AreEqual(1.0, same.arrive, 0);
            Assert.IsNull(same.leave);
        }
    }
}
