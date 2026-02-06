using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ShabbatMovieLauncher.Services.MovieLauncher
{
    public class RippedDVDLauncher : IMovieLauncher
    {
        // Keep references to running processes so they are not GC-collected
        private static readonly ConcurrentDictionary<int, Process> _runningProcesses = new ConcurrentDictionary<int, Process>();

        /// <summary>
        /// Launches ffmpeg to concatenate .vob files found next to the provided path
        /// and streams the result to UDP local port 1234 (udp://127.0.0.1:1234).
        /// Also launches ffplay to play from the same UDP port.
        /// - If url is a directory: uses all *.vob files in that directory (sorted by name).
        /// - If url is a file: uses all *.vob files in the file's directory (sorted by name).
        /// </summary>
        public void Launch(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                throw new ArgumentException("url must be a file or directory path", nameof(url));

            string directory;
            if (Directory.Exists(url))
            {
                directory = url;
            }
            else
            {
                throw new FileNotFoundException("The specified path does not exist", url);
            }

            // Find .vob files, filter to those that start with "VTS" and exclude those
            // whose last underscore-separated segment is exactly "0" (e.g. VTS_01_0.vob).
            // Files like VTS_01_10.vob are kept because last segment is "10".
            string[] vobFiles = Directory.GetFiles(directory, "*.vob", SearchOption.TopDirectoryOnly)
                                    .Where(p =>
                                    {
                                        var nameNoExt = Path.GetFileNameWithoutExtension(p);
                                        if (string.IsNullOrEmpty(nameNoExt))
                                            return false;

                                        // Must start with "VTS" (case-insensitive)
                                        if (!nameNoExt.StartsWith("VTS", StringComparison.OrdinalIgnoreCase))
                                            return false;

                                        // Exclude if the final underscore-separated part is exactly "0"
                                        var parts = nameNoExt.Split('_');
                                        var lastPart = parts.Length > 0 ? parts[parts.Length - 1] : string.Empty;
                                        if (string.Equals(lastPart, "0", StringComparison.Ordinal))
                                            return false;

                                        return true;
                                    })
                                    .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                                    .ToArray();


            if (vobFiles.Length == 0)
                throw new InvalidOperationException($"No .vob files found in directory '{directory}' after filtering.");

            // Create a string of vob files for ffmpeg concat demuxer like "concat:file1.vob|file2.vob|file3.vob"  
            string concatInput = string.Join("|", vobFiles.Select(f => f.Replace("\\", "/"))); // Use forward slashes for ffmpeg
            concatInput = "concat:" + concatInput;

            // Build ffmpeg arguments to concat and stream as mpegts over UDP
            string udpUrl = "udp://127.0.0.1:1234";
            string ffmpegArgs = $"-re -i \"{concatInput}\" -map 0:v:0 -map 0:a:0 -c:v libx264 -preset veryfast -c:a ac3 -f mpegts {udpUrl}";
            var psi_ffmpeg = new ProcessStartInfo
            {
                FileName = "ffmpeg.exe",
                Arguments = ffmpegArgs,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            Process.Start(psi_ffmpeg);

            string ffplayArgs = $"-fs -noborder -vf \"scale='if(gt(a,1),-1,iw*min(1,1))':'if(gt(a,1),ih*min(1,1),-1)'\" {udpUrl}";
            ProcessStartInfo psi_ffplay = new ProcessStartInfo
            {
                FileName = "ffplay.exe",
                Arguments = ffplayArgs,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            Process.Start(psi_ffplay);
        }
    }
}