using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions
{
    /// <summary>
    /// Text for Help, Report an issue. The browser form gets a short copy that fits in the address.
    /// The clipboard gets a longer copy of the same logs.
    /// </summary>
    internal static class BugReport
    {
        private const string IssuePrefix = "https://github.com/Darth9292/WindowsGSM-DGO-Edition/issues/new?labels=bug&body=";
        private const int UrlLimit = 7000;
        private static readonly Regex Secret = new Regex(@"(?i)(RConPassword\s+)\S+|(\bpasswordAdmin\s*=\s*"")[^""]*|(\b(?:password|passwd)\s*[=:]\s*)\S+", RegexOptions.Compiled);

        internal sealed class Text
        {
            public string Clipboard;
            public string Url;
        }

        public static Text Create(string version, string game)
        {
            string header = Header(version, game);
            string launcher = Redact(LauncherTail(15000));
            var reports = ServerReports(15000);
            var full = new StringBuilder();
            full.Append(header);
            AppendBlock(full, "WindowsGSM log", launcher);
            AppendReports(full, reports, 15000);
            string clipboard = full.ToString();

            int launcherBudget = 2200;
            int reportBudget = 3200;
            string urlBody = Fit(header, launcher, reports, launcherBudget, reportBudget);
            while (IssuePrefix.Length + Uri.EscapeDataString(urlBody).Length > UrlLimit && (launcherBudget > 400 || reportBudget > 600))
            {
                if (reportBudget >= launcherBudget && reportBudget > 600)
                {
                    reportBudget -= 400;
                }
                else
                {
                    launcherBudget -= 300;
                }

                urlBody = Fit(header, launcher, reports, launcherBudget, reportBudget);
            }

            return new Text
            {
                Clipboard = clipboard,
                Url = IssuePrefix + Uri.EscapeDataString(urlBody)
            };
        }

        private static string Fit(string header, string launcher, List<string> reports, int launcherBudget, int reportBudget)
        {
            var text = new StringBuilder();
            text.Append(header);
            AppendBlock(text, "WindowsGSM log", End(launcher, launcherBudget));
            AppendReports(text, reports, reportBudget);
            return text.ToString();
        }

        private static string Header(string version, string game)
        {
            var text = new StringBuilder();
            text.Append("**Version** ").AppendLine(string.IsNullOrWhiteSpace(version) ? "unknown" : version);
            text.AppendLine();
            text.AppendLine("**Game**");
            text.AppendLine(string.IsNullOrWhiteSpace(game) ? string.Empty : game);
            text.AppendLine();
            text.AppendLine("**What happened**");
            text.AppendLine();
            text.AppendLine();
            text.AppendLine("**What you expected**");
            text.AppendLine();
            text.AppendLine();
            return text.ToString();
        }

        private static void AppendBlock(StringBuilder text, string title, string body)
        {
            text.Append("**").Append(title).AppendLine("**");
            text.AppendLine("```");
            text.AppendLine(string.IsNullOrWhiteSpace(body) ? "No log was found." : body.Trim());
            text.AppendLine("```");
            text.AppendLine();
        }

        private static void AppendReports(StringBuilder text, List<string> reports, int budget)
        {
            if (reports.Count == 0)
            {
                AppendBlock(text, "Server report", "No .rpt was found. Start the server once.");
                return;
            }

            int each = Math.Max(400, budget / reports.Count);
            foreach (string report in reports)
            {
                int split = report.IndexOf('\n');
                string title = split > 0 ? report.Substring(0, split) : "Server report";
                string body = split > 0 ? report.Substring(split + 1) : report;
                AppendBlock(text, title, End(body, each));
            }
        }

        private static string LauncherTail(int maxChars)
        {
            string today = ReadTail(LogFile(DateTime.Now), maxChars);
            string yesterday = ReadTail(LogFile(DateTime.Now.AddDays(-1)), maxChars);
            if (string.IsNullOrWhiteSpace(yesterday))
            {
                return today;
            }

            if (string.IsNullOrWhiteSpace(today))
            {
                return yesterday;
            }

            return End(yesterday + "\n" + today, maxChars);
        }

        private static string LogFile(DateTime day)
        {
            return ServerPath.GetLogs("L" + day.ToString("yyyyMMdd") + ".log");
        }

        private static List<string> ServerReports(int maxChars)
        {
            var found = new List<string>();
            string servers = Path.Combine(MainWindow.WGSM_PATH, ServerPath.FolderName.Servers);
            if (!Directory.Exists(servers))
            {
                return found;
            }

            var ranked = new List<KeyValuePair<DateTime, string>>();
            foreach (string dir in Directory.GetDirectories(servers))
            {
                string file = NewestRpt(dir, 0);
                if (file == null)
                {
                    continue;
                }

                string id = Path.GetFileName(dir);
                string title = "Server report " + id;
                try
                {
                    var config = new ServerConfig(id);
                    if (!string.IsNullOrWhiteSpace(config.ServerGame))
                    {
                        title = title + " " + config.ServerGame;
                    }
                }
                catch
                {
                }

                string body = ReadTail(file, maxChars);
                if (string.IsNullOrWhiteSpace(body))
                {
                    continue;
                }

                ranked.Add(new KeyValuePair<DateTime, string>(File.GetLastWriteTimeUtc(file), title + "\n" + Path.GetFileName(file) + "\n" + Redact(body)));
            }

            ranked.Sort((a, b) => b.Key.CompareTo(a.Key));
            int take = ranked.Count < 4 ? ranked.Count : 4;
            for (int i = 0; i < take; i++)
            {
                found.Add(ranked[i].Value);
            }

            return found;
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

        private static string End(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
            {
                return text;
            }

            string cut = text.Substring(text.Length - maxChars);
            int line = cut.IndexOf('\n');
            if (line >= 0 && line + 1 < cut.Length)
            {
                cut = cut.Substring(line + 1);
            }

            return cut;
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

                return match.Groups[3].Value + "[redacted]";
            });
        }
    }
}
