using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Rising Storm 2: Vietnam dedicated server (Steam app 418480). Anonymous install.
    /// Supremacy Song Be is the stock map. The game writes its own rules on first start.
    /// </summary>
    class RS2
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Rising Storm 2: Vietnam Dedicated Server";
        public string StartPath = @"Binaries\Win64\VNGame.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7777";
        public string QueryPort = "27015";
        public string Defaultmap = "vnsu-SongBe";
        public string Maxplayers = "64";
        public string Additional = string.Empty;
        public string AppId = "418480";

        public RS2(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string path = ServerPath.GetServersConfigs(_serverData.ServerID, "rs2-admin.txt");
            if (string.IsNullOrWhiteSpace(Dedicated.ReadSecret(path)))
            {
                Dedicated.WriteSecret(path, Dedicated.Token(10));
            }
        }

        public async Task<Process> Start()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string exe = Path.Combine(root, StartPath);
            if (!File.Exists(exe))
            {
                Error = "VNGame.exe not found (" + exe + ")";
                return null;
            }

            int port = Dedicated.Number(_serverData.ServerPort, 7777);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27015);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 64);
            string map = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Rising Storm 2 Server" : _serverData.ServerName.Replace("\"", string.Empty);
            string ini = Path.Combine(root, "ROGame", "Config", "ROGame.ini");
            KF2.ReplaceExisting(ini, "ServerName", name);
            string admin = Dedicated.ReadSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "rs2-admin.txt"));
            FillEmpty(ini, "AdminPassword", admin);
            var args = new StringBuilder();
            args.Append(map);
            args.Append("?MaxPlayers=").Append(slots.ToString(CultureInfo.InvariantCulture));
            args.Append(" -Port=").Append(port.ToString(CultureInfo.InvariantCulture));
            args.Append(" -QueryPort=").Append(query.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + " and the next port, query UDP " + query + ". Supremacy Song Be is the stock map. Territory maps use a VNTE- name in the Map box. The admin password is in configs\\rs2-admin.txt once the game has written ROGame.ini. Web admin stays off.";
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

                    if (Dedicated.RequestSave(process) && process.WaitForExit(15000))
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
            Error = "Invalid Path! Fail to find VNGame.exe";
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

        private static void FillEmpty(string path, string key, string value)
        {
            if (!File.Exists(path) || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (!trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string current = trimmed.Substring(key.Length + 1).Trim();
                if (current.Length == 0)
                {
                    lines[i] = key + "=" + value;
                    File.WriteAllLines(path, lines);
                }

                return;
            }
        }
    }
}
