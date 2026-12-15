using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Valheim dedicated server (Steam app 896660). Anonymous install.
    /// The world is stored outside the Steam files. A public server needs a password, so one is created once.
    /// </summary>
    class VALHEIM
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Valheim Dedicated Server";
        public string StartPath = "valheim_server.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 3;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "2456";
        public string QueryPort = "2457";
        public string Defaultmap = "Dedicated";
        public string Maxplayers = "10";
        public string Additional = "-public 1 -crossplay";
        public string AppId = "896660";

        public VALHEIM(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            Directory.CreateDirectory(SaveRoot());
            if (string.IsNullOrWhiteSpace(Dedicated.ReadSecret(PasswordPath())))
            {
                Dedicated.WriteSecret(PasswordPath(), Dedicated.Token(8));
            }
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = StartPath + " not found (" + exe + ")";
                return null;
            }

            CreateServerCFG();
            int port = Dedicated.Number(_serverData.ServerPort, 2456);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Valheim Server" : _serverData.ServerName;
            string world = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            string password = Dedicated.ReadSecret(PasswordPath());
            string param = _serverData.ServerParam ?? string.Empty;
            var args = new StringBuilder();
            args.Append("-nographics -batchmode");
            args.Append(" -name ").Append(Dedicated.Quote(name));
            args.Append(" -port ").Append(port.ToString());
            args.Append(" -world ").Append(Dedicated.Quote(world));
            if (param.IndexOf("-password", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(" -password ").Append(Dedicated.Quote(password));
            }

            if (param.IndexOf("-savedir", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(" -savedir ").Append(Dedicated.Quote(SaveRoot()));
            }

            if (param.IndexOf("-public", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(" -public 1");
            }

            if (!string.IsNullOrWhiteSpace(param))
            {
                args.Append(' ').Append(param.Trim());
            }

            Notice = "UDP " + port + ", " + (port + 1) + ", and " + (port + 2) + " all need to be open. The next server steps three ports ahead. The password is in configs\\valheim-password.txt. The world name is the Map box. Stop sends Ctrl+C so the world saves.";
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

                    if (Dedicated.RequestSave(process) && process.WaitForExit(90000))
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

        private string SaveRoot()
        {
            return ServerPath.GetServers(_serverData.ServerID, "valheim-data");
        }

        private string PasswordPath()
        {
            return ServerPath.GetServersConfigs(_serverData.ServerID, "valheim-password.txt");
        }
    }
}
