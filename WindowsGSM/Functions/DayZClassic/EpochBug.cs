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
            public int Waiting;
        }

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

            return "Press Escape and choose Report a bug. The DGO Epoch client has that button. Epoch Tools files it on GitHub.";
        }

        internal static Report Next(string serverId)
        {
            string profile = ClassicServer.Profile(serverId, DAYZEPOCH.FullName);
            var filed = ReadFiled(serverId);
            var waiting = new List<Report>();
            foreach (string line in TailLines(NewestRpt(profile)))
            {
                Report report = Parse(line);
                if (report == null || filed.Contains(report.Key))
                {
                    continue;
                }

                waiting.Add(report);
            }

            if (waiting.Count == 0)
            {
                return null;
            }

            Report next = waiting[0];
            next.Waiting = waiting.Count - 1;
            return next;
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

        internal static BugReport.Text ToGitHub(string version, Report report)
        {
            string game = "DayZ Epoch, in game, " + (report.Name ?? string.Empty) + " " + (report.Uid ?? string.Empty) + " at " + (report.Position ?? string.Empty);
            return BugReport.Create(version, game.Trim(), report.Happened, report.Expected, IssuePage);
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

            return new Report
            {
                Key = Key(payload),
                Name = parts[1].Trim(),
                Uid = parts[2].Trim(),
                Position = parts[3].Trim(),
                Happened = parts[4].Trim(),
                Expected = parts[5].Trim()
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

        private static string NewestRpt(string profile)
        {
            if (string.IsNullOrWhiteSpace(profile) || !Directory.Exists(profile))
            {
                return null;
            }

            string best = null;
            DateTime bestTime = DateTime.MinValue;
            try
            {
                foreach (string file in Directory.GetFiles(profile, "*.rpt"))
                {
                    DateTime written = File.GetLastWriteTimeUtc(file);
                    if (best == null || written > bestTime)
                    {
                        best = file;
                        bestTime = written;
                    }
                }
            }
            catch (IOException)
            {
            }

            return best;
        }

        private static IEnumerable<string> TailLines(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                yield break;
            }

            string text;
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (stream.Length > 2000000)
                    {
                        stream.Seek(-2000000, SeekOrigin.End);
                    }

                    using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        text = reader.ReadToEnd();
                    }
                }
            }
            catch (IOException)
            {
                yield break;
            }

            foreach (string line in text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                yield return line.TrimEnd('\r');
            }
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
            "\tDGO_BugReport = [name player, getPlayerUID player, _pos, _happened, _expected];\r\n" +
            "\tpublicVariableServer \"DGO_BugReport\";\r\n" +
            "\tcutText [\"Bug report sent. The server keeps it for GitHub.\", \"PLAIN DOWN\"];\r\n" +
            "};\r\n" +
            "if (isServer) then {\r\n" +
            "\tDGO_BugReport = [];\r\n" +
            "\tDGO_BugAt = [];\r\n" +
            "\t\"DGO_BugReport\" addPublicVariableEventHandler {\r\n" +
            "\t\tprivate [\"_data\",\"_uid\",\"_now\",\"_wait\",\"_kept\"];\r\n" +
            "\t\t_data = _this select 1;\r\n" +
            "\t\tif (typeName _data != \"ARRAY\") exitWith {};\r\n" +
            "\t\tif ((count _data) < 5) exitWith {};\r\n" +
            "\t\t_uid = _data select 1;\r\n" +
            "\t\t_now = time;\r\n" +
            "\t\t_wait = false;\r\n" +
            "\t\t{ if ((_x select 0) == _uid && {(_now - (_x select 1)) < 60}) then { _wait = true; }; } forEach DGO_BugAt;\r\n" +
            "\t\tif (_wait) exitWith {};\r\n" +
            "\t\t_kept = [];\r\n" +
            "\t\t{ if ((_x select 0) != _uid) then { _kept set [count _kept, _x]; }; } forEach DGO_BugAt;\r\n" +
            "\t\t_kept set [count _kept, [_uid, _now]];\r\n" +
            "\t\tDGO_BugAt = _kept;\r\n" +
            "\t\tdiag_log format [\"DGO_BUG\t%1\t%2\t%3\t%4\t%5\", _data select 0, _uid, _data select 2, _data select 3, _data select 4];\r\n" +
            "\t};\r\n" +
            "};\r\n";
    }
}
