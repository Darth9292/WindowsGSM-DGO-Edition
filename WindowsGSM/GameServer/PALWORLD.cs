using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Palworld dedicated server (Steam app 2394010). Anonymous install.
    /// A new settings file is a copy of the stock DefaultPalWorldSettings.ini shipped with the server.
    /// Later starts update the name, slots, and port.
    /// </summary>
    class PALWORLD
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Palworld Dedicated Server";
        public string StartPath = @"Pal\Binaries\Win64\PalServer-Win64-Shipping-Cmd.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = null;
        public bool loginAnonymous = true;

        public string Port = "8211";
        public string QueryPort = "8212";
        public string Defaultmap = "MainWorld5";
        public string Maxplayers = "32";
        public string Additional = "-publiclobby -logformat=text";
        public string AppId = "2394010";

        public PALWORLD(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            EnsureSettings(true);
        }

        public async Task<Process> Start()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string exe = Path.Combine(root, StartPath);
            if (!File.Exists(exe))
            {
                string fallback = Path.Combine(root, "Pal", "Binaries", "Win64", "PalServer.exe");
                if (File.Exists(fallback))
                {
                    exe = fallback;
                }
                else
                {
                    Error = "PalServer executable not found (" + exe + ")";
                    return null;
                }
            }

            EnsureSettings(false);
            int port = Dedicated.Number(_serverData.ServerPort, 8211);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 32);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Palworld Server" : _serverData.ServerName;
            var args = new StringBuilder();
            args.Append("-port=").Append(port.ToString());
            args.Append(" -publicport=").Append(port.ToString());
            args.Append(" -players=").Append(slots.ToString());
            args.Append(" -servername=").Append(Dedicated.Quote(name));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                args.Append(" -publicip=").Append(Dedicated.Quote(_serverData.ServerIP));
            }

            string extra = (_serverData.ServerParam ?? string.Empty).Trim();
            if (extra.IndexOf("-publiclobby", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(" -publiclobby");
            }

            if (extra.IndexOf("-logformat=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(" -logformat=text");
            }

            if (extra.Length > 0)
            {
                args.Append(' ').Append(extra);
            }

            string workshopArgs = Functions.Workshop.WorkshopLoader.LaunchArgs(_serverData.ServerID, FullName);
            if (!string.IsNullOrWhiteSpace(workshopArgs) && extra.IndexOf("-workshopdir=", StringComparison.OrdinalIgnoreCase) < 0)
            {
                args.Append(' ').Append(workshopArgs);
            }

            Notice = "Game UDP " + port + ". The next port, " + (port + 1) + ", is reserved. World rates stay at the stock values in PalWorldSettings.ini. The admin password is in configs\\palworld-admin.txt. The player count in the server list stays blank because Palworld does not answer a Steam query.";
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
            if (Dedicated.Installed(_serverData.ServerID, StartPath))
            {
                return true;
            }

            string alt = Path.Combine(ServerPath.GetServersServerFiles(_serverData.ServerID, "Pal", "Binaries", "Win64"), "PalServer.exe");
            return File.Exists(alt);
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find PalServer";
            return File.Exists(Path.Combine(path, StartPath)) || File.Exists(Path.Combine(path, "Pal", "Binaries", "Win64", "PalServer.exe"));
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private void EnsureSettings(bool creating)
        {
            string settings = SettingsPath();
            bool fresh = creating || !File.Exists(settings);
            if (fresh)
            {
                string source = DefaultSettings();
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                if (source == null)
                {
                    Notice = "DefaultPalWorldSettings.ini was not in the install, so the stock world file was not copied.";
                    return;
                }

                string text = File.ReadAllText(source);
                text = text.Replace(";OptionSettings", "OptionSettings").Replace(";[", "[");
                string admin = Dedicated.Token(10);
                text = SetOption(text, "AdminPassword", admin, true);
                Dedicated.WriteSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "palworld-admin.txt"), admin);
                text = ApplyIdentity(text);
                File.WriteAllText(settings, text, new UTF8Encoding(false));
                return;
            }

            File.WriteAllText(settings, ApplyIdentity(File.ReadAllText(settings)), new UTF8Encoding(false));
        }

        private string ApplyIdentity(string text)
        {
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Palworld Server" : _serverData.ServerName.Replace("\"", string.Empty);
            int port = Dedicated.Number(_serverData.ServerPort, 8211);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 32);
            text = SetOption(text, "ServerName", name, true);
            text = SetOption(text, "ServerPlayerMaxNum", slots.ToString(), false);
            text = SetOption(text, "PublicPort", port.ToString(), false);
            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                text = SetOption(text, "PublicIP", _serverData.ServerIP, true);
            }

            return text;
        }

        private static string SetOption(string text, string key, string value, bool quoted)
        {
            string pattern = quoted ? key + "=\"[^\"]*\"" : key + @"=[^,)\s]+";
            string replacement = quoted ? key + "=\"" + value + "\"" : key + "=" + value;
            return Regex.Replace(text, pattern, replacement);
        }

        private string SettingsPath()
        {
            return Path.Combine(ServerPath.GetServersServerFiles(_serverData.ServerID, "Pal", "Saved", "Config"), "WindowsServer", "PalWorldSettings.ini");
        }

        private string DefaultSettings()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string[] candidates = new[]
            {
                Path.Combine(root, "DefaultPalWorldSettings.ini"),
                Path.Combine(root, "Pal", "DefaultPalWorldSettings.ini")
            };
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }
    }
}
