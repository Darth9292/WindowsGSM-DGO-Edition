using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions
{
    /// <summary>
    /// Help, Report an issue. The browser form stays short. The logs go in a zip the page can attach.
    /// </summary>
    internal static class BugReport
    {
        private const int MaxLogChars = 1500000;
        private static readonly Regex Secret = new Regex(@"(?i)(RConPassword\s+)\S+|(\bpasswordAdmin\s*=\s*"")[^""]*|(""(?:Password|ModIoAccessToken|ModioToken|AdminPassword|ServerPassword)""\s*:\s*"")[^""]*|(\b(?:password|passwd|api[_-]?key|apikey|ModioToken|ModIoAccessToken|AdminPassword|ServerPassword)\s*[=:]\s*)\S+|(-(?:AdminPassword|ModioToken|ServerPassword)=)\S+", RegexOptions.Compiled);

        internal sealed class Text
        {
            public string ZipPath;
            public string Url;
        }

        public static Text Create(string version, string game)
        {
            return Create(version, game, string.Empty, string.Empty, null);
        }

        internal static Text Create(string version, string game, string happened, string expected, string issuePage, string zipName = null, string details = null)
        {
            string zipPath = WriteZip(version, game, happened, expected, zipName, details);
            var body = new StringBuilder();
            if (zipPath == null)
            {
                body.AppendLine("The log zip could not be created.");
            }
            else
            {
                body.AppendLine("The log zip is on the clipboard. Click this box and press Ctrl+V to attach " + Path.GetFileName(zipPath) + ". Passwords were removed.");
            }

            body.AppendLine();
            body.AppendLine();

            string page = string.IsNullOrWhiteSpace(issuePage) ? "https://github.com/Darth9292/WindowsGSM-DGO-Edition/issues/new" : issuePage;
            var url = new StringBuilder();
            url.Append(page);
            url.Append(page.IndexOf('?') >= 0 ? '&' : '?');
            url.Append("labels=bug");
            url.Append("&body=").Append(Uri.EscapeDataString(body.ToString()));
            return new Text
            {
                ZipPath = zipPath,
                Url = url.ToString()
            };
        }

        private static string WriteZip(string version, string game, string happened, string expected, string zipName, string details)
        {
            try
            {
                string directory = ServerPath.GetLogs();
                Directory.CreateDirectory(directory);
                bool named = !string.IsNullOrWhiteSpace(zipName);
                string path = Path.Combine(directory, named ? "WindowsGSM-bugreport-" + ZipToken(zipName) + ".zip" : "WindowsGSM-bugreport.zip");
                if (!named)
                {
                    try
                    {
                        if (File.Exists(path))
                        {
                            File.Delete(path);
                        }
                    }
                    catch
                    {
                        path = Path.Combine(directory, "WindowsGSM-bugreport-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".zip");
                    }
                }

                using (var zip = new ZipArchive(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None), ZipArchiveMode.Create))
                {
                    var readme = new StringBuilder();
                    readme.AppendLine("WindowsGSM DGO Edition bug report");
                    readme.AppendLine("Version: " + (string.IsNullOrWhiteSpace(version) ? "unknown" : version));
                    readme.AppendLine("Game: " + (string.IsNullOrWhiteSpace(game) ? string.Empty : game));
                    readme.AppendLine("Passwords were removed.");
                    if (!string.IsNullOrWhiteSpace(details))
                    {
                        readme.AppendLine(Redact(details).Trim());
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(happened))
                        {
                            readme.AppendLine("What happened: " + Redact(happened).Trim());
                        }

                        if (!string.IsNullOrWhiteSpace(expected))
                        {
                            readme.AppendLine("What you expected: " + Redact(expected).Trim());
                        }
                    }

                    AddText(zip, "report.txt", readme.ToString());

                    AddFile(zip, "logs/" + Path.GetFileName(LogFile(DateTime.Now)), LogFile(DateTime.Now));
                    AddFile(zip, "logs/" + Path.GetFileName(LogFile(DateTime.Now.AddDays(-1))), LogFile(DateTime.Now.AddDays(-1)));

                    foreach (LogFileEntry report in ServerReports())
                    {
                        AddText(zip, report.Name, report.Text);
                    }

                    foreach (LogFileEntry report in NuclearOptionReports())
                    {
                        AddText(zip, report.Name, report.Text);
                    }
                }

                return path;
            }
            catch
            {
                return null;
            }
        }

        private static string ZipToken(string key)
        {
            var text = new StringBuilder();
            foreach (char c in key)
            {
                if (char.IsLetterOrDigit(c) || c == '-')
                {
                    text.Append(c);
                }
            }

            string token = text.ToString();
            if (token.Length > 48)
            {
                token = token.Substring(0, 48);
            }

            return token.Length == 0 ? "report" : token;
        }

        private static void AddFile(ZipArchive zip, string name, string path)
        {
            string text = Redact(ReadTail(path, MaxLogChars));
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            AddText(zip, name, text);
        }

        private static void AddText(ZipArchive zip, string name, string text)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name.Replace('\\', '/'), CompressionLevel.Optimal);
            using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
            {
                writer.Write(text);
            }
        }

        private sealed class LogFileEntry
        {
            public string Name;
            public string Text;
            public string Folder;
        }

        private static List<LogFileEntry> ServerReports()
        {
            var found = new List<LogFileEntry>();
            string servers = Path.Combine(MainWindow.WGSM_PATH, ServerPath.FolderName.Servers);
            if (!Directory.Exists(servers))
            {
                return found;
            }

            var ranked = new List<KeyValuePair<DateTime, LogFileEntry>>();
            foreach (string dir in Directory.GetDirectories(servers))
            {
                string file = NewestRpt(dir, 0);
                if (file == null)
                {
                    continue;
                }

                string text = Redact(ReadTail(file, MaxLogChars));
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                string id = Path.GetFileName(dir);
                string relative = file.Substring(dir.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                ranked.Add(new KeyValuePair<DateTime, LogFileEntry>(File.GetLastWriteTimeUtc(file), new LogFileEntry
                {
                    Name = "servers/" + SafeName(id) + "/" + relative.Replace('\\', '/'),
                    Text = text,
                    Folder = Path.GetDirectoryName(file)
                }));
            }

            ranked.Sort((a, b) => b.Key.CompareTo(a.Key));
            int take = ranked.Count < 4 ? ranked.Count : 4;
            for (int i = 0; i < take; i++)
            {
                found.Add(ranked[i].Value);
                found.AddRange(ConsoleLogs(ranked[i].Value.Folder));
            }

            return found;
        }

        private static List<LogFileEntry> NuclearOptionReports()
        {
            var found = new List<LogFileEntry>();
            string servers = Path.Combine(MainWindow.WGSM_PATH, ServerPath.FolderName.Servers);
            if (!Directory.Exists(servers))
            {
                return found;
            }

            foreach (string dir in Directory.GetDirectories(servers))
            {
                string files = Path.Combine(dir, "serverfiles");
                string config = Path.Combine(files, "DedicatedServerConfig.json");
                if (!File.Exists(config))
                {
                    continue;
                }

                string id = SafeName(Path.GetFileName(dir));
                string configText = Redact(ReadTail(config, MaxLogChars));
                if (!string.IsNullOrWhiteSpace(configText))
                {
                    found.Add(new LogFileEntry
                    {
                        Name = "servers/" + id + "/serverfiles/DedicatedServerConfig.json",
                        Text = configText,
                        Folder = files
                    });
                }

                string log = Functions.NuclearOption.NuclearOptionConfig.NewestLogPath(Path.GetFileName(dir));
                if (log == null)
                {
                    continue;
                }

                string logText = Redact(ReadTail(log, MaxLogChars));
                if (string.IsNullOrWhiteSpace(logText))
                {
                    continue;
                }

                found.Add(new LogFileEntry
                {
                    Name = "servers/" + id + "/serverfiles/logs/" + Path.GetFileName(log),
                    Text = logText,
                    Folder = Path.GetDirectoryName(log)
                });
            }

            return found;
        }

        private static List<LogFileEntry> ConsoleLogs(string folder)
        {
            var found = new List<LogFileEntry>();
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                return found;
            }

            var paths = new List<string>();
            AddLog(paths, Path.Combine(folder, "server_log.txt"));
            AddLog(paths, Path.Combine(folder, "server_log-live.txt"));
            AddLog(paths, Path.Combine(folder, "server_console.log"));
            try
            {
                foreach (string sub in Directory.GetDirectories(folder))
                {
                    AddLog(paths, Path.Combine(sub, "server_log.txt"));
                    AddLog(paths, Path.Combine(sub, "server_console.log"));
                }
            }
            catch
            {
            }
            string users = Path.Combine(folder, "Users");
            if (Directory.Exists(users))
            {
                try
                {
                    foreach (string user in Directory.GetDirectories(users))
                    {
                        AddLog(paths, Path.Combine(user, "server_log.txt"));
                    }
                }
                catch
                {
                }
            }

            string battleye = Path.Combine(folder, "BattlEye");
            if (Directory.Exists(battleye))
            {
                try
                {
                    paths.AddRange(Directory.GetFiles(battleye, "*.log"));
                }
                catch
                {
                }
            }

            string servers = Path.Combine(MainWindow.WGSM_PATH, ServerPath.FolderName.Servers);
            foreach (string path in paths)
            {
                string text = Redact(ReadTail(path, MaxLogChars));
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                string name = Path.GetFileName(path);
                if (path.StartsWith(servers, StringComparison.OrdinalIgnoreCase))
                {
                    name = path.Substring(servers.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Replace('\\', '/');
                }

                found.Add(new LogFileEntry
                {
                    Name = "servers/" + name,
                    Text = text,
                    Folder = folder
                });
            }

            return found;
        }

        private static void AddLog(List<string> paths, string path)
        {
            if (File.Exists(path))
            {
                paths.Add(path);
            }
        }

        private static string SafeName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }

            return name;
        }

        private static string LogFile(DateTime day)
        {
            return ServerPath.GetLogs("L" + day.ToString("yyyyMMdd") + ".log");
        }

        private static string NewestRpt(string dir, int depth)
        {
            if (depth > 6 || Skip(dir))
            {
                return null;
            }

            string best = null;
            DateTime bestTime = DateTime.MinValue;
            try
            {
                foreach (string file in Directory.GetFiles(dir, "*.rpt"))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (best == null || written > bestTime)
                    {
                        best = file;
                        bestTime = written;
                    }
                }

                foreach (string sub in Directory.GetDirectories(dir))
                {
                    if (Skip(sub))
                    {
                        continue;
                    }

                    string nested = NewestRpt(sub, depth + 1);
                    if (nested == null)
                    {
                        continue;
                    }

                    DateTime written = File.GetLastWriteTimeUtc(nested);
                    if (best == null || written > bestTime)
                    {
                        best = nested;
                        bestTime = written;
                    }
                }
            }
            catch
            {
            }

            return best;
        }

        private static bool Skip(string dir)
        {
            try
            {
                var info = new DirectoryInfo(dir);
                if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }

            string name = Path.GetFileName(dir);
            return name.Equals("addons", StringComparison.OrdinalIgnoreCase)
                || name.Equals("expansion", StringComparison.OrdinalIgnoreCase)
                || name.Equals("mpmissions", StringComparison.OrdinalIgnoreCase)
                || name.Equals("keys", StringComparison.OrdinalIgnoreCase)
                || name.Equals("dta", StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadTail(string path, int maxChars)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long start = stream.Length > maxChars ? stream.Length - maxChars : 0;
                    stream.Seek(start, SeekOrigin.Begin);
                    var buffer = new byte[stream.Length - start];
                    int count = stream.Read(buffer, 0, buffer.Length);
                    string text = Encoding.UTF8.GetString(buffer, 0, count);
                    int line = text.IndexOf('\n');
                    if (start > 0 && line >= 0 && line + 1 < text.Length)
                    {
                        text = text.Substring(line + 1);
                    }

                    return text.Trim();
                }
            }
            catch
            {
                return null;
            }
        }

        private static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            return Secret.Replace(text, match =>
            {
                if (match.Groups[1].Success)
                {
                    return match.Groups[1].Value + "[redacted]";
                }

                if (match.Groups[2].Success)
                {
                    return match.Groups[2].Value + "[redacted]";
                }

                if (match.Groups[3].Success)
                {
                    return match.Groups[3].Value + "[redacted]";
                }

                if (match.Groups[4].Success)
                {
                    return match.Groups[4].Value + "[redacted]";
                }

                return match.Groups[5].Value + "[redacted]";
            });
        }
    }
}
