using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.NuclearOption
{
    static class NuclearOptionPreflight
    {
        public static List<string> Check(string serverId)
        {
            var lines = new List<string>();
            string root = ServerPath.GetServersServerFiles(serverId);
            string exe = Path.Combine(root, "NuclearOptionServer.exe");
            lines.Add(File.Exists(exe) ? "Server executable is in place." : "NuclearOptionServer.exe is missing. Install or update the server.");

            JObject config = null;
            try
            {
                config = NuclearOptionConfig.Load(serverId);
            }
            catch (Exception ex)
            {
                lines.Add("DedicatedServerConfig.json could not be read. " + ex.Message);
            }

            if (config == null)
            {
                lines.Add("DedicatedServerConfig.json is missing. Open Settings and save, or start the server once, so the stock file is written.");
                return lines;
            }

            string serverName = NuclearOptionConfig.Read(config, "ServerName");
            if (string.IsNullOrWhiteSpace(serverName))
            {
                lines.Add("The server name is empty, so the server list shows a blank name.");
            }

            int game = ReadTokenPort(config, "Port");
            int query = ReadTokenPort(config, "QueryPort");
            bool gameOverride = TokenOverride(config, "Port");
            bool queryOverride = TokenOverride(config, "QueryPort");
            lines.Add(gameOverride ? "Game port override is on (" + game + ")." : "Game port override is off, so the server ignores the port and uses 7777.");
            lines.Add(queryOverride ? "Query port override is on (" + query + ")." : "Query port override is off, so the server ignores the query port and uses 7778.");
            if (game == query)
            {
                lines.Add("The game port and the query port are the same. The query port should be the game port plus 1.");
            }
            else if (query != game + 1)
            {
                lines.Add("The query port is not the game port plus 1. Players can still join, and the server browser uses the query port you set.");
            }

            lines.Add("Start opens remote commands on TCP " + (game + 2) + ". Tools, the command box, and Discord use that port on this machine.");

            int remote = game + 2;
            foreach (string other in CollidingServers(serverId, game, query, remote))
            {
                lines.Add(other);
            }

            JArray rotation = config["MissionRotation"] as JArray;
            if (rotation == null || rotation.Count == 0)
            {
                lines.Add("The mission list is empty. Add Escalation or another mission before starting.");
            }
            else
            {
                string missionFolder = NuclearOptionConfig.Read(config, "MissionDirectory");
                foreach (JToken token in rotation)
                {
                    JObject key = token["Key"] as JObject;
                    if (key == null)
                    {
                        lines.Add("A mission row has no group and name.");
                        continue;
                    }

                    string group = (string)key["Group"] ?? string.Empty;
                    string name = (string)key["Name"] ?? string.Empty;
                    if (group == "User")
                    {
                        string folder = Path.Combine(missionFolder, name, name + ".json");
                        lines.Add(File.Exists(folder)
                            ? "User mission " + name + " is in the mission folder."
                            : "User mission " + name + " was not found at " + folder + ".");
                    }

                    if (group == "Workshop" && !name.All(char.IsDigit))
                    {
                        lines.Add("Workshop mission \"" + name + "\" should be the published file id, digits only.");
                    }
                }
            }

            int slots;
            int.TryParse(NuclearOptionConfig.Read(config, "MaxPlayers"), NumberStyles.Integer, CultureInfo.InvariantCulture, out slots);
            if (slots > 16)
            {
                lines.Add("Player slots are " + slots + ". The in-game list warns that more than 16 can hurt performance.");
            }

            bool plugins = Directory.Exists(Path.Combine(root, "BepInEx", "plugins"))
                && Directory.EnumerateFiles(Path.Combine(root, "BepInEx", "plugins"), "*.dll", SearchOption.AllDirectories).Any();
            bool modded = string.Equals(NuclearOptionConfig.Read(config, "ModdedServer"), "true", StringComparison.OrdinalIgnoreCase);
            if (plugins && !modded)
            {
                lines.Add("BepInEx plugins are installed and Modded server is off. Turn it on if those plugins change gameplay.");
            }
            else if (plugins)
            {
                lines.Add("BepInEx plugins are installed and Modded server is on.");
            }
            else
            {
                lines.Add("No BepInEx gameplay plugins were found. Steam Workshop plane skins are installed by players, not by this server.");
            }

            if (NommClient.Installed(serverId).Count > 0 && !File.Exists(Path.Combine(root, "winhttp.dll")))
            {
                lines.Add("NOMM mods are recorded, and the BepInEx loader (winhttp.dll) is missing. Install the mod again from the Mod Manager.");
            }

            string ban = NuclearOptionConfig.BanFile(serverId);
            lines.Add(File.Exists(ban) ? "Ban file is in place." : "ban_list.txt will be created when you save the Bans tab.");

            JArray staffPaths = config["StaffListPaths"] as JArray;
            if (staffPaths != null && staffPaths.Count > 0 && !File.Exists(NuclearOptionConfig.StaffFile(serverId)))
            {
                lines.Add("StaffListPaths names a staff file, and staff_list.json is missing.");
            }

            return lines;
        }

        public static bool Quiet(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return true;
            }

            return line.StartsWith("Server executable is in place", StringComparison.Ordinal)
                || line.StartsWith("Game port override is on", StringComparison.Ordinal)
                || line.StartsWith("Query port override is on", StringComparison.Ordinal)
                || line.StartsWith("Start opens remote commands", StringComparison.Ordinal)
                || line.StartsWith("User mission ", StringComparison.Ordinal) && line.EndsWith(" is in the mission folder.", StringComparison.Ordinal)
                || line.StartsWith("BepInEx plugins are installed and Modded server is on", StringComparison.Ordinal)
                || line.StartsWith("No BepInEx gameplay plugins", StringComparison.Ordinal)
                || line.StartsWith("Ban file is in place", StringComparison.Ordinal);
        }

        private static int ReadTokenPort(JObject config, string name)
        {
            JObject port = config[name] as JObject;
            int value;
            if (port != null && int.TryParse(port["Value"] == null ? null : port["Value"].ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            return name == "QueryPort" ? 7778 : 7777;
        }

        private static bool TokenOverride(JObject config, string name)
        {
            JObject port = config[name] as JObject;
            return port != null && port["IsOverride"] != null && port["IsOverride"].Type == JTokenType.Boolean && (bool)port["IsOverride"];
        }

        private static List<string> CollidingServers(string serverId, int game, int query, int remote)
        {
            var lines = new List<string>();
            string root = ServerPath.Get(ServerPath.FolderName.Servers);
            if (!Directory.Exists(root))
            {
                return lines;
            }

            foreach (string directory in Directory.GetDirectories(root))
            {
                string id = Path.GetFileName(directory);
                if (id == serverId)
                {
                    continue;
                }

                ServerConfig other;
                try
                {
                    other = new ServerConfig(id);
                }
                catch
                {
                    continue;
                }

                if (other.ServerGame != NUCLEAROPTION.FullName)
                {
                    continue;
                }

                int otherGame;
                int otherQuery;
                int.TryParse(other.ServerPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out otherGame);
                int.TryParse(other.ServerQueryPort, NumberStyles.Integer, CultureInfo.InvariantCulture, out otherQuery);
                int otherRemote = otherGame + 2;
                if (game == otherGame || game == otherQuery || game == otherRemote
                    || query == otherGame || query == otherQuery || query == otherRemote
                    || remote == otherGame || remote == otherQuery || remote == otherRemote)
                {
                    lines.Add("Ports overlap server " + id + " (" + other.ServerName + "), which uses game " + otherGame + ", query " + otherQuery + ", remote " + otherRemote + ".");
                }
            }

            return lines;
        }
    }
}
