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
using TiltBrush.FrameAnimation;

namespace TiltBrush.Movie
{
    /// Owns the current sketch's movie (sets and shots) while the app runs, and converts it
    /// to and from the saved sketch.
    ///
    /// Runtime keys: a layer is its animation track's Id (stable while layers are added,
    /// deleted and restored by undo); a camera path is an id handed out by this manager.
    /// Saved keys: positions in the sketch's saved Layers and CameraPaths arrays.
    public class MovieManager
    {
        private static MovieManager s_Instance;
        public static MovieManager Instance => s_Instance ??= new MovieManager();

        private readonly Dictionary<int, CameraPathWidget> m_CameraPaths =
            new Dictionary<int, CameraPathWidget>();
        private int m_NextCameraPathKey = 1;

        public MovieModel Model { get; private set; } = new MovieModel();

        /// Raised whenever the movie is replaced or edited through this manager.
        public event System.Action Changed;

        public void NotifyChanged() => Changed?.Invoke();

        /// Call after editing Model: flags the sketch as having unsaved changes.
        public void MarkEdited()
        {
            SketchMemoryScript.m_Instance?.MarkUnrecordedChange();
            if (MovieDirector.IsActive)
            {
                // Edits show up immediately in a playing preview.
                MovieDirector.Instance.RefreshFromModel();
            }
            NotifyChanged();
        }

        /// Called when the scene is cleared (new sketch, or before a full load).
        public void Reset()
        {
            if (MovieDirector.IsActive)
            {
                MovieDirector.Instance.Stop();
            }
            Model = new MovieModel();
            m_CameraPaths.Clear();
            m_NextCameraPathKey = 1;
            NotifyChanged();
        }

        // ------------------------------------------------------------------------------------ //
        // Layers
        // ------------------------------------------------------------------------------------ //

        private static AnimationUI_Manager Animation => App.Scene?.animationUI_manager;

        /// Runtime key of the layer a canvas belongs to, or null.
        public int? LayerKeyForCanvas(CanvasScript canvas)
        {
            var anim = Animation;
            if (anim?.Timeline == null || canvas == null) return null;
            int track = anim.GetCanvasLocation(canvas).Item1;
            if (track < 0 || track >= anim.Timeline.Count) return null;
            return anim.Timeline[track].Id;
        }

        /// Runtime key for a layer number as shown in the layer panel (and used by layer.* API
        /// commands), or null.
        public int? LayerKeyForLayerIndex(int layerIndex)
        {
            CanvasScript canvas = App.Scene.GetCanvasByLayerIndex(layerIndex);
            return canvas != null ? LayerKeyForCanvas(canvas) : null;
        }

        /// The layer's canvas at the current animation frame, or null if it was deleted.
        public CanvasScript CanvasForLayerKey(int key)
        {
            var anim = Animation;
            int track = TrackIndexForLayerKey(key);
            return anim != null && track >= 0 ? anim.GetTimelineCanvas(track, anim.FrameOn) : null;
        }

        /// Layer number for a key, or -1 if the layer was deleted.
        public int LayerIndexForKey(int key)
        {
            CanvasScript canvas = CanvasForLayerKey(key);
            return canvas != null ? App.Scene.GetIndexOfCanvas(canvas) : -1;
        }

        /// Index of the live (not deleted) track with this key, or -1.
        public int TrackIndexForLayerKey(int key)
        {
            var anim = Animation;
            if (anim?.Timeline == null) return -1;
            for (int i = 0; i < anim.Timeline.Count; i++)
            {
                if (anim.Timeline[i].Id == key && !anim.Timeline[i].Deleted) return i;
            }
            return -1;
        }

        /// Saved layers are the live tracks in order (see SceneScript.AnimationTracksSerialized).
        private static List<int> LiveTrackIds()
        {
            var anim = Animation;
            if (anim?.Timeline == null) return new List<int>();
            return anim.ActiveTrackIndexes().Select(i => anim.Timeline[i].Id).ToList();
        }

        // ------------------------------------------------------------------------------------ //
        // Camera paths
        // ------------------------------------------------------------------------------------ //

        /// Runtime key for a camera path, handing out a new one the first time it is seen.
        public int KeyForCameraPath(CameraPathWidget widget)
        {
            foreach (var kv in m_CameraPaths)
            {
                if (kv.Value == widget) return kv.Key;
            }
            int key = m_NextCameraPathKey++;
            m_CameraPaths[key] = widget;
            return key;
        }

        /// The camera path for a key, or null if it has been deleted.
        public CameraPathWidget CameraPathForKey(int key)
        {
            if (!m_CameraPaths.TryGetValue(key, out var widget) || widget == null ||
                !SavedCameraPaths().Contains(widget))
            {
                return null;
            }
            return widget;
        }

        /// Camera paths in the order they are written to the sketch (MetadataUtils.GetCameraPaths).
        private static List<CameraPathWidget> SavedCameraPaths() =>
            WidgetManager.m_Instance.CameraPathWidgets
                .Where(cpw => cpw.WidgetScript.ShouldSerialize())
                .Select(cpw => cpw.WidgetScript)
                .ToList();

        // ------------------------------------------------------------------------------------ //
        // Save and load
        // ------------------------------------------------------------------------------------ //

        /// The movie with saved keys, or null when there is nothing to save.
        public MovieModel SerializeForSave()
        {
            if (Model.IsEmpty) return null;
            List<int> trackIds = LiveTrackIds();
            List<CameraPathWidget> paths = SavedCameraPaths();
            return Model.Remap(
                layerKey =>
                {
                    int i = trackIds.IndexOf(layerKey);
                    return i >= 0 ? i : (int?)null;
                },
                pathKey =>
                {
                    int i = m_CameraPaths.TryGetValue(pathKey, out var w) ? paths.IndexOf(w) : -1;
                    return i >= 0 ? i : (int?)null;
                });
        }

        /// Called after a full (non-additive) load, once layers and camera paths exist.
        public void LoadFromSave(MovieModel saved)
        {
            m_CameraPaths.Clear();
            m_NextCameraPathKey = 1;
            if (saved == null)
            {
                Model = new MovieModel();
                NotifyChanged();
                return;
            }
            List<int> trackIds = LiveTrackIds();
            List<CameraPathWidget> paths = SavedCameraPaths();
            Model = saved.Remap(
                index => index >= 0 && index < trackIds.Count ? trackIds[index] : (int?)null,
                index => index >= 0 && index < paths.Count ? KeyForCameraPath(paths[index]) : (int?)null);
            NotifyChanged();
        }
    }
}
