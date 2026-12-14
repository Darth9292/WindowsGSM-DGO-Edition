using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZCheck
    {
        public bool Problem;
        public string Text;
    }

    public static class DayZPreflight
    {
        public static List<DayZCheck> Check(string serverId, IEnumerable<string> otherGamePorts)
        {
            var results = new List<DayZCheck>();
            string root = ServerPath.GetServersServerFiles(serverId);
            string cfg = DayZConfigFile.PathFor(serverId);
            DayZConfigDocument doc = File.Exists(cfg) ? DayZConfigFile.Load(serverId) : null;
            var config = new ServerConfig(serverId);
            DayZLaunchState launch = DayZLaunchLine.Read(config.ServerParam);

            if (doc == null)
            {
                results.Add(Problem("serverDZ.cfg is missing, so the server will start on engine defaults."));
            }
            else if (!doc.Values.ContainsKey("hostname") || string.IsNullOrWhiteSpace(doc.Values["hostname"]))
            {
                results.Add(Problem("hostname is empty, so the server browser shows a blank name."));
            }

            if (doc != null && (!doc.Values.ContainsKey("passwordAdmin") || string.IsNullOrWhiteSpace(doc.Values["passwordAdmin"])))
            {
                results.Add(Note("passwordAdmin is empty. Anyone who opens the console can use admin commands."));
            }

            if (!launch.ConfigWasPresent)
            {
                results.Add(Problem("-config is missing from the launch line, so serverDZ.cfg is ignored."));
            }

            int gamePort = ParsePort(config.ServerPort);
            int queryPort = ParsePort(config.ServerQueryPort);
            if (gamePort > 0 && gamePort == queryPort)
            {
                results.Add(Problem("The game port and the query port are both " + gamePort + ". They must be different or the server will not show in the browser."));
            }

            if (doc != null && doc.Values.ContainsKey("steamQueryPort") && int.TryParse(doc.Values["steamQueryPort"], out int cfgQuery) && cfgQuery != queryPort)
            {
                results.Add(Note("steamQueryPort in serverDZ.cfg is " + cfgQuery + " but WindowsGSM queries port " + queryPort + ". The player count will be wrong until they match."));
            }

            int clientPort = 0;
            if (doc != null && doc.Values.ContainsKey("clientPort"))
            {
                int.TryParse(doc.Values["clientPort"], out clientPort);
            }

            string instanceId = doc != null && doc.Values.ContainsKey("instanceId") ? doc.Values["instanceId"] : null;
            foreach (string message in Overlaps(serverId, gamePort, queryPort, clientPort, instanceId, otherGamePorts))
            {
                results.Add(Problem(message));
            }

            if (doc != null && doc.Values.ContainsKey("verifySignatures") && doc.Values["verifySignatures"] != "2")
            {
                results.Add(Problem("verifySignatures is " + doc.Values["verifySignatures"] + ". Only 2 is valid, and anything else can refuse clients."));
            }

            string exe = Path.Combine(root, "DayZServer_x64.exe");
            if (!File.Exists(exe))
            {
                results.Add(Problem("DayZServer_x64.exe is missing from the server folder."));
            }

            string template = doc?.MissionTemplate;
            if (!string.IsNullOrWhiteSpace(template))
            {
                string mission = Path.Combine(root, "mpmissions", template);
                if (!Directory.Exists(mission))
                {
                    results.Add(Problem("Mission template \"" + template + "\" has no folder in mpmissions, so the world will not load."));
                }
            }

            CheckMods(serverId, root, results);

            if (results.Count == 0)
            {
                results.Add(Note("Nothing looks wrong. The server can still fail for reasons this check cannot see, such as a mod that needs a newer game build."));
            }

            return results;
        }

        public static List<string> Overlaps(string serverId, int gamePort, int queryPort, int clientPort, string instanceId, IEnumerable<string> otherGamePorts)
        {
            var messages = new List<string>();
            var gamePorts = new HashSet<int>();
            var queryPorts = new HashSet<int>();
            var clientPorts = new HashSet<int>();
            var instances = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (otherGamePorts != null)
            {
                foreach (string other in otherGamePorts)
                {
                    AddPort(gamePorts, other);
                }
            }

            string servers = ServerPath.Get(ServerPath.FolderName.Servers);
            if (Directory.Exists(servers))
            {
                foreach (string dir in Directory.GetDirectories(servers))
                {
                    string otherId = Path.GetFileName(dir);
                    if (string.Equals(otherId, serverId, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    AddPort(gamePorts, ReadSetting(otherId, ServerConfig.SettingName.ServerPort));
                    AddPort(queryPorts, ReadSetting(otherId, ServerConfig.SettingName.ServerQueryPort));
                    if (!File.Exists(DayZConfigFile.PathFor(otherId)))
                    {
                        continue;
                    }

                    DayZConfigDocument other = DayZConfigFile.Load(otherId);
                    if (other.Values.TryGetValue("clientPort", out string client))
                    {
                        AddPort(clientPorts, client);
                    }

                    if (other.Values.TryGetValue("instanceId", out string id) && !string.IsNullOrWhiteSpace(id))
                    {
                        instances.Add(id.Trim());
                    }
                }
            }

            if (gamePort > 0 && gamePorts.Contains(gamePort))
            {
                messages.Add("Another server on this machine already uses game port " + gamePort + ".");
            }

            if (gamePort > 0 && (UsesNextPort(gamePort, gamePorts) || gamePorts.Contains(gamePort + 1)))
            {
                messages.Add("DayZ uses the game port and the next port for players. Game port " + gamePort + " sits on another server. Leave a gap of 2 between DayZ game ports, such as 2302 and 2304.");
            }

            if (gamePort > 0 && queryPorts.Contains(gamePort))
            {
                messages.Add("Game port " + gamePort + " is already another server's query port.");
            }

            if (gamePort > 0 && clientPorts.Contains(gamePort))
            {
                messages.Add("Game port " + gamePort + " is already another server's client port.");
            }

            if (queryPort > 0 && (gamePorts.Contains(queryPort) || UsesNextPort(queryPort, gamePorts) || queryPorts.Contains(queryPort) || clientPorts.Contains(queryPort)))
            {
                messages.Add("Query port " + queryPort + " overlaps a port another server already uses.");
            }

            if (clientPort > 0 && clientPort == gamePort)
            {
                messages.Add("The client port has to be different from this server's game port.");
            }
            else if (clientPort > 0 && clientPort == queryPort)
            {
                messages.Add("The client port has to be different from this server's query port.");
            }
            else if (clientPort > 0 && (gamePorts.Contains(clientPort) || UsesNextPort(clientPort, gamePorts) || queryPorts.Contains(clientPort) || clientPorts.Contains(clientPort)))
            {
                messages.Add("Client port " + clientPort + " overlaps a port another server already uses.");
            }

            if (!string.IsNullOrWhiteSpace(instanceId) && instances.Contains(instanceId.Trim()))
            {
                messages.Add("Instance id " + instanceId.Trim() + " is already used by another DayZ server, so the two servers would share one save folder.");
            }

            return messages;
        }

        private static bool UsesNextPort(int port, HashSet<int> gamePorts)
        {
            foreach (int other in gamePorts)
            {
                if (other > 0 && port == other + 1)
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddPort(HashSet<int> ports, string raw)
        {
            if (int.TryParse((raw ?? string.Empty).Trim(), out int port) && port > 0)
            {
                ports.Add(port);
            }
        }

        private static string ReadSetting(string serverId, string settingName)
        {
            try
            {
                return ServerConfig.GetSetting(serverId, settingName);
            }
            catch
            {
                return null;
            }
        }

        private static void CheckMods(string serverId, string root, List<DayZCheck> results)
        {
            string configDir = ServerPath.GetServersConfigs(serverId);
            List<string> client = ReadNames(Path.Combine(configDir, WorkshopModStore.ClientModsFile));
            List<string> server = ReadNames(Path.Combine(configDir, WorkshopModStore.ServerModsFile));
            foreach (string folder in client)
            {
                if (server.Any(name => string.Equals(name, folder, StringComparison.OrdinalIgnoreCase)))
                {
                    results.Add(Problem(folder + " is in both the client list and the server-only list. It should be in one."));
                }
            }

            var enabled = new List<string>();
            foreach (string folder in client.Concat(server))
            {
                if (!enabled.Any(name => string.Equals(name, folder, StringComparison.OrdinalIgnoreCase)))
                {
                    enabled.Add(folder);
                }
            }

            foreach (string folder in enabled)
            {
                if (folder.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
                {
                    results.Add(Problem(folder + " is not a mod folder name."));
                    continue;
                }

                string path = Path.Combine(root, folder);
                if (!Directory.Exists(path))
                {
                    results.Add(Problem(folder + " is enabled but the folder is missing."));
                    continue;
                }

                var keyFiles = new List<string>();
                bool signed = false;
                try
                {
                    keyFiles.AddRange(Directory.EnumerateFiles(path, "*.bikey", SearchOption.AllDirectories));
                    foreach (string ignored in Directory.EnumerateFiles(path, "*.bisign", SearchOption.AllDirectories))
                    {
                        signed = true;
                        break;
                    }
                }
                catch (IOException)
                {
                    keyFiles.Clear();
                }
                catch (UnauthorizedAccessException)
                {
                    keyFiles.Clear();
                }

                if (keyFiles.Count == 0 && signed)
                {
                    if (!ManualKeys.CoversSignatures(path, Path.Combine(root, "keys")))
                    {
                        string expected = ManualKeys.ExpectedKeyLabel(path);
                        string which = string.IsNullOrEmpty(expected) ? "" : " Expected " + expected + ".";
                        results.Add(Problem(folder + " is signed but has no .bikey." + which + " Choose Add key in the mod manager and pick the .bikey."));
                    }

                    continue;
                }

                string keysDir = Path.Combine(root, "keys");
                foreach (string keyFile in keyFiles)
                {
                    string name = Path.GetFileName(keyFile);
                    if (!File.Exists(Path.Combine(keysDir, name)))
                    {
                        results.Add(Problem(folder + " key " + name + " is not in the server keys folder."));
                    }
                }
            }
        }

        private static List<string> ReadNames(string path)
        {
            var names = new List<string>();
            if (!File.Exists(path))
            {
                return names;
            }

            foreach (string line in File.ReadLines(path))
            {
                string name = line.Trim();
                if (name.Length > 0 && !name.StartsWith("//"))
                {
                    names.Add(name);
                }
            }

            return names;
        }

        private static int ParsePort(string value)
        {
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) ? port : 0;
        }

        private static DayZCheck Problem(string text)
        {
            return new DayZCheck { Problem = true, Text = text };
        }

        private static DayZCheck Note(string text)
        {
            return new DayZCheck { Problem = false, Text = text };
        }
    }
}
