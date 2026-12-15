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

using UnityEngine;

namespace TiltBrush.Movie
{
    /// Animation panel buttons for timing and the movie. "Now" means the playhead's time, or
    /// the moment you hear while the movie is previewing.
    public class MovieActionButton : BaseButton
    {
        public enum Action
        {
            HideNow = 0,
            ShowNow = 1,
            StartNow = 2,
            StopNow = 3,
            Mark = 4,
            PlayMovie = 5,
            RenderMovie = 6,
            CutHere = 7,
            // Movie panel
            StopMovie = 9,
            StandInCamera = 10,
            PreviousShot = 11,
            NextShot = 12,
            NewShotHere = 13,
            NewShotOnPath = 14,
            CopyShot = 15,
            DeleteShot = 16,
            AimShotFromView = 17,
            ShotShorter = 18,
            ShotLonger = 19,
            CutType = 20,
            Follow = 21,
            NewSetFromLayer = 22,
            NextSet = 23,
            AddLayerToSet = 24,
            RemoveLayerFromSet = 25,
            SetInShot = 26,
            Take = 27,
            PreviousMarker = 28,
            NextMarker = 29,
            NextSoundtrack = 30,
            SoundtrackStartsNow = 31,
            ShotInfo = 32,
        }

        [SerializeField] private Action m_Action;

        private static double NowSeconds =>
            MovieDirector.IsActive && MovieDirector.Instance.CurrentMode == MovieDirector.Mode.Preview
                ? MovieDirector.Instance.CurrentSeconds
                : App.Scene.animationUI_manager?.StorySeconds ?? 0;

        void Update()
        {
            if (m_Action == Action.PlayMovie || m_Action == Action.StandInCamera)
            {
                bool playing = m_Action == Action.PlayMovie
                    ? MovieDirector.IsActive && MovieDirector.Instance.CurrentMode == MovieDirector.Mode.Preview &&
                      !MovieDirector.Instance.IsPaused
                    : MovieDirector.IsActive && MovieDirector.Instance.StandingInCamera;
                if (playing != m_ToggleActive)
                {
                    m_ToggleActive = playing;
                    SetButtonActivated(playing);
                }
            }
        }

        override protected void OnButtonPressed()
        {
            switch (m_Action)
            {
                case Action.HideNow:
                case Action.ShowNow:
                    SetActiveLayerAppearance(m_Action == Action.ShowNow);
                    break;
                case Action.StartNow:
                case Action.StopNow:
                    TimeActiveLayerPath(m_Action == Action.StartNow);
                    break;
                case Action.Mark:
                {
                    var model = MovieManager.Instance.Model;
                    var marker = model.SetMarker(null, NowSeconds);
                    MovieManager.Instance.MarkEdited();
                    Tell($"{marker.Name} at {marker.Seconds:0.00}s");
                    break;
                }
                case Action.PlayMovie: MovieVrActions.PlayPause(); break;
                case Action.StopMovie: MovieVrActions.Stop(); break;
                case Action.StandInCamera: MovieVrActions.ToggleStandIn(); break;
                case Action.PreviousShot: MovieVrActions.StepShot(-1); break;
                case Action.NextShot: MovieVrActions.StepShot(+1); break;
                case Action.NewShotHere: MovieVrActions.NewShotHere(onSelectedPath: false); break;
                case Action.NewShotOnPath: MovieVrActions.NewShotHere(onSelectedPath: true); break;
                case Action.CopyShot: MovieVrActions.CopyShot(); break;
                case Action.DeleteShot: MovieVrActions.DeleteShot(); break;
                case Action.AimShotFromView: MovieVrActions.AimShotFromView(); break;
                case Action.ShotShorter: MovieVrActions.ChangeLength(-1); break;
                case Action.ShotLonger: MovieVrActions.ChangeLength(+1); break;
                case Action.CutType: MovieVrActions.CycleCutType(); break;
                case Action.Follow: MovieVrActions.CycleFollow(); break;
                case Action.NewSetFromLayer: MovieVrActions.NewSetFromActiveLayer(); break;
                case Action.NextSet: MovieVrActions.StepSet(); break;
                case Action.AddLayerToSet: MovieVrActions.AddOrRemoveActiveLayer(add: true); break;
                case Action.RemoveLayerFromSet: MovieVrActions.AddOrRemoveActiveLayer(add: false); break;
                case Action.SetInShot: MovieVrActions.ToggleSetInShot(); break;
                case Action.Take: MovieVrActions.CycleTake(); break;
                case Action.PreviousMarker: MovieVrActions.StepMarker(-1); break;
                case Action.NextMarker: MovieVrActions.StepMarker(+1); break;
                case Action.NextSoundtrack: MovieVrActions.StepSoundtrack(); break;
                case Action.SoundtrackStartsNow: MovieVrActions.SoundtrackStartsNow(); break;
                case Action.ShotInfo: MovieVrActions.ShotInfo(); break;
                case Action.CutHere:
                {
                    double? length = MovieDirector.IsActive ? MovieDirector.Instance.CutHere() : null;
                    Tell(length.HasValue
                        ? $"Cut: shot is now {length.Value:0.00}s"
                        : "Play the movie, then press Cut Here on the beat");
                    break;
                }
                case Action.RenderMovie:
                    if (!MovieDirector.Instance.RenderVideo())
                    {
                        Tell("Add shots to the movie first, or stop the current recording");
                    }
                    break;
            }
        }

        private static void SetActiveLayerAppearance(bool visible)
        {
            int? layer = MovieManager.Instance.LayerKeyForCanvas(App.Scene.ActiveCanvas);
            if (!layer.HasValue)
            {
                return;
            }
            double now = NowSeconds;
            MovieManager.Instance.Model.SetAppearance(layer.Value, now, visible);
            MovieManager.Instance.MarkEdited();
            Tell($"{App.Scene.ActiveCanvas.name}: {(visible ? "shown" : "hidden")} from {now:0.00}s");
        }

        /// Start now: the object leaves its first anchor now. Stop now: it reaches its last
        /// anchor now and stays there.
        private static void TimeActiveLayerPath(bool start)
        {
            var anim = App.Scene.animationUI_manager;
            int track = anim?.GetCanvasLocation(App.Scene.ActiveCanvas).Item1 ?? -1;
            int frame = anim?.FrameOn ?? 0;
            CameraPathWidget widget = track >= 0 && frame < anim.Timeline[track].Frames.Count
                ? anim.Timeline[track].Frames[frame].AnimatedPath : null;
            if (widget == null || widget.Path.NumPositionKnots == 0)
            {
                Tell("This layer has no animation path here");
                return;
            }
            double now = NowSeconds;
            var knots = widget.Path.PositionKnots;
            if (start)
            {
                CameraPathPositionKnot first = knots[0];
                if (!first.ArriveSeconds.HasValue || first.ArriveSeconds.Value > now)
                {
                    first.ArriveSeconds = now;
                }
                first.LeaveSeconds = now;
                Tell($"Starts at {now:0.00}s");
            }
            else
            {
                CameraPathPositionKnot last = knots[knots.Count - 1];
                last.ArriveSeconds = now;
                last.LeaveSeconds = null;
                Tell($"Stops at {now:0.00}s");
            }
            MovieManager.Instance.MarkEdited();
        }

        private static void Tell(string message)
        {
            OutputWindowScript.m_Instance?.CreateInfoCardAtController(
                InputManager.ControllerName.Brush, message);
        }
    }
}
