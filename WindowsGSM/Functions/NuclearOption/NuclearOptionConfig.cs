using System;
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
        /// Puts the gameplay keys back to the stock dedicated-server values.
        /// The server name, ports, player slots, mission folder, mission list, and ban file stay.
        /// </summary>
        public static void ResetGameplay(JObject config)
        {
            config["ModdedServer"] = false;
            config["Hidden"] = false;
            config["Password"] = string.Empty;
            config["DisableErrorKick"] = false;
            config["ErrorKickImmuneListPaths"] = new JArray();
            config["NoPlayerStopTime"] = 30.0;
            config["PostMissionDelay"] = 30.0;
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

        public static bool SameAsStock(string path, string value)
        {
            string stock = Stock(path);
            if (stock == null)
            {
                return true;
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
                case "NoPlayerStopTime": return "30";
                case "PostMissionDelay": return "30";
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
}
