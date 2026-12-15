using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Project Zomboid dedicated server (Steam app 380870). Anonymous install.
    /// The world stays in this server's Zomboid folder, outside the SteamCMD files.
    /// A new ini only sets the name, ports, slots, and map. Every other sandbox value stays the game's own default.
    /// </summary>
    class PROJECTZOMBOID
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Project Zomboid Dedicated Server";
        public string StartPath = @"jre64\bin\java.exe";
        public bool AllowsEmbedConsole = true;
        public int PortIncrements = 100;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "16261";
        public string QueryPort = "16261";
        public string Defaultmap = "Muldraugh, KY";
        public string Maxplayers = "32";
        public string Additional = string.Empty;
        public string AppId = "380870";
        private int _workshopCount;

        public PROJECTZOMBOID(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            EnsureIni(true);
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = "java.exe not found (" + exe + ")";
                return null;
            }

            int port = Dedicated.Number(_serverData.ServerPort, 16261);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 32);
            EnsureIni(false);
            string home = ServerPath.GetServers(_serverData.ServerID);
            var args = new StringBuilder();
            args.Append("-Djava.awt.headless=true -Dzomboid.steam=1 -Dzomboid.znetlog=1 -Duser.home=").Append(Dedicated.Quote(home));
            args.Append(" -XX:+UseZGC -XX:-CreateCoredumpOnCrash -XX:-OmitStackTraceInFastThrow");
            args.Append(" -Xms2g -Xmx4g");
            args.Append(" \"-Djava.library.path=natives/;natives/win64/;.\"");
            args.Append(" -Dstatistic=0");
            args.Append(" -cp \"java/;java/projectzomboid.jar/\"");
            args.Append(" zombie.network.GameServer");
            args.Append(" -servername servertest -port ").Append(port.ToString());
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Steam UDP " + port + ", player UDP " + (port + 1) + " through " + (port + slots) + ". The next server should stay " + PortIncrements + " ports away. Heap is 4 GB. Sandbox rules stay at the game defaults until you edit Server/servertest.ini.";
            if (_workshopCount > 0)
            {
                Notice += " Workshop items on this server: " + _workshopCount.ToString() + ".";
            }
            try
            {
                return Dedicated.Launch(_serverData.ServerID, exe, args.ToString(), ServerPath.GetServersServerFiles(_serverData.ServerID), _serverData.EmbedConsole, true);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        public Task Stop(Process process)
        {
            return Dedicated.Stop(process, true, 20000);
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

        private void EnsureIni(bool creating)
        {
            int port = Dedicated.Number(_serverData.ServerPort, 16261);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 32);
            string path = Path.Combine(ServerPath.GetServers(_serverData.ServerID), "Zomboid", "Server", "servertest.ini");
            var values = new Dictionary<string, string>
            {
                { "PublicName", string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Project Zomboid Server" : _serverData.ServerName },
                { "DefaultPort", port.ToString() },
                { "UDPPort", (port + 1).ToString() },
                { "MaxPlayers", slots.ToString() },
                { "Map", string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap }
            };
            if (creating || !File.Exists(path))
            {
                values["Password"] = string.Empty;
                values["Open"] = "true";
                values["PVP"] = "true";
                values["PauseEmpty"] = "true";
                values["Mods"] = string.Empty;
                values["WorkshopItems"] = string.Empty;
            }

            _workshopCount = ApplyWorkshop(values);
            SetIni(path, values);
        }

        private int ApplyWorkshop(Dictionary<string, string> values)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(FullName, out game))
            {
                return 0;
            }

            var items = new List<string>();
            var modIds = new List<string>();
            foreach (InstalledWorkshopMod mod in new WorkshopModStore().Load(_serverData.ServerID, game))
            {
                if (mod == null || !mod.Active || !IsDigits(mod.WorkshopId) || items.Contains(mod.WorkshopId))
                {
                    continue;
                }

                items.Add(mod.WorkshopId);
                string folder = Path.Combine(ServerPath.GetServersServerFiles(_serverData.ServerID), "workshop", mod.WorkshopId);
                CollectModIds(folder, modIds);
            }

            if (items.Count == 0)
            {
                return 0;
            }

            values["WorkshopItems"] = string.Join(";", items.ToArray());
            if (modIds.Count > 0)
            {
                values["Mods"] = string.Join(";", modIds.ToArray());
            }

            return items.Count;
        }

        private static void CollectModIds(string folder, List<string> modIds)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (string info in Directory.GetFiles(folder, "mod.info", SearchOption.AllDirectories))
            {
                foreach (string line in File.ReadAllLines(info))
                {
                    string trimmed = line.Trim();
                    if (!trimmed.StartsWith("id=", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string id = trimmed.Substring(3).Trim();
                    if (id.Length > 0 && !modIds.Contains(id))
                    {
                        modIds.Add(id);
                    }
                }
            }
        }

        private static bool IsDigits(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static void SetIni(string path, Dictionary<string, string> values)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            if (File.Exists(path))
            {
                lines.AddRange(File.ReadAllLines(path));
            }

            foreach (KeyValuePair<string, string> pair in values)
            {
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string trimmed = lines[i].Trim();
                    if (trimmed.StartsWith(pair.Key + "=", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = pair.Key + "=" + pair.Value;
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    lines.Add(pair.Key + "=" + pair.Value);
                }
            }

            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }
    }
}
