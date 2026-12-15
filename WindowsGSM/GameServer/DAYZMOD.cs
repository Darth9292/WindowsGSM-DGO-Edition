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
    /// Arma II: DayZ Mod. The dedicated server is Operation Arrowhead.
    /// Steam app 224580 is the mod players launch, and it is installed into that same folder.
    /// The first start fetches the official 1.9.0 hive and can run a local database for it.
    /// </summary>
    class DAYZMOD
    {
        private readonly ServerConfig _serverData;

        // Arma 2 first, then Operation Arrowhead, then the dedicated server exe, then the mod.
        // Installing Arma 2 after Operation Arrowhead overwrites the server files.
        private static readonly string[] Apps = { "33910", "33930", "33935", "224580" };

        public string Error;
        public string Notice;

        public const string FullName = "Arma 2: DayZ Mod";
        public string StartPath = "arma2oaserver.exe";
        public bool AllowsEmbedConsole = false;
        // Game, Steam, query, and BattlEye RCon. RCon is the game port plus 3.
        public int PortIncrements = 4;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = false;

        public string Port = "2302";
        public string QueryPort = "2304";
        public string Defaultmap = "dayz.chernarus";
        public string Maxplayers = "50";
        public string Additional = string.Empty;
        public string AppId = "33935";

        public DAYZMOD(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            WriteAppId(root);
            string adminPath = ServerPath.GetServersConfigs(_serverData.ServerID, "dayzmod-admin.txt");
            if (string.IsNullOrWhiteSpace(Dedicated.ReadSecret(adminPath)))
            {
                Dedicated.WriteSecret(adminPath, Dedicated.Token(10));
            }

            WriteHiveTemplate(ServerPath.GetServersConfigs(_serverData.ServerID, "dayzmod-hive.txt"));
            DayZClassicMods.EnsureList(_serverData.ServerID);
            string config = OutsideFile(_serverData.ServerID, "server.cfg");
            if (!File.Exists(config))
            {
                int port = Dedicated.Number(_serverData.ServerPort, 2302);
                File.WriteAllText(config, StockConfig(_serverData.ServerName, Dedicated.Number(_serverData.ServerMaxPlayer, 50), port, Dedicated.ReadSecret(adminPath), FindMission(root)), new UTF8Encoding(false));
            }

            string basic = OutsideFile(_serverData.ServerID, "basic.cfg");
            if (!File.Exists(basic))
            {
                File.WriteAllText(basic, StockBasic(), new UTF8Encoding(false));
            }

            EnsureMissionConfig(root);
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

            string dayz = ModFolder(root, "dayz");
            if (dayz == null)
            {
                Error = "The DayZ Mod folder is missing. Install needs Arma 2, Operation Arrowhead, and Arma II: DayZ Mod (224580) on the SteamCMD account.";
                return null;
            }

            WriteAppId(root);
            int port = Dedicated.Number(_serverData.ServerPort, 2302);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 50);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Mod" : _serverData.ServerName.Replace("\"", string.Empty);
            CreateServerCFG();
            string setup = await DayZModSetup.Prepare(_serverData.ServerID, root, port);
            string config = OutsideFile(_serverData.ServerID, "server.cfg");
            string basic = OutsideFile(_serverData.ServerID, "basic.cfg");
            if (!File.Exists(config))
            {
                string admin = Dedicated.ReadSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "dayzmod-admin.txt"));
                File.WriteAllText(config, StockConfig(name, slots, port, admin, FindMission(root)), new UTF8Encoding(false));
            }

            if (!File.Exists(basic))
            {
                File.WriteAllText(basic, StockBasic(), new UTF8Encoding(false));
            }

            SyncConfig(config, name, slots, port);
            EnsureMissionConfig(root);
            ApplyHive(root);
            DayZModSetup.PublishIni(_serverData.ServerID, root);
            DayZClassicMods.Loaded mods = await DayZClassicMods.Apply(_serverData.ServerID, root);

            string hive = ModFolder(root, "hive");
            var args = new StringBuilder();
            args.Append("-mod=");
            if (hive != null)
            {
                args.Append(hive).Append(';');
            }

            args.Append(dayz);
            foreach (string folder in mods.Folders)
            {
                args.Append(';').Append(folder);
            }
            string profile = Profile(_serverData.ServerID);
            args.Append(" -port=").Append(port.ToString(CultureInfo.InvariantCulture));
            args.Append(" \"-config=").Append(config).Append('"');
            args.Append(" \"-cfg=").Append(basic).Append('"');
            args.Append(" \"-profiles=").Append(profile).Append('"');
            args.Append(" -name=dayzmod");
            args.Append(" \"-BEpath=").Append(Path.Combine(profile, "BattlEye")).Append('"');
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

            Notice = "Game UDP " + port + ", Steam UDP " + (port + 1) + ", query UDP " + (port + 2) + ", BattlEye RCon UDP " + (port + 3) + ". Players launch Arma II: DayZ Mod from Steam. The admin password is configs\\dayzmod-admin.txt.";
            if (!string.IsNullOrWhiteSpace(setup))
            {
                Notice += " " + setup;
            }

            if (!string.IsNullOrWhiteSpace(mods.Notice))
            {
                Notice += " " + mods.Notice;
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

            if (ModFolder(root, "dayz") == null)
            {
                Error = "Arma II: DayZ Mod (224580) did not install. The SteamCMD account needs to own Arma 2 and Operation Arrowhead.";
                return false;
            }

            return true;
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find arma2oaserver.exe";
            return File.Exists(Path.Combine(path, StartPath));
        }

        internal static string Profile(string serverId)
        {
            string path = ServerPath.GetServers(serverId, "dayzmod-config");
            Directory.CreateDirectory(path);
            return path;
        }

        private static string OutsideFile(string serverId, string name)
        {
            string current = Path.Combine(Profile(serverId), name);
            string old = Path.Combine(ServerPath.GetServersServerFiles(serverId), name);
            if (!File.Exists(current) && File.Exists(old))
            {
                File.Move(old, current);
            }
            else if (File.Exists(old))
            {
                try
                {
                    File.Delete(old);
                }
                catch
                {
                }
            }

            return current;
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private static void WriteAppId(string root)
        {
            Directory.CreateDirectory(root);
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
            text.AppendLine("Database=dayzmod");
            text.AppendLine("Username=dayzhivemind");
            text.AppendLine("Password=");
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        private static string StockConfig(string hostname, int slots, int port, string admin, string mission)
        {
            if (string.IsNullOrWhiteSpace(hostname))
            {
                hostname = "DayZ Mod";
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
            text.Append("steamPort = ").Append((port + 1).ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            text.Append("steamQueryPort = ").Append((port + 2).ToString(CultureInfo.InvariantCulture)).AppendLine(";");
            text.AppendLine("verifySignatures = 2;");
            text.AppendLine("BattlEye = 1;");
            text.AppendLine("disableVoN = 0;");
            text.AppendLine("vonCodecQuality = 10;");
            text.AppendLine("persistent = 1;");
            text.AppendLine("motd[] = {\"DayZ Mod\"};");
            text.AppendLine("motdInterval = 0;");
            text.AppendLine("class Missions");
            text.AppendLine("{");
            text.AppendLine("    class DayZ");
            text.AppendLine("    {");
            text.Append("        template = \"").Append(mission).AppendLine("\";");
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
                if (key == "hostname")
                {
                    lines[i] = "hostname = \"" + hostname + "\";";
                }
                else if (key == "maxPlayers")
                {
                    lines[i] = "maxPlayers = " + slots.ToString(CultureInfo.InvariantCulture) + ";";
                }
                else if (key == "steamPort")
                {
                    lines[i] = "steamPort = " + (port + 1).ToString(CultureInfo.InvariantCulture) + ";";
                }
                else if (key == "steamQueryPort")
                {
                    lines[i] = "steamQueryPort = " + (port + 2).ToString(CultureInfo.InvariantCulture) + ";";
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

        private void ApplyHive(string root)
        {
            string settings = ServerPath.GetServersConfigs(_serverData.ServerID, "dayzmod-hive.txt");
            WriteHiveTemplate(settings);
            var values = ReadKeys(settings);
            string profile = Profile(_serverData.ServerID);
            string destination = Path.Combine(profile, "HiveExt.ini");
            string old = Path.Combine(root, "dayzmod", "HiveExt.ini");
            if (!File.Exists(destination) && File.Exists(old))
            {
                File.Move(old, destination);
            }

            if (!File.Exists(destination))
            {
                string shipped = FindHiveIni(root);
                if (shipped != null)
                {
                    File.Copy(shipped, destination);
                }
                else
                {
                    File.WriteAllText(destination, "[Database]" + Environment.NewLine + "Type = MySql" + Environment.NewLine, new UTF8Encoding(false));
                }
            }

            SetIni(destination, "Type", "MySql", false);
            SetIni(destination, "Host", Value(values, "Host", "127.0.0.1"));
            SetIni(destination, "Port", Value(values, "Port", "3316"));
            SetIni(destination, "Database", Value(values, "Database", "dayzmod"));
            SetIni(destination, "Username", Value(values, "Username", "dayzhivemind"));
            SetIni(destination, "Password", Value(values, "Password", string.Empty));
        }

        private static string Value(Dictionary<string, string> values, string key, string fallback)
        {
            string found;
            if (values != null && values.TryGetValue(key, out found))
            {
                return found ?? string.Empty;
            }

            return fallback;
        }

        private static Dictionary<string, string> ReadKeys(string path)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path))
            {
                return values;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }

            return values;
        }

        private static void SetIni(string path, string key, string value, bool overwrite = true)
        {
            var lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path) : new string[0]);
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                if (CfgKey(lines[i]) == key)
                {
                    if (overwrite)
                    {
                        lines[i] = key + " = " + (value ?? string.Empty);
                    }

                    found = true;
                    break;
                }
            }

            if (!found)
            {
                int insert = 0;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().Equals("[Database]", StringComparison.OrdinalIgnoreCase))
                    {
                        insert = i + 1;
                        break;
                    }
                }

                lines.Insert(insert, key + " = " + (value ?? string.Empty));
            }

            File.WriteAllLines(path, lines.ToArray());
        }

        private static string FindHiveIni(string root)
        {
            string hive = ModFolder(root, "hive");
            if (hive == null)
            {
                return null;
            }

            string path = Path.Combine(root, hive, "HiveExt.ini");
            return File.Exists(path) ? path : null;
        }

        private static void EnsureMissionConfig(string root)
        {
            foreach (string dir in MissionDirs(root))
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (string mission in Directory.GetDirectories(dir))
                {
                    string dist = Path.Combine(mission, "config_dist.sqf");
                    string config = Path.Combine(mission, "config.sqf");
                    if (File.Exists(dist) && !File.Exists(config))
                    {
                        File.Copy(dist, config);
                    }
                }
            }
        }

        private static string FindMission(string root)
        {
            string packed = null;
            foreach (string dir in MissionDirs(root))
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (string entry in Directory.GetFileSystemEntries(dir))
                {
                    string name = Path.GetFileName(entry);
                    bool pbo = name.EndsWith(".pbo", StringComparison.OrdinalIgnoreCase);
                    if (pbo)
                    {
                        name = name.Substring(0, name.Length - 4);
                    }

                    if (!name.StartsWith("dayz", StringComparison.OrdinalIgnoreCase) || name.IndexOf("chernarus", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    if (!pbo && File.Exists(Path.Combine(entry, "mission.sqm")))
                    {
                        return name;
                    }

                    if (packed == null)
                    {
                        packed = name;
                    }
                }
            }

            return packed ?? "dayz.chernarus";
        }

        private static IEnumerable<string> MissionDirs(string root)
        {
            yield return Path.Combine(root, "MPMissions");
            string dayz = ModFolder(root, "dayz");
            if (dayz != null)
            {
                yield return Path.Combine(root, dayz, "MPMissions");
            }
        }

        internal static string ModFolder(string root, string word)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            string exact = null;
            string loose = null;
            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (name.Length < 2 || name[0] != '@')
                {
                    continue;
                }

                if (string.Equals(name, "@" + word, StringComparison.OrdinalIgnoreCase))
                {
                    exact = name;
                    break;
                }

                if (loose == null && name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0 && name.IndexOf("epoch", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    loose = name;
                }
            }

            return exact ?? loose;
        }
    }
}
