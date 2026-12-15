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
using System.Linq;

namespace TiltBrush.Movie
{
    // The movie (cut scene) model: sets and a shot list. Kept free of UnityEngine so it can
    // be unit tested and saved as plain JSON in the sketch.
    //
    // Layers and cameras are referred to by integer keys. While the app runs these are
    // stable runtime ids (animation track ids, camera path registry ids); in a saved sketch
    // they are positions in the saved Layers / CameraPaths arrays. Remap() converts between
    // the two, so deleting or reordering layers can never point a set at the wrong layer.

    /// What happens to story (animation) time when a shot starts.
    public enum CutTimeMode
    {
        /// Story time carries on from the end of the previous shot. Use for a new camera
        /// angle on the same moment (dialogue back and forth) or a cut to another place at
        /// the same moment.
        Continue = 0,
        /// Story time jumps to a chosen animation frame.
        JumpToFrame = 1,
        /// Story time picks up where it was when these sets were last on screen. Use when
        /// returning to a scene: the house carries on from where we left it.
        ResumeSets = 2,
    }

    public enum ShotCameraKind
    {
        /// The camera stays at a fixed pose for the whole shot.
        Fixed = 0,
        /// The camera travels along a camera path, fitted to the shot length (speed knots
        /// shape the fast and slow parts).
        Path = 1,
    }

    /// A camera pose in canvas space: position, rotation (quaternion) and uniform scale.
    [Serializable]
    public class ShotPose
    {
        public float PX, PY, PZ;
        public float RX, RY, RZ, RW = 1;

        public ShotPose Clone() => (ShotPose)MemberwiseClone();
    }

    /// A named group of layers that can be shown or hidden together, such as "House".
    [Serializable]
    public class MovieSet
    {
        public int Id;
        public string Name;
        public List<int> Layers = new List<int>();

        public MovieSet Clone() =>
            new MovieSet { Id = Id, Name = Name, Layers = new List<int>(Layers) };
    }

    [Serializable]
    public class MovieShot
    {
        public int Id;
        public string Name;
        public double DurationSeconds = 4;

        public ShotCameraKind Camera = ShotCameraKind.Fixed;
        public ShotPose FixedPose = new ShotPose();
        /// Field of view for a fixed camera, in degrees; 0 keeps the camera's current setting.
        public float FixedFov;
        /// Camera path key, for ShotCameraKind.Path.
        public int CameraPath = -1;

        /// Layer the camera rides along with, or -1: the shot's camera (fixed or path) moves
        /// with that layer's animation, so a path drawn around the ball circles it in flight.
        public int FollowLayer = -1;
        /// While following, keep the camera turned toward the followed layer.
        public bool LookAtFollowed;

        /// Sets on screen during this shot. Layers of other sets are hidden; layers that
        /// belong to no set are left alone.
        public List<int> Sets = new List<int>();

        public CutTimeMode TimeMode = CutTimeMode.Continue;
        /// Animation frame to start on, for CutTimeMode.JumpToFrame.
        public int JumpToFrame;

        /// Per-shot layer overrides, for picking a take: hide the cat's first take and show
        /// its second, say. Applied after the sets.
        public List<int> HideLayers = new List<int>();
        public List<int> ShowLayers = new List<int>();

        public MovieShot Clone()
        {
            var c = (MovieShot)MemberwiseClone();
            c.FixedPose = FixedPose?.Clone();
            c.Sets = new List<int>(Sets);
            c.HideLayers = new List<int>(HideLayers);
            c.ShowLayers = new List<int>(ShowLayers);
            return c;
        }
    }

    /// From `Seconds` of story time on, the layer is shown or hidden ("show now" / "hide
    /// now"): the ball hidden in the glove, appearing in the hand, gone after the window.
    [Serializable]
    public class LayerAppearance
    {
        public int Layer;
        public double Seconds;
        public bool Visible;

        public LayerAppearance Clone() => (LayerAppearance)MemberwiseClone();
    }

    /// A named moment in movie time, such as a beat or a word in the soundtrack.
    [Serializable]
    public class MovieMarker
    {
        public string Name;
        public double Seconds;
    }

    [Serializable]
    public class MovieModel
    {
        public const int CurrentVersion = 1;

        public int Version = CurrentVersion;
        public List<MovieSet> Sets = new List<MovieSet>();
        public List<MovieShot> Shots = new List<MovieShot>();
        public List<LayerAppearance> Appearances = new List<LayerAppearance>();

        /// Audio file (in the Sound Clips library) that plays under the whole movie, or null.
        public string Soundtrack;
        /// Movie time at which the soundtrack starts; negative skips into the audio.
        public double SoundtrackStartSeconds;
        public List<MovieMarker> Markers = new List<MovieMarker>();

        /// Adds a marker, replacing one with the same name. Returns it.
        public MovieMarker SetMarker(string name, double seconds)
        {
            name = string.IsNullOrWhiteSpace(name) ? $"Marker {Markers.Count + 1}" : name.Trim();
            Markers.RemoveAll(mk => string.Equals(mk.Name, name, StringComparison.OrdinalIgnoreCase));
            var marker = new MovieMarker { Name = name, Seconds = seconds };
            Markers.Add(marker);
            Markers.Sort((a, b) => a.Seconds.CompareTo(b.Seconds));
            return marker;
        }

        public MovieMarker FindMarker(string name) => Markers.FirstOrDefault(
            mk => string.Equals(mk.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));
        public bool IsEmpty => Sets.Count == 0 && Shots.Count == 0 && Appearances.Count == 0 &&
            string.IsNullOrEmpty(Soundtrack) && Markers.Count == 0;

        /// Shows or hides a layer from `seconds` on, replacing a key at the same time.
        public void SetAppearance(int layer, double seconds, bool visible)
        {
            Appearances.RemoveAll(a => a.Layer == layer && Math.Abs(a.Seconds - seconds) < 1e-6);
            Appearances.Add(new LayerAppearance { Layer = layer, Seconds = seconds, Visible = visible });
        }

        /// Whether the layer's hide/show keys make it visible at `seconds`; null when it has no
        /// key at or before then (it is left as the sets and shots have it).
        public bool? AppearanceAt(int layer, double seconds)
        {
            LayerAppearance latest = null;
            foreach (var a in Appearances)
            {
                if (a.Layer == layer && a.Seconds <= seconds + 1e-9 &&
                    (latest == null || a.Seconds >= latest.Seconds))
                {
                    latest = a;
                }
            }
            return latest?.Visible;
        }

        public MovieSet FindSet(int id) => Sets.FirstOrDefault(s => s.Id == id);
        public MovieShot FindShot(int id) => Shots.FirstOrDefault(s => s.Id == id);

        public int NextSetId() => Sets.Count == 0 ? 1 : Sets.Max(s => s.Id) + 1;
        public int NextShotId() => Shots.Count == 0 ? 1 : Shots.Max(s => s.Id) + 1;

        public double TotalSeconds => Shots.Sum(s => Math.Max(0, s.DurationSeconds));

        // ---- Editing ----

        public MovieSet AddSet(string name)
        {
            var set = new MovieSet { Id = NextSetId(), Name = name ?? "" };
            Sets.Add(set);
            return set;
        }

        /// Removes a set and every shot's reference to it. Returns false if there is no such set.
        public bool RemoveSet(int setId)
        {
            int removed = Sets.RemoveAll(s => s.Id == setId);
            foreach (var shot in Shots)
            {
                shot.Sets.RemoveAll(id => id == setId);
            }
            return removed > 0;
        }

        /// Adds a shot at the end, or at `index` (clamped).
        public MovieShot AddShot(string name, double seconds, int index = -1)
        {
            var shot = new MovieShot { Id = NextShotId(), Name = name ?? "", DurationSeconds = Math.Max(0, seconds) };
            if (index < 0 || index > Shots.Count)
            {
                Shots.Add(shot);
            }
            else
            {
                Shots.Insert(index, shot);
            }
            return shot;
        }

        public bool RemoveShot(int shotId) => Shots.RemoveAll(s => s.Id == shotId) > 0;

        /// Moves a shot to position `index` in the shot list (clamped).
        public bool MoveShot(int shotId, int index)
        {
            var shot = FindShot(shotId);
            if (shot == null)
            {
                return false;
            }
            Shots.Remove(shot);
            Shots.Insert(Math.Max(0, Math.Min(index, Shots.Count)), shot);
            return true;
        }

        // ---- Editing in VR: one press steps through the choices ----

        /// Continue -> jump to `playheadFrame` -> resume sets -> continue.
        public static void CycleCutType(MovieShot shot, int playheadFrame)
        {
            switch (shot.TimeMode)
            {
                case CutTimeMode.Continue:
                    shot.TimeMode = CutTimeMode.JumpToFrame;
                    shot.JumpToFrame = Math.Max(0, playheadFrame);
                    break;
                case CutTimeMode.JumpToFrame:
                    shot.TimeMode = CutTimeMode.ResumeSets;
                    break;
                default:
                    shot.TimeMode = CutTimeMode.Continue;
                    break;
            }
        }

        /// Not following -> follow `layer` -> follow and look at it -> not following. Pressing
        /// with a different layer starts following that one.
        public static void CycleFollow(MovieShot shot, int layer)
        {
            if (shot.FollowLayer != layer)
            {
                shot.FollowLayer = layer;
                shot.LookAtFollowed = false;
            }
            else if (!shot.LookAtFollowed)
            {
                shot.LookAtFollowed = true;
            }
            else
            {
                shot.FollowLayer = -1;
                shot.LookAtFollowed = false;
            }
        }

        public enum TakeState { AsSet, Hidden, Shown }

        public static TakeState GetTake(MovieShot shot, int layer) =>
            shot.HideLayers.Contains(layer) ? TakeState.Hidden :
            shot.ShowLayers.Contains(layer) ? TakeState.Shown : TakeState.AsSet;

        /// As its set has it -> hidden in this shot -> shown in this shot -> as its set has it.
        public static TakeState CycleTake(MovieShot shot, int layer)
        {
            TakeState next = GetTake(shot, layer) switch
            {
                TakeState.AsSet => TakeState.Hidden,
                TakeState.Hidden => TakeState.Shown,
                _ => TakeState.AsSet,
            };
            shot.HideLayers.Remove(layer);
            shot.ShowLayers.Remove(layer);
            if (next == TakeState.Hidden) shot.HideLayers.Add(layer);
            if (next == TakeState.Shown) shot.ShowLayers.Add(layer);
            return next;
        }

        /// Adds the set to the shot or takes it out. Returns true if the set is now in the shot.
        public static bool ToggleSet(MovieShot shot, int setId)
        {
            if (shot.Sets.Remove(setId)) return false;
            shot.Sets.Add(setId);
            return true;
        }

        /// The item after (or before) `current` in `items`, wrapping round; the first (or
        /// last) if `current` is not there. Default for an empty list.
        public static T Step<T>(IReadOnlyList<T> items, T current, int direction)
        {
            if (items == null || items.Count == 0) return default;
            int i = -1;
            for (int k = 0; k < items.Count; k++)
            {
                if (Equals(items[k], current)) { i = k; break; }
            }
            if (i < 0) return direction >= 0 ? items[0] : items[items.Count - 1];
            int n = items.Count;
            return items[((i + Math.Sign(direction == 0 ? 1 : direction)) % n + n) % n];
        }

        /// A new shot right after `afterShotId` (or at the end), showing the same sets.
        public MovieShot AddShotAfter(int afterShotId, double seconds)
        {
            MovieShot after = FindShot(afterShotId);
            int index = after != null ? Shots.IndexOf(after) + 1 : -1;
            var shot = AddShot($"Shot {Shots.Count + 1}", seconds, index);
            if (after != null)
            {
                shot.Sets.AddRange(after.Sets);
            }
            return shot;
        }

        /// A copy of a shot placed right after it, with a new id: handy for the reverse angle
        /// of a dialogue, or another take of the same moment.
        public MovieShot DuplicateShot(int shotId)
        {
            var shot = FindShot(shotId);
            if (shot == null)
            {
                return null;
            }
            var copy = shot.Clone();
            copy.Id = NextShotId();
            Shots.Insert(Shots.IndexOf(shot) + 1, copy);
            return copy;
        }

        /// A copy with every layer and camera path key passed through the maps. Keys that
        /// map to null (a deleted layer, say) are dropped; a shot whose camera path is gone
        /// falls back to a fixed camera. Sets missing from the model are removed from shots.
        public MovieModel Remap(Func<int, int?> layerMap, Func<int, int?> cameraPathMap)
        {
            var result = new MovieModel
            {
                Version = CurrentVersion,
                Soundtrack = Soundtrack,
                SoundtrackStartSeconds = SoundtrackStartSeconds,
                Markers = (Markers ?? new List<MovieMarker>())
                    .Select(mk => new MovieMarker { Name = mk.Name, Seconds = mk.Seconds }).ToList(),
            };
            foreach (var set in Sets)
            {
                var s = set.Clone();
                s.Layers = MapAll(set.Layers, layerMap);
                result.Sets.Add(s);
            }
            foreach (var a in Appearances ?? new List<LayerAppearance>())
            {
                int? layer = layerMap(a.Layer);
                if (layer.HasValue)
                {
                    var c = a.Clone();
                    c.Layer = layer.Value;
                    result.Appearances.Add(c);
                }
            }
            var setIds = new HashSet<int>(result.Sets.Select(s => s.Id));
            foreach (var shot in Shots)
            {
                var s = shot.Clone();
                s.Sets = shot.Sets.Where(setIds.Contains).Distinct().ToList();
                s.HideLayers = MapAll(shot.HideLayers, layerMap);
                s.ShowLayers = MapAll(shot.ShowLayers, layerMap);
                if (s.Camera == ShotCameraKind.Path)
                {
                    int? mapped = shot.CameraPath >= 0 ? cameraPathMap(shot.CameraPath) : null;
                    if (mapped.HasValue)
                    {
                        s.CameraPath = mapped.Value;
                    }
                    else
                    {
                        s.Camera = ShotCameraKind.Fixed;
                        s.CameraPath = -1;
                    }
                }
                if (s.FixedPose == null)
                {
                    s.FixedPose = new ShotPose();
                }
                if (shot.FollowLayer >= 0)
                {
                    s.FollowLayer = layerMap(shot.FollowLayer) ?? -1;
                    if (s.FollowLayer < 0)
                    {
                        s.LookAtFollowed = false;
                    }
                }
                result.Shots.Add(s);
            }
            return result;
        }

        private static List<int> MapAll(IEnumerable<int> keys, Func<int, int?> map)
        {
            var result = new List<int>();
            foreach (int k in keys ?? Enumerable.Empty<int>())
            {
                int? m = map(k);
                if (m.HasValue && !result.Contains(m.Value))
                {
                    result.Add(m.Value);
                }
            }
            return result;
        }
    }
}
