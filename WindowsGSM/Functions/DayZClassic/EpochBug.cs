using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.DayZClassic
{
    /// <summary>
    /// A player presses Escape and chooses Report a bug. The server writes one line in the RPT.
    /// Epoch Tools opens that text in the same GitHub issue form the WindowsGSM report uses.
    /// </summary>
    internal static class EpochBug
    {
        internal const string IssuePage = "https://github.com/Darth9292/DayZ-Epoch-DGO-Edition/issues/new";

        private const string DialogMark = "// DGO_BUG_DIALOG";
        private const string DialogEnd = "// DGO_BUG_DIALOG_END";
        private const string InitMark = "// DGO_BUG_INIT";

        internal sealed class Report
        {
            public string Key;
            public string Name;
            public string Uid;
            public string Position;
            public string Happened;
            public string Expected;
            public string Payload;
            public int Waiting;
        }

        private static readonly object Gate = new object();

        internal static string Install(string serverRoot, string mission)
        {
            if (string.IsNullOrWhiteSpace(serverRoot) || string.IsNullOrWhiteSpace(mission))
            {
                return null;
            }

            string folder = Path.Combine(serverRoot, "MPMissions", mission);
            if (!File.Exists(Path.Combine(folder, "mission.sqm")))
            {
                return "In-game bug reports need the mission as a folder in MPMissions.";
            }

            try
            {
                File.WriteAllText(Path.Combine(folder, "dgo_bug.sqf"), Script, new UTF8Encoding(false));
                string open = Path.Combine(folder, "dgo_bug_open.sqf");
                if (File.Exists(open))
                {
                    File.Delete(open);
                }

                RemoveBlock(Path.Combine(folder, "description.ext"), DialogMark, DialogEnd);
                EnsureLine(Path.Combine(folder, "init.sqf"), InitMark, "[] execVM \"dgo_bug.sqf\";");
            }
            catch (Exception ex)
            {
                return "The in-game bug report could not be added to the mission. " + ex.Message;
            }

            return "Press Escape and choose Report a bug. Every report is kept until Epoch Tools files it.";
        }

        internal static void Collect(string serverId)
        {
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return;
            }

            lock (Gate)
            {
                Harvest(serverId);
            }
        }

        internal static void Remember(string serverId, string line)
        {
            if (string.IsNullOrWhiteSpace(serverId) || string.IsNullOrWhiteSpace(line))
            {
                return;
            }

            lock (Gate)
            {
                var known = InboxKeys(serverId);
                Keep(serverId, line, known);
            }
        }

        internal static List<Report> Pending(string serverId)
        {
            lock (Gate)
            {
                Harvest(serverId);
                var filed = ReadFiled(serverId);
                var waiting = new List<Report>();
                foreach (string line in ReadLines(InboxPath(serverId)))
                {
                    Report report = Parse(line);
                    if (report == null || filed.Contains(report.Key))
                    {
                        continue;
                    }

                    waiting.Add(report);
                }

                return waiting;
            }
        }

        internal static void MarkFiled(string serverId, string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }

            string path = FiledPath(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, key + Environment.NewLine, new UTF8Encoding(false));
        }

        internal static BugReport.Text ToGitHub(string version, IList<Report> reports)
        {
            var text = new StringBuilder();
            text.Append("Reports: ").AppendLine((reports == null ? 0 : reports.Count).ToString(CultureInfo.InvariantCulture));
            if (reports != null)
            {
                int number = 1;
                foreach (Report report in reports)
                {
                    text.AppendLine();
                    text.Append(number.ToString(CultureInfo.InvariantCulture)).Append(". ");
                    text.Append(string.IsNullOrWhiteSpace(report.Name) ? "A player" : report.Name.Trim());
                    if (!string.IsNullOrWhiteSpace(report.Uid))
                    {
                        text.Append(' ').Append(report.Uid.Trim());
                    }

                    if (!string.IsNullOrWhiteSpace(report.Position))
                    {
                        text.Append(" at ").Append(report.Position.Trim());
                    }

                    text.AppendLine();
                    text.AppendLine("What happened: " + (report.Happened ?? string.Empty).Trim());
                    text.AppendLine("What you expected: " + (report.Expected ?? string.Empty).Trim());
                    number++;
                }
            }

            string zipName = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            return BugReport.Create(version, "DayZ Epoch, in game", string.Empty, string.Empty, IssuePage, zipName, text.ToString());
        }

        private static Report Parse(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }

            int at = line.IndexOf("DGO_BUG\t", StringComparison.Ordinal);
            if (at < 0)
            {
                return null;
            }

            string payload = line.Substring(at).Trim().Trim('"');
            string[] parts = payload.Split('\t');
            if (parts.Length < 6 || !parts[0].Equals("DGO_BUG", StringComparison.Ordinal))
            {
                return null;
            }

            string id = parts.Length >= 7 ? parts[6].Trim() : string.Empty;
            return new Report
            {
                Key = id.Length > 0 ? id : Key(payload),
                Name = parts[1].Trim(),
                Uid = parts[2].Trim(),
                Position = parts[3].Trim(),
                Happened = parts[4].Trim(),
                Expected = parts[5].Trim(),
                Payload = string.Join("\t", parts)
            };
        }

        private static string Key(string payload)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(payload));
                var text = new StringBuilder(16);
                for (int i = 0; i < 8; i++)
                {
                    text.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return text.ToString();
            }
        }

        private static HashSet<string> ReadFiled(string serverId)
        {
            var filed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string path = FiledPath(serverId);
            if (!File.Exists(path))
            {
                return filed;
            }

            foreach (string line in File.ReadAllLines(path))
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    filed.Add(line.Trim());
                }
            }

            return filed;
        }

        private static string FiledPath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, "epoch-bug-filed.txt");
        }

        private static string InboxPath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, "epoch-bug-inbox.txt");
        }

        private static void Harvest(string serverId)
        {
            var known = InboxKeys(serverId);
            string profile = ClassicServer.Profile(serverId, DAYZEPOCH.FullName);
            if (string.IsNullOrWhiteSpace(profile) || !Directory.Exists(profile))
            {
                return;
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(profile, "*.rpt");
            }
            catch (IOException)
            {
                return;
            }

            Array.Sort(files, (a, b) => File.GetLastWriteTimeUtc(a).CompareTo(File.GetLastWriteTimeUtc(b)));
            foreach (string file in files)
            {
                foreach (string line in ReadLines(file))
                {
                    if (line.IndexOf("DGO_BUG", StringComparison.Ordinal) < 0)
                    {
                        continue;
                    }

                    Keep(serverId, line, known);
                }
            }
        }

        private static void Keep(string serverId, string line, HashSet<string> known)
        {
            Report report = Parse(line);
            if (report == null || known.Contains(report.Key))
            {
                return;
            }

            string path = InboxPath(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.AppendAllText(path, report.Payload + Environment.NewLine, new UTF8Encoding(false));
            known.Add(report.Key);
        }

        private static HashSet<string> InboxKeys(string serverId)
        {
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string line in ReadLines(InboxPath(serverId)))
            {
                Report report = Parse(line);
                if (report != null)
                {
                    known.Add(report.Key);
                }
            }

            return known;
        }

        private static List<string> ReadLines(string path)
        {
            var lines = new List<string>();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return lines;
            }

            try
            {
                using (var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length > 0)
                        {
                            lines.Add(line);
                        }
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return lines;
        }

        private static void EnsureLine(string path, string mark, string line)
        {
            string text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            if (text.IndexOf(mark, StringComparison.Ordinal) >= 0)
            {
                return;
            }

            if (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal))
            {
                text += Environment.NewLine;
            }

            text += Environment.NewLine + mark + Environment.NewLine + line + Environment.NewLine;
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static void RemoveBlock(string path, string start, string end)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string text = File.ReadAllText(path);
            int at = text.IndexOf(start, StringComparison.Ordinal);
            int to = text.IndexOf(end, StringComparison.Ordinal);
            if (at < 0 || to < at)
            {
                return;
            }

            to = to + end.Length;
            if (to < text.Length && (text[to] == '\r' || text[to] == '\n'))
            {
                if (text[to] == '\r' && to + 1 < text.Length && text[to + 1] == '\n')
                {
                    to += 2;
                }
                else
                {
                    to += 1;
                }
            }

            text = text.Substring(0, at) + text.Substring(to);
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private const string Script =
            "if (!isNil \"DGO_BugReady\") exitWith {};\r\n" +
            "DGO_BugReady = true;\r\n" +
            "DGO_BugClean = {\r\n" +
            "\tprivate [\"_text\",\"_max\",\"_out\",\"_i\",\"_code\"];\r\n" +
            "\t_text = _this select 0;\r\n" +
            "\t_max = _this select 1;\r\n" +
            "\tif (typeName _text != \"STRING\") exitWith { \"\" };\r\n" +
            "\t_out = \"\";\r\n" +
            "\tfor \"_i\" from 0 to ((count (toArray _text)) - 1) do {\r\n" +
            "\t\t_code = (toArray _text) select _i;\r\n" +
            "\t\tif (_code < 32 || _code == 34) then { _code = 32; };\r\n" +
            "\t\t_out = _out + toString [_code];\r\n" +
            "\t\tif ((count (toArray _out)) >= _max) exitWith {};\r\n" +
            "\t};\r\n" +
            "\t_out\r\n" +
            "};\r\n" +
            "DGO_SubmitBug = {\r\n" +
            "\tif (isDedicated) exitWith {};\r\n" +
            "\tdisableSerialization;\r\n" +
            "\tprivate [\"_display\",\"_happened\",\"_expected\",\"_pos\"];\r\n" +
            "\t_display = uiNamespace getVariable [\"DGO_BugDialog\", displayNull];\r\n" +
            "\tif (isNull _display) exitWith {};\r\n" +
            "\t_happened = ctrlText (_display displayCtrl 43922);\r\n" +
            "\t_expected = ctrlText (_display displayCtrl 43923);\r\n" +
            "\tcloseDialog 0;\r\n" +
            "\t_happened = [_happened, 240] call DGO_BugClean;\r\n" +
            "\t_expected = [_expected, 240] call DGO_BugClean;\r\n" +
            "\tif (_happened == \"\") exitWith { cutText [\"Write what happened first.\", \"PLAIN DOWN\"]; };\r\n" +
            "\t_pos = mapGridPosition (getPosATL player);\r\n" +
            "\tDGO_BugReport = [name player, getPlayerUID player, _pos, _happened, _expected, format [\"%1-%2-%3\", getPlayerUID player, floor (time * 1000), floor (random 1000000)]];\r\n" +
            "\tpublicVariableServer \"DGO_BugReport\";\r\n" +
            "\tcutText [\"Bug report sent. The server keeps it for GitHub.\", \"PLAIN DOWN\"];\r\n" +
            "};\r\n" +
            "if (isServer) then {\r\n" +
            "\tDGO_BugReport = [];\r\n" +
            "\t\"DGO_BugReport\" addPublicVariableEventHandler {\r\n" +
            "\t\tprivate [\"_data\",\"_id\"];\r\n" +
            "\t\t_data = _this select 1;\r\n" +
            "\t\tif (typeName _data != \"ARRAY\") exitWith {};\r\n" +
            "\t\tif ((count _data) < 5) exitWith {};\r\n" +
            "\t\t_id = if ((count _data) >= 6) then { _data select 5 } else { \"\" };\r\n" +
            "\t\tdiag_log format [\"DGO_BUG\t%1\t%2\t%3\t%4\t%5\t%6\", _data select 0, _data select 1, _data select 2, _data select 3, _data select 4, _id];\r\n" +
            "\t};\r\n" +
            "};\r\n";
    }
}
