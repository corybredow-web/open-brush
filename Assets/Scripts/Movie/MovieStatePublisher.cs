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
using System.Net;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace TiltBrush.Movie
{
    /// Serves /movie/state: a JSON snapshot of the movie, the layers, soundtrack files and the
    /// playhead, for the movie editor page (/examplescripts/movie_editor.html).
    ///
    /// The snapshot is built on the main thread a few times a second (Publish, from ApiManager's
    /// Update) and only read by the HTTP thread, which never touches the scene.
    public static class MovieStatePublisher
    {
        public const string kStatePath = "/movie/state";
        private const float kPublishInterval = 0.25f;
        private const float kFileListInterval = 2f;
        private static readonly string[] kAudioExtensions = { ".wav", ".mp3", ".ogg", ".aif", ".aiff" };

        private static volatile string s_StateJson = "{}";
        private static float s_NextPublish;
        private static float s_NextFileList;
        private static string[] s_SoundClips = new string[0];

        public static void RegisterHandler(HttpServer server)
        {
            server.AddHttpHandler(kStatePath, context =>
            {
                byte[] buffer = Encoding.UTF8.GetBytes(s_StateJson);
                context.Response.ContentType = "application/json";
                context.Response.ContentEncoding = Encoding.UTF8;
                context.Response.Headers.Add("Cache-Control", "no-store");
                context.Response.ContentLength64 = buffer.Length;
                context.Response.OutputStream.Write(buffer, 0, buffer.Length);
            });
        }

        /// Main thread only.
        public static void PublishIfDue()
        {
            if (Time.unscaledTime < s_NextPublish)
            {
                return;
            }
            s_NextPublish = Time.unscaledTime + kPublishInterval;
            try
            {
                s_StateJson = BuildState();
            }
            catch (System.Exception e)
            {
                // Never let the editor page break the app; report on the page instead.
                s_StateJson = JsonConvert.SerializeObject(new { error = e.Message });
            }
        }

        private static string BuildState()
        {
            var mm = MovieManager.Instance;
            var model = mm.Model;
            var anim = App.Scene?.animationUI_manager;

            if (Time.unscaledTime >= s_NextFileList)
            {
                s_NextFileList = Time.unscaledTime + kFileListInterval;
                string dir = App.SoundClipLibraryPath();
                s_SoundClips = Directory.Exists(dir)
                    ? Directory.GetFiles(dir)
                        .Where(f => kAudioExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        .Select(Path.GetFileName).OrderBy(n => n).ToArray()
                    : new string[0];
            }

            int Index(int key) => mm.LayerIndexForKey(key);
            int[] Indices(System.Collections.Generic.IEnumerable<int> keys) =>
                keys.Select(Index).Where(i => i >= 0).ToArray();

            var layers = App.Scene.LayerCanvases
                .Select(c => new { index = App.Scene.GetIndexOfCanvas(c), name = c.name })
                .Where(l => l.index >= 0)
                .OrderBy(l => l.index)
                .ToArray();

            var director = MovieDirector.IsActive ? MovieDirector.Instance : null;
            return JsonConvert.SerializeObject(new
            {
                totalSeconds = model.TotalSeconds,
                soundtrack = model.Soundtrack,
                soundtrackStart = model.SoundtrackStartSeconds,
                soundClips = s_SoundClips,
                markers = model.Markers.Select(m => new { name = m.Name, seconds = m.Seconds }),
                layers,
                activeLayer = App.Scene.GetIndexOfCanvas(App.Scene.ActiveCanvas),
                sets = model.Sets.Select(s => new { id = s.Id, name = s.Name, layers = Indices(s.Layers) }),
                shots = model.Shots.Select(s => new
                {
                    id = s.Id,
                    name = s.Name,
                    seconds = s.DurationSeconds,
                    camera = s.Camera == ShotCameraKind.Path ? "path" : "fixed",
                    fov = s.FixedFov,
                    sets = s.Sets,
                    timeMode = s.TimeMode.ToString(),
                    jumpToFrame = s.JumpToFrame,
                    followLayer = s.FollowLayer >= 0 ? Index(s.FollowLayer) : -1,
                    lookAt = s.LookAtFollowed,
                    hideLayers = Indices(s.HideLayers),
                    showLayers = Indices(s.ShowLayers),
                }),
                hideShowKeys = model.Appearances
                    .Select(a => new { layer = Index(a.Layer), seconds = a.Seconds, visible = a.Visible })
                    .Where(a => a.layer >= 0),
                status = new
                {
                    mode = director?.CurrentMode.ToString() ?? "Idle",
                    movieSeconds = director?.CurrentSeconds ?? 0,
                    shotIndex = director != null ? director.CurrentMoment.ShotIndex : -1,
                    playheadSeconds = anim?.StorySeconds ?? 0,
                    animationFps = anim?.FramesPerSecond ?? 0,
                    recording = VideoRecorderUtils.IsCapturing,
                },
            });
        }
    }
}
