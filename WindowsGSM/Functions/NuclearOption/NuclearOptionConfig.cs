using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;

namespace WindowsGSM.Functions.NuclearOption
{
    /// <summary>
    /// Reads and writes one server's DedicatedServerConfig.json.
    /// A new file is the stock dedicated-server document. Later saves change only the keys the tools set.
    /// </summary>
    static class NuclearOptionConfig
    {
        public const string WorkshopAppId = "2168680";

        public static string PathFor(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "DedicatedServerConfig.json");
        }

        public static string MissionFolder(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "missions");
        }

        public static string BanFile(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "ban_list.txt");
        }

        public static string ImmuneFile(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "error_kick_immune_list.txt");
        }

        public static string StaffFile(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "staff_list.json");
        }

        public static string LogFolder(string serverId)
        {
            return ServerPath.GetServersServerFiles(serverId, "logs");
        }

        public static JObject Load(string serverId)
        {
            string path = PathFor(serverId);
            if (!File.Exists(path))
            {
                return null;
            }

            return JObject.Parse(File.ReadAllText(path));
        }

        public static void Save(string serverId, JObject config)
        {
            string path = PathFor(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        public static string Read(JObject config, string path)
        {
            JToken token = Token(config, path);
            if (token == null || token.Type == JTokenType.Null)
            {
                return string.Empty;
            }

            return token.ToString();
        }

        public static void Write(JObject config, string path, string value, string kind)
        {
            string[] parts = path.Split('.');
            JObject parent = config;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                JObject next = parent[parts[i]] as JObject;
                if (next == null)
                {
                    next = new JObject();
                    parent[parts[i]] = next;
                }

                parent = next;
            }

            string leaf = parts[parts.Length - 1];
            if (kind == "bool")
            {
                parent[leaf] = string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
                return;
            }

            if (kind == "int")
            {
                int number;
                if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                {
                    number = 0;
                }

                parent[leaf] = number;
                return;
            }

            if (kind == "number")
            {
                double number;
                if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
                {
                    number = 0;
                }

                parent[leaf] = number;
                return;
            }

            parent[leaf] = value ?? string.Empty;
        }

        public static void WritePort(JObject config, string name, int port)
        {
            config[name] = new JObject
            {
                ["IsOverride"] = true,
                ["Value"] = port
            };
        }

        /// <summary>
        /// Adds keys the current dedicated server documents, without changing a value that is already set.
        /// </summary>
        public static void FillMissing(JObject config)
        {
            if (config["StaffListPaths"] == null)
            {
                config["StaffListPaths"] = new JArray();
            }

            if (config["IdleBypass"] == null)
            {
                config["IdleBypass"] = false;
            }

            if (config["EnableTacviewRecording"] == null)
            {
                config["EnableTacviewRecording"] = false;
            }

            if (config["TacviewExportPath"] == null)
            {
                config["TacviewExportPath"] = string.Empty;
            }

            if (config["ErrorKickImmuneListPaths"] == null)
            {
                config["ErrorKickImmuneListPaths"] = new JArray();
            }
        }

        public static void SyncRuntime(string serverId)
        {
            JObject config = Load(serverId);
            if (config == null)
            {
                return;
            }

            var meta = new ServerConfig(serverId);
            FillMissing(config);
            config["ServerName"] = string.IsNullOrWhiteSpace(meta.ServerName) ? "Nuclear Option Server" : meta.ServerName;
            int players = 16;
            int.TryParse(meta.ServerMaxPlayer, out players);
            if (players < 1)
            {
                players = 16;
            }

            config["MaxPlayers"] = players;
            WritePort(config, "Port", PortOr(meta.ServerPort, 7777));
            WritePort(config, "QueryPort", PortOr(meta.ServerQueryPort, 7778));
            Save(serverId, config);
        }

        /// <summary>
        /// Puts the gameplay keys back to the stock dedicated-server values.
        /// The server name, ports, player slots, mission folder, mission list, and ban file stay.
        /// </summary>
        public static void ResetGameplay(JObject config)
        {
            config["ModdedServer"] = false;
            config["Hidden"] = false;
            config["Password"] = string.Empty;
            config["DisableErrorKick"] = false;
            config["IdleBypass"] = false;
            config["NoPlayerStopTime"] = 30.0;
            config["PostMissionDelay"] = 30.0;
            config["EnableTacviewRecording"] = false;
            config["TacviewExportPath"] = string.Empty;
            config["RotationType"] = 0;
            config["VoteKick"] = new JObject
            {
                ["Enabled"] = true,
                ["PassRatio"] = 0.6,
                ["MinVotes"] = 3,
                ["AutoBanThreshold"] = 3,
                ["VoteDuration"] = 45.0,
                ["ResolutionDisplayTime"] = 20.0,
                ["NewVoteLockout"] = 10.0,
                ["RequesterCooldown"] = 300.0
            };
        }

        public static void AddWorkshopMission(string serverId, string workshopId)
        {
            if (string.IsNullOrWhiteSpace(workshopId))
            {
                return;
            }

            JObject config = Load(serverId);
            if (config == null)
            {
                return;
            }

            JArray rotation = config["MissionRotation"] as JArray;
            if (rotation == null)
            {
                rotation = new JArray();
                config["MissionRotation"] = rotation;
            }

            foreach (JToken item in rotation)
            {
                JObject key = item["Key"] as JObject;
                if (key != null && string.Equals((string)key["Name"], workshopId, StringComparison.Ordinal))
                {
                    return;
                }
            }

            rotation.Add(new JObject
            {
                ["Key"] = new JObject
                {
                    ["Group"] = "Workshop",
                    ["Name"] = workshopId.Trim()
                },
                ["MaxTime"] = 7200.0
            });
            Save(serverId, config);
        }

        public static void SetModded(string serverId, bool modded)
        {
            JObject config = Load(serverId);
            if (config == null)
            {
                return;
            }

            config["ModdedServer"] = modded;
            Save(serverId, config);
        }

        public static string RotationChoice(string raw)
        {
            string value = (raw ?? string.Empty).Trim();
            if (value.Equals("Sequence", StringComparison.OrdinalIgnoreCase) || value == "0")
            {
                return "0";
            }

            if (value.Equals("PureRandom", StringComparison.OrdinalIgnoreCase) || value == "1")
            {
                return "1";
            }

            if (value.Equals("RandomQueue", StringComparison.OrdinalIgnoreCase) || value == "2")
            {
                return "2";
            }

            return "0";
        }

        public static bool SameAsStock(string path, string value)
        {
            string stock = Stock(path);
            if (stock == null)
            {
                return true;
            }

            if (path == "RotationType")
            {
                return RotationChoice(value) == stock;
            }

            double left;
            double right;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out left)
                && double.TryParse(stock, NumberStyles.Float, CultureInfo.InvariantCulture, out right))
            {
                return Math.Abs(left - right) < 0.0001;
            }

            return string.Equals((value ?? string.Empty).Trim(), stock, StringComparison.OrdinalIgnoreCase);
        }

        public static string Stock(string path)
        {
            switch (path)
            {
                case "ModdedServer": return "false";
                case "Hidden": return "false";
                case "Password": return string.Empty;
                case "MaxPlayers": return "16";
                case "DisableErrorKick": return "false";
                case "IdleBypass": return "false";
                case "NoPlayerStopTime": return "30";
                case "PostMissionDelay": return "30";
                case "EnableTacviewRecording": return "false";
                case "TacviewExportPath": return string.Empty;
                case "RotationType": return "0";
                case "VoteKick.Enabled": return "true";
                case "VoteKick.PassRatio": return "0.6";
                case "VoteKick.MinVotes": return "3";
                case "VoteKick.AutoBanThreshold": return "3";
                case "VoteKick.VoteDuration": return "45";
                case "VoteKick.ResolutionDisplayTime": return "20";
                case "VoteKick.NewVoteLockout": return "10";
                case "VoteKick.RequesterCooldown": return "300";
                default: return null;
            }
        }

        public static string ReadIdFile(string path)
        {
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }

        public static int WriteIdFile(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            foreach (string raw in (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                lines.Add(line);
            }

            File.WriteAllText(path, string.Join(Environment.NewLine, lines) + (lines.Count > 0 ? Environment.NewLine : string.Empty), new UTF8Encoding(false));
            return lines.Count;
        }

        public static void EnsureListed(JObject config, string key, string fileName)
        {
            JArray paths = config[key] as JArray;
            if (paths == null)
            {
                paths = new JArray();
                config[key] = paths;
            }

            foreach (JToken token in paths)
            {
                if (string.Equals(token.ToString(), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            paths.Add(fileName);
        }

        public static List<StaffRow> LoadStaff(string serverId)
        {
            var rows = new List<StaffRow>();
            string path = StaffFile(serverId);
            if (!File.Exists(path))
            {
                return rows;
            }

            JObject doc = JObject.Parse(File.ReadAllText(path));
            JArray staff = doc["Staff"] as JArray;
            if (staff == null)
            {
                return rows;
            }

            foreach (JToken token in staff)
            {
                JObject item = token as JObject;
                if (item == null)
                {
                    continue;
                }

                rows.Add(new StaffRow
                {
                    SteamId = item["steamId"] == null ? string.Empty : item["steamId"].ToString(),
                    Permission = item["permissionLevel"] == null ? "Player" : item["permissionLevel"].ToString(),
                    Tag = item["tag"] == null ? string.Empty : item["tag"].ToString()
                });
            }

            return rows;
        }

        public static void SaveStaff(string serverId, IList<StaffRow> rows)
        {
            var staff = new JArray();
            if (rows != null)
            {
                foreach (StaffRow row in rows)
                {
                    string id = (row.SteamId ?? string.Empty).Trim();
                    if (id.Length == 0)
                    {
                        continue;
                    }

                    string permission = (row.Permission ?? string.Empty).Trim();
                    if (permission.Length == 0)
                    {
                        permission = "Player";
                    }

                    JToken level = permission;
                    int number;
                    if (int.TryParse(permission, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
                    {
                        level = number;
                    }

                    var item = new JObject
                    {
                        ["steamId"] = id,
                        ["permissionLevel"] = level
                    };
                    string tag = (row.Tag ?? string.Empty).Trim();
                    if (tag.Length > 0)
                    {
                        item["tag"] = tag;
                    }

                    staff.Add(item);
                }
            }

            var doc = new JObject { ["Staff"] = staff };
            File.WriteAllText(StaffFile(serverId), doc.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        public static string LatestLog(string serverId)
        {
            string folder = LogFolder(serverId);
            if (!Directory.Exists(folder))
            {
                return "No Nuclear Option log yet. Start the server with Embed Console on, or start it once so the log folder is written.";
            }

            string preferred = Path.Combine(folder, "windowsgsm.log");
            string path = File.Exists(preferred) ? preferred : NewestLog(folder);
            if (path == null)
            {
                return "The log folder is empty.";
            }

            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    const int max = 200000;
                    long start = stream.Length > max ? stream.Length - max : 0;
                    stream.Seek(start, SeekOrigin.Begin);
                    var buffer = new byte[stream.Length - start];
                    int count = stream.Read(buffer, 0, buffer.Length);
                    string text = Encoding.UTF8.GetString(buffer, 0, count);
                    int line = text.IndexOf('\n');
                    if (start > 0 && line >= 0 && line + 1 < text.Length)
                    {
                        text = text.Substring(line + 1);
                    }

                    return Path.GetFileName(path) + Environment.NewLine + Environment.NewLine + text.Trim();
                }
            }
            catch (Exception ex)
            {
                return "Could not read " + Path.GetFileName(path) + ". " + ex.Message;
            }
        }

        public static string NewestLogPath(string serverId)
        {
            string folder = LogFolder(serverId);
            if (!Directory.Exists(folder))
            {
                return null;
            }

            string preferred = Path.Combine(folder, "windowsgsm.log");
            return File.Exists(preferred) ? preferred : NewestLog(folder);
        }

        private static string NewestLog(string folder)
        {
            string newest = null;
            DateTime stamp = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(folder, "*.log"))
            {
                DateTime written;
                try
                {
                    written = File.GetLastWriteTimeUtc(file);
                }
                catch (IOException)
                {
                    continue;
                }

                if (newest == null || written > stamp)
                {
                    newest = file;
                    stamp = written;
                }
            }

            return newest;
        }

        private static int PortOr(string raw, int fallback)
        {
            int port;
            if (int.TryParse(raw, out port) && port > 0 && port <= 65535)
            {
                return port;
            }

            return fallback;
        }

        private static JToken Token(JObject config, string path)
        {
            JToken current = config;
            string[] parts = path.Split('.');
            for (int i = 0; i < parts.Length; i++)
            {
                if (current == null)
                {
                    return null;
                }

                current = current[parts[i]];
            }

            return current;
        }
    }

    sealed class StaffRow
    {
        public string SteamId { get; set; }
        public string Permission { get; set; }
        public string Tag { get; set; }
    }
}
