using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// ARK: Survival Ascended dedicated server (Steam app 2430930). Anonymous install.
    /// The Island is the stock map. Difficulty and the ini files stay at the values the server writes on first start.
    /// </summary>
    class ARKSA
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "ARK: Survival Ascended Dedicated Server";
        public string StartPath = @"ShooterGame\Binaries\Win64\ArkAscendedServer.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7777";
        public string QueryPort = "27015";
        public string Defaultmap = "TheIsland_WP";
        public string Maxplayers = "70";
        public string Additional = string.Empty;
        public string AppId = "2430930";

        public ARKSA(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = "ArkAscendedServer.exe not found (" + exe + ")";
                return null;
            }

            int port = Dedicated.Number(_serverData.ServerPort, 7777);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27015);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 70);
            string map = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "ARK Server" : _serverData.ServerName.Replace("\"", string.Empty);
            var url = new StringBuilder();
            url.Append(map);
            url.Append("?listen?SessionName=").Append(name);
            url.Append("?Port=").Append(port.ToString());
            url.Append("?QueryPort=").Append(query.ToString());
            url.Append("?MaxPlayers=").Append(slots.ToString());
            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                url.Append("?MultiHome=").Append(_serverData.ServerIP);
            }

            var args = new StringBuilder();
            args.Append(Dedicated.Quote(url.ToString()));

            string originalParam = (_serverData.ServerParam ?? string.Empty).Trim();
            string param = Functions.ModCatalog.CatalogLoader.WithoutManagedLaunchFlags(_serverData.ServerID, FullName, originalParam).Trim();
            if (param.StartsWith("?", StringComparison.Ordinal))
            {
                url.Append(param);
                args.Clear();
                args.Append(Dedicated.Quote(url.ToString()));
            }

            args.Append(" -WinLiveMaxPlayers=").Append(slots.ToString());
            args.Append(" -log");
            if (param.StartsWith("-", StringComparison.Ordinal))
            {
                args.Append(' ').Append(param);
            }
            else if (param.Length > 0 && !param.StartsWith("?", StringComparison.Ordinal))
            {
                args.Append(' ').Append(param);
            }

            string catalogArgs = Functions.ModCatalog.CatalogLoader.LaunchArgs(_serverData.ServerID, FullName, originalParam);
            if (!string.IsNullOrWhiteSpace(catalogArgs))
            {
                args.Append(catalogArgs);
            }

            Notice = "Game UDP " + port + " and " + (port + 1) + ", query UDP " + query + ". The Island is the stock map. Difficulty stays at the values the server writes on first start. Mods chosen in Mod Manager are added as -mods= on start.";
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
            return Dedicated.Stop(process, false, 15000);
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
    }
}
