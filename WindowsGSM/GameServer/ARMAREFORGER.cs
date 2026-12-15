using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Arma Reforger dedicated server (Steam app 1874900). Anonymous install.
    /// A new server.json is the stock Conflict Everon scenario, with this server's name, slots, and ports.
    /// </summary>
    class ARMAREFORGER
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Arma Reforger Dedicated Server";
        public string StartPath = "ArmaReforgerServer.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 1;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "2001";
        public string QueryPort = "17777";
        public string Defaultmap = "{ECC61978EDCC2B5A}Missions/23_Campaign.conf";
        public string Maxplayers = "32";
        public string Additional = "-maxFPS 30";
        public string AppId = "1874900";

        public ARMAREFORGER(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            EnsureConfig(true);
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = StartPath + " not found (" + exe + ")";
                return null;
            }

            string config = EnsureConfig(false);
            int port = Dedicated.Number(_serverData.ServerPort, 2001);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 17777);
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            var args = new StringBuilder();
            args.Append("-config ").Append(Dedicated.Quote(config));
            args.Append(" -profile ").Append(Dedicated.Quote(Path.Combine(root, "Saved")));
            args.Append(" -bindPort ").Append(port.ToString());
            args.Append(" -a2sPort ").Append(query.ToString());
            args.Append(" -maxFPS 30");
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ", RCon " + RconPort(port) + ". The admin password is in configs\\arma-admin.txt. The Map box is the scenario id. Mods are added in Configs\\server.json.";
            try
            {
                return Dedicated.Launch(_serverData.ServerID, exe, args.ToString(), root, false, false);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        public Task Stop(Process process)
        {
            return Dedicated.Stop(process, false, 8000);
        }

        public async Task<Process> Install()
        {
            var steam = new Installer.SteamCMD();
            Process process = await steam.Install(_serverData.ServerID, string.Empty, AppId, true, loginAnonymous);
            Error = steam.Error;
            return process;
        }

        public async Task<Process> Update(bool validate = false, string custom = null)
        {
            return await Dedicated.Update(_serverData, AppId, loginAnonymous, validate, custom, value => Error = value);
        }

        public bool IsInstallValid()
        {
            return Dedicated.Installed(_serverData.ServerID, StartPath);
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find " + StartPath;
            return File.Exists(Path.Combine(path, StartPath));
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private string EnsureConfig(bool creating)
        {
            string path = ServerPath.GetServersServerFiles(_serverData.ServerID, "Configs", "server.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JObject config;
            bool fresh = creating || !File.Exists(path);
            if (!fresh)
            {
                config = JObject.Parse(File.ReadAllText(path));
            }
            else
            {
                config = Stock();
                string admin = Dedicated.Token(10);
                config["game"]["passwordAdmin"] = admin;
                Dedicated.WriteSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "arma-admin.txt"), admin);
            }

            int port = Dedicated.Number(_serverData.ServerPort, 2001);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 17777);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 32);
            config["bindAddress"] = "0.0.0.0";
            config["bindPort"] = port;
            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                config["publicAddress"] = _serverData.ServerIP;
                config["publicPort"] = port;
            }

            JObject a2s = config["a2s"] as JObject ?? new JObject();
            a2s["address"] = "0.0.0.0";
            a2s["port"] = query;
            config["a2s"] = a2s;
            JObject rcon = config["rcon"] as JObject ?? new JObject();
            rcon["address"] = "127.0.0.1";
            rcon["port"] = RconPort(port);
            if (rcon["password"] == null || string.IsNullOrWhiteSpace(rcon["password"].ToString()))
            {
                rcon["password"] = Dedicated.Token(12);
            }

            config["rcon"] = rcon;
            JObject game = config["game"] as JObject ?? new JObject();
            game["name"] = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Arma Reforger Server" : _serverData.ServerName;
            game["maxPlayers"] = slots;
            if (!string.IsNullOrWhiteSpace(_serverData.ServerMap))
            {
                game["scenarioId"] = _serverData.ServerMap.Trim();
            }

            config["game"] = game;
            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
            return path;
        }

        private static int RconPort(int gamePort)
        {
            int port = 19999 + (gamePort - 2001);
            if (port < 1 || port > 65535)
            {
                return 19999;
            }

            return port;
        }

        private static JObject Stock()
        {
            return new JObject
            {
                ["bindAddress"] = "0.0.0.0",
                ["bindPort"] = 2001,
                ["publicPort"] = 2001,
                ["a2s"] = new JObject { ["address"] = "0.0.0.0", ["port"] = 17777 },
                ["rcon"] = new JObject { ["address"] = "127.0.0.1", ["port"] = 19999, ["password"] = string.Empty },
                ["game"] = new JObject
                {
                    ["name"] = "Arma Reforger Server",
                    ["password"] = string.Empty,
                    ["passwordAdmin"] = string.Empty,
                    ["admins"] = new JArray(),
                    ["scenarioId"] = "{ECC61978EDCC2B5A}Missions/23_Campaign.conf",
                    ["maxPlayers"] = 32,
                    ["visible"] = true,
                    ["crossPlatform"] = false,
                    ["supportedPlatforms"] = new JArray("PLATFORM_PC"),
                    ["gameProperties"] = new JObject
                    {
                        ["serverMaxViewDistance"] = 1600,
                        ["serverMinGrassDistance"] = 0,
                        ["networkViewDistance"] = 1500,
                        ["disableThirdPerson"] = false,
                        ["fastValidation"] = true,
                        ["battlEye"] = true,
                        ["VONDisableUI"] = false,
                        ["VONDisableDirectSpeechUI"] = false,
                        ["VONCanTransmitCrossFaction"] = false
                    },
                    ["mods"] = new JArray()
                }
            };
        }
    }
}
