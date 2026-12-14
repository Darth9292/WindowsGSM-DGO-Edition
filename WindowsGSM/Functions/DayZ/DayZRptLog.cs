using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.Functions.DayZ
{
    public static class DayZRptLog
    {
        public static void Follow(Process process, string directory, string serverId)
        {
            var snapshot = Snapshot(directory);
            var console = new ServerConsole(serverId);
            Task.Run(() => Read(process, directory, snapshot, console));
        }

        private static async Task Read(Process process, string directory, Dictionary<string, long> snapshot, ServerConsole console)
        {
            string current = null;
            long offset = 0;
            var pending = new StringBuilder();
            var bytes = new byte[8192];
            bool toldWaiting = false;
            DateTime noticeAt = DateTime.UtcNow.AddSeconds(15);
            console.Publish("[WindowsGSM] Waiting for the DayZ log in " + directory);
            try
            {
                while (true)
                {
                    string active = Newest(directory, snapshot);
                    if (active != null)
                    {
                        try
                        {
                            using (var stream = new FileStream(active, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                            {
                                bool changed = !string.Equals(active, current, StringComparison.OrdinalIgnoreCase) || stream.Length < offset;
                                if (changed)
                                {
                                    current = active;
                                    offset = 0;
                                    long old;
                                    if (snapshot.TryGetValue(active, out old) && stream.Length > old)
                                    {
                                        offset = old;
                                    }

                                    pending.Clear();
                                    console.Publish("[WindowsGSM] Reading " + Path.GetFileName(active));
                                }

                                stream.Position = offset;
                                int read;
                                int remaining = 1024 * 1024;
                                while (remaining > 0 && (read = stream.Read(bytes, 0, Math.Min(bytes.Length, remaining))) > 0)
                                {
                                    string chunk = Encoding.UTF8.GetString(bytes, 0, read);
                                    for (int i = 0; i < chunk.Length; i++)
                                    {
                                        if (chunk[i] == '\n')
                                        {
                                            console.Publish(pending.ToString().TrimEnd('\r').TrimStart('\uFEFF'));
                                            pending.Clear();
                                        }
                                        else
                                        {
                                            pending.Append(chunk[i]);
                                        }
                                    }

                                    offset = stream.Position;
                                    remaining -= read;
                                }
                            }
                        }
                        catch (IOException)
                        {
                        }
                        catch (UnauthorizedAccessException)
                        {
                            console.Publish("[WindowsGSM] Cannot read the DayZ log. Check the profile folder.");
                            return;
                        }
                    }

                    if (!toldWaiting && current == null && DateTime.UtcNow >= noticeAt)
                    {
                        toldWaiting = true;
                        console.Publish("[WindowsGSM] No DayZ log yet. The profile folder needs -doLogs, and -noLogs turns the log off.");
                    }

                    if (Ended(process))
                    {
                        break;
                    }

                    await Task.Delay(200);
                }

                if (pending.Length > 0)
                {
                    console.Publish(pending.ToString().TrimEnd('\r').TrimStart('\uFEFF'));
                }
            }
            catch (Exception ex)
            {
                console.Publish("[WindowsGSM] DayZ log stopped. " + ex.Message);
            }
        }

        private static Dictionary<string, long> Snapshot(string directory)
        {
            var snapshot = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in Files(directory))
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

        private static string Newest(string directory, Dictionary<string, long> snapshot)
        {
            string active = null;
            DateTime newest = DateTime.MinValue;
            foreach (string file in Files(directory))
            {
                try
                {
                    var info = new FileInfo(file);
                    long old;
                    if (snapshot.TryGetValue(file, out old) && info.Length == old)
                    {
                        continue;
                    }

                    if (active == null || info.LastWriteTimeUtc > newest)
                    {
                        active = file;
                        newest = info.LastWriteTimeUtc;
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return active;
        }

        private static IEnumerable<string> Files(string directory)
        {
            var files = new List<string>();
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return files;
            }

            try
            {
                AddMatching(files, directory);
                foreach (string child in Directory.GetDirectories(directory))
                {
                    try
                    {
                        if ((File.GetAttributes(child) & FileAttributes.ReparsePoint) == 0)
                        {
                            AddMatching(files, child);
                        }
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return files;
        }

        private static void AddMatching(List<string> files, string directory)
        {
            foreach (string file in Directory.GetFiles(directory, "*.rpt"))
            {
                if (Path.GetFileName(file).StartsWith("DayZ", StringComparison.OrdinalIgnoreCase))
                {
                    files.Add(file);
                }
            }
        }

        private static bool Ended(Process process)
        {
            try
            {
                return process == null || process.HasExited;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }
    }
}
