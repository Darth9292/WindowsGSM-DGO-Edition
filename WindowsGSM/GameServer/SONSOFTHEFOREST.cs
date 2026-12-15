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
    /// Sons of the Forest dedicated server (Steam app 2465200). Anonymous install.
    /// A new dedicatedserver.cfg is the stock Normal game. Later starts update the name, slots, and ports.
    /// </summary>
    class SONSOFTHEFOREST
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Sons of the Forest Dedicated Server";
        public string StartPath = "SonsOfTheForestDS.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 1;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "8766";
        public string QueryPort = "27016";
        public string Defaultmap = "Normal";
        public string Maxplayers = "8";
        public string Additional = string.Empty;
        public string AppId = "2465200";

        public SONSOFTHEFOREST(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            File.WriteAllText(ServerPath.GetServersServerFiles(_serverData.ServerID, "steam_appid.txt"), "1326470", new UTF8Encoding(false));
            EnsureConfig();
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = StartPath + " not found (" + exe + ")";
                return null;
            }

            File.WriteAllText(ServerPath.GetServersServerFiles(_serverData.ServerID, "steam_appid.txt"), "1326470", new UTF8Encoding(false));
            int port = Dedicated.Number(_serverData.ServerPort, 8766);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27016);
            int blob = BlobPort(port);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 8);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Sons of the Forest Server" : _serverData.ServerName;
            string data = DataRoot();
            Directory.CreateDirectory(data);
            EnsureConfig();
            var args = new StringBuilder();
            args.Append("-dedicatedserver.IpAddress 0.0.0.0");
            args.Append(" -dedicatedserver.ServerName ").Append(Dedicated.Quote(name));
            args.Append(" -dedicatedserver.MaxPlayers ").Append(slots.ToString());
            args.Append(" -dedicatedserver.GamePort ").Append(port.ToString());
            args.Append(" -dedicatedserver.QueryPort ").Append(query.ToString());
            args.Append(" -dedicatedserver.BlobSyncPort ").Append(blob.ToString());
            args.Append(" -dedicatedserver.LogFilesEnabled true");
            args.Append(" -userdatapath ").Append(Dedicated.Quote(data));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ", blob sync UDP " + blob + ". Open all three. The save stays in sotf-data. Game mode stays Normal until you change GameMode in dedicatedserver.cfg. If the server exits during its internet check, set SkipNetworkAccessibilityTest to true in that file.";
            try
            {
                return Dedicated.Launch(_serverData.ServerID, exe, args.ToString(), ServerPath.GetServersServerFiles(_serverData.ServerID), false, false);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        public async Task Stop(Process process)
        {
            await Task.Run(() =>
            {
                try
                {
                    if (process == null || process.HasExited)
                    {
                        return;
                    }

                    if (Dedicated.RequestSave(process) && process.WaitForExit(20000))
                    {
                        return;
                    }
                }
                catch (Exception)
                {
                }

                try
                {
                    if (process != null && !process.HasExited)
                    {
                        process.Kill();
                    }
                }
                catch (Exception)
                {
                }
            });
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

        private string DataRoot()
        {
            return ServerPath.GetServers(_serverData.ServerID, "sotf-data");
        }

        private void EnsureConfig()
        {
            string path = Path.Combine(DataRoot(), "dedicatedserver.cfg");
            Directory.CreateDirectory(DataRoot());
            JObject config;
            if (File.Exists(path))
            {
                config = JObject.Parse(File.ReadAllText(path));
            }
            else
            {
                config = new JObject
                {
                    ["IpAddress"] = "0.0.0.0",
                    ["GamePort"] = 8766,
                    ["QueryPort"] = 27016,
                    ["BlobSyncPort"] = 9700,
                    ["ServerName"] = "Sons of the Forest Server",
                    ["MaxPlayers"] = 8,
                    ["Password"] = string.Empty,
                    ["LanOnly"] = false,
                    ["SaveSlot"] = 1,
                    ["SaveMode"] = "Continue",
                    ["GameMode"] = "Normal",
                    ["SaveInterval"] = 600,
                    ["IdleDayCycleSpeed"] = 0.0,
                    ["IdleTargetFramerate"] = 5,
                    ["ActiveTargetFramerate"] = 60,
                    ["LogFilesEnabled"] = true,
                    ["TimestampLogFilenames"] = true,
                    ["TimestampLogEntries"] = true,
                    ["SkipNetworkAccessibilityTest"] = false,
                    ["GameSettings"] = new JObject(),
                    ["CustomGameModeSettings"] = new JObject()
                };
            }

            int port = Dedicated.Number(_serverData.ServerPort, 8766);
            config["IpAddress"] = "0.0.0.0";
            config["GamePort"] = port;
            config["QueryPort"] = Dedicated.Number(_serverData.ServerQueryPort, 27016);
            config["BlobSyncPort"] = BlobPort(port);
            config["ServerName"] = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Sons of the Forest Server" : _serverData.ServerName;
            config["MaxPlayers"] = Dedicated.Number(_serverData.ServerMaxPlayer, 8);
            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        private static int BlobPort(int gamePort)
        {
            int port = 9700 + (gamePort - 8766);
            if (port < 1 || port > 65535)
            {
                return 9700;
            }

            return port;
        }
    }
}
