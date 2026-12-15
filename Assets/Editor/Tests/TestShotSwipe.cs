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

using NUnit.Framework;
using TiltBrush.Movie;

namespace TiltBrush
{
    internal class TestShotSwipe
    {
        const float kFrame = 1f / 90f;

        [Test]
        public void StickStepsOncePushedAndRepeatsAfterDelay()
        {
            var s = new ShotSwipe();
            Assert.AreEqual(0, s.Update(true, true, 0.2f, kFrame), "below the threshold");
            Assert.AreEqual(+1, s.Update(true, true, 0.9f, kFrame), "pushed right");
            int steps = 0;
            // Held for 0.2 s: still inside the repeat delay.
            for (int i = 0; i < 18; i++) steps += s.Update(true, true, 0.9f, kFrame);
            Assert.AreEqual(0, steps);
            // Held past 0.25 s: one repeat.
            for (int i = 0; i < 6; i++) steps += s.Update(true, true, 0.9f, kFrame);
            Assert.AreEqual(1, steps);
        }

        [Test]
        public void StickLeftStepsBack()
        {
            var s = new ShotSwipe();
            Assert.AreEqual(-1, s.Update(true, true, -0.9f, kFrame));
        }

        [Test]
        public void ReleasingResetsTheRepeatDelay()
        {
            var s = new ShotSwipe();
            Assert.AreEqual(+1, s.Update(true, true, 0.9f, kFrame));
            Assert.AreEqual(0, s.Update(false, true, 0, kFrame));
            Assert.AreEqual(+1, s.Update(true, true, 0.9f, kFrame), "a fresh push steps at once");
        }

        [Test]
        public void PadStepsAfterASwipeOfThresholdLength()
        {
            var s = new ShotSwipe();
            int steps = 0;
            // Swipe 0.1 per frame in the negative direction: past 0.25 on the third frame.
            for (int i = 0; i < 3; i++) steps += s.Update(true, false, -0.1f, kFrame);
            Assert.AreEqual(+1, steps);
            // Opposite swipe steps back.
            steps = 0;
            for (int i = 0; i < 3; i++) steps += s.Update(true, false, 0.1f, kFrame);
            Assert.AreEqual(-1, steps);
        }

        [Test]
        public void LiftingFromThePadForgetsAPartialSwipe()
        {
            var s = new ShotSwipe();
            Assert.AreEqual(0, s.Update(true, false, -0.2f, kFrame));
            Assert.AreEqual(0, s.Update(false, false, 0, kFrame));
            Assert.AreEqual(0, s.Update(true, false, -0.1f, kFrame), "0.1 is not a whole swipe");
        }
    }
}
