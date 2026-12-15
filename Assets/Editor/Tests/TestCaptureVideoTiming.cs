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

namespace TiltBrush.Tests
{
    internal class TestCaptureVideoTiming
    {
        [Test]
        public void StartsOnFirstFrame()
        {
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(0, 30, 300, loop: true));
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(-1, 30, 300, loop: true));
        }

        [Test]
        public void EveryCaptureFrameAtSameRateAdvancesOneVideoFrame()
        {
            // 30 fps render of a 30 fps video: frame n of the render shows video frame n,
            // with no repeats or skips (the old freeze-then-catch-up bug).
            for (int n = 0; n < 900; n++)
            {
                Assert.AreEqual(n % 300, CaptureVideoTiming.FrameAt(n / 30.0, 30, 300, loop: true));
            }
        }

        [Test]
        public void NtscRateHasNoRoundingSkips()
        {
            double rate = 30000.0 / 1001.0;
            long previous = -1;
            for (int n = 0; n < 2000; n++)
            {
                long f = CaptureVideoTiming.FrameAt(n / rate, rate, 100000, loop: false);
                Assert.AreEqual(previous + 1, f);
                previous = f;
            }
        }

        [Test]
        public void SixtyFpsRenderOfThirtyFpsVideoShowsEachFrameTwice()
        {
            for (int n = 0; n < 120; n++)
            {
                Assert.AreEqual(n / 2, CaptureVideoTiming.FrameAt(n / 60.0, 30, 1000, loop: false));
            }
        }

        [Test]
        public void LoopsOrHoldsLastFrameAtEnd()
        {
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(10.0, 30, 300, loop: true));
            Assert.AreEqual(15, CaptureVideoTiming.FrameAt(10.5, 30, 300, loop: true));
            Assert.AreEqual(299, CaptureVideoTiming.FrameAt(10.5, 30, 300, loop: false));
        }

        [Test]
        public void UnpreparedVideoReturnsFrameZero()
        {
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(3, 0, 300, loop: true));
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(3, 30, 0, loop: true));
            Assert.AreEqual(0, CaptureVideoTiming.FrameAt(double.NaN, 30, 300, loop: true));
        }

        [Test]
        public void HoldsUntilFramesAreReady()
        {
            var hold = new CaptureHoldState(timeoutSeconds: 5);
            Assert.IsFalse(hold.Evaluate(framesReady: false, realtimeNow: 0));
            Assert.IsTrue(hold.IsHolding);
            Assert.IsFalse(hold.Evaluate(framesReady: false, realtimeNow: 1));
            Assert.IsTrue(hold.Evaluate(framesReady: true, realtimeNow: 1.1));
            Assert.IsFalse(hold.IsHolding);
            Assert.AreEqual(0, hold.TimeoutCount);
        }

        [Test]
        public void ReadyFramesCaptureImmediately()
        {
            var hold = new CaptureHoldState();
            for (int i = 0; i < 10; i++)
            {
                Assert.IsTrue(hold.Evaluate(framesReady: true, realtimeNow: i));
            }
        }

        [Test]
        public void GivesUpAfterTimeoutAndCountsIt()
        {
            var hold = new CaptureHoldState(timeoutSeconds: 5);
            Assert.IsFalse(hold.Evaluate(false, 100));
            Assert.IsFalse(hold.Evaluate(false, 104.9));
            Assert.IsTrue(hold.Evaluate(false, 105));
            Assert.IsTrue(hold.LastEvaluateTimedOut);
            Assert.AreEqual(1, hold.TimeoutCount);

            // The next stuck frame gets a fresh timeout window.
            Assert.IsFalse(hold.Evaluate(false, 106));
            Assert.IsFalse(hold.LastEvaluateTimedOut);
            Assert.IsFalse(hold.Evaluate(false, 110.5));
            Assert.IsTrue(hold.Evaluate(false, 111));
            Assert.AreEqual(2, hold.TimeoutCount);

            hold.Reset();
            Assert.AreEqual(0, hold.TimeoutCount);
            Assert.IsFalse(hold.IsHolding);
        }
    }
}
