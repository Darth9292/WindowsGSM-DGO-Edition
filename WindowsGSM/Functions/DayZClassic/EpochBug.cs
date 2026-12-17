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
    /// A player uses Report a bug in the scroll menu. The server writes one line in the RPT.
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
                File.WriteAllText(Path.Combine(folder, "dgo_bug_open.sqf"), OpenScript, new UTF8Encoding(false));
                EnsureBlock(Path.Combine(folder, "description.ext"), DialogMark, DialogEnd, Dialog);
                EnsureLine(Path.Combine(folder, "init.sqf"), InitMark, "[] execVM \"dgo_bug.sqf\";");
            }
            catch (Exception ex)
            {
                return "The in-game bug report could not be added to the mission. " + ex.Message;
            }

            return "Players can scroll and choose Report a bug. Epoch Tools files it on GitHub.";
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
            string title = report.Happened ?? string.Empty;
            if (title.Length > 80)
            {
                title = title.Substring(0, 80);
            }

            string game = "DayZ Epoch, in game, " + (report.Name ?? string.Empty) + " " + (report.Uid ?? string.Empty) + " at " + (report.Position ?? string.Empty);
            return BugReport.Create(version, game.Trim(), report.Happened, report.Expected, IssuePage, title);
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

        private static void EnsureBlock(string path, string start, string end, string block)
        {
            string text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            string piece = start + Environment.NewLine + block + Environment.NewLine + end + Environment.NewLine;
            int at = text.IndexOf(start, StringComparison.Ordinal);
            int to = text.IndexOf(end, StringComparison.Ordinal);
            if (at >= 0 && to > at)
            {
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

                text = text.Substring(0, at) + piece + text.Substring(to);
            }
            else
            {
                if (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal))
                {
                    text += Environment.NewLine;
                }

                text += Environment.NewLine + piece;
            }

            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private const string OpenScript = "if (isDedicated) exitWith {};\r\ncreateDialog \"DGO_BugDialog\";\r\n";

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
            "};\r\n" +
            "if (!isDedicated) then {\r\n" +
            "\t[] spawn {\r\n" +
            "\t\twhile {true} do {\r\n" +
            "\t\t\tif (!isNull player && {alive player} && {isNil {player getVariable \"DGO_BugAction\"}}) then {\r\n" +
            "\t\t\t\tplayer setVariable [\"DGO_BugAction\", player addAction [\"Report a bug\", \"dgo_bug_open.sqf\", [], -90, false, false, \"\", \"true\"]];\r\n" +
            "\t\t\t};\r\n" +
            "\t\t\tsleep 15;\r\n" +
            "\t\t};\r\n" +
            "\t};\r\n" +
            "};\r\n";

        private const string Dialog =
            "class DGO_BugText {\r\n" +
            "\ttype = 0;\r\n" +
            "\tstyle = 0;\r\n" +
            "\tfont = \"TahomaB\";\r\n" +
            "\tsizeEx = 0.03;\r\n" +
            "\tcolorBackground[] = {0,0,0,0};\r\n" +
            "\tcolorText[] = {1,1,1,1};\r\n" +
            "\ttext = \"\";\r\n" +
            "};\r\n" +
            "class DGO_BugEdit {\r\n" +
            "\ttype = 2;\r\n" +
            "\tstyle = 64;\r\n" +
            "\tfont = \"TahomaB\";\r\n" +
            "\tsizeEx = 0.03;\r\n" +
            "\tcolorBackground[] = {0,0,0,1};\r\n" +
            "\tcolorText[] = {0.95,0.95,0.95,1};\r\n" +
            "\tcolorDisabled[] = {1,1,1,0.25};\r\n" +
            "\tcolorSelection[] = {0.2,0.4,0.8,1};\r\n" +
            "\tautocomplete = \"\";\r\n" +
            "\ttext = \"\";\r\n" +
            "\tshadow = 0;\r\n" +
            "};\r\n" +
            "class DGO_BugButton {\r\n" +
            "\ttype = 1;\r\n" +
            "\tstyle = 2;\r\n" +
            "\tfont = \"TahomaB\";\r\n" +
            "\tsizeEx = 0.03;\r\n" +
            "\ttext = \"\";\r\n" +
            "\tcolorText[] = {1,1,1,1};\r\n" +
            "\tcolorDisabled[] = {1,1,1,0.25};\r\n" +
            "\tcolorBackground[] = {0.15,0.25,0.15,1};\r\n" +
            "\tcolorBackgroundDisabled[] = {0.1,0.1,0.1,1};\r\n" +
            "\tcolorBackgroundActive[] = {0.25,0.4,0.25,1};\r\n" +
            "\tcolorFocused[] = {0.25,0.4,0.25,1};\r\n" +
            "\tcolorShadow[] = {0,0,0,0};\r\n" +
            "\tcolorBorder[] = {0,0,0,1};\r\n" +
            "\tsoundEnter[] = {\"\",0.09,1};\r\n" +
            "\tsoundPush[] = {\"\",0.09,1};\r\n" +
            "\tsoundClick[] = {\"\",0.09,1};\r\n" +
            "\tsoundEscape[] = {\"\",0.09,1};\r\n" +
            "\toffsetX = 0;\r\n" +
            "\toffsetY = 0;\r\n" +
            "\toffsetPressedX = 0;\r\n" +
            "\toffsetPressedY = 0;\r\n" +
            "\tborderSize = 0;\r\n" +
            "};\r\n" +
            "class DGO_BugDialog {\r\n" +
            "\tidd = 43921;\r\n" +
            "\tmovingEnable = 0;\r\n" +
            "\tonLoad = \"uiNamespace setVariable ['DGO_BugDialog', _this select 0];\";\r\n" +
            "\tclass controls {\r\n" +
            "\t\tclass Back: DGO_BugText { x = 0.28; y = 0.28; w = 0.44; h = 0.36; colorBackground[] = {0,0,0,0.85}; };\r\n" +
            "\t\tclass Title: DGO_BugText { text = \"Report a bug\"; x = 0.30; y = 0.30; w = 0.40; h = 0.04; };\r\n" +
            "\t\tclass HappenedLabel: DGO_BugText { text = \"What happened\"; x = 0.30; y = 0.35; w = 0.40; h = 0.03; };\r\n" +
            "\t\tclass Happened: DGO_BugEdit { idc = 43922; x = 0.30; y = 0.39; w = 0.40; h = 0.04; };\r\n" +
            "\t\tclass ExpectedLabel: DGO_BugText { text = \"What you expected\"; x = 0.30; y = 0.44; w = 0.40; h = 0.03; };\r\n" +
            "\t\tclass Expected: DGO_BugEdit { idc = 43923; x = 0.30; y = 0.48; w = 0.40; h = 0.04; };\r\n" +
            "\t\tclass Send: DGO_BugButton { text = \"Send\"; action = \"call DGO_SubmitBug;\"; x = 0.30; y = 0.55; w = 0.18; h = 0.05; };\r\n" +
            "\t\tclass Cancel: DGO_BugButton { text = \"Cancel\"; action = \"closeDialog 0;\"; x = 0.50; y = 0.55; w = 0.18; h = 0.05; colorBackground[] = {0.25,0.15,0.15,1}; colorBackgroundActive[] = {0.4,0.2,0.2,1}; colorFocused[] = {0.4,0.2,0.2,1}; };\r\n" +
            "\t};\r\n" +
            "};\r\n";
    }
}
