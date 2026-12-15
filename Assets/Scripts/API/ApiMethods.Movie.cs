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

using System.Linq;
using Newtonsoft.Json;
using TiltBrush.Movie;
using UnityEngine;

namespace TiltBrush
{
    // Movie making: sets (groups of layers) and a shot list with cuts.
    // Layers are numbered as in the layer panel and the layer.* commands. Sets and shots are
    // referred to by the id these commands return (see movie.list).
    public static partial class ApiMethods
    {
        private static MovieModel MovieModel => MovieManager.Instance.Model;

        private static string MovieEdited(string result)
        {
            MovieManager.Instance.MarkEdited();
            return result;
        }

        // Bad ids and layer numbers come back to the caller as "error: ..." rather than as an
        // exception, which the API would not report.
        private static string MovieCommand(System.Func<string> command)
        {
            try
            {
                return command();
            }
            catch (System.ArgumentException e)
            {
                return $"error: {e.Message}";
            }
        }

        private static MovieShot RequireShot(int shotId) =>
            MovieModel.FindShot(shotId) ?? throw new System.ArgumentException($"No shot {shotId}");

        private static MovieSet RequireSet(int setId) =>
            MovieModel.FindSet(setId) ?? throw new System.ArgumentException($"No set {setId}");

        private static int RequireLayerKey(int layer) =>
            MovieManager.Instance.LayerKeyForLayerIndex(layer) ??
            throw new System.ArgumentException($"No layer {layer}");

        // ---- Overview ----

        [ApiEndpoint("movie.list", "Lists the sets and shots of the movie as JSON")]
        public static string MovieList()
        {
            return MovieCommand(() =>
            {
                var mm = MovieManager.Instance;
                var sets = MovieModel.Sets.Select(s => new
                {
                    s.Id,
                    s.Name,
                    Layers = s.Layers.Select(mm.LayerIndexForKey).Where(i => i >= 0).ToArray(),
                });
                var shots = MovieModel.Shots.Select((s, i) => new
                {
                    Position = i,
                    s.Id,
                    s.Name,
                    Seconds = s.DurationSeconds,
                    Camera = s.Camera.ToString(),
                    s.Sets,
                    Time = s.TimeMode.ToString(),
                    s.JumpToFrame,
                    HideLayers = s.HideLayers.Select(mm.LayerIndexForKey).Where(i => i >= 0).ToArray(),
                    ShowLayers = s.ShowLayers.Select(mm.LayerIndexForKey).Where(i => i >= 0).ToArray(),
                });
                var appearances = MovieModel.Appearances
                    .Select(a => new { Layer = mm.LayerIndexForKey(a.Layer), a.Seconds, a.Visible })
                    .Where(a => a.Layer >= 0)
                    .OrderBy(a => a.Layer).ThenBy(a => a.Seconds);
                return JsonConvert.SerializeObject(new
                {
                    TotalSeconds = MovieModel.TotalSeconds,
                    Sets = sets,
                    Shots = shots,
                    HideShowKeys = appearances,
                    MovieModel.Soundtrack,
                    MovieModel.SoundtrackStartSeconds,
                    MovieModel.Markers,
                });
            });
        }

        // ---- Sets ----

        [ApiEndpoint("movie.set.add", "Creates a set (a named group of layers). Returns its id", "House")]
        public static string MovieSetAdd(string name)
        {
            return MovieCommand(() =>
            {
                return MovieEdited(MovieModel.AddSet(name).Id.ToString());
            });
        }

        [ApiEndpoint("movie.set.rename", "Renames a set", "1,Kitchen")]
        public static string MovieSetRename(int setId, string name)
        {
            return MovieCommand(() =>
            {
                RequireSet(setId).Name = name;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.set.delete", "Deletes a set (its layers are kept)", "1")]
        public static string MovieSetDelete(int setId)
        {
            return MovieCommand(() =>
            {
                return MovieEdited(MovieModel.RemoveSet(setId) ? "ok" : $"No set {setId}");
            });
        }

        [ApiEndpoint("movie.set.addlayer", "Adds a layer to a set", "1,2")]
        public static string MovieSetAddLayer(int setId, int layer)
        {
            return MovieCommand(() =>
            {
                var set = RequireSet(setId);
                int key = RequireLayerKey(layer);
                if (!set.Layers.Contains(key))
                {
                    set.Layers.Add(key);
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.set.addactivelayer", "Adds the active layer to a set", "1")]
        public static string MovieSetAddActiveLayer(int setId)
        {
            return MovieCommand(() =>
            {
                var set = RequireSet(setId);
                int key = MovieManager.Instance.LayerKeyForCanvas(App.Scene.ActiveCanvas) ??
                    throw new System.ArgumentException("No active layer");
                if (!set.Layers.Contains(key))
                {
                    set.Layers.Add(key);
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.set.removelayer", "Removes a layer from a set", "1,2")]
        public static string MovieSetRemoveLayer(int setId, int layer)
        {
            return MovieCommand(() =>
            {
                RequireSet(setId).Layers.Remove(RequireLayerKey(layer));
                return MovieEdited("ok");
            });
        }

        // ---- Reusing sets in other videos ----
        // Strokes only, for now: images, models, videos and animation in a set are not carried.

        [ApiEndpoint("movie.set.select",
            "Selects the strokes of a set (on the current animation frame)", "1")]
        public static string MovieSetSelect(int setId)
        {
            return MovieCommand(() =>
            {
                var strokes = RequireSet(setId).Layers
                    .Select(MovieManager.Instance.CanvasForLayerKey)
                    .Where(canvas => canvas != null)
                    .SelectMany(canvas => SketchMemoryScript.m_Instance.GetAllActiveStrokes(canvas))
                    .ToList();
                if (strokes.Count == 0)
                {
                    return "error: this set has no strokes on the current frame";
                }
                SelectionManager.m_Instance.ClearActiveSelection();
                SelectionManager.m_Instance.SelectStrokes(strokes);
                return strokes.Count.ToString();
            });
        }

        [ApiEndpoint("movie.set.save",
            "Saves a set's strokes to your Saved Strokes library for use in other videos (leaves them selected)",
            "1")]
        public static string MovieSetSave(int setId)
        {
            return MovieCommand(() =>
            {
                string selected = MovieSetSelect(setId);
                if (selected.StartsWith("error"))
                {
                    return selected;
                }
                SketchControlsScript.m_Instance.IssueGlobalCommand(
                    SketchControlsScript.GlobalCommands.SaveSelected, 1);
                return "saving";
            });
        }

        [ApiEndpoint("movie.set.import",
            "Brings a saved set or sketch (from Saved Strokes, else Sketches) into a new layer and makes it a set. Returns the set id",
            "House.tilt,House")]
        public static string MovieSetImport(string filename, string setName)
        {
            return MovieCommand(() =>
            {
                if (!filename.EndsWith(SaveLoadScript.TILT_SUFFIX))
                {
                    filename += SaveLoadScript.TILT_SUFFIX;
                }
                string path = GetSafePathInDirectory(App.SavedStrokesPath(), filename, "set filename");
                if (!System.IO.File.Exists(path))
                {
                    path = GetSafePathInDirectory(App.UserSketchPath(), filename, "set filename");
                }
                if (!System.IO.File.Exists(path))
                {
                    return $"error: no saved set or sketch called {filename}";
                }
                var before = new System.Collections.Generic.HashSet<CanvasScript>(App.Scene.LayerCanvases);
                // Same as merge.named: the strokes go into one new layer.
                SketchControlsScript.m_Instance.IssueGlobalCommand(
                    SketchControlsScript.GlobalCommands.LoadNamedFile,
                    (int)SketchControlsScript.LoadSpeed.Quick, 1, path);
                CanvasScript layer = App.Scene.LayerCanvases.FirstOrDefault(c => !before.Contains(c));
                int? key = layer != null ? MovieManager.Instance.LayerKeyForCanvas(layer) : null;
                if (!key.HasValue)
                {
                    return "error: the import did not create a layer";
                }
                var set = MovieModel.AddSet(string.IsNullOrEmpty(setName) ? layer.name : setName);
                set.Layers.Add(key.Value);
                return MovieEdited(set.Id.ToString());
            });
        }

        // ---- Soundtrack and markers ----

        [ApiEndpoint("movie.soundtrack",
            "Sets the soundtrack: an audio file (wav, mp3, ogg, aiff) in Media Library/Sound Clips. 'none' removes it",
            "announcer.wav")]
        public static string MovieSoundtrack(string filename)
        {
            return MovieCommand(() =>
            {
                if (string.Equals(filename?.Trim(), "none", System.StringComparison.OrdinalIgnoreCase))
                {
                    MovieModel.Soundtrack = null;
                    return MovieEdited("ok");
                }
                string path = GetSafePathInDirectory(App.SoundClipLibraryPath(), filename.Trim(), "soundtrack");
                if (!System.IO.File.Exists(path))
                {
                    return $"error: no file called {filename} in {App.SoundClipLibraryPath()}";
                }
                MovieModel.Soundtrack = System.IO.Path.GetFileName(path);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.soundtrack.start",
            "When the soundtrack starts, in movie seconds (negative skips into the audio)", "0.5")]
        public static string MovieSoundtrackStart(float seconds)
        {
            MovieModel.SoundtrackStartSeconds = seconds;
            return MovieEdited("ok");
        }

        /// While previewing, the movie's time (mark it as you hear it); otherwise the playhead.
        private static double MarkSeconds =>
            MovieDirector.IsActive && MovieDirector.Instance.CurrentMode == MovieDirector.Mode.Preview
                ? MovieDirector.Instance.CurrentSeconds
                : PlayheadSeconds;

        [ApiEndpoint("movie.mark",
            "Marks this moment with a name (while previewing: as you hear it). Returns the time",
            "OH NO")]
        public static string MovieMark(string name)
        {
            var marker = MovieModel.SetMarker(name, MarkSeconds);
            MovieManager.Instance.MarkEdited();
            return $"{marker.Name}: {marker.Seconds:0.###}";
        }

        [ApiEndpoint("movie.mark.at", "Places a named marker at a time in seconds", "swing,2.0")]
        public static string MovieMarkAt(string name, float seconds)
        {
            MovieModel.SetMarker(name, seconds);
            return MovieEdited("ok");
        }

        [ApiEndpoint("movie.marker.delete", "Deletes a marker", "swing")]
        public static string MovieMarkerDelete(string name)
        {
            return MovieEdited(MovieModel.Markers.RemoveAll(mk =>
                string.Equals(mk.Name, name?.Trim(), System.StringComparison.OrdinalIgnoreCase)) > 0
                ? "ok" : $"error: no marker called {name}");
        }

        [ApiEndpoint("movie.markers", "Lists the markers as JSON")]
        public static string MovieMarkers()
        {
            return JsonConvert.SerializeObject(MovieModel.Markers);
        }

        [ApiEndpoint("movie.seek.marker", "Moves the playhead to a marker", "OH NO")]
        public static string MovieSeekMarker(string name)
        {
            var marker = MovieModel.FindMarker(name);
            return marker == null ? $"error: no marker called {name}" : MovieSeek((float)marker.Seconds);
        }

        // ---- Timing objects: timed anchors, start/stop, holds, hide/show ----
        // Times are story seconds. "now" commands use the playhead (see movie.seek).

        private static double PlayheadSeconds =>
            App.Scene.animationUI_manager?.StorySeconds ?? 0;

        /// The animation path on a layer's clip under the playhead.
        private static CameraPath RequireLayerPath(int layer)
        {
            var anim = App.Scene.animationUI_manager;
            int track = MovieManager.Instance.TrackIndexForLayerKey(RequireLayerKey(layer));
            int frame = anim.FrameOn;
            CameraPathWidget widget = track >= 0 && frame < anim.Timeline[track].Frames.Count
                ? anim.Timeline[track].Frames[frame].AnimatedPath : null;
            if (widget == null || widget.Path.NumPositionKnots == 0)
            {
                throw new System.ArgumentException(
                    $"Layer {layer} has no animation path at the playhead");
            }
            return widget.Path;
        }

        private static CameraPathPositionKnot RequireAnchor(int layer, int anchor)
        {
            var path = RequireLayerPath(layer);
            if (anchor < 0 || anchor >= path.NumPositionKnots)
            {
                throw new System.ArgumentException(
                    $"Anchor {anchor} not found: the path has anchors 0 to {path.NumPositionKnots - 1}");
            }
            return path.PositionKnots[anchor];
        }

        [ApiEndpoint("movie.seek", "Moves the playhead to a story time in seconds (frame-exact)", "3.4")]
        public static string MovieSeek(float seconds)
        {
            return MovieCommand(() =>
            {
                App.Scene.animationUI_manager.SeekStorySeconds(Mathf.Max(0, seconds));
                return PlayheadSeconds.ToString("0.###");
            });
        }

        [ApiEndpoint("movie.time", "The playhead's story time in seconds")]
        public static string MovieTime()
        {
            return PlayheadSeconds.ToString("0.###");
        }

        [ApiEndpoint("movie.path.anchors",
            "Lists the anchors of a layer's animation path with their times, as JSON", "3")]
        public static string MoviePathAnchors(int layer)
        {
            return MovieCommand(() =>
            {
                var path = RequireLayerPath(layer);
                return JsonConvert.SerializeObject(path.PositionKnots.Select((k, i) => new
                {
                    Anchor = i,
                    Arrive = k.ArriveSeconds,
                    Leave = k.LeaveSeconds,
                }));
            });
        }

        [ApiEndpoint("movie.path.time",
            "The object reaches this anchor at a story time; speed to and from it is calculated",
            "3,2,1.5")]
        public static string MoviePathTime(int layer, int anchor, float seconds)
        {
            return MovieCommand(() =>
            {
                var knot = RequireAnchor(layer, anchor);
                knot.ArriveSeconds = seconds;
                if (knot.LeaveSeconds.HasValue && knot.LeaveSeconds.Value < seconds)
                {
                    knot.LeaveSeconds = null;
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.path.timenow",
            "The object reaches this anchor at the playhead's time", "3,2")]
        public static string MoviePathTimeNow(int layer, int anchor)
        {
            return MoviePathTime(layer, anchor, (float)PlayheadSeconds);
        }

        [ApiEndpoint("movie.path.hold",
            "The object waits at this anchor from one story time to another", "3,0,0,1")]
        public static string MoviePathHold(int layer, int anchor, float arriveSeconds, float leaveSeconds)
        {
            return MovieCommand(() =>
            {
                var knot = RequireAnchor(layer, anchor);
                knot.ArriveSeconds = arriveSeconds;
                knot.LeaveSeconds = Mathf.Max(arriveSeconds, leaveSeconds);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.path.cleartime",
            "Removes an anchor's time (its timing is worked out from the anchors around it)", "3,2")]
        public static string MoviePathClearTime(int layer, int anchor)
        {
            return MovieCommand(() =>
            {
                var knot = RequireAnchor(layer, anchor);
                knot.ArriveSeconds = null;
                knot.LeaveSeconds = null;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.path.start",
            "Start now: the object waits at its first anchor and sets off at this story time", "3,1")]
        public static string MoviePathStart(int layer, float seconds)
        {
            return MovieCommand(() =>
            {
                var knot = RequireAnchor(layer, 0);
                if (!knot.ArriveSeconds.HasValue || knot.ArriveSeconds.Value > seconds)
                {
                    knot.ArriveSeconds = seconds;
                }
                knot.LeaveSeconds = seconds;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.path.startnow", "Start now, at the playhead's time", "3")]
        public static string MoviePathStartNow(int layer)
        {
            return MoviePathStart(layer, (float)PlayheadSeconds);
        }

        [ApiEndpoint("movie.path.stop",
            "Stop now: the object reaches its last anchor at this story time and stays there", "3,7.25")]
        public static string MoviePathStop(int layer, float seconds)
        {
            return MovieCommand(() =>
            {
                var path = RequireLayerPath(layer);
                return MoviePathTime(layer, path.NumPositionKnots - 1, seconds);
            });
        }

        [ApiEndpoint("movie.path.stopnow", "Stop now, at the playhead's time", "3")]
        public static string MoviePathStopNow(int layer)
        {
            return MoviePathStop(layer, (float)PlayheadSeconds);
        }

        [ApiEndpoint("movie.layer.hide", "Hides a layer from a story time on", "3,0")]
        public static string MovieLayerHide(int layer, float seconds)
        {
            return MovieCommand(() =>
            {
                MovieModel.SetAppearance(RequireLayerKey(layer), seconds, visible: false);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.layer.show", "Shows a layer from a story time on", "3,1")]
        public static string MovieLayerShow(int layer, float seconds)
        {
            return MovieCommand(() =>
            {
                MovieModel.SetAppearance(RequireLayerKey(layer), seconds, visible: true);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.layer.hidenow", "Hides a layer from the playhead's time on", "3")]
        public static string MovieLayerHideNow(int layer)
        {
            return MovieLayerHide(layer, (float)PlayheadSeconds);
        }

        [ApiEndpoint("movie.layer.shownow", "Shows a layer from the playhead's time on", "3")]
        public static string MovieLayerShowNow(int layer)
        {
            return MovieLayerShow(layer, (float)PlayheadSeconds);
        }

        [ApiEndpoint("movie.layer.clearkeys", "Removes a layer's hide/show keys", "3")]
        public static string MovieLayerClearKeys(int layer)
        {
            return MovieCommand(() =>
            {
                int key = RequireLayerKey(layer);
                MovieModel.Appearances.RemoveAll(a => a.Layer == key);
                return MovieEdited("ok");
            });
        }

        // ---- Shots ----

        [ApiEndpoint("movie.shot.add",
            "Adds a shot at the end of the shot list, filmed from your current view. Returns its id",
            "Wake up,4")]
        public static string MovieShotAdd(string name, float seconds)
        {
            return MovieCommand(() =>
            {
                var shot = MovieModel.AddShot(name, seconds);
                Transform view = App.VrSdk.GetVrCamera().transform;
                shot.FixedPose = MovieDirector.PoseFromWorld(view.position, view.rotation);
                return MovieEdited(shot.Id.ToString());
            });
        }

        [ApiEndpoint("movie.shot.duplicate",
            "Copies a shot right after itself (for a reverse angle or another take). Returns the new id",
            "1")]
        public static string MovieShotDuplicate(int shotId)
        {
            return MovieCommand(() =>
            {
                var copy = MovieModel.DuplicateShot(shotId) ??
                    throw new System.ArgumentException($"No shot {shotId}");
                return MovieEdited(copy.Id.ToString());
            });
        }

        [ApiEndpoint("movie.shot.delete", "Deletes a shot", "1")]
        public static string MovieShotDelete(int shotId)
        {
            return MovieCommand(() =>
            {
                return MovieEdited(MovieModel.RemoveShot(shotId) ? "ok" : $"No shot {shotId}");
            });
        }

        [ApiEndpoint("movie.shot.move", "Moves a shot to a position in the shot list (0 = first)", "3,0")]
        public static string MovieShotMove(int shotId, int position)
        {
            return MovieCommand(() =>
            {
                return MovieEdited(MovieModel.MoveShot(shotId, position) ? "ok" : $"No shot {shotId}");
            });
        }

        [ApiEndpoint("movie.shot.rename", "Renames a shot", "1,Drive to the store")]
        public static string MovieShotRename(int shotId, string name)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).Name = name;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.seconds", "Sets how long a shot lasts", "1,2.5")]
        public static string MovieShotSeconds(int shotId, float seconds)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).DurationSeconds = Mathf.Max(0, seconds);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.addset", "Shows a set in a shot", "1,2")]
        public static string MovieShotAddSet(int shotId, int setId)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                RequireSet(setId);
                if (!shot.Sets.Contains(setId))
                {
                    shot.Sets.Add(setId);
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.removeset", "Stops showing a set in a shot", "1,2")]
        public static string MovieShotRemoveSet(int shotId, int setId)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).Sets.Remove(setId);
                return MovieEdited("ok");
            });
        }

        // Cameras

        [ApiEndpoint("movie.shot.camera.view", "Films a shot from a fixed camera at your current view", "1")]
        public static string MovieShotCameraView(int shotId)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                Transform view = App.VrSdk.GetVrCamera().transform;
                shot.Camera = ShotCameraKind.Fixed;
                shot.FixedPose = MovieDirector.PoseFromWorld(view.position, view.rotation);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.camera.path",
            "Films a shot along the current camera path (the one selected in the camera path tool)",
            "1")]
        public static string MovieShotCameraPath(int shotId)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                var current = WidgetManager.m_Instance.GetCurrentCameraPath();
                if (current == null || current.WidgetScript.Path.belongsToAnimation)
                {
                    throw new System.ArgumentException("Select a camera path first");
                }
                shot.Camera = ShotCameraKind.Path;
                shot.CameraPath = MovieManager.Instance.KeyForCameraPath(current.WidgetScript);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.follow",
            "The shot's camera rides along with a layer's animation; add ',true' to keep it turned toward the layer",
            "4,3,true")]
        public static string MovieShotFollow(int shotId, int layer, bool lookAt = false)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                shot.FollowLayer = RequireLayerKey(layer);
                shot.LookAtFollowed = lookAt;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.unfollow", "The shot's camera stops following a layer", "4")]
        public static string MovieShotUnfollow(int shotId)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                shot.FollowLayer = -1;
                shot.LookAtFollowed = false;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.camera.fov",
            "Field of view in degrees for a fixed camera (0 = keep the camera's setting)", "1,40")]
        public static string MovieShotCameraFov(int shotId, float degrees)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).FixedFov = Mathf.Max(0, degrees);
                return MovieEdited("ok");
            });
        }

        // Story time at the cut

        [ApiEndpoint("movie.shot.time.continue",
            "At this cut, story time carries on from the previous shot (a new angle, or another place at the same moment)",
            "1")]
        public static string MovieShotTimeContinue(int shotId)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).TimeMode = CutTimeMode.Continue;
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.time.jump", "At this cut, story time jumps to an animation frame", "1,40")]
        public static string MovieShotTimeJump(int shotId, int frame)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                shot.TimeMode = CutTimeMode.JumpToFrame;
                shot.JumpToFrame = Mathf.Max(0, frame);
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.time.resume",
            "At this cut, the shot's sets pick up where they were last on screen (returning to a scene)",
            "1")]
        public static string MovieShotTimeResume(int shotId)
        {
            return MovieCommand(() =>
            {
                RequireShot(shotId).TimeMode = CutTimeMode.ResumeSets;
                return MovieEdited("ok");
            });
        }

        // Takes: per-shot layer overrides

        [ApiEndpoint("movie.shot.hidelayer",
            "Hides a layer in this shot even if its set is shown (to choose a take)", "1,3")]
        public static string MovieShotHideLayer(int shotId, int layer)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                int key = RequireLayerKey(layer);
                shot.ShowLayers.Remove(key);
                if (!shot.HideLayers.Contains(key))
                {
                    shot.HideLayers.Add(key);
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.showlayer",
            "Shows a layer in this shot even if its set is hidden", "1,3")]
        public static string MovieShotShowLayer(int shotId, int layer)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                int key = RequireLayerKey(layer);
                shot.HideLayers.Remove(key);
                if (!shot.ShowLayers.Contains(key))
                {
                    shot.ShowLayers.Add(key);
                }
                return MovieEdited("ok");
            });
        }

        [ApiEndpoint("movie.shot.clearlayers", "Removes a shot's layer overrides", "1")]
        public static string MovieShotClearLayers(int shotId)
        {
            return MovieCommand(() =>
            {
                var shot = RequireShot(shotId);
                shot.HideLayers.Clear();
                shot.ShowLayers.Clear();
                return MovieEdited("ok");
            });
        }

        // ---- Playback and rendering ----

        [ApiEndpoint("movie.play", "Plays the movie in the app, optionally from a time in seconds", "0")]
        public static string MoviePlay(float fromSeconds = 0)
        {
            return MovieCommand(() =>
            {
                return MovieDirector.Instance.Play(fromSeconds) ? "playing" : "Nothing to play (add shots first), or a recording is in progress";
            });
        }

        [ApiEndpoint("movie.cut",
            "While the movie plays: the current shot ends now and the next one starts (cut on the beat)")]
        public static string MovieCut()
        {
            double? length = MovieDirector.IsActive ? MovieDirector.Instance.CutHere() : null;
            return length.HasValue ? $"{length.Value:0.###}" : "error: play the movie first";
        }

        [ApiEndpoint("movie.stop", "Stops movie playback or rendering")]
        public static string MovieStop()
        {
            return MovieCommand(() =>
            {
                MovieDirector.Instance.Stop();
                return "stopped";
            });
        }

        [ApiEndpoint("movie.render",
            "Renders the movie to a video file (offline: frame-exact, slower than real time)")]
        public static string MovieRender()
        {
            return MovieCommand(() =>
            {
                return MovieDirector.Instance.RenderVideo()
                    ? "rendering"
                    : "Nothing to render (add shots first), or a recording is in progress";
            });
        }
    }
}
