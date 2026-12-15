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
using System.Linq;
using UnityEngine;

namespace TiltBrush.Movie
{
    /// What the Movie panel's buttons do. They work on the current shot (the one playing, or
    /// the last one stepped to) and the current set, and on the active layer, and report
    /// each change on a card at the controller.
    public static class MovieVrActions
    {
        private const double kLengthStep = 0.25;
        private const double kNewShotSeconds = 3;

        private static int s_CurrentShotId = -1;
        private static int s_CurrentSetId = -1;

        private static MovieModel Model => MovieManager.Instance.Model;
        private static MovieDirector Director => MovieDirector.Instance;

        // ---- Current shot / set ----

        public static MovieShot CurrentShot
        {
            get
            {
                if (MovieDirector.IsActive && Director.CurrentMoment.HasShot)
                {
                    s_CurrentShotId = Director.CurrentMoment.Shot.Id;
                }
                return Model.FindShot(s_CurrentShotId) ?? Model.Shots.FirstOrDefault();
            }
        }

        public static MovieSet CurrentSet =>
            Model.FindSet(s_CurrentSetId) ?? Model.Sets.FirstOrDefault();

        private static int? ActiveLayer => MovieManager.Instance.LayerKeyForCanvas(App.Scene.ActiveCanvas);

        private static string ActiveLayerName => App.Scene.ActiveCanvas != null ? App.Scene.ActiveCanvas.name : "layer";

        private static string SetName(int id) => Model.FindSet(id)?.Name ?? $"set {id}";

        private static string LayerName(int key) =>
            MovieManager.Instance.CanvasForLayerKey(key)?.name ?? "deleted layer";

        public static string Describe(MovieShot shot)
        {
            if (shot == null) return "No shots yet: press New Shot Here";
            int n = Model.Shots.IndexOf(shot) + 1;
            string sets = shot.Sets.Count == 0 ? "no sets" : string.Join(", ", shot.Sets.Select(SetName));
            string cut = shot.TimeMode switch
            {
                CutTimeMode.JumpToFrame => $"jumps to frame {shot.JumpToFrame}",
                CutTimeMode.ResumeSets => "resumes its sets",
                _ => "story continues",
            };
            string camera = shot.Camera == ShotCameraKind.Path ? "camera path" : "fixed camera";
            string follow = shot.FollowLayer >= 0
                ? $" · {(shot.LookAtFollowed ? "follows and looks at" : "follows")} {LayerName(shot.FollowLayer)}"
                : "";
            return $"Shot {n}/{Model.Shots.Count} · {shot.Name} · {shot.DurationSeconds:0.00}s · {camera} · {sets} · {cut}{follow}";
        }

        private static void Tell(string message)
        {
            OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                InputManager.ControllerName.Brush, message);
        }

        private static void Edited(string message)
        {
            MovieManager.Instance.MarkEdited();
            Tell(message);
        }

        /// Shows a shot through the viewfinder (and the stand-in view), held at its start.
        private static void CueShot(MovieShot shot)
        {
            if (shot == null) return;
            s_CurrentShotId = shot.Id;
            double? start = Director.ShotStartSeconds(Model.Shots.IndexOf(shot));
            if (start.HasValue)
            {
                Director.Cue(start.Value + 1e-4);
            }
        }

        private static double NowSeconds =>
            MovieDirector.IsActive ? Director.CurrentSeconds : App.Scene.animationUI_manager?.StorySeconds ?? 0;

        /// Holds the movie on the current shot's first frame (starting a paused preview).
        public static bool CueCurrentShot()
        {
            var shot = CurrentShot;
            if (shot == null) return false;
            CueShot(shot);
            return MovieDirector.IsActive;
        }

        /// The Movie Camera tool's trigger: the current shot is filmed from this pose.
        public static void FrameCurrentShot(Vector3 position, Quaternion rotation)
        {
            var shot = CurrentShot;
            if (shot == null) return;
            if (Director.StandingInCamera)
            {
                Tell("Step out of the camera first, then frame with your hand");
                return;
            }
            bool wasPath = shot.Camera == ShotCameraKind.Path;
            shot.Camera = ShotCameraKind.Fixed;
            shot.FixedPose = MovieDirector.PoseFromWorld(position, rotation);
            Edited(wasPath ? $"{shot.Name}: framed (now a still camera, not its path)" : $"{shot.Name}: framed");
        }

        // ---- Transport and views ----

        public static void PlayPause()
        {
            if (MovieDirector.IsActive && !Director.IsPaused)
            {
                Director.Pause();
                Tell($"Paused at {Director.CurrentSeconds:0.00}s");
            }
            else if (!Director.Resume())
            {
                Tell("Add a shot first: press New Shot Here");
            }
        }

        public static void Stop()
        {
            Director.Stop();
            Tell("Stopped");
        }

        public static void ToggleStandIn()
        {
            bool on = !Director.StandingInCamera;
            if (!Director.SetStandInCamera(on))
            {
                Tell("Add a shot first (and not while rendering)");
                return;
            }
            Tell(on ? "Standing in the camera: look around to see the 360 view" : "Back to the world view");
        }

        // ---- Shots ----

        public static void StepShot(int direction)
        {
            var shot = MovieModel.Step(Model.Shots, CurrentShot, direction);
            if (shot == null)
            {
                Tell(Describe(null));
                return;
            }
            CueShot(shot);
            Tell(Describe(shot));
        }

        public static void NewShotHere(bool onSelectedPath)
        {
            CameraPathWidget path = null;
            if (onSelectedPath)
            {
                var current = WidgetManager.m_Instance.GetCurrentCameraPath();
                path = current != null && !current.WidgetScript.Path.belongsToAnimation ? current.WidgetScript : null;
                if (path == null)
                {
                    Tell("Select a camera path first (camera path panel)");
                    return;
                }
            }
            var shot = Model.AddShotAfter(CurrentShot?.Id ?? -1, kNewShotSeconds);
            if (shot.Sets.Count == 0 && CurrentSet != null)
            {
                shot.Sets.Add(CurrentSet.Id);
            }
            if (path != null)
            {
                shot.Camera = ShotCameraKind.Path;
                shot.CameraPath = MovieManager.Instance.KeyForCameraPath(path);
            }
            else
            {
                AimFromView(shot);
            }
            MovieManager.Instance.MarkEdited();
            CueShot(shot);
            Tell("New " + Describe(shot));
        }

        private static void AimFromView(MovieShot shot)
        {
            Transform view = App.VrSdk.GetVrCamera().transform;
            shot.Camera = ShotCameraKind.Fixed;
            shot.FixedPose = MovieDirector.PoseFromWorld(view.position, view.rotation);
        }

        public static void AimShotFromView()
        {
            var shot = CurrentShot;
            if (shot == null) { Tell(Describe(null)); return; }
            if (Director.StandingInCamera)
            {
                Tell("Step out of the camera first, then aim from where you stand");
                return;
            }
            AimFromView(shot);
            Edited($"{shot.Name}: camera set to your view");
        }

        public static void CopyShot()
        {
            var shot = CurrentShot;
            var copy = shot != null ? Model.DuplicateShot(shot.Id) : null;
            if (copy == null) { Tell(Describe(null)); return; }
            copy.Name = shot.Name + " (copy)";
            MovieManager.Instance.MarkEdited();
            CueShot(copy);
            Tell("Copied: aim it for the reverse angle. " + Describe(copy));
        }

        public static void DeleteShot()
        {
            var shot = CurrentShot;
            if (shot == null) { Tell(Describe(null)); return; }
            int index = Model.Shots.IndexOf(shot);
            Model.RemoveShot(shot.Id);
            s_CurrentShotId = Model.Shots.Count > 0 ? Model.Shots[Mathf.Min(index, Model.Shots.Count - 1)].Id : -1;
            if (Model.Shots.Count == 0) Director.Stop();
            Edited($"Deleted {shot.Name}");
        }

        public static void ChangeLength(int direction)
        {
            var shot = CurrentShot;
            if (shot == null) { Tell(Describe(null)); return; }
            shot.DurationSeconds = System.Math.Max(0.05, shot.DurationSeconds + direction * kLengthStep);
            Edited($"{shot.Name}: {shot.DurationSeconds:0.00}s");
        }

        public static void CycleCutType()
        {
            var shot = CurrentShot;
            if (shot == null) { Tell(Describe(null)); return; }
            MovieModel.CycleCutType(shot, App.Scene.animationUI_manager?.FrameOn ?? 0);
            MovieManager.Instance.MarkEdited();
            Tell(Describe(shot));
        }

        public static void CycleFollow()
        {
            var shot = CurrentShot;
            int? layer = ActiveLayer;
            if (shot == null || !layer.HasValue) { Tell(Describe(shot)); return; }
            MovieModel.CycleFollow(shot, layer.Value);
            Edited(shot.FollowLayer < 0 ? $"{shot.Name}: camera stops following"
                : shot.LookAtFollowed ? $"{shot.Name}: camera follows and looks at {ActiveLayerName}"
                : $"{shot.Name}: camera follows {ActiveLayerName}");
        }

        public static void ShotInfo()
        {
            Tell(Describe(CurrentShot));
        }

        // ---- Sets and takes ----

        public static void NewSetFromActiveLayer()
        {
            int? layer = ActiveLayer;
            if (!layer.HasValue) return;
            var set = Model.AddSet(ActiveLayerName);
            set.Layers.Add(layer.Value);
            s_CurrentSetId = set.Id;
            Edited($"New set '{set.Name}' (now the current set)");
        }

        public static void StepSet()
        {
            var set = MovieModel.Step(Model.Sets, CurrentSet, +1);
            if (set == null) { Tell("No sets yet: press New Set from Layer"); return; }
            s_CurrentSetId = set.Id;
            Tell($"Set '{set.Name}': {set.Layers.Count} layer(s)");
        }

        public static void AddOrRemoveActiveLayer(bool add)
        {
            var set = CurrentSet;
            int? layer = ActiveLayer;
            if (set == null || !layer.HasValue) { Tell("No sets yet: press New Set from Layer"); return; }
            if (add && !set.Layers.Contains(layer.Value)) set.Layers.Add(layer.Value);
            if (!add) set.Layers.Remove(layer.Value);
            Edited($"{ActiveLayerName} {(add ? "added to" : "removed from")} set '{set.Name}'");
        }

        public static void ToggleSetInShot()
        {
            var set = CurrentSet;
            var shot = CurrentShot;
            if (set == null || shot == null) { Tell(set == null ? "No sets yet" : Describe(null)); return; }
            bool shown = MovieModel.ToggleSet(shot, set.Id);
            Edited($"{shot.Name}: set '{set.Name}' {(shown ? "shown" : "not shown")}");
        }

        public static void CycleTake()
        {
            var shot = CurrentShot;
            int? layer = ActiveLayer;
            if (shot == null || !layer.HasValue) { Tell(Describe(shot)); return; }
            var take = MovieModel.CycleTake(shot, layer.Value);
            Edited($"{shot.Name}: {ActiveLayerName} " + take switch
            {
                MovieModel.TakeState.Hidden => "hidden in this shot",
                MovieModel.TakeState.Shown => "shown in this shot",
                _ => "as its set has it",
            });
        }

        // ---- Soundtrack and markers ----

        public static void StepMarker(int direction)
        {
            var markers = Model.Markers;
            if (markers.Count == 0) { Tell("No markers yet: play the movie and press Mark"); return; }
            double now = NowSeconds;
            var marker = direction > 0
                ? markers.FirstOrDefault(m => m.Seconds > now + 0.01) ?? markers[0]
                : markers.LastOrDefault(m => m.Seconds < now - 0.01) ?? markers[markers.Count - 1];
            if (Director.Cue(marker.Seconds))
            {
                Tell($"{marker.Name} · {marker.Seconds:0.00}s");
            }
            else
            {
                App.Scene.animationUI_manager?.SeekStorySeconds(marker.Seconds);
                Tell($"{marker.Name} · {marker.Seconds:0.00}s (playhead)");
            }
        }

        public static void StepSoundtrack()
        {
            string dir = App.SoundClipLibraryPath();
            string[] extensions = { ".wav", ".mp3", ".ogg", ".aif", ".aiff" };
            var files = (Directory.Exists(dir) ? Directory.GetFiles(dir) : new string[0])
                .Where(f => extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .Select(Path.GetFileName).OrderBy(n => n).ToList();
            files.Insert(0, null); // no soundtrack
            Model.Soundtrack = MovieModel.Step(files, Model.Soundtrack, +1);
            Edited(Model.Soundtrack == null
                ? (files.Count == 1 ? "No audio in Media Library/Sound Clips" : "No soundtrack")
                : $"Soundtrack: {Model.Soundtrack}");
        }

        public static void SoundtrackStartsNow()
        {
            Model.SoundtrackStartSeconds = NowSeconds;
            Edited($"Soundtrack starts at {Model.SoundtrackStartSeconds:0.00}s");
        }
    }
}
