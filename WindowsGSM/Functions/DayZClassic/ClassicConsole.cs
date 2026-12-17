using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace WindowsGSM.Functions.DayZClassic
{
    /// <summary>
    /// Arma 2 draws its console in its own window and does not write that text to standard output.
    /// logFile mirrors the window into server_log.txt. The report gets the lines the window never shows.
    /// </summary>
    internal static class ClassicConsole
    {
        private static readonly Regex Secret = new Regex(@"(?i)(RConPassword\s+)\S+|(passwordAdmin\s*=\s*"")[^""]*", RegexOptions.Compiled);

        public static void Follow(Process process, string profile, string serverId)
        {
            var console = new ServerConsole(serverId);
            var seen = Snapshot(profile);
            Task.Run(() => Read(process, profile, seen, console));
        }

        private static async Task Read(Process process, string profile, Dictionary<string, long> seen, ServerConsole console)
        {
            var offset = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            var pending = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
            var bytes = new byte[8192];
            bool toldWaiting = false;
            DateTime noticeAt = DateTime.UtcNow.AddSeconds(15);
            console.Publish("[WindowsGSM] Embedded console is reading the server log.");
            try
            {
                while (!Ended(process))
                {
                    List<string> files = Wanted(profile);
                    bool any = false;
                    foreach (string file in files)
                    {
                        if (ReadFile(file, seen, offset, pending, bytes, console))
                        {
                            any = true;
                        }
                    }

                    if (!toldWaiting && !any && DateTime.UtcNow >= noticeAt)
                    {
                        toldWaiting = true;
                        console.Publish("[WindowsGSM] No server log yet. It is written next to the profile as server_log.txt.");
                    }

                    await Task.Delay(200);
                }

                foreach (string file in Wanted(profile))
                {
                    ReadFile(file, seen, offset, pending, bytes, console);
                }
            }
            catch (Exception ex)
            {
                console.Publish("[WindowsGSM] Embedded console stopped. " + ex.Message);
            }
        }

        private static bool ReadFile(string file, Dictionary<string, long> seen, Dictionary<string, long> offset, Dictionary<string, StringBuilder> pending, byte[] bytes, ServerConsole console)
        {
            try
            {
                using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long start;
                    if (!offset.TryGetValue(file, out start) || stream.Length < start)
                    {
                        long old;
                        start = seen.TryGetValue(file, out old) && stream.Length >= old ? old : 0;
                        offset[file] = start;
                        pending[file] = new StringBuilder();
                        console.Publish("[WindowsGSM] Reading " + Path.GetFileName(file));
                    }

                    if (stream.Length == start)
                    {
                        return offset.ContainsKey(file);
                    }

                    StringBuilder line = pending.ContainsKey(file) ? pending[file] : new StringBuilder();
                    pending[file] = line;
                    stream.Position = start;
                    int read;
                    int remaining = 1024 * 1024;
                    while (remaining > 0 && (read = stream.Read(bytes, 0, Math.Min(bytes.Length, remaining))) > 0)
                    {
                        string chunk = Encoding.UTF8.GetString(bytes, 0, read);
                        for (int i = 0; i < chunk.Length; i++)
                        {
                            if (chunk[i] == '\n')
                            {
                                Publish(console, line.ToString());
                                line.Clear();
                            }
                            else
                            {
                                line.Append(chunk[i]);
                            }
                        }

                        start = stream.Position;
                        remaining -= read;
                    }

                    offset[file] = start;
                    return true;
                }
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                console.Publish("[WindowsGSM] Cannot read " + Path.GetFileName(file) + ".");
                return false;
            }
        }

        private static void Publish(ServerConsole console, string raw)
        {
            string line = raw.TrimEnd('\r').TrimStart('\uFEFF').Trim();
            if (line.Length == 0)
            {
                return;
            }

            if (line.IndexOf("Updating base class", StringComparison.Ordinal) >= 0)
            {
                return;
            }

            if (line.IndexOf("Unrecognized Cfg", StringComparison.Ordinal) >= 0)
            {
                return;
            }

            string shown = Secret.Replace(line, "$1$2[redacted]");
            console.Publish(shown);
            if (line.IndexOf("DGO_BUG", StringComparison.Ordinal) >= 0)
            {
                EpochBug.Remember(console.ServerId, line);
                console.Publish("[WindowsGSM] A player sent a bug report. Epoch Tools, File on GitHub, opens it.");
            }
        }

        private static Dictionary<string, long> Snapshot(string profile)
        {
            var snapshot = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Wanted(profile))
            {
                try
                {
                    snapshot[file] = new FileInfo(file).Length;
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return snapshot;
        }

        private static List<string> Wanted(string profile)
        {
            var files = new List<string>();
            if (string.IsNullOrWhiteSpace(profile) || !Directory.Exists(profile))
            {
                return files;
            }

            try
            {
                foreach (string file in Directory.GetFiles(profile))
                {
                    string name = Path.GetFileName(file);
                    if (name.EndsWith(".rpt", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("server_log.txt", StringComparison.OrdinalIgnoreCase)
                        || (name.IndexOf("log", StringComparison.OrdinalIgnoreCase) >= 0 && (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".log", StringComparison.OrdinalIgnoreCase))))
                    {
                        files.Add(file);
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            files.Sort(StringComparer.OrdinalIgnoreCase);
            return files;
        }

        private static bool Ended(Process process)
        {
            try
            {
                return process == null || process.HasExited;
            }
            catch
            {
                return true;
            }
        }
    }
}
