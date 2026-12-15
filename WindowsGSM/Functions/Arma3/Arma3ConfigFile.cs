using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.Arma3
{
    public sealed class Arma3Document
    {
        public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Network = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Leftovers = new List<string>();
        public List<string> NetworkLeftovers = new List<string>();
        public string MissionTemplate;
        public string Difficulty;
        public string MissionsBlock;
    }

    public static class Arma3ConfigFile
    {
        public const string StockMission = "MP_COOP_m01.Altis";

        public static string ConfigPath(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "server.cfg");
        }

        public static string BasicPath(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "basic.cfg");
        }

        public static Arma3Document Load(string serverId)
        {
            var doc = new Arma3Document();
            LoadCfg(ConfigPath(serverId), doc.Values, doc.Leftovers, doc);
            LoadBasic(BasicPath(serverId), doc);
            return doc;
        }

        public static void WriteStock(string serverId, string hostname, string maxPlayers, string mission, string difficulty, string adminPassword)
        {
            string name = string.IsNullOrWhiteSpace(hostname) ? "Arma 3 Server" : hostname.Replace("\"", string.Empty);
            string slots = string.IsNullOrWhiteSpace(maxPlayers) ? "40" : maxPlayers.Trim();
            string template = string.IsNullOrWhiteSpace(mission) ? StockMission : mission.Trim();
            string level = string.IsNullOrWhiteSpace(difficulty) ? "Regular" : difficulty.Trim();
            var text = new StringBuilder();
            text.AppendLine("// Official Arma 3 dedicated server example, with the name, slots, mission, and admin password filled in.");
            text.AppendLine("// Lines you remove here are left out of the file, and the server keeps its own default.");
            text.AppendLine();
            text.AppendLine("hostname = \"" + name + "\";");
            text.AppendLine("passwordAdmin = \"" + (adminPassword ?? string.Empty).Replace("\"", string.Empty) + "\";");
            text.AppendLine("maxPlayers = " + slots + ";");
            text.AppendLine("persistent = 1;");
            text.AppendLine();
            text.AppendLine("disableVoN = 0;");
            text.AppendLine("vonCodecQuality = 10;");
            text.AppendLine();
            text.AppendLine("voteMissionPlayers = 1;");
            text.AppendLine("voteThreshold = 0.33;");
            text.AppendLine("allowedVoteCmds[] =");
            text.AppendLine("{");
            text.AppendLine("\t{ \"admin\", false, false },");
            text.AppendLine("\t{ \"kick\", false, true, 0.51 },");
            text.AppendLine("\t{ \"missions\", false, false },");
            text.AppendLine("\t{ \"mission\", false, false },");
            text.AppendLine("\t{ \"restart\", false, false },");
            text.AppendLine("\t{ \"reassign\", false, false }");
            text.AppendLine("};");
            text.AppendLine();
            text.AppendLine("motd[] =");
            text.AppendLine("{");
            text.AppendLine("\t\"Welcome to " + name.Replace("\\", "\\\\") + "\"");
            text.AppendLine("};");
            text.AppendLine("motdInterval = 5;");
            text.AppendLine();
            text.AppendLine("class Missions");
            text.AppendLine("{");
            text.AppendLine("\tclass Mission1");
            text.AppendLine("\t{");
            text.AppendLine("\t\ttemplate = \"" + template.Replace("\"", string.Empty) + "\";");
            text.AppendLine("\t\tdifficulty = \"" + level.Replace("\"", string.Empty) + "\";");
            text.AppendLine("\t};");
            text.AppendLine("};");
            text.AppendLine();
            text.AppendLine("timeStampFormat = \"short\";");
            text.AppendLine("logFile = \"server_console.log\";");
            text.AppendLine();
            text.AppendLine("BattlEye = 1;");
            text.AppendLine("verifySignatures = 2;");
            text.AppendLine("kickDuplicate = 1;");
            text.AppendLine("allowedFilePatching = 1;");
            text.AppendLine();
            text.AppendLine("allowedLoadFileExtensions[] = { \"hpp\", \"sqs\", \"sqf\", \"fsm\", \"cpp\", \"paa\", \"txt\", \"xml\", \"inc\", \"ext\", \"sqm\", \"ods\", \"fxy\", \"lip\", \"csv\", \"kb\", \"bik\", \"bikb\", \"html\", \"htm\", \"biedi\" };");
            text.AppendLine("allowedPreprocessFileExtensions[] = { \"hpp\", \"sqs\", \"sqf\", \"fsm\", \"cpp\", \"paa\", \"txt\", \"xml\", \"inc\", \"ext\", \"sqm\", \"ods\", \"fxy\", \"lip\", \"csv\", \"kb\", \"bik\", \"bikb\", \"html\", \"htm\", \"biedi\" };");
            text.AppendLine("allowedHTMLLoadExtensions[] = { \"htm\", \"html\", \"php\", \"xml\", \"txt\" };");
            text.AppendLine();
            text.AppendLine("onUserConnected = \"\";");
            text.AppendLine("onUserDisconnected = \"\";");
            text.AppendLine("doubleIdDetected = \"\";");
            text.AppendLine("onUnsignedData = \"kick (_this select 0)\";");
            text.AppendLine("onHackedData = \"kick (_this select 0)\";");
            text.AppendLine();
            text.AppendLine("headlessClients[] = { \"127.0.0.1\" };");
            text.AppendLine("localClient[] = { \"127.0.0.1\" };");
            File.WriteAllText(ConfigPath(serverId), text.ToString(), new UTF8Encoding(false));
            WriteBasicSample(serverId);
            DedicatedAdminFile(serverId, adminPassword);
        }

        public static void Save(string serverId, Arma3Document original, IDictionary<string, string> values, IDictionary<string, string> network, string mission, string difficulty)
        {
            var text = new StringBuilder();
            text.AppendLine("// Written by WindowsGSM. Lines you did not set are left out so the server keeps its own default.");
            string group = null;
            foreach (Arma3Setting setting in Arma3Setting.All)
            {
                if (setting.Kind == Arma3ValueKind.GamePort || setting.Kind == Arma3ValueKind.Network || setting.Kind == Arma3ValueKind.Mission)
                {
                    continue;
                }

                if (setting.Key == "difficulty")
                {
                    continue;
                }

                if (!values.ContainsKey(setting.Key))
                {
                    continue;
                }

                if (group != setting.Group)
                {
                    group = setting.Group;
                    text.AppendLine();
                    text.AppendLine("// " + group);
                }

                text.AppendLine("// " + setting.Description);
                text.AppendLine(Format(setting, values[setting.Key]));
            }

            text.AppendLine();
            if (original != null && !string.IsNullOrWhiteSpace(original.MissionsBlock) && Regex.Matches(original.MissionsBlock, "template\\s*=", RegexOptions.IgnoreCase).Count > 1)
            {
                text.AppendLine(original.MissionsBlock.TrimEnd());
            }
            else
            {
                text.AppendLine("class Missions");
                text.AppendLine("{");
                text.AppendLine("\tclass Mission1");
                text.AppendLine("\t{");
                text.AppendLine("\t\ttemplate = \"" + (mission ?? StockMission).Replace("\"", string.Empty) + "\";");
                text.AppendLine("\t\tdifficulty = \"" + (string.IsNullOrWhiteSpace(difficulty) ? "Regular" : difficulty).Replace("\"", string.Empty) + "\";");
                text.AppendLine("\t};");
                text.AppendLine("};");
            }

            if (original != null && original.Leftovers.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("// Other lines kept from the previous file");
                foreach (string line in original.Leftovers)
                {
                    text.AppendLine(line);
                }
            }

            File.WriteAllText(ConfigPath(serverId), text.ToString(), new UTF8Encoding(false));
            SaveBasic(serverId, original, network);
        }

        public static int CountTemplates(string serverId)
        {
            string path = ConfigPath(serverId);
            if (!File.Exists(path))
            {
                return 0;
            }

            return Regex.Matches(File.ReadAllText(path), "template\\s*=", RegexOptions.IgnoreCase).Count;
        }

        public static void SyncIdentity(string serverId, string hostname, string maxPlayers, string mission)
        {
            string path = ConfigPath(serverId);
            if (!File.Exists(path))
            {
                string admin = ReadAdmin(serverId);
                if (string.IsNullOrWhiteSpace(admin))
                {
                    admin = GameServer.Dedicated.Token(12);
                }

                WriteStock(serverId, hostname, maxPlayers, mission, "Regular", admin);
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            ReplaceAssignment(lines, "hostname", "\"" + (hostname ?? "Arma 3 Server").Replace("\"", string.Empty) + "\"");
            if (!string.IsNullOrWhiteSpace(maxPlayers))
            {
                ReplaceAssignment(lines, "maxPlayers", maxPlayers.Trim());
            }

            if (!string.IsNullOrWhiteSpace(mission) && CountTemplates(serverId) <= 1)
            {
                ReplaceAssignment(lines, "template", "\"" + mission.Trim().Replace("\"", string.Empty) + "\"");
            }

            File.WriteAllLines(path, lines);
        }

        private static void LoadCfg(string path, Dictionary<string, string> values, List<string> leftovers, Arma3Document doc)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string[] lines = File.ReadAllLines(path);
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Arma3Setting setting in Arma3Setting.All)
            {
                if (setting.Kind != Arma3ValueKind.GamePort && setting.Kind != Arma3ValueKind.Network && setting.Kind != Arma3ValueKind.Mission)
                {
                    known.Add(setting.Key);
                }
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string trimmed = line.Trim();
                if (trimmed.StartsWith("class Missions", StringComparison.OrdinalIgnoreCase))
                {
                    string block = TakeBlock(lines, ref i);
                    doc.MissionsBlock = block;
                    Match template = Regex.Match(block, "template\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                    Match difficulty = Regex.Match(block, "difficulty\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                    if (template.Success && string.IsNullOrEmpty(doc.MissionTemplate))
                    {
                        doc.MissionTemplate = template.Groups[1].Value;
                    }

                    if (difficulty.Success && string.IsNullOrEmpty(doc.Difficulty))
                    {
                        doc.Difficulty = difficulty.Groups[1].Value;
                    }

                    continue;
                }

                if (Regex.IsMatch(trimmed, @"^[A-Za-z_][A-Za-z0-9_]*\s*\[\]"))
                {
                    string block = TakeStatement(lines, ref i);
                    Match key = Regex.Match(trimmed, @"^([A-Za-z_][A-Za-z0-9_]*)");
                    if (key.Success && key.Groups[1].Value.Equals("motd", StringComparison.OrdinalIgnoreCase))
                    {
                        values["motd"] = JoinQuoted(block);
                    }
                    else
                    {
                        leftovers.Add(block.TrimEnd());
                    }

                    continue;
                }

                if (trimmed.Length == 0 || trimmed.StartsWith("//"))
                {
                    continue;
                }

                Match assignment = Regex.Match(trimmed, @"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?);\s*(//.*)?$");
                if (!assignment.Success)
                {
                    leftovers.Add(line);
                    continue;
                }

                string name = assignment.Groups[1].Value;
                string value = Unquote(assignment.Groups[2].Value.Trim());
                if (known.Contains(name))
                {
                    values[name] = value;
                }
                else
                {
                    leftovers.Add(line);
                }
            }
        }

        private static void LoadBasic(string path, Arma3Document doc)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Arma3Setting setting in Arma3Setting.All)
            {
                if (setting.Kind == Arma3ValueKind.Network)
                {
                    known.Add(setting.Key);
                }
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string trimmed = raw.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//"))
                {
                    continue;
                }

                Match assignment = Regex.Match(trimmed, @"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*?);?\s*(//.*)?$");
                if (!assignment.Success)
                {
                    doc.NetworkLeftovers.Add(raw);
                    continue;
                }

                string name = assignment.Groups[1].Value;
                if (known.Contains(name))
                {
                    doc.Network[name] = Unquote(assignment.Groups[2].Value.Trim());
                }
                else
                {
                    doc.NetworkLeftovers.Add(raw);
                }
            }
        }

        private static void SaveBasic(string serverId, Arma3Document original, IDictionary<string, string> network)
        {
            var text = new StringBuilder();
            text.AppendLine("// basic.cfg. Empty values are left out so the server keeps its own default.");
            foreach (Arma3Setting setting in Arma3Setting.All)
            {
                if (setting.Kind != Arma3ValueKind.Network || !network.ContainsKey(setting.Key))
                {
                    continue;
                }

                text.AppendLine(setting.Key + "=" + network[setting.Key] + ";");
            }

            if (original != null)
            {
                foreach (string line in original.NetworkLeftovers)
                {
                    text.AppendLine(line);
                }
            }

            File.WriteAllText(BasicPath(serverId), text.ToString(), new UTF8Encoding(false));
        }

        public static void WriteBasicSample(string serverId)
        {
            if (File.Exists(BasicPath(serverId)))
            {
                return;
            }

            var text = new StringBuilder();
            text.AppendLine("// Official Arma 3 basic.cfg example.");
            text.AppendLine("MinBandwidth=800000;");
            text.AppendLine("MaxBandwidth=25000000;");
            text.AppendLine("MaxMsgSend=384;");
            text.AppendLine("MaxSizeGuaranteed=512;");
            text.AppendLine("MaxSizeNonguaranteed=256;");
            text.AppendLine("MinErrorToSend=0.003;");
            text.AppendLine("MaxCustomFileSize=100000;");
            File.WriteAllText(BasicPath(serverId), text.ToString(), new UTF8Encoding(false));
        }

        private static string Format(Arma3Setting setting, string value)
        {
            if (setting.Kind == Arma3ValueKind.Motd)
            {
                var lines = new StringBuilder();
                lines.AppendLine("motd[] =");
                lines.AppendLine("{");
                string[] rows = (value ?? string.Empty).Replace("\r", string.Empty).Split('\n');
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].Trim().Length == 0)
                    {
                        continue;
                    }

                    lines.AppendLine("\t\"" + rows[i].Replace("\\", "\\\\").Replace("\"", string.Empty) + "\"" + (i == rows.Length - 1 ? string.Empty : ","));
                }

                lines.Append("};");
                return lines.ToString();
            }

            if (setting.Kind == Arma3ValueKind.BoolTF)
            {
                bool on = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                return setting.Key + " = " + (on ? "true" : "false") + ";";
            }

            if (setting.Quoted || setting.Kind == Arma3ValueKind.Text || setting.Kind == Arma3ValueKind.Choice && setting.Quoted)
            {
                return setting.Key + " = \"" + (value ?? string.Empty).Replace("\"", string.Empty) + "\";";
            }

            return setting.Key + " = " + (value ?? string.Empty).Trim() + ";";
        }

        private static void ReplaceAssignment(List<string> lines, string key, string rawValue)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (Regex.IsMatch(lines[i], "^\\s*" + Regex.Escape(key) + "\\s*=", RegexOptions.IgnoreCase))
                {
                    string indent = Regex.Match(lines[i], "^\\s*").Value;
                    lines[i] = indent + key + " = " + rawValue + ";";
                    return;
                }
            }
        }

        private static string TakeBlock(string[] lines, ref int index)
        {
            var block = new StringBuilder();
            int depth = 0;
            bool started = false;
            for (int j = index; j < lines.Length; j++)
            {
                block.AppendLine(lines[j]);
                foreach (char c in lines[j])
                {
                    if (c == '{')
                    {
                        depth++;
                        started = true;
                    }
                    else if (c == '}')
                    {
                        depth--;
                    }
                }

                index = j;
                if (started && depth <= 0)
                {
                    break;
                }
            }

            return block.ToString();
        }

        private static string TakeStatement(string[] lines, ref int index)
        {
            var block = new StringBuilder();
            int depth = 0;
            bool started = false;
            for (int j = index; j < lines.Length; j++)
            {
                block.AppendLine(lines[j]);
                foreach (char c in lines[j])
                {
                    if (c == '{')
                    {
                        depth++;
                        started = true;
                    }
                    else if (c == '}')
                    {
                        depth--;
                    }
                }

                index = j;
                if (lines[j].Contains(";") && (!started || depth <= 0))
                {
                    break;
                }
            }

            return block.ToString();
        }

        private static string JoinQuoted(string block)
        {
            var rows = new List<string>();
            foreach (Match match in Regex.Matches(block, "\"([^\"]*)\""))
            {
                rows.Add(match.Groups[1].Value);
            }

            return string.Join(Environment.NewLine, rows);
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2);
            }

            return value;
        }

        private static void DedicatedAdminFile(string serverId, string adminPassword)
        {
            string path = ServerPath.GetServersConfigs(serverId, "arma3-admin.txt");
            if (string.IsNullOrWhiteSpace(GameServer.Dedicated.ReadSecret(path)))
            {
                GameServer.Dedicated.WriteSecret(path, adminPassword ?? string.Empty);
            }
        }

        public static string ReadAdmin(string serverId)
        {
            return GameServer.Dedicated.ReadSecret(ServerPath.GetServersConfigs(serverId, "arma3-admin.txt"));
        }
    }
}
