using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Bellwright dedicated server (Steam app 4664430). Anonymous install.
    /// The world is stored beside the Steam files so an update does not wipe it.
    /// Gameplay rules stay at the game's stock values inside that save.
    /// </summary>
    class BELLWRIGHT
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Bellwright Dedicated Server";
        public string StartPath = @"Bellwright\Binaries\Win64\BellwrightServer-Win64-Shipping.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 1;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7850";
        public string QueryPort = "27165";
        public string Defaultmap = "Karvenia";
        public string Maxplayers = "8";
        public string Additional = string.Empty;
        public string AppId = "4664430";

        public BELLWRIGHT(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string path = PasswordPath();
            if (!File.Exists(path))
            {
                Dedicated.WriteSecret(path, string.Empty);
            }

            Directory.CreateDirectory(DataRoot());
            Directory.CreateDirectory(Path.Combine(DataRoot(), "Mods"));
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = "BellwrightServer-Win64-Shipping.exe not found (" + exe + ")";
                return null;
            }

            CreateServerCFG();
            int port = Dedicated.Number(_serverData.ServerPort, 7850);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27165);
            int ping = query + 100;
            if (ping > 65535)
            {
                ping = 27265;
            }

            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 8);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Bellwright Server" : _serverData.ServerName;
            string data = DataRoot();
            var args = new StringBuilder();
            args.Append("Karvenia_08?listen?MaxSessionPlayers=").Append(slots.ToString());
            args.Append(" -PlatformMode=Steam -SteamServer=1 -SteamGSGameDir= -SteamGSProductName=Bellwright -SteamGSGameDesc=Bellwright");
            args.Append(" -ServerName=").Append(Dedicated.Quote(name));
            args.Append(" -SaveFile=World");
            args.Append(" -UserDir=").Append(Dedicated.Quote(data));
            args.Append(" -ModsDir=").Append(Dedicated.Quote(Path.Combine(data, "Mods")));
            args.Append(" -Port=").Append(port.ToString());
            args.Append(" -QueryPort=").Append(query.ToString());
            args.Append(" -PingPort=").Append(ping.ToString());
            args.Append(" -ServerFpsCap=60 -nullrhi -unattended -useperfthreads -NoAsyncLoadingThread -UseMultithreadForDS");
            args.Append(" -LOG=").Append(Dedicated.Quote(Path.Combine(data, "bellwright.log")));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            string password = Dedicated.ReadSecret(PasswordPath());
            Notice = "Steam relay is on, so players can find the server without a forwarded port. Direct ports are game UDP " + port + ", query UDP " + query + ", ping UDP " + ping + ". Put a join password on its own line in configs\\bellwright-password.txt. The world stays in bellwright-data and keeps the game's stock rules.";
            try
            {
                string work = Path.GetDirectoryName(exe);
                var process = new Process
                {
                    StartInfo =
                    {
                        FileName = exe,
                        Arguments = args.ToString(),
                        WorkingDirectory = work,
                        WindowStyle = ProcessWindowStyle.Minimized,
                        UseShellExecute = false
                    },
                    EnableRaisingEvents = true
                };
                if (!string.IsNullOrWhiteSpace(password))
                {
                    process.StartInfo.EnvironmentVariables["MIST_SERVER_PASSWORD"] = password;
                }

                process.Start();
                return process;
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

        private string DataRoot()
        {
            return ServerPath.GetServers(_serverData.ServerID, "bellwright-data");
        }

        private string PasswordPath()
        {
            return ServerPath.GetServersConfigs(_serverData.ServerID, "bellwright-password.txt");
        }
    }
}
