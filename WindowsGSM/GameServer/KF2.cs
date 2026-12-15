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
    /// Killing Floor 2 dedicated server (Steam app 232130). Anonymous install.
    /// The first start creates the stock ini files. Later starts update the name when that line already exists.
    /// </summary>
    class KF2
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Killing Floor 2 Dedicated Server";
        public string StartPath = @"Binaries\Win64\KFServer.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7777";
        public string QueryPort = "27015";
        public string Defaultmap = "KF-BioticsLab";
        public string Maxplayers = "6";
        public string Additional = string.Empty;
        public string AppId = "232130";

        public KF2(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
        }

        public async Task<Process> Start()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string exe = ExePath(root);
            if (exe == null)
            {
                Error = "KFServer.exe not found (" + Path.Combine(root, StartPath) + ")";
                return null;
            }

            int port = Dedicated.Number(_serverData.ServerPort, 7777);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 27015);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 6);
            string map = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Killing Floor 2 Server" : _serverData.ServerName.Replace("\"", string.Empty);
            PatchName(root, name);
            var args = new StringBuilder();
            args.Append(map);
            args.Append("?MaxPlayers=").Append(slots.ToString(CultureInfo.InvariantCulture));
            args.Append(" -Port=").Append(port.ToString(CultureInfo.InvariantCulture));
            args.Append(" -QueryPort=").Append(query.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + " and the next port, query UDP " + query + ". Biotics Lab is the stock map and the difficulty stays Normal until you change it. The first start writes the stock ini files. Web admin stays off. Steam also uses UDP 20560.";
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
            return ExePath(ServerPath.GetServersServerFiles(_serverData.ServerID)) != null;
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find KFServer.exe";
            return ExePath(path) != null;
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private static string ExePath(string root)
        {
            string[] names = { "KFServer.exe", "kfserver.exe" };
            foreach (string name in names)
            {
                string path = Path.Combine(root, "Binaries", "Win64", name);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return null;
        }

        private static void PatchName(string root, string name)
        {
            string[] files =
            {
                Path.Combine(root, "KFGame", "Config", "PCServer-KFGame.ini"),
                Path.Combine(root, "KFGame", "Config", "KFGame.ini")
            };
            foreach (string file in files)
            {
                ReplaceExisting(file, "ServerName", name);
            }
        }

        internal static void ReplaceExisting(string path, string key, string value)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string[] lines = File.ReadAllLines(path);
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = key + "=" + value;
                    changed = true;
                    break;
                }
            }

            if (changed)
            {
                File.WriteAllLines(path, lines);
            }
        }
    }
}
