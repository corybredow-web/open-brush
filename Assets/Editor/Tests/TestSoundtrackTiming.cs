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

namespace TiltBrush.Tests
{
    internal class TestSoundtrackTiming
    {
        [Test]
        public void AudioFollowsMovieTime()
        {
            Assert.AreEqual(0.0, SoundtrackTiming.AudioTimeAt(0, 0).Value, 0);
            Assert.AreEqual(7.25, SoundtrackTiming.AudioTimeAt(7.25, 0).Value, 0);
            Assert.IsNull(SoundtrackTiming.AudioTimeAt(1.0, 2.0));          // starts later
            Assert.AreEqual(1.0, SoundtrackTiming.AudioTimeAt(3.0, 2.0).Value, 1e-12);
            Assert.AreEqual(4.5, SoundtrackTiming.AudioTimeAt(0.5, -4.0).Value, 1e-12); // trimmed
            Assert.IsNull(SoundtrackTiming.AudioTimeAt(double.NaN, 0));
        }

        [Test]
        public void ResyncOnlyWhenDriftIsAudible()
        {
            Assert.IsFalse(SoundtrackTiming.NeedsResync(3.02, 3.0));
            Assert.IsTrue(SoundtrackTiming.NeedsResync(3.2, 3.0));
            Assert.IsTrue(SoundtrackTiming.NeedsResync(2.9, 3.0));
        }

        [Test]
        public void MuxArgumentsCopyVideoAndCutToMovieLength()
        {
            string args = SoundtrackTiming.MuxArguments("in.mp4", "song.wav", 0, 30, "out.mp4");
            Assert.AreEqual(
                "-y -i \"in.mp4\" -i \"song.wav\" -map 0:v:0 -map 1:a:0 -c:v copy -c:a aac -b:a 192k -t 30 \"out.mp4\"",
                args);
        }

        [Test]
        public void MuxArgumentsDelayOrTrimTheAudio()
        {
            Assert.AreEqual("-i \"a.wav\"", SoundtrackTiming.AudioInputArgs("a.wav", 1.5));
            StringAssertContains("-af adelay=1500:all=1 ", SoundtrackTiming.AudioOutputArgs(8, true, 1.5));
            StringAssertContains("-ss 2.25 -i \"a.wav\"", SoundtrackTiming.AudioInputArgs("a.wav", -2.25));
            Assert.IsFalse(SoundtrackTiming.AudioOutputArgs(8, true, -2.25).Contains("adelay"));
            Assert.AreEqual("-i \"a.wav\"", SoundtrackTiming.AudioInputArgs("a.wav", 0));
        }

        [Test]
        public void NumbersAreWrittenTheSameInEveryLanguage()
        {
            var previous = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE"); // uses a decimal comma
                StringAssertContains("adelay=1500.5:", SoundtrackTiming.AudioOutputArgs(8, true, 1.5005));
                StringAssertContains("-ss 1.5 ", SoundtrackTiming.AudioInputArgs("a.wav", -1.5));
                StringAssertContains("-t 7.25 ", SoundtrackTiming.AudioOutputArgs(7.25, false) + " ");
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = previous;
            }
        }

        [Test]
        public void MarkersAreSortedAndReplacedByName()
        {
            var m = new MovieModel();
            m.SetMarker("OH NO", 7.25);
            m.SetMarker("swing", 2.0);
            m.SetMarker("pitch", 1.0);
            m.SetMarker("Swing", 2.1); // same name, any case: replaced
            Assert.AreEqual(3, m.Markers.Count);
            Assert.AreEqual("pitch", m.Markers[0].Name);
            Assert.AreEqual(2.1, m.FindMarker("swing").Seconds, 0);
            Assert.AreEqual("Marker 4", m.SetMarker("  ", 9).Name);
            Assert.IsNull(m.FindMarker("nope"));
        }

        [Test]
        public void SoundtrackAndMarkersSurviveRemap()
        {
            var m = new MovieModel { Soundtrack = "announcer.wav", SoundtrackStartSeconds = -0.5 };
            m.SetMarker("swing", 2);
            Assert.IsFalse(m.IsEmpty);
            var copy = m.Remap(l => l, c => c);
            Assert.AreEqual("announcer.wav", copy.Soundtrack);
            Assert.AreEqual(-0.5, copy.SoundtrackStartSeconds, 0);
            Assert.AreEqual(2.0, copy.FindMarker("swing").Seconds, 0);
            copy.Markers[0].Seconds = 9;
            Assert.AreEqual(2.0, m.Markers[0].Seconds, 0); // a real copy
        }

        private static void StringAssertContains(string expected, string actual)
        {
            Assert.IsTrue(actual.Contains(expected), $"'{actual}' should contain '{expected}'");
        }
    }
}
