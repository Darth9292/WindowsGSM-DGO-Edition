using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Arma 2 DayZ Epoch 1.0.7.1. The dedicated server is Operation Arrowhead.
    /// The first start fetches the official Epoch server and client packs.
    /// </summary>
    class DAYZEPOCH
    {
        private readonly ServerConfig _serverData;

        // Arma 2 first, then Operation Arrowhead, then the dedicated server exe.
        // Epoch replaces the DayZ Mod folder, so 224580 is not installed here.
        private static readonly string[] Apps = { "33910", "33930", "33935" };

        public string Error;
        public string Notice;

        public const string FullName = "Arma 2: DayZ Epoch";
        public string StartPath = "arma2oaserver.exe";
        public bool AllowsEmbedConsole = false;
        // Game, query, Steam, and BattlEye RCon. Query is the game port plus 1. RCon is the game port plus 3.
        public int PortIncrements = 4;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = false;

        public string Port = "2302";
        public string QueryPort = "2303";
        public string Defaultmap = "DayZ_Epoch_11.Chernarus";
        public string Maxplayers = "50";
        public string Additional = string.Empty;
        public string AppId = "33935";

        public DAYZEPOCH(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            Directory.CreateDirectory(Profile(_serverData.ServerID));
            WriteAppId(root);
            string adminPath = ServerPath.GetServersConfigs(_serverData.ServerID, "epoch-admin.txt");
            if (string.IsNullOrWhiteSpace(Dedicated.ReadSecret(adminPath)))
            {
                Dedicated.WriteSecret(adminPath, Dedicated.Token(10));
            }

            WriteHiveTemplate(ServerPath.GetServersConfigs(_serverData.ServerID, "epoch-hive.txt"));
            string config = Path.Combine(Profile(_serverData.ServerID), "chernarus.cfg");
            if (!File.Exists(config))
            {
                int port = Dedicated.Number(_serverData.ServerPort, 2302);
                string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Epoch" : _serverData.ServerName;
                File.WriteAllText(config, StockConfig(name, Dedicated.Number(_serverData.ServerMaxPlayer, 50), port, Dedicated.ReadSecret(adminPath)), new UTF8Encoding(false));
            }

            string basic = Path.Combine(Profile(_serverData.ServerID), "basic.cfg");
            if (!File.Exists(basic))
            {
                File.WriteAllText(basic, StockBasic(), new UTF8Encoding(false));
            }
        }

        public async Task<Process> Start()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string exe = Path.Combine(root, StartPath);
            if (!File.Exists(exe))
            {
                Error = "arma2oaserver.exe not found (" + exe + ")";
                return null;
            }

            WriteAppId(root);
            int port = Dedicated.Number(_serverData.ServerPort, 2302);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 50);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Epoch" : _serverData.ServerName.Replace("\"", string.Empty);
            CreateServerCFG();
            DayZEpochSetup.Result setup = await DayZEpochSetup.Prepare(_serverData.ServerID, root, port);
            if (setup == null || !string.IsNullOrWhiteSpace(setup.Error))
            {
                Error = setup == null ? "Epoch setup did not finish." : setup.Error;
                return null;
            }

            SyncConfig(setup.Config, name, slots, port);
            var args = new StringBuilder();
            args.Append("\"-mod=").Append(setup.ClientMod).Append(';').Append(setup.ServerMod).Append(";\"");
            args.Append(" -port=").Append(port.ToString(CultureInfo.InvariantCulture));
            args.Append(" \"-config=").Append(setup.Config).Append('"');
            args.Append(" \"-cfg=").Append(setup.Basic).Append('"');
            args.Append(" \"-profiles=").Append(setup.Profiles).Append('"');
            args.Append(" -name=server");
            args.Append(" \"-BEpath=").Append(setup.BattlEye).Append('"');
            int cpu = Environment.ProcessorCount;
            if (cpu < 1)
            {
                cpu = 1;
            }

            if (cpu > 4)
            {
                cpu = 4;
            }

            args.Append(" -cpuCount=").Append(cpu.ToString(CultureInfo.InvariantCulture));
            args.Append(" -exThreads=1 -maxMem=2047 -noSound -noPause -nosplash");
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + (port + 1) + ", Steam UDP " + (port + 2) + ", BattlEye RCon UDP " + (port + 3) + ". Players join from DayZ Launcher with DayZ Epoch 1.0.7.1. The admin password is configs\\epoch-admin.txt.";
            if (!string.IsNullOrWhiteSpace(setup.Notice))
            {
                Notice += " " + setup.Notice;
            }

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
            return Dedicated.Stop(process, false, 15000);
        }

        public async Task<Process> Install()
        {
            var steam = new Installer.SteamCMD();
            Process process = await steam.InstallChain(_serverData.ServerID, Apps, loginAnonymous);
            Error = steam.Error;
            return process;
        }

        public Task<Process> Update(bool validate = false, string custom = null)
        {
            return UpdateChain(validate);
        }

        private async Task<Process> UpdateChain(bool validate)
        {
            var result = await Installer.SteamCMD.UpdateChain(_serverData.ServerID, Apps, validate, loginAnonymous);
            Error = result.Item2;
            return result.Item1;
        }

        public bool IsInstallValid()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            if (!File.Exists(Path.Combine(root, StartPath)))
            {
                Error = "Fail to find arma2oaserver.exe";
                return false;
            }

            return true;
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find arma2oaserver.exe";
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

        internal static string Profile(string serverId)
        {
            return ServerPath.GetServers(serverId, "epoch-config");
        }

        private static void WriteAppId(string root)
        {
            Directory.CreateDirectory(root);
            // DayZ Launcher joins through the DayZ Mod app. 33930 shows up in the Operation Arrowhead browser and drops the session.
            File.WriteAllText(Path.Combine(root, "steam_appid.txt"), "224580", new UTF8Encoding(false));
        }

        private static void WriteHiveTemplate(string path)
        {
            if (File.Exists(path))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("# Local=1 starts a database on this PC, on 127.0.0.1 port 3316. Local=0 uses the host below.");
            text.AppendLine("Local=1");
            text.AppendLine("Host=127.0.0.1");
            text.AppendLine("Port=3316");
            text.AppendLine("Database=epoch");
            text.AppendLine("Username=epoch");
            text.AppendLine("Password=");
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        private static string StockConfig(string hostname, int slots, int port, string admin)
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                hostname = "DayZ Epoch";
            }

            hostname = hostname.Replace("\"", string.Empty);
            if (string.IsNullOrWhiteSpace(admin))
            {
                admin = "changeme";
            }

            var text = new StringBuilder();
            text.Append("hostname = \"").Append(hostname).AppendLine("\";");
            text.AppendLine("password = \"\";");
            text.Append("passwordAdmin = \"").Append(admin.Replace("\"", string.Empty)).AppendLine("\";");
            text.Append("maxPlayers = ").Append(slots.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            text.Append("steamport = ").Append((port + 2).ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            text.Append("steamqueryport = ").Append((port + 1).ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            text.AppendLine("verifySignatures = 2;");
            text.AppendLine("BattlEye = 1;");
            text.AppendLine("disableVoN = 0;");
            text.AppendLine("vonCodecQuality = 11;");
            text.AppendLine("persistent = 1;");
            text.AppendLine("kickduplicate = 1;");
            text.AppendLine("requiredBuild = 144629;");
            text.AppendLine("onUnsignedData = \"kick (_this select 0)\";");
            text.AppendLine("onHackedData = \"kick (_this select 0)\";");
            text.AppendLine("motd[] = {\"DayZ Epoch\",\"Have fun!\"};");
            text.AppendLine("motdInterval = 0;");
            text.AppendLine("class Missions");
            text.AppendLine("{");
            text.AppendLine("    class Mission1");
            text.AppendLine("    {");
            text.AppendLine("        template = \"DayZ_Epoch_11.Chernarus\";");
            text.AppendLine("        difficulty = \"veteran\";");
            text.AppendLine("    };");
            text.AppendLine("};");
            return text.ToString();
        }

        private static string StockBasic()
        {
            return "MinBandwidth = 131072;" + Environment.NewLine
                + "MaxBandwidth = 2097152000;" + Environment.NewLine
                + "MaxMsgSend = 256;" + Environment.NewLine
                + "MaxSizeGuaranteed = 512;" + Environment.NewLine
                + "MaxSizeNonguaranteed = 256;" + Environment.NewLine
                + "MinErrorToSendNear = 0.029999999;" + Environment.NewLine
                + "MinErrorToSend = 0.003;" + Environment.NewLine
                + "MaxCustomFileSize = 1310720;" + Environment.NewLine
                + "adapter = -1;" + Environment.NewLine
                + "3D_Performance = 1;" + Environment.NewLine
                + "Resolution_Bpp = 32;" + Environment.NewLine;
        }

        private static void SyncConfig(string path, string hostname, int slots, int port)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string[] lines = File.ReadAllLines(path);
            for (int i = 0; i < lines.Length; i++)
            {
                string key = CfgKey(lines[i]);
                if (key == null)
                {
                    continue;
                }

                if (key.Equals("hostname", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "hostname = \"" + hostname + "\";";
                }
                else if (key.Equals("maxPlayers", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "maxPlayers = " + slots.ToString(CultureInfo.InvariantCulture) + ";";
                }
                else if (key.Equals("steamport", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "steamport = " + (port + 2).ToString(CultureInfo.InvariantCulture) + ";";
                }
                else if (key.Equals("steamqueryport", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = "steamqueryport = " + (port + 1).ToString(CultureInfo.InvariantCulture) + ";";
                }
            }

            File.WriteAllLines(path, lines);
        }

        private static string CfgKey(string line)
        {
            string trimmed = line.Trim();
            int eq = trimmed.IndexOf('=');
            if (eq <= 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(";", StringComparison.Ordinal))
            {
                return null;
            }

            return trimmed.Substring(0, eq).Trim();
        }
    }
}
