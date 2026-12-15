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

using System.IO;
using Newtonsoft.Json;
using NUnit.Framework;
using TiltBrush.Movie;

namespace TiltBrush.Tests
{
    internal class TestMovieSerialization
    {
        private class SketchJson
        {
            [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
            public MovieModel Movie { get; set; }
            public int SchemaVersion { get; set; }
        }

        private static string Write(object o)
        {
            var writer = new StringWriter();
            new JsonSerializer().Serialize(writer, o);
            return writer.ToString();
        }

        private static T Read<T>(string json) =>
            new JsonSerializer().Deserialize<T>(new JsonTextReader(new StringReader(json)));

        [Test]
        public void MovieSurvivesSaveAndLoad()
        {
            var m = new MovieModel();
            m.Sets.Add(new MovieSet { Id = 1, Name = "House", Layers = { 0, 2 } });
            var shot = new MovieShot
            {
                Id = 3,
                Name = "Come home",
                DurationSeconds = 2.5,
                Camera = ShotCameraKind.Path,
                CameraPath = 1,
                TimeMode = CutTimeMode.ResumeSets,
                JumpToFrame = 12,
                Sets = { 1 },
                HideLayers = { 2 },
                ShowLayers = { 4 },
                FixedPose = new ShotPose { PX = 1, PY = 2, PZ = 3, RX = 0, RY = 0.7071f, RZ = 0, RW = 0.7071f },
            };
            m.Shots.Add(shot);

            var loaded = Read<SketchJson>(Write(new SketchJson { Movie = m, SchemaVersion = 3 })).Movie;

            Assert.AreEqual(MovieModel.CurrentVersion, loaded.Version);
            Assert.AreEqual("House", loaded.Sets[0].Name);
            CollectionAssert.AreEqual(new[] { 0, 2 }, loaded.Sets[0].Layers);
            var s = loaded.Shots[0];
            Assert.AreEqual("Come home", s.Name);
            Assert.AreEqual(2.5, s.DurationSeconds, 0);
            Assert.AreEqual(ShotCameraKind.Path, s.Camera);
            Assert.AreEqual(1, s.CameraPath);
            Assert.AreEqual(CutTimeMode.ResumeSets, s.TimeMode);
            Assert.AreEqual(12, s.JumpToFrame);
            CollectionAssert.AreEqual(new[] { 1 }, s.Sets);
            CollectionAssert.AreEqual(new[] { 2 }, s.HideLayers);
            CollectionAssert.AreEqual(new[] { 4 }, s.ShowLayers);
            Assert.AreEqual(2f, s.FixedPose.PY, 0);
            Assert.AreEqual(0.7071f, s.FixedPose.RW, 0);
        }

        [Test]
        public void SketchesWithoutAMovieStayWithoutOne()
        {
            Assert.IsFalse(Write(new SketchJson { SchemaVersion = 3 }).Contains("Movie"));
            Assert.IsNull(Read<SketchJson>("{\"SchemaVersion\":3}").Movie);
        }

        [Test]
        public void LoadingToleratesMissingAndFutureFields()
        {
            var loaded = Read<SketchJson>(
                "{\"Movie\":{\"Version\":2,\"Shots\":[{\"Id\":1,\"FutureThing\":true}],\"Extra\":[1]}}").Movie;
            Assert.AreEqual(1, loaded.Shots.Count);
            Assert.AreEqual(4.0, loaded.Shots[0].DurationSeconds, 0);
            Assert.AreEqual(ShotCameraKind.Fixed, loaded.Shots[0].Camera);
            Assert.IsNotNull(loaded.Shots[0].Sets);
            Assert.AreEqual(0, loaded.Sets.Count);
        }
    }
}
