using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using WindowsGSM.Functions;
using WindowsGSM.Functions.Arma3;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Arma 3 dedicated server (Steam app 233780). Anonymous install.
    /// A new server.cfg is the official example. Later starts update the name, slots, and the single mission.
    /// </summary>
    class ARMA3
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Arma 3 Dedicated Server";
        public string StartPath = "arma3server_x64.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 6;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "2302";
        public string QueryPort = "2303";
        public string Defaultmap = Arma3ConfigFile.StockMission;
        public string Maxplayers = "40";
        public string Additional = "-config=server.cfg -cfg=basic.cfg -profiles=profile -world=empty -limitFPS=100";
        public string AppId = "233780";

        public ARMA3(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string admin = Arma3ConfigFile.ReadAdmin(_serverData.ServerID);
            if (string.IsNullOrWhiteSpace(admin))
            {
                admin = Dedicated.Token(12);
            }

            if (!File.Exists(Arma3ConfigFile.ConfigPath(_serverData.ServerID)))
            {
                Arma3ConfigFile.WriteStock(_serverData.ServerID, _serverData.ServerName, _serverData.ServerMaxPlayer, _serverData.ServerMap, "Regular", admin);
            }

            Arma3ConfigFile.WriteBasicSample(_serverData.ServerID);
            Directory.CreateDirectory(ServerPath.GetServersServerFiles(_serverData.ServerID, "profile"));
            Notice = Arma3Rcon.Prepare(_serverData.ServerID, Dedicated.Number(_serverData.ServerPort, 2302));
        }

        public async Task<Process> Start()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string exe = Path.Combine(root, StartPath);
            if (!File.Exists(exe))
            {
                string fallback = Path.Combine(root, "arma3server.exe");
                if (File.Exists(fallback))
                {
                    exe = fallback;
                }
                else
                {
                    Error = "arma3server_x64.exe not found (" + Path.Combine(root, StartPath) + ")";
                    return null;
                }
            }

            int port = Dedicated.Number(_serverData.ServerPort, 2302);
            int templates = Arma3ConfigFile.CountTemplates(_serverData.ServerID);
            Arma3ConfigFile.SyncIdentity(_serverData.ServerID, _serverData.ServerName, _serverData.ServerMaxPlayer, templates > 1 ? null : _serverData.ServerMap);
            Arma3ConfigFile.WriteBasicSample(_serverData.ServerID);
            Directory.CreateDirectory(Path.Combine(root, "profile"));
            string rcon = Arma3Rcon.Prepare(_serverData.ServerID, port);
            string param = BuildArguments(port);
            int query = port + 1;
            if (_serverData.ServerQueryPort != query.ToString(CultureInfo.InvariantCulture))
            {
                ServerConfig.SetSetting(_serverData.ServerID, ServerConfig.SettingName.ServerQueryPort, query.ToString(CultureInfo.InvariantCulture));
            }

            Notice = "UDP " + port + " through " + (port + 4) + " need to be open. Query is " + query + ". " + rcon + " The admin password is in configs\\arma3-admin.txt. Mods from the Mod Manager load with -mod.";
            if (templates > 1)
            {
                Notice += " This server.cfg has more than one mission, so the Map box was left alone.";
            }

            try
            {
                return Dedicated.Launch(_serverData.ServerID, exe, param, root, false, false);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        public Task Stop(Process process)
        {
            return Task.CompletedTask;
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
            return Dedicated.Installed(_serverData.ServerID, StartPath)
                || File.Exists(ServerPath.GetServersServerFiles(_serverData.ServerID, "arma3server.exe"));
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find arma3server_x64.exe";
            return File.Exists(Path.Combine(path, StartPath)) || File.Exists(Path.Combine(path, "arma3server.exe"));
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private string BuildArguments(int port)
        {
            string param = DayZLaunchLine.Without(_serverData.ServerParam, "port", "ip", "mod", "serverMod", "config", "cfg", "profiles", "world");
            param = (param + " -config=server.cfg -cfg=basic.cfg -profiles=profile -world=empty").Trim();
            if (param.IndexOf("-limitFPS", StringComparison.OrdinalIgnoreCase) < 0)
            {
                param += " -limitFPS=100";
            }

            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                param += " -ip=" + _serverData.ServerIP;
            }

            param += " -port=" + port.ToString(CultureInfo.InvariantCulture);
            string mods = JoinMods(WorkshopModStore.ClientModsFile);
            if (!string.IsNullOrEmpty(mods))
            {
                param += " \"-mod=" + mods + "\"";
            }

            string serverMods = JoinMods(WorkshopModStore.ServerModsFile);
            if (!string.IsNullOrEmpty(serverMods))
            {
                param += " \"-serverMod=" + serverMods + "\"";
            }

            return param.Trim();
        }

        private string JoinMods(string fileName)
        {
            string path = ServerPath.GetServersConfigs(_serverData.ServerID, fileName);
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            var mods = new System.Collections.Generic.List<string>();
            foreach (string line in File.ReadLines(path))
            {
                DayZLaunchLine.AddList(mods, line);
            }

            return mods.Count == 0 ? string.Empty : string.Join(";", mods);
        }
    }
}
