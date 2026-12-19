using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace WindowsGSM.Functions.DayZ
{
    public static class DayZCrashSummary
    {
        public static string Summarize(string serverId)
        {
            string path = NewestReport(serverId);
            if (path == null)
            {
                return "No .RPT log was found. Set -profiles to a folder such as profiles, start the server once, and look again.";
            }

            string tail = Tail(path, 96 * 1024);
            string[] lines = tail.Replace("\r", string.Empty).Split('\n');
            string hit = LastProblem(lines);
            string when = File.GetLastWriteTime(path).ToString("g");
            string name = Path.GetFileName(path);
            if (hit == null)
            {
                string last = lines.LastOrDefault(line => !string.IsNullOrWhiteSpace(line)) ?? "(empty)";
                return "The newest log is " + name + " from " + when + ", and its last lines have no clear error. Last line: " + Trim(last);
            }

            return "The newest log is " + name + " from " + when + ". The last problem it records is: " + Trim(hit);
        }

        public static string SummarizeWithTail(string serverId)
        {
            string summary = Summarize(serverId);
            string path = NewestReport(serverId);
            if (path == null)
            {
                return summary;
            }

            return summary + Environment.NewLine + Environment.NewLine + Tail(path, 12000);
        }

        private static string NewestReport(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            var config = new ServerConfig(serverId);
            var dirs = new List<string> { root };
            string profiles = DayZLaunchLine.Value(config.ServerParam, "profiles");
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                dirs.Add(Path.IsPathRooted(profiles) ? profiles : Path.Combine(root, profiles));
            }

            dirs.Add(Path.Combine(root, "profiles"));
            dirs.Add(Path.Combine(root, "profile"));
            dirs.Add(Path.Combine(root, "config"));

            string newest = null;
            DateTime newestTime = DateTime.MinValue;
            foreach (string dir in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                IEnumerable<string> files;
                try
                {
                    files = Directory.EnumerateFiles(dir, "*.RPT", dir.Equals(root, StringComparison.OrdinalIgnoreCase) ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories);
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (string file in files)
                {
                    DateTime time;
                    try
                    {
                        time = File.GetLastWriteTime(file);
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    if (time >= newestTime)
                    {
                        newestTime = time;
                        newest = file;
                    }
                }
            }

            return newest;
        }

        private static string LastProblem(string[] lines)
        {
            string[] needles =
            {
                "Can't find",
                "Cannot find",
                "Cannot load",
                "File not found",
                "Addon",
                "Unable to",
                "Undefined",
                "Bad syntax",
                "Server terminated",
                "Error:"
            };

            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                foreach (string needle in needles)
                {
                    if (line.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (line.IndexOf("Updating base class", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            break;
                        }

                        return line;
                    }
                }
            }

            return null;
        }

        private static string Tail(string path, int maxBytes)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long start = Math.Max(0, stream.Length - maxBytes);
                stream.Seek(start, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static string Trim(string line)
        {
            line = line.Trim();
            return line.Length > 400 ? line.Substring(0, 400) + "..." : line;
        }
    }
}
