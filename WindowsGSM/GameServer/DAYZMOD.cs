using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZClassic;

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
        public bool AllowsEmbedConsole = true;
        // Query is the game port plus 1, because Arma 2 binds that port itself. Steam is the game port plus 2.
        // BattlEye RCon uses the game port. The extra slots stay reserved so the next server stays off query and Steam.
        public int PortIncrements = 4;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = false;

        public string Port = "2302";
        public string QueryPort = "2303";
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
            int port = Dedicated.Number(_serverData.ServerPort, 2302);
            int query = ClassicServer.ApplyQuery(_serverData, port);
            // An unquoted mission name makes Arma stop with "'.': ';' encountered instead of '='".
            // Rewriting each start repairs a file that was already on disk.
            File.WriteAllText(config, StockConfig(config, _serverData.ServerName, Dedicated.Number(_serverData.ServerMaxPlayer, 50), port, query, Dedicated.ReadSecret(adminPath), FindMission(root)), new UTF8Encoding(false));

            ClassicServer.WriteBasic(OutsideFile(_serverData.ServerID, "basic.cfg"));
            DayZModSetup.WriteBattlEye(_serverData.ServerID, Path.Combine(Profile(_serverData.ServerID), "BattlEye"), port);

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
            int storedQuery = Dedicated.Number(_serverData.ServerQueryPort, 0);
            int query = ClassicServer.ApplyQuery(_serverData, port);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 50);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Mod" : _serverData.ServerName.Replace("\"", string.Empty);
            CreateServerCFG();
            DayZModSetup.Result setup = await DayZModSetup.Prepare(_serverData.ServerID, root, port);
            if (setup == null || !string.IsNullOrWhiteSpace(setup.Error))
            {
                Error = setup == null ? "DayZ Mod setup did not finish." : setup.Error;
                return null;
            }

            string config = OutsideFile(_serverData.ServerID, "server.cfg");
            string basic = OutsideFile(_serverData.ServerID, "basic.cfg");
            if (!File.Exists(config))
            {
                string admin = Dedicated.ReadSecret(ServerPath.GetServersConfigs(_serverData.ServerID, "dayzmod-admin.txt"));
                File.WriteAllText(config, StockConfig(config, name, slots, port, query, admin, FindMission(root)), new UTF8Encoding(false));
            }

            ClassicServer.WriteBasic(basic);

            SyncConfig(config, name, slots, port, query);
            EnsureMissionConfig(root);
            ApplyHive(root);
            DayZModSetup.PublishIni(_serverData.ServerID, root);
            DayZClassicMods.Loaded mods = await DayZClassicMods.Apply(_serverData.ServerID, root);

            string hive = ModFolder(root, "hive");
            string launchParam = _serverData.ServerParam;
            string modLine = DayZModLine(dayz, hive, mods.Folders, ref launchParam);
            var args = new StringBuilder();
            args.Append("\"-mod=").Append(modLine).Append('"');
            string profile = Profile(_serverData.ServerID);
            string repair = await ClassicServer.RepairWorld(_serverData.ServerID, root, loginAnonymous);
            string profileNote = ClassicServer.EnsureProfile(profile, "dayzmod");
            args.Append(" -port=").Append(port.ToString(CultureInfo.InvariantCulture));
            string listen = string.IsNullOrWhiteSpace(_serverData.ServerIP) ? string.Empty : _serverData.ServerIP.Trim();
            if (listen.Length > 0)
            {
                args.Append(" -ip=").Append(listen);
            }
            args.Append(" \"-config=").Append(config).Append('"');
            args.Append(" \"-cfg=").Append(basic).Append('"');
            args.Append(" \"-profiles=").Append(profile).Append('"');
            args.Append(" -name=dayzmod");
            args.Append(" \"-BEpath=").Append(Path.Combine(profile, "BattlEye")).Append('"');
            string runtime = ClassicServer.PrepareRuntime(root);
            string battleye = ClassicServer.PlaceBattlEye(root, Path.Combine(profile, "BattlEye"));
            bool emptyWorld = ClassicServer.HasPbo(root, "empty.pbo");
            args.Append(" -malloc=system");
            if (emptyWorld)
            {
                args.Append(" -world=empty");
            }
            if (!string.IsNullOrWhiteSpace(launchParam))
            {
                args.Append(' ').Append(launchParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ", Steam UDP " + (port + 2) + ", BattlEye RCon UDP " + ClassicServer.RconPort(port).ToString(CultureInfo.InvariantCulture) + ". Mods load as " + modLine.TrimEnd(';') + ". Steam app 224580. Players launch Arma II: DayZ Mod 1.9.0 from Steam. The admin password is configs\\dayzmod-admin.txt. Settings, the hive, mods, and RCon are in DayZ Mod Tools.";
            Notice += listen.Length > 0
                ? " Listening on " + listen + "."
                : " No IP is set, so Arma 2 picks an adapter.";
            Notice += " BattlEye RCon uses the game port. This server does not open a separate RCon socket.";
            string rconNote = ClassicServer.RconPasswordNote(_serverData.ServerID, FullName);
            if (!string.IsNullOrWhiteSpace(rconNote))
            {
                Notice += " " + rconNote;
            }
            string lifted = ClassicServer.LiftNote(port, storedQuery, query);
            if (!string.IsNullOrWhiteSpace(lifted))
            {
                Notice += " " + lifted;
            }
            if (!string.IsNullOrWhiteSpace(setup.Notice))
            {
                Notice += " " + setup.Notice;
            }

            if (!string.IsNullOrWhiteSpace(mods.Notice))
            {
                Notice += " " + mods.Notice;
            }

            string steamClient = ClassicServer.DropSteamClient(root);
            if (!string.IsNullOrWhiteSpace(steamClient))
            {
                Notice += " " + steamClient;
            }

            if (!string.IsNullOrWhiteSpace(repair))
            {
                Notice += " " + repair;
            }

            if (!string.IsNullOrWhiteSpace(profileNote))
            {
                Notice += " " + profileNote;
            }

            if (!string.IsNullOrWhiteSpace(runtime))
            {
                Notice += " " + runtime;
            }

            if (!string.IsNullOrWhiteSpace(battleye))
            {
                Notice += " " + battleye;
            }

            if (!emptyWorld)
            {
                Notice += " empty.pbo was not found, so the server starts without -world=empty.";
            }

            try
            {
                Process process = Dedicated.LaunchInConsole(_serverData.ServerID, exe, args.ToString(), root, true);
                if (AllowsEmbedConsole && process != null)
                {
                    ClassicConsole.Follow(process, profile, _serverData.ServerID);
                }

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
            return Task.CompletedTask;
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
            if (result.Item1 != null)
            {
                await Task.Run(() => result.Item1.WaitForExit());
            }

            if (!string.IsNullOrWhiteSpace(result.Item2))
            {
                Error = result.Item2;
                return result.Item1;
            }

            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            string hive = await DayZModSetup.RefreshInstalled(_serverData.ServerID, root);
            if (!string.IsNullOrWhiteSpace(hive))
            {
                Error = hive;
                return null;
            }

            DayZClassicMods.Loaded loaded = await DayZClassicMods.Apply(_serverData.ServerID, root);
            if (!string.IsNullOrWhiteSpace(loaded.Notice))
            {
                Notice = loaded.Notice;
            }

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
            if (!File.Exists(Path.Combine(path, StartPath)))
            {
                Error = "Invalid Path! Fail to find arma2oaserver.exe";
                return false;
            }

            if (ModFolder(path, "dayz") == null)
            {
                Error = "Invalid Path! Arma II: DayZ Mod (224580) is missing from that folder.";
                return false;
            }

            return true;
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

        private static string StockConfig(string existing, string hostname, int slots, int port, int query, string admin, string mission)
        {
            return ClassicSettings.Compose(false, existing, hostname, slots, port, query, admin, mission, null, false);
        }

        /// <summary>
        /// DayZ Mod loads the Steam client pack, then the hive, then any extra packs.
        /// A -mod in the extra launch parameters is merged into that order.
        /// </summary>
        private static string DayZModLine(string clientMod, string hiveMod, IList<string> extras, ref string launchParam)
        {
            var parts = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddMod(parts, seen, clientMod);
            AddMod(parts, seen, hiveMod);
            if (extras != null)
            {
                foreach (string folder in extras)
                {
                    AddMod(parts, seen, folder);
                }
            }

            foreach (string folder in ModsInParameter(launchParam))
            {
                AddMod(parts, seen, folder);
            }

            launchParam = StripModParameter(launchParam);
            return string.Join(";", parts.ToArray()) + ";";
        }

        private static void AddMod(List<string> parts, HashSet<string> seen, string entry)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                return;
            }

            string trimmed = entry.Trim().TrimEnd('\\', '/');
            if (trimmed.Length == 0)
            {
                return;
            }

            string key = ModKey(trimmed);
            if (!seen.Add(key))
            {
                return;
            }

            parts.Add(trimmed);
        }

        private static string ModKey(string entry)
        {
            int slash = Math.Max(entry.LastIndexOf('\\'), entry.LastIndexOf('/'));
            return slash >= 0 ? entry.Substring(slash + 1) : entry;
        }

        private static IEnumerable<string> ModsInParameter(string param)
        {
            if (string.IsNullOrWhiteSpace(param))
            {
                yield break;
            }

            foreach (Match match in Regex.Matches(param, "-mod=(?:\"(?<m>[^\"]*)\"|(?<m>\\S+))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                string value = match.Groups["m"].Value;
                foreach (string part in value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    yield return part.Trim();
                }
            }
        }

        private static string StripModParameter(string param)
        {
            if (string.IsNullOrWhiteSpace(param))
            {
                return string.Empty;
            }

            string stripped = Regex.Replace(param, "-mod=(?:\"[^\"]*\"|\\S+)", " ", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            return Regex.Replace(stripped, "[ \\t]{2,}", " ").Trim();
        }

        private static void SyncConfig(string path, string hostname, int slots, int port, int query)
        {
            ClassicServer.WriteRuntime(path, hostname, slots, port + 2, query, "steamPort", "steamQueryPort");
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
