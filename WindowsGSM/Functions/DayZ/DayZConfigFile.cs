using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZConfigDocument
    {
        public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Leftovers = new List<string>();
        public string MissionsBlock;
        public string MissionTemplate;
    }

    public static class DayZConfigFile
    {
        public static string PathFor(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "serverDZ.cfg");
        }

        public static DayZConfigDocument Load(string serverId)
        {
            var doc = new DayZConfigDocument();
            string path = PathFor(serverId);
            if (!File.Exists(path))
            {
                return doc;
            }

            string[] lines = File.ReadAllLines(path);
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DayZSetting setting in DayZSetting.All)
            {
                if (setting.Kind != DayZValueKind.LaunchText && setting.Kind != DayZValueKind.LaunchBool && setting.Kind != DayZValueKind.GamePort && setting.Kind != DayZValueKind.Mission)
                {
                    known.Add(setting.Key);
                }
            }

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.IndexOf("class Missions", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var block = new StringBuilder();
                    int depth = 0;
                    bool started = false;
                    for (int j = i; j < lines.Length; j++)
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

                        i = j;
                        if (started && depth <= 0)
                        {
                            break;
                        }
                    }

                    doc.MissionsBlock = block.ToString().TrimEnd();
                    Match template = Regex.Match(doc.MissionsBlock, "template\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                    if (template.Success)
                    {
                        doc.MissionTemplate = template.Groups[1].Value;
                    }

                    continue;
                }

                string trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("//"))
                {
                    continue;
                }

                Match assignment = Regex.Match(trimmed, @"^([A-Za-z_][A-Za-z0-9_]*)\s*(\[\])?\s*=\s*(.*?);\s*(//.*)?$");
                if (!assignment.Success)
                {
                    doc.Leftovers.Add(line);
                    continue;
                }

                string key = assignment.Groups[1].Value;
                string value = assignment.Groups[3].Value.Trim();
                if (known.Contains(key))
                {
                    doc.Values[key] = key.Equals("motd", StringComparison.OrdinalIgnoreCase) ? JoinMotd(value) : Unquote(value);
                }
                else
                {
                    doc.Leftovers.Add(line);
                }
            }

            return doc;
        }

        public static void Save(string serverId, DayZConfigDocument original, IList<DayZSetting> writtenSettings, IDictionary<string, string> values, string missionTemplate)
        {
            var text = new StringBuilder();
            text.AppendLine("// Written by WindowsGSM. Lines you did not set are left out so the server keeps its own default.");
            string group = null;
            foreach (DayZSetting setting in writtenSettings)
            {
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

            if (original.Leftovers.Count > 0)
            {
                text.AppendLine();
                text.AppendLine("// Other lines kept from the previous file");
                foreach (string line in original.Leftovers)
                {
                    text.AppendLine(line);
                }
            }

            text.AppendLine();
            if (!string.IsNullOrWhiteSpace(missionTemplate)
                && (original.MissionTemplate == null || !string.Equals(original.MissionTemplate, missionTemplate, StringComparison.Ordinal)))
            {
                text.AppendLine("class Missions");
                text.AppendLine("{");
                text.AppendLine("    class DayZ");
                text.AppendLine("    {");
                text.AppendLine("        template=\"" + Escape(missionTemplate) + "\";");
                text.AppendLine("    };");
                text.AppendLine("};");
            }
            else if (!string.IsNullOrWhiteSpace(original.MissionsBlock))
            {
                text.AppendLine(original.MissionsBlock);
            }
            else if (!string.IsNullOrWhiteSpace(missionTemplate))
            {
                text.AppendLine("class Missions");
                text.AppendLine("{");
                text.AppendLine("    class DayZ");
                text.AppendLine("    {");
                text.AppendLine("        template=\"" + Escape(missionTemplate) + "\";");
                text.AppendLine("    };");
                text.AppendLine("};");
            }

            string path = PathFor(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text.ToString());
        }

        private static string Format(DayZSetting setting, string value)
        {
            if (setting.Kind == DayZValueKind.Motd)
            {
                var parts = new List<string>();
                foreach (string line in (value ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    parts.Add("\"" + Escape(line.Trim()) + "\"");
                }

                return "motd[] = {" + string.Join(",", parts) + "};";
            }

            if (setting.Kind == DayZValueKind.BoolTF)
            {
                return setting.Key + " = " + (IsTrue(value) ? "true" : "false") + ";";
            }

            if (setting.Kind == DayZValueKind.Bool01)
            {
                return setting.Key + " = " + (IsTrue(value) ? "1" : "0") + ";";
            }

            if (setting.Kind == DayZValueKind.Number || setting.Kind == DayZValueKind.QueryPort)
            {
                return setting.Key + " = " + value.Trim() + ";";
            }

            if (setting.Kind == DayZValueKind.Choice && setting.Key != "timeStampFormat")
            {
                return setting.Key + " = " + value.Trim() + ";";
            }

            if (setting.Key == "serverTimeAcceleration" || setting.Key == "serverNightTimeAcceleration" || setting.Key == "networkObjectBatchBandwidthLimit")
            {
                if (Regex.IsMatch((value ?? string.Empty).Trim(), @"^\d+(\.\d+)?$"))
                {
                    return setting.Key + " = " + value.Trim() + ";";
                }
            }

            if (setting.Key == "serverTime" && value.Trim().Equals("SystemTime", StringComparison.OrdinalIgnoreCase))
            {
                return "serverTime = \"SystemTime\";";
            }

            return setting.Key + " = \"" + Escape(value ?? string.Empty) + "\";";
        }

        public static string ClientPortFor(string gamePort)
        {
            int port;
            if (!int.TryParse((gamePort ?? string.Empty).Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out port))
            {
                return null;
            }

            if (port < 1 || port >= 65535)
            {
                return null;
            }

            return (port + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public static void SyncRuntime(string configPath, string maxPlayers, string queryPort, string gamePort)
        {
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
            {
                return;
            }

            string original = File.ReadAllText(configPath);
            string updated = original;
            if (IsWholeNumber(maxPlayers))
            {
                updated = SetRootValue(updated, "maxPlayers", maxPlayers.Trim());
            }

            if (IsWholeNumber(queryPort))
            {
                updated = SetRootValue(updated, "steamQueryPort", queryPort.Trim());
            }

            string clientPort = ClientPortFor(gamePort);
            if (!string.IsNullOrEmpty(clientPort))
            {
                updated = SetRootValue(updated, "clientPort", clientPort);
            }

            ReplaceIfChanged(configPath, original, updated);
        }

        /// <summary>
        /// A new serverDZ.cfg always ships with instanceId 1. Give this server a free id so it does not share a save folder.
        /// </summary>
        public static void AssignInstanceId(string configPath, string serverId)
        {
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath) || !IsWholeNumber(serverId))
            {
                return;
            }

            int chosen = int.Parse(serverId.Trim(), System.Globalization.CultureInfo.InvariantCulture);
            if (chosen < 1)
            {
                return;
            }

            var used = new HashSet<int>();
            string servers = ServerPath.Get(ServerPath.FolderName.Servers);
            if (Directory.Exists(servers))
            {
                foreach (string dir in Directory.GetDirectories(servers))
                {
                    string otherId = Path.GetFileName(dir);
                    if (string.Equals(otherId, serverId, StringComparison.OrdinalIgnoreCase) || !File.Exists(PathFor(otherId)))
                    {
                        continue;
                    }

                    DayZConfigDocument other = Load(otherId);
                    if (other.Values.TryGetValue("instanceId", out string raw) && int.TryParse((raw ?? string.Empty).Trim(), out int id) && id > 0)
                    {
                        used.Add(id);
                    }
                }
            }

            while (used.Contains(chosen))
            {
                chosen++;
            }

            string original = File.ReadAllText(configPath);
            string updated = SetRootValue(original, "instanceId", chosen.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ReplaceIfChanged(configPath, original, updated);
        }

        /// <summary>
        /// The serverDZ.cfg a new server is given. hostname and maxPlayers are filled in by the caller.
        /// </summary>
        public const string StockTemplate =
            "hostname = \"{{hostname}}\";\r\n" +
            "password = \"\";\r\n" +
            "passwordAdmin = \"\";\r\n" +
            "enableWhitelist = 0;\r\n" +
            "maxPlayers = {{maxplayers}};\r\n" +
            "verifySignatures = 2;\r\n" +
            "forceSameBuild = 1;\r\n" +
            "disableVoN = 0;\r\n" +
            "vonCodecQuality = 20;\r\n" +
            "disable3rdPerson = 0;\r\n" +
            "disableCrosshair = 0;\r\n" +
            "serverTime = \"SystemTime\";\r\n" +
            "serverTimeAcceleration = 12;\r\n" +
            "serverNightTimeAcceleration = 1;\r\n" +
            "serverTimePersistent = 0;\r\n" +
            "guaranteedUpdates = 1;\r\n" +
            "loginQueueConcurrentPlayers = 5;\r\n" +
            "loginQueueMaxPlayers = 500;\r\n" +
            "instanceId = 1;\r\n" +
            "storeHouseStateDisabled = false;\r\n" +
            "storageAutoFix = 1;\r\n" +
            "\r\n" +
            "class Missions\r\n" +
            "{\r\n" +
            "    class DayZ\r\n" +
            "    {\r\n" +
            "        template=\"dayzOffline.chernarusplus\";\r\n" +
            "    };\r\n" +
            "};\r\n";

        /// <summary>
        /// Replace serverDZ.cfg with the stock file. Keeps this server's name, slot count, query port, and instance id.
        /// </summary>
        public static void WriteStock(string serverId, string hostname, string maxPlayers, string queryPort, string instanceId, string gamePort)
        {
            string path = PathFor(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string slots = IsWholeNumber(maxPlayers) ? maxPlayers.Trim() : "60";
            string text = StockTemplate
                .Replace("{{hostname}}", Escape(hostname ?? string.Empty))
                .Replace("{{maxplayers}}", slots);
            if (IsWholeNumber(queryPort))
            {
                text = SetRootValue(text, "steamQueryPort", queryPort.Trim());
            }

            if (IsWholeNumber(instanceId))
            {
                text = SetRootValue(text, "instanceId", instanceId.Trim());
            }

            string clientPort = ClientPortFor(gamePort);
            if (!string.IsNullOrEmpty(clientPort))
            {
                text = SetRootValue(text, "clientPort", clientPort);
            }

            string original = File.Exists(path) ? File.ReadAllText(path) : null;
            if (original == null)
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return;
            }

            ReplaceIfChanged(path, original, text);
        }

        public static string ReadMissionTemplate(string configPath)
        {
            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
            {
                return null;
            }

            string text = File.ReadAllText(configPath);
            int at = text.IndexOf("class Missions", StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                return null;
            }

            Match match = Regex.Match(text.Substring(at), "template\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : null;
        }

        public static void SetMissionTemplate(string configPath, string mission)
        {
            if (string.IsNullOrWhiteSpace(configPath) || string.IsNullOrWhiteSpace(mission) || !File.Exists(configPath))
            {
                return;
            }

            string original = File.ReadAllText(configPath);
            string updated = ReplaceMissionTemplate(original, mission.Trim());
            ReplaceIfChanged(configPath, original, updated);
        }

        private static void ReplaceIfChanged(string configPath, string original, string updated)
        {
            if (updated == original)
            {
                return;
            }

            string temporary = configPath + ".sync.tmp";
            File.WriteAllText(temporary, updated, new UTF8Encoding(false));
            try
            {
                File.Replace(temporary, configPath, configPath + ".bak", true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    File.Delete(temporary);
                }
            }
        }

        private static string ReplaceMissionTemplate(string text, string mission)
        {
            string quoted = Escape(mission);
            int at = text.IndexOf("class Missions", StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                if (text.Length > 0 && !text.EndsWith("\n"))
                {
                    text += Environment.NewLine;
                }

                return text
                    + "class Missions" + Environment.NewLine
                    + "{" + Environment.NewLine
                    + "    class DayZ" + Environment.NewLine
                    + "    {" + Environment.NewLine
                    + "        template=\"" + quoted + "\";" + Environment.NewLine
                    + "    };" + Environment.NewLine
                    + "};" + Environment.NewLine;
            }

            Match match = Regex.Match(text.Substring(at), "template\\s*=\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return text;
            }

            int start = at + match.Groups[1].Index;
            return text.Remove(start, match.Groups[1].Length).Insert(start, quoted);
        }

        private static bool IsWholeNumber(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && Regex.IsMatch(value.Trim(), @"^\d+$");
        }

        private static string SetRootValue(string text, string key, string value)
        {
            int depth = 0;
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '"')
                {
                    i++;
                    while (i < text.Length && text[i] != '"')
                    {
                        if (text[i] == '\\')
                        {
                            i++;
                        }

                        i++;
                    }

                    i++;
                    continue;
                }

                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }

                    continue;
                }

                if (c == '{')
                {
                    depth++;
                    i++;
                    continue;
                }

                if (c == '}')
                {
                    if (depth > 0)
                    {
                        depth--;
                    }

                    i++;
                    continue;
                }

                if (depth == 0 && IsKeyAt(text, i, key))
                {
                    int equals = text.IndexOf('=', i);
                    int semi = equals < 0 ? -1 : text.IndexOf(';', equals + 1);
                    if (equals >= 0 && semi > equals)
                    {
                        return text.Remove(equals + 1, semi - equals - 1).Insert(equals + 1, " " + value);
                    }

                    break;
                }

                i++;
            }

            if (text.Length > 0 && !text.EndsWith("\n"))
            {
                text += Environment.NewLine;
            }

            return text + key + " = " + value + ";" + Environment.NewLine;
        }

        private static bool IsKeyAt(string text, int index, string key)
        {
            if (index > 0 && (char.IsLetterOrDigit(text[index - 1]) || text[index - 1] == '_'))
            {
                return false;
            }

            if (index + key.Length > text.Length || !text.Substring(index, key.Length).Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            int after = index + key.Length;
            while (after < text.Length && char.IsWhiteSpace(text[after]))
            {
                after++;
            }

            return after < text.Length && text[after] == '=';
        }

        public static bool IsTrue(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            value = value.Trim();
            return value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryReadPorts(string directory, out int gamePort, out int queryPort)
        {
            gamePort = 0;
            queryPort = 0;
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return false;
            }

            string cfg = Path.Combine(directory, "serverDZ.cfg");
            if (File.Exists(cfg))
            {
                Match match = Regex.Match(File.ReadAllText(cfg), @"steamQueryPort\s*=\s*(\d+)");
                if (match.Success)
                {
                    int.TryParse(match.Groups[1].Value, out queryPort);
                }
            }

            string battlEye = Path.Combine(directory, "BattlEye", "BEServer_x64.cfg");
            if (File.Exists(battlEye))
            {
                foreach (string line in File.ReadAllLines(battlEye))
                {
                    string trimmed = line.Trim();
                    if (!trimmed.StartsWith("RConPort", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string[] parts = trimmed.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    int rcon;
                    if (parts.Length >= 2 && int.TryParse(parts[1], out rcon) && rcon > 4)
                    {
                        gamePort = rcon - 4;
                    }
                }
            }

            if (gamePort <= 0 && queryPort >= 27016)
            {
                gamePort = queryPort - 27016 + 2302;
            }

            if (queryPort <= 0 && gamePort > 0)
            {
                queryPort = gamePort - 2302 + 27016;
            }

            return gamePort > 0 && gamePort <= 65535 && queryPort > 0 && queryPort <= 65535;
        }

        private static string JoinMotd(string raw)
        {
            var lines = new List<string>();
            foreach (Match match in Regex.Matches(raw ?? string.Empty, "\"((?:\\\\.|[^\"\\\\])*)\""))
            {
                lines.Add(match.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\"));
            }

            return lines.Count == 0 ? string.Empty : string.Join("\n", lines);
        }

        private static string Unquote(string value)
        {
            if (value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"')
            {
                return value.Substring(1, value.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
            }

            return value;
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
