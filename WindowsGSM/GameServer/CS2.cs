using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Counter-Strike 2 dedicated server. Steam app 730, anonymous install.
    /// A new server.cfg is the stock casual public server: de_dust2, 10 players.
    /// </summary>
    class CS2
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Counter-Strike 2 Dedicated Server";
        public string StartPath = @"game\bin\win64\cs2.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "27015";
        public string QueryPort = "27015";
        public string Defaultmap = "de_dust2";
        public string Maxplayers = "10";
        public string Additional = "+sv_logfile 1 +game_type 0 +game_mode 0";
        public string AppId = "730";

        public CS2(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            WriteCfg();
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = "cs2.exe not found (" + exe + ")";
                return null;
            }

            WriteCfg();
            int port = Dedicated.Number(_serverData.ServerPort, 27015);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 10);
            string map = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Counter-Strike 2 Server" : _serverData.ServerName;
            var args = new StringBuilder();
            args.Append("-dedicated -console");
            args.Append(" +hostname ").Append(Dedicated.Quote(name));
            args.Append(" +map ").Append(map);
            args.Append(" -port ").Append(port.ToString());
            args.Append(" -maxplayers ").Append(slots.ToString());
            args.Append(" +servercfgfile server.cfg");
            if (!string.IsNullOrWhiteSpace(_serverData.ServerGSLT))
            {
                args.Append(" +sv_setsteamaccount ").Append(_serverData.ServerGSLT.Trim());
            }

            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "UDP " + port + ". The server list on the internet needs a Game Server Login Token for app 730 in the GSLT box. Casual is the stock mode (game_type 0, game_mode 0).";
            if (string.IsNullOrWhiteSpace(_serverData.ServerGSLT))
            {
                Notice += " No token is set, so this server can be reached by IP and may not appear in the public list.";
            }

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

        private void WriteCfg()
        {
            string path = Path.Combine(ServerPath.GetServersServerFiles(_serverData.ServerID, "game", "csgo", "cfg"), "server.cfg");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Counter-Strike 2 Server" : _serverData.ServerName.Replace("\"", string.Empty);
            string hostname = "hostname \"" + name + "\"";
            if (!File.Exists(path))
            {
                File.WriteAllText(path, hostname + Environment.NewLine + "sv_lan 0" + Environment.NewLine + "sv_hibernate_when_empty 1" + Environment.NewLine, new UTF8Encoding(false));
                return;
            }

            var lines = new System.Collections.Generic.List<string>(File.ReadAllLines(path));
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].TrimStart().StartsWith("hostname", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = hostname;
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                lines.Insert(0, hostname);
            }

            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }
    }
}
