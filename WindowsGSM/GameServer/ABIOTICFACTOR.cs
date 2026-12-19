using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Abiotic Factor dedicated server (Steam app 2857200). Anonymous install.
    /// Launch arguments carry the name, slots, and ports. The sandbox file the game writes on first start is left at stock.
    /// </summary>
    class ABIOTICFACTOR
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Abiotic Factor Dedicated Server";
        public string StartPath = @"AbioticFactor\Binaries\Win64\AbioticFactorServer-Win64-Shipping.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 1;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7777";
        public string QueryPort = "27015";
        public string Defaultmap = "Facility";
        public string Maxplayers = "6";
        public string Additional = string.Empty;
        public string AppId = "2857200";

        public ABIOTICFACTOR(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string admin = Dedicated.Token(10);
            Dedicated.WriteSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "abiotic-admin.txt"), admin);
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = "AbioticFactorServer-Win64-Shipping.exe not found (" + exe + ")";
                return null;
            }

            string secretPath = ServerPath.GetServersConfigs(_serverData.ServerID, "abiotic-admin.txt");
            if (!File.Exists(secretPath))
            {
                Dedicated.WriteSecret(secretPath, Dedicated.Token(10));
            }

            int port = Dedicated.Number(_serverData.ServerPort, 7777);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27015);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 6);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Abiotic Factor Server" : _serverData.ServerName;
            var args = new StringBuilder();
            args.Append("-log -useperfthreads -NoAsyncLoadingThread -unattended");
            args.Append(" -PORT=").Append(port.ToString());
            args.Append(" -QueryPort=").Append(query.ToString());
            args.Append(" -MaxServerPlayers=").Append(slots.ToString());
            args.Append(" -SteamServerName=").Append(Dedicated.Quote(name));
            args.Append(" -AdminPassword=").Append(Dedicated.ReadSecret(secretPath));
            string launchParam = Functions.ModCatalog.CatalogLoader.WithoutManagedLaunchFlags(_serverData.ServerID, FullName, _serverData.ServerParam);
            if (!string.IsNullOrWhiteSpace(launchParam))
            {
                args.Append(' ').Append(launchParam.Trim());
            }

            string catalogArgs = Functions.ModCatalog.CatalogLoader.LaunchArgs(_serverData.ServerID, FullName, _serverData.ServerParam);
            if (!string.IsNullOrWhiteSpace(catalogArgs))
            {
                args.Append(catalogArgs);
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ". Open both. The admin password is in configs\\abiotic-admin.txt. A join password is optional: add -ServerPassword=yourpassword in Additional. Mods chosen in Mod Manager are added on start. The sandbox file stays at the game's stock values after the first start.";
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
    }
}
