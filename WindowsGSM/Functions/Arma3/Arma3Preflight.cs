using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.Functions.Arma3
{
    public static class Arma3Preflight
    {
        public static List<DayZCheck> Check(string serverId, IEnumerable<string> otherGamePorts)
        {
            var checks = new List<DayZCheck>();
            var config = new ServerConfig(serverId);
            string root = ServerPath.GetServersServerFiles(serverId);
            string exe = Path.Combine(root, "arma3server_x64.exe");
            if (!File.Exists(exe))
            {
                checks.Add(Problem("arma3server_x64.exe is not in the server folder."));
            }

            string cfg = Arma3ConfigFile.ConfigPath(serverId);
            if (!File.Exists(cfg))
            {
                checks.Add(Problem("server.cfg has not been written yet."));
                return checks;
            }

            Arma3Document doc = Arma3ConfigFile.Load(serverId);
            string param = config.ServerParam ?? string.Empty;
            if (param.IndexOf("-config", StringComparison.OrdinalIgnoreCase) < 0)
            {
                checks.Add(Problem("The launch line has no -config, so the server ignores server.cfg."));
            }

            if (!doc.Values.ContainsKey("hostname") || string.IsNullOrWhiteSpace(doc.Values["hostname"]))
            {
                checks.Add(Problem("The server name is empty."));
            }

            string admin;
            doc.Values.TryGetValue("passwordAdmin", out admin);
            if (string.IsNullOrWhiteSpace(admin) || admin == "AdminPassword")
            {
                checks.Add(Note("The admin password is still empty or the sample placeholder. #login will not be useful until it is set."));
            }

            string signatures;
            if (!doc.Values.TryGetValue("verifySignatures", out signatures) || signatures.Trim() != "2")
            {
                checks.Add(Problem("verifySignatures is not 2, so unsigned mods can join."));
            }

            string battleye;
            if (doc.Values.TryGetValue("BattlEye", out battleye) && battleye.Trim() == "0")
            {
                checks.Add(Problem("BattlEye is off."));
            }

            int gamePort = Parse(config.ServerPort);
            int queryPort = Parse(config.ServerQueryPort);
            if (gamePort > 0 && queryPort != gamePort + 1)
            {
                checks.Add(Problem("The Steam query port is " + queryPort + ". Arma 3 answers on the game port plus one, which is " + (gamePort + 1) + "."));
            }

            if (otherGamePorts != null && gamePort > 0)
            {
                var used = new HashSet<int>();
                foreach (string other in otherGamePorts)
                {
                    int port = Parse(other);
                    if (port > 0)
                    {
                        used.Add(port);
                    }
                }

                for (int offset = 0; offset <= 5; offset++)
                {
                    if (used.Contains(gamePort + offset))
                    {
                        checks.Add(Problem("Port " + (gamePort + offset) + " is already used by another server. Arma 3 needs the game port and the next five ports."));
                        break;
                    }
                }
            }

            string mission = string.IsNullOrWhiteSpace(doc.MissionTemplate) ? config.ServerMap : doc.MissionTemplate;
            if (string.IsNullOrWhiteSpace(mission))
            {
                checks.Add(Problem("No mission is selected."));
            }
            else
            {
                string pbo = Path.Combine(root, "mpmissions", mission + ".pbo");
                if (!File.Exists(pbo))
                {
                    checks.Add(Note("mpmissions\\" + mission + ".pbo is not there yet. A mod mission appears after that mod is installed. A stock mission name that is wrong keeps the server in the lobby."));
                }
            }

            if (Arma3ConfigFile.CountTemplates(serverId) > 1)
            {
                checks.Add(Note("server.cfg has more than one mission. The Map box is not copied over that rotation."));
            }

            string modsFile = ServerPath.GetServersConfigs(serverId, WorkshopModStore.ClientModsFile);
            if (File.Exists(modsFile))
            {
                foreach (string line in File.ReadAllLines(modsFile))
                {
                    string folder = line.Trim().TrimStart('@');
                    if (folder.Length == 0)
                    {
                        continue;
                    }

                    if (!Directory.Exists(Path.Combine(root, "@" + folder)))
                    {
                        checks.Add(Problem("Mod folder @" + folder + " is on the launch list and is not in the server folder."));
                    }
                }
            }

            int rconPort;
            string rconPassword;
            if (!Arma3Rcon.TryRead(serverId, out rconPort, out rconPassword))
            {
                checks.Add(Note("BattlEye RCon is written the next time the server starts."));
            }
            else if (gamePort > 0 && rconPort >= gamePort && rconPort <= gamePort + 4)
            {
                checks.Add(Problem("RCon port " + rconPort + " sits on the game ports. Arma 3 refuses RCon inside game port through game port plus 4."));
            }

            if (checks.Count == 0)
            {
                checks.Add(Note("Nothing is blocking a start."));
            }

            return checks;
        }

        private static DayZCheck Problem(string text)
        {
            return new DayZCheck { Problem = true, Text = text };
        }

        private static DayZCheck Note(string text)
        {
            return new DayZCheck { Problem = false, Text = text };
        }

        private static int Parse(string value)
        {
            int port;
            return int.TryParse((value ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) ? port : 0;
        }
    }
}
