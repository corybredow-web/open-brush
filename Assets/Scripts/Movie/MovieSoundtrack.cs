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

using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;

namespace TiltBrush.Movie
{
    /// Plays the movie's soundtrack in step with movie preview, and adds it to rendered videos.
    public class MovieSoundtrack : MonoBehaviour
    {
        private AudioSource m_Source;
        private string m_LoadedPath;
        private string m_LoadingPath;

        /// Absolute path of the movie's soundtrack, or null if it has none or the file is missing.
        public static string SoundtrackPath()
        {
            string name = MovieManager.Instance.Model.Soundtrack;
            if (string.IsNullOrEmpty(name) || Path.GetFileName(name) != name)
            {
                return null;
            }
            string path = Path.Combine(App.SoundClipLibraryPath(), name);
            return File.Exists(path) ? path : null;
        }

        void Awake()
        {
            m_Source = gameObject.AddComponent<AudioSource>();
            m_Source.playOnAwake = false;
            m_Source.loop = false;
            m_Source.spatialBlend = 0; // Heard the same wherever you stand.
        }

        /// Keeps the soundtrack playing at the right place for `movieSeconds` (call every frame
        /// while previewing). Loads it the first time; until then the movie plays silently.
        public void SyncPreview(double movieSeconds)
        {
            string path = SoundtrackPath();
            if (path == null)
            {
                StopPreview();
                return;
            }
            if (path != m_LoadedPath)
            {
                if (path != m_LoadingPath)
                {
                    StartCoroutine(Load(path));
                }
                return;
            }
            AudioClip clip = m_Source.clip;
            double? audioTime = SoundtrackTiming.AudioTimeAt(
                movieSeconds, MovieManager.Instance.Model.SoundtrackStartSeconds);
            if (clip == null || !audioTime.HasValue || audioTime.Value >= clip.length)
            {
                if (m_Source.isPlaying) m_Source.Stop();
                return;
            }
            if (!m_Source.isPlaying)
            {
                m_Source.time = (float)audioTime.Value;
                m_Source.Play();
            }
            else if (SoundtrackTiming.NeedsResync(m_Source.time, audioTime.Value))
            {
                m_Source.time = (float)audioTime.Value;
            }
        }

        public void StopPreview()
        {
            if (m_Source != null && m_Source.isPlaying)
            {
                m_Source.Stop();
            }
        }

        private IEnumerator Load(string path)
        {
            m_LoadingPath = path;
            AudioType type = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".wav" => AudioType.WAV,
                ".mp3" => AudioType.MPEG,
                ".ogg" => AudioType.OGGVORBIS,
                ".aif" => AudioType.AIFF,
                ".aiff" => AudioType.AIFF,
                _ => AudioType.UNKNOWN,
            };
            using (var request = UnityWebRequestMultimedia.GetAudioClip(new System.Uri(path).AbsoluteUri, type))
            {
                yield return request.SendWebRequest();
                if (m_LoadingPath != path)
                {
                    yield break; // Another soundtrack was chosen meanwhile.
                }
                m_LoadingPath = null;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogWarning($"Movie soundtrack could not be loaded: {request.error}");
                    OutputWindowScript.Error($"Soundtrack could not be loaded: {Path.GetFileName(path)}");
                    yield break;
                }
                if (m_Source.clip != null)
                {
                    Destroy(m_Source.clip);
                }
                m_Source.clip = DownloadHandlerAudioClip.GetContent(request);
                m_LoadedPath = path;
            }
        }

        /// After a flat video render: waits for the recorder to finish writing the file, then
        /// adds the soundtrack to it with FFmpeg (the video itself is not re-encoded).
        public IEnumerator AddToRenderedVideo(VideoRecorder recorder, string videoPath,
                                              double movieSeconds)
        {
            string audioPath = SoundtrackPath();
            if (audioPath == null || string.IsNullOrEmpty(videoPath))
            {
                yield break;
            }
            string ffmpeg = FfmpegPipe.GetFfmpegExe();
            if (string.IsNullOrEmpty(ffmpeg))
            {
                OutputWindowScript.Error("FFmpeg not found: the movie was saved without its soundtrack.");
                yield break;
            }

            // Wait until the recorder is done and the file has stopped growing.
            float giveUpAt = Time.realtimeSinceStartup + 30 * 60;
            long lastSize = -1;
            int stableChecks = 0;
            while (stableChecks < 3)
            {
                if (Time.realtimeSinceStartup > giveUpAt)
                {
                    OutputWindowScript.Error("The movie file was not finished: soundtrack not added.");
                    yield break;
                }
                yield return new WaitForSecondsRealtime(0.5f);
                if (recorder != null && recorder.IsSaving)
                {
                    stableChecks = 0;
                    continue;
                }
                long size = File.Exists(videoPath) ? new FileInfo(videoPath).Length : -1;
                stableChecks = size > 0 && size == lastSize ? stableChecks + 1 : 0;
                lastSize = size;
            }

            string withSound = Path.Combine(Path.GetDirectoryName(videoPath),
                Path.GetFileNameWithoutExtension(videoPath) + ".soundtrack" + Path.GetExtension(videoPath));
            var process = new System.Diagnostics.Process();
            process.StartInfo.FileName = ffmpeg;
            process.StartInfo.Arguments = SoundtrackTiming.MuxArguments(
                videoPath, audioPath, MovieManager.Instance.Model.SoundtrackStartSeconds,
                movieSeconds, withSound);
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardError = false;
            try
            {
                process.Start();
            }
            catch (System.Exception e)
            {
                Debug.LogException(e);
                OutputWindowScript.Error("Could not run FFmpeg: the movie was saved without its soundtrack.");
                yield break;
            }
            while (!process.HasExited)
            {
                yield return null;
            }
            bool ok = process.ExitCode == 0 && File.Exists(withSound);
            process.Dispose();
            if (!ok)
            {
                OutputWindowScript.Error("Adding the soundtrack failed: the movie was saved without it.");
                yield break;
            }
            File.Delete(videoPath);
            File.Move(withSound, videoPath);
            OutputWindowScript.ReportFileSaved("Soundtrack added!", videoPath,
                OutputWindowScript.InfoCardSpawnPos.Brush);
        }
    }
}
