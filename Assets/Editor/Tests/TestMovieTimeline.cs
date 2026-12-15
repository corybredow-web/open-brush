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
using NUnit.Framework;
using TiltBrush.Movie;

namespace TiltBrush.Tests
{
    internal class TestMovieTimeline
    {
        // Layers: 10 house walls, 11 cat take 1, 12 cat take 2, 20 car, 30 store, 99 sky (no set).
        private const int House = 1, Car = 2, Store = 3;
        private const int Walls = 10, Cat1 = 11, Cat2 = 12, CarBody = 20, Shelves = 30, Sky = 99;

        private static MovieShot Shot(int id, double seconds, CutTimeMode mode, params int[] sets) =>
            new MovieShot { Id = id, DurationSeconds = seconds, TimeMode = mode, Sets = sets.ToList() };

        // Leave the house, drive to the store, shop, drive back, come home to a different cat.
        private static MovieModel ErrandMovie()
        {
            var m = new MovieModel();
            m.Sets.Add(new MovieSet { Id = House, Name = "House", Layers = { Walls, Cat1, Cat2 } });
            m.Sets.Add(new MovieSet { Id = Car, Name = "Car", Layers = { CarBody } });
            m.Sets.Add(new MovieSet { Id = Store, Name = "Store", Layers = { Shelves } });
            var wake = Shot(1, 5, CutTimeMode.Continue, House);
            wake.HideLayers.Add(Cat2);
            var talkA = Shot(2, 3, CutTimeMode.Continue, House);       // same scene, new angle
            talkA.HideLayers.Add(Cat2);
            var talkB = Shot(3, 3, CutTimeMode.Continue, House);       // ...and back again
            talkB.HideLayers.Add(Cat2);
            m.Shots.Add(wake);
            m.Shots.Add(talkA);
            m.Shots.Add(talkB);
            m.Shots.Add(Shot(4, 4, CutTimeMode.Continue, Car));       // new scene
            m.Shots.Add(Shot(5, 6, CutTimeMode.Continue, Store));
            m.Shots.Add(Shot(6, 4, CutTimeMode.ResumeSets, Car));     // reuse the car
            var home = Shot(7, 5, CutTimeMode.ResumeSets, House);      // reuse the house...
            home.HideLayers.Add(Cat1);                                  // ...with the cat's other take
            m.Shots.Add(home);
            return m;
        }

        [Test]
        public void TotalLengthIsSumOfShots()
        {
            var timeline = new MovieTimeline(ErrandMovie(), animationFps: 8);
            Assert.AreEqual(30.0, timeline.TotalSeconds, 1e-12);
            Assert.AreEqual(30.0, ErrandMovie().TotalSeconds, 1e-12);
        }

        [Test]
        public void CutsHappenExactlyAtShotStarts()
        {
            var timeline = new MovieTimeline(ErrandMovie(), 8);
            Assert.AreEqual(0, timeline.At(0).ShotIndex);
            Assert.AreEqual(0, timeline.At(4.999).ShotIndex);
            Assert.AreEqual(1, timeline.At(5).ShotIndex);
            // Frame 150 of a 30 fps render is exactly 5 s: it belongs to the new shot.
            Assert.AreEqual(1, timeline.At(150 / 30.0).ShotIndex);
            Assert.AreEqual(2, timeline.At(8).ShotIndex);
            Assert.AreEqual(6, timeline.At(29.9).ShotIndex);
        }

        [Test]
        public void EveryRenderFrameMapsToExactlyOneShotInOrder()
        {
            var timeline = new MovieTimeline(ErrandMovie(), 8);
            int previous = 0;
            int frames = (int)(timeline.TotalSeconds * 30);
            for (int f = 0; f < frames; f++)
            {
                var moment = timeline.At(f / 30.0);
                Assert.IsTrue(moment.HasShot);
                Assert.GreaterOrEqual(moment.ShotIndex, previous);
                Assert.LessOrEqual(moment.ShotIndex - previous, 1);
                previous = moment.ShotIndex;
            }
            Assert.AreEqual(6, previous);
        }

        [Test]
        public void SameSceneNewAngleContinuesStoryTime()
        {
            var timeline = new MovieTimeline(ErrandMovie(), 8);
            Assert.AreEqual(4.5, timeline.At(4.5).StorySeconds, 1e-12);
            Assert.AreEqual(5.0, timeline.At(5.0).StorySeconds, 1e-12);   // dialogue angle A
            Assert.AreEqual(9.0, timeline.At(9.0).StorySeconds, 1e-12);   // angle B
        }

        [Test]
        public void ReturningToASceneResumesWhereItWasLeft()
        {
            var timeline = new MovieTimeline(ErrandMovie(), 8);
            // Car first seen story 11..15; store 15..21; back in the car resumes at 15.
            Assert.AreEqual(15.0, timeline.ShotStoryStartSeconds(5), 1e-12);
            // House last seen at story 11; coming home resumes the house at 11, not 19.
            Assert.AreEqual(11.0, timeline.ShotStoryStartSeconds(6), 1e-12);
            Assert.AreEqual(13.0, timeline.At(27).StorySeconds, 1e-12);
        }

        [Test]
        public void ResumingASetNeverSeenContinues()
        {
            var m = new MovieModel();
            m.Sets.Add(new MovieSet { Id = 1, Layers = { 1 } });
            m.Sets.Add(new MovieSet { Id = 2, Layers = { 2 } });
            m.Shots.Add(Shot(1, 3, CutTimeMode.Continue, 1));
            m.Shots.Add(Shot(2, 3, CutTimeMode.ResumeSets, 2));
            Assert.AreEqual(3.0, new MovieTimeline(m, 8).ShotStoryStartSeconds(1), 1e-12);
        }

        [Test]
        public void JumpToFrameUsesAnimationFrameRate()
        {
            var m = ErrandMovie();
            var jump = Shot(8, 2, CutTimeMode.JumpToFrame, House);
            jump.JumpToFrame = 40;
            m.Shots.Add(jump);
            var timeline = new MovieTimeline(m, animationFps: 8);
            Assert.AreEqual(5.0, timeline.ShotStoryStartSeconds(7), 1e-12);
            Assert.AreEqual(5.5, timeline.At(30.5).StorySeconds, 1e-12);
        }

        [Test]
        public void ShotsShowTheirSetsAndHideOtherSets()
        {
            var m = ErrandMovie();
            var timeline = new MovieTimeline(m, 8);
            var store = timeline.LayersFor(m.Shots[4]);
            CollectionAssert.AreEquivalent(new[] { Shelves }, store.Shown);
            CollectionAssert.AreEquivalent(new[] { Walls, Cat1, Cat2, CarBody }, store.Hidden);
            Assert.IsFalse(store.Shown.Contains(Sky) || store.Hidden.Contains(Sky));
        }

        [Test]
        public void TakeOverridesPickWhichCatAppears()
        {
            var m = ErrandMovie();
            var timeline = new MovieTimeline(m, 8);
            var morning = timeline.LayersFor(m.Shots[0]);
            Assert.IsTrue(morning.Shown.Contains(Cat1));
            Assert.IsTrue(morning.Hidden.Contains(Cat2));
            var evening = timeline.LayersFor(m.Shots[6]);
            Assert.IsTrue(evening.Shown.Contains(Cat2));
            Assert.IsTrue(evening.Hidden.Contains(Cat1));
            Assert.IsTrue(evening.Shown.Contains(Walls));
        }

        [Test]
        public void ShowOverrideCanBorrowALayerFromAnotherSet()
        {
            var m = ErrandMovie();
            m.Shots[4].ShowLayers.Add(CarBody); // the car seen through the store window
            var store = new MovieTimeline(m, 8).LayersFor(m.Shots[4]);
            Assert.IsTrue(store.Shown.Contains(CarBody));
            Assert.IsFalse(store.Hidden.Contains(CarBody));
        }

        [Test]
        public void ZeroLengthShotsAreNeverOnScreen()
        {
            var m = new MovieModel();
            m.Shots.Add(Shot(1, 0, CutTimeMode.Continue));
            m.Shots.Add(Shot(2, 2, CutTimeMode.Continue));
            m.Shots.Add(Shot(3, 0, CutTimeMode.Continue));
            m.Shots.Add(Shot(4, 2, CutTimeMode.Continue));
            var timeline = new MovieTimeline(m, 8);
            Assert.AreEqual(1, timeline.At(0).ShotIndex);
            Assert.AreEqual(3, timeline.At(2).ShotIndex);
            Assert.AreEqual(1, timeline.At(-1).ShotIndex);
        }

        [Test]
        public void HoldsFirstAndLastFrameOutsideTheMovie()
        {
            var timeline = new MovieTimeline(ErrandMovie(), 8);
            var before = timeline.At(-3);
            Assert.AreEqual(0, before.ShotIndex);
            Assert.AreEqual(0.0, before.ShotProgress, 1e-12);
            var after = timeline.At(100);
            Assert.AreEqual(6, after.ShotIndex);
            Assert.AreEqual(1.0, after.ShotProgress, 1e-12);
            Assert.IsFalse(new MovieTimeline(new MovieModel(), 8).At(0).HasShot);
        }

        [Test]
        public void RemapConvertsKeysAndDropsDeletedOnes()
        {
            var m = ErrandMovie();
            m.Shots[1].Camera = ShotCameraKind.Path;
            m.Shots[1].CameraPath = 7;
            m.Shots[2].Camera = ShotCameraKind.Path;
            m.Shots[2].CameraPath = 8; // this path was deleted
            // Layer 12 (cat take 2) was deleted; everything else is renumbered +100.
            var saved = m.Remap(l => l == Cat2 ? (int?)null : l + 100, c => c == 7 ? 0 : (int?)null);

            CollectionAssert.AreEqual(new[] { 110, 111 }, saved.FindSet(House).Layers);
            Assert.AreEqual(ShotCameraKind.Path, saved.Shots[1].Camera);
            Assert.AreEqual(0, saved.Shots[1].CameraPath);
            Assert.AreEqual(ShotCameraKind.Fixed, saved.Shots[2].Camera);
            Assert.AreEqual(-1, saved.Shots[2].CameraPath);
            Assert.AreEqual(0, saved.Shots[0].HideLayers.Count);
            // The original is untouched.
            CollectionAssert.AreEqual(new[] { Walls, Cat1, Cat2 }, m.FindSet(House).Layers);
        }

        [Test]
        public void RemapDropsReferencesToMissingSets()
        {
            var m = ErrandMovie();
            m.Shots[0].Sets.Add(42);
            var copy = m.Remap(l => l, c => c);
            CollectionAssert.AreEqual(new[] { House }, copy.Shots[0].Sets);
        }

        [Test]
        public void NewIdsAreUnique()
        {
            var m = ErrandMovie();
            Assert.AreEqual(4, m.NextSetId());
            Assert.AreEqual(8, m.NextShotId());
            Assert.AreEqual(1, new MovieModel().NextShotId());
        }

        [Test]
        public void EditingSetsAndShots()
        {
            var m = new MovieModel();
            var house = m.AddSet("House");
            var store = m.AddSet("Store");
            Assert.AreEqual(1, house.Id);
            Assert.AreEqual(2, store.Id);

            var a = m.AddShot("A", 3);
            var b = m.AddShot("B", 2);
            var first = m.AddShot("Opening", 1, index: 0);
            CollectionAssert.AreEqual(new[] { first.Id, a.Id, b.Id }, m.Shots.Select(s => s.Id).ToList());

            a.Sets.Add(house.Id);
            a.Sets.Add(store.Id);
            Assert.IsTrue(m.RemoveSet(store.Id));
            CollectionAssert.AreEqual(new[] { house.Id }, a.Sets);
            Assert.IsFalse(m.RemoveSet(store.Id));

            Assert.IsTrue(m.MoveShot(first.Id, 99));
            CollectionAssert.AreEqual(new[] { a.Id, b.Id, first.Id }, m.Shots.Select(s => s.Id).ToList());
            Assert.IsTrue(m.MoveShot(first.Id, -5));
            Assert.AreEqual(first.Id, m.Shots[0].Id);

            var reverse = m.DuplicateShot(a.Id);
            Assert.AreEqual(2, m.Shots.IndexOf(reverse));
            Assert.AreNotEqual(a.Id, reverse.Id);
            CollectionAssert.AreEqual(a.Sets, reverse.Sets);
            reverse.Sets.Clear();
            Assert.AreEqual(1, a.Sets.Count); // a real copy, not shared lists

            Assert.IsTrue(m.RemoveShot(b.Id));
            Assert.IsFalse(m.RemoveShot(b.Id));
            Assert.IsNull(m.DuplicateShot(12345));
            Assert.AreEqual(0.0, m.AddShot("neg", -4).DurationSeconds, 0);
        }

        [Test]
        public void HideAndShowKeysFollowStoryTime()
        {
            var m = new MovieModel();
            const int Ball = 5;
            m.SetAppearance(Ball, 0, visible: false);     // hidden in the glove
            m.SetAppearance(Ball, 1.0, visible: true);    // in the hand
            m.SetAppearance(Ball, 7.25, visible: false);  // gone after the window
            Assert.IsNull(m.AppearanceAt(Ball, -1));
            Assert.AreEqual(false, m.AppearanceAt(Ball, 0.5));
            Assert.AreEqual(true, m.AppearanceAt(Ball, 1.0));
            Assert.AreEqual(true, m.AppearanceAt(Ball, 7.2));
            Assert.AreEqual(false, m.AppearanceAt(Ball, 7.25));
            Assert.IsNull(m.AppearanceAt(99, 3));

            m.SetAppearance(Ball, 1.0, visible: false);   // replaces the key at 1.0
            Assert.AreEqual(3, m.Appearances.Count);
            Assert.AreEqual(false, m.AppearanceAt(Ball, 2));
            Assert.IsFalse(m.IsEmpty);
        }

        [Test]
        public void RemapCarriesHideAndShowKeys()
        {
            var m = new MovieModel();
            m.SetAppearance(5, 1, true);
            m.SetAppearance(6, 2, false); // layer 6 deleted
            var saved = m.Remap(l => l == 6 ? (int?)null : l * 10, c => c);
            Assert.AreEqual(1, saved.Appearances.Count);
            Assert.AreEqual(50, saved.Appearances[0].Layer);
            Assert.AreEqual(5, m.Appearances[0].Layer);
        }

        [Test]
        public void RemapKeepsOrDropsTheFollowedLayer()
        {
            var m = ErrandMovie();
            m.Shots[0].FollowLayer = Cat1;
            m.Shots[0].LookAtFollowed = true;
            m.Shots[1].FollowLayer = Cat2; // deleted below
            m.Shots[1].LookAtFollowed = true;
            var saved = m.Remap(l => l == Cat2 ? (int?)null : l + 100, c => c);
            Assert.AreEqual(Cat1 + 100, saved.Shots[0].FollowLayer);
            Assert.IsTrue(saved.Shots[0].LookAtFollowed);
            Assert.AreEqual(-1, saved.Shots[1].FollowLayer);
            Assert.IsFalse(saved.Shots[1].LookAtFollowed);
            Assert.AreEqual(-1, saved.Shots[2].FollowLayer);
        }

        [Test]
        public void VrPressesStepThroughChoices()
        {
            var shot = new MovieShot();
            MovieModel.CycleCutType(shot, playheadFrame: 24);
            Assert.AreEqual(CutTimeMode.JumpToFrame, shot.TimeMode);
            Assert.AreEqual(24, shot.JumpToFrame);
            MovieModel.CycleCutType(shot, 0);
            Assert.AreEqual(CutTimeMode.ResumeSets, shot.TimeMode);
            MovieModel.CycleCutType(shot, 0);
            Assert.AreEqual(CutTimeMode.Continue, shot.TimeMode);

            MovieModel.CycleFollow(shot, 7);
            Assert.AreEqual(7, shot.FollowLayer); Assert.IsFalse(shot.LookAtFollowed);
            MovieModel.CycleFollow(shot, 7);
            Assert.IsTrue(shot.LookAtFollowed);
            MovieModel.CycleFollow(shot, 9);                 // another layer: follow that one
            Assert.AreEqual(9, shot.FollowLayer); Assert.IsFalse(shot.LookAtFollowed);
            MovieModel.CycleFollow(shot, 9); MovieModel.CycleFollow(shot, 9);
            Assert.AreEqual(-1, shot.FollowLayer);

            Assert.AreEqual(MovieModel.TakeState.Hidden, MovieModel.CycleTake(shot, Cat2));
            CollectionAssert.AreEqual(new[] { Cat2 }, shot.HideLayers);
            Assert.AreEqual(MovieModel.TakeState.Shown, MovieModel.CycleTake(shot, Cat2));
            Assert.AreEqual(0, shot.HideLayers.Count);
            CollectionAssert.AreEqual(new[] { Cat2 }, shot.ShowLayers);
            Assert.AreEqual(MovieModel.TakeState.AsSet, MovieModel.CycleTake(shot, Cat2));
            Assert.AreEqual(0, shot.ShowLayers.Count);

            Assert.IsTrue(MovieModel.ToggleSet(shot, House));
            Assert.IsFalse(MovieModel.ToggleSet(shot, House));
            Assert.AreEqual(0, shot.Sets.Count);
        }

        [Test]
        public void StepWrapsRound()
        {
            var ids = new List<int> { 3, 5, 8 };
            Assert.AreEqual(5, MovieModel.Step(ids, 3, +1));
            Assert.AreEqual(3, MovieModel.Step(ids, 8, +1));
            Assert.AreEqual(8, MovieModel.Step(ids, 3, -1));
            Assert.AreEqual(3, MovieModel.Step(ids, 42, +1));
            Assert.AreEqual(8, MovieModel.Step(ids, 42, -1));
            Assert.AreEqual(0, MovieModel.Step(new List<int>(), 1, 1));
        }

        [Test]
        public void NewShotGoesAfterTheCurrentOneWithItsSets()
        {
            var m = ErrandMovie();
            var shot = m.AddShotAfter(m.Shots[3].Id, 2);
            Assert.AreEqual(4, m.Shots.IndexOf(shot));
            CollectionAssert.AreEqual(new[] { Car }, shot.Sets);
            Assert.AreEqual("Shot 8", shot.Name);
            var last = m.AddShotAfter(999, 1);
            Assert.AreEqual(m.Shots.Count - 1, m.Shots.IndexOf(last));
            Assert.AreEqual(0, last.Sets.Count);
        }
    }
}
