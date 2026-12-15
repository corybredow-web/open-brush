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
using System.Globalization;
using System.Text;

namespace TiltBrush.Movie
{
    /// Timing and FFmpeg arguments for a movie's soundtrack. The soundtrack runs on movie time:
    /// it starts at `startSeconds` into the movie (negative trims the start of the audio).
    /// Kept free of UnityEngine so it can be unit tested anywhere.
    public static class SoundtrackTiming
    {
        /// Drift tolerated during preview before the audio is moved back into place.
        public const double kResyncToleranceSeconds = 0.05;

        /// Where in the audio file `movieSeconds` falls, or null before the audio starts.
        public static double? AudioTimeAt(double movieSeconds, double startSeconds)
        {
            double t = movieSeconds - startSeconds;
            return t < 0 || double.IsNaN(t) ? (double?)null : t;
        }

        public static bool NeedsResync(double actualAudioSeconds, double expectedAudioSeconds,
                                       double tolerance = kResyncToleranceSeconds)
        {
            return Math.Abs(actualAudioSeconds - expectedAudioSeconds) > tolerance;
        }

        private static string Num(double v) =>
            v.ToString("0.######", CultureInfo.InvariantCulture);

        private static string Quote(string path) => "\"" + path.Replace("\"", "\\\"") + "\"";

        /// FFmpeg input options for the soundtrack, trimmed when it starts before the movie.
        public static string AudioInputArgs(string audioPath, double startSeconds)
        {
            var sb = new StringBuilder();
            if (startSeconds < 0)
            {
                sb.Append("-ss ").Append(Num(-startSeconds)).Append(' ');
            }
            sb.Append("-i ").Append(Quote(audioPath));
            return sb.ToString();
        }

        /// FFmpeg output options taking video from input 0 and the soundtrack from input 1, cut
        /// to the movie's length so a long song doesn't extend the video. A soundtrack that
        /// starts later gets real leading silence (not a stream start offset, which some
        /// players ignore, playing the audio early).
        public static string AudioOutputArgs(double movieSeconds, bool copyVideo, double startSeconds = 0)
        {
            var sb = new StringBuilder("-map 0:v:0 -map 1:a:0 ");
            if (copyVideo)
            {
                sb.Append("-c:v copy ");
            }
            if (startSeconds > 0)
            {
                sb.Append("-af adelay=").Append(Num(startSeconds * 1000)).Append(":all=1 ");
            }
            sb.Append("-c:a aac -b:a 192k -t ").Append(Num(movieSeconds));
            return sb.ToString();
        }

        /// Arguments that add the soundtrack to a finished video without re-encoding it.
        public static string MuxArguments(string videoIn, string audioIn, double startSeconds,
                                          double movieSeconds, string videoOut)
        {
            return "-y -i " + Quote(videoIn) + " " + AudioInputArgs(audioIn, startSeconds) + " " +
                AudioOutputArgs(movieSeconds, copyVideo: true, startSeconds) + " " + Quote(videoOut);
        }
    }
}
