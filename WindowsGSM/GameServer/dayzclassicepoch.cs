using System;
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
    /// Arma 2 DayZ Epoch DGO Edition 1.0.7.3. The dedicated server is Operation Arrowhead.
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
        public bool AllowsEmbedConsole = true;
        // Query is the game port plus 1, because Arma 2 binds that port itself. Steam is the game port plus 2.
        // BattlEye RCon uses the game port. The extra slots stay reserved so the next server stays off query and Steam.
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
            int port = Dedicated.Number(_serverData.ServerPort, 2302);
            int query = ClassicServer.ApplyQuery(_serverData, port);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Epoch" : _serverData.ServerName;
            string config = Path.Combine(Profile(_serverData.ServerID), "chernarus.cfg");
            // An unquoted mission name makes Arma stop with "'.': ';' encountered instead of '='".
            // Rewriting each start repairs a file that was already on disk.
            File.WriteAllText(config, StockConfig(config, name, Dedicated.Number(_serverData.ServerMaxPlayer, 50), port, query, Dedicated.ReadSecret(adminPath)), new UTF8Encoding(false));
            ClassicServer.WriteBasic(Path.Combine(Profile(_serverData.ServerID), "basic.cfg"));

            DayZEpochSetup.WriteBattlEye(_serverData.ServerID, Path.Combine(Profile(_serverData.ServerID), "BattlEye"), port);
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
            int storedQuery = Dedicated.Number(_serverData.ServerQueryPort, 0);
            int query = ClassicServer.ApplyQuery(_serverData, port);
            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 50);
            string name = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "DayZ Epoch" : Clean(_serverData.ServerName);
            CreateServerCFG();
            DayZEpochSetup.Result setup = await DayZEpochSetup.Prepare(_serverData.ServerID, root, port);
            if (setup == null || !string.IsNullOrWhiteSpace(setup.Error))
            {
                Error = setup == null ? "Epoch setup did not finish." : setup.Error;
                return null;
            }

            SyncConfig(setup.Config, name, slots, port, query);
            DayZClassicMods.Loaded mods = await DayZClassicMods.Apply(_serverData.ServerID, root, DayZClassicMods.ListPath(_serverData.ServerID, true));
            string launchParam = _serverData.ServerParam;
            string modLine = EpochModLine(setup.ClientMod, setup.ServerMod, mods.Folders, ref launchParam);

            var args = new StringBuilder();
            args.Append("\"-mod=").Append(modLine).Append('"');
            args.Append(" -port=").Append(port.ToString(CultureInfo.InvariantCulture));
            string listen = string.IsNullOrWhiteSpace(_serverData.ServerIP) ? string.Empty : _serverData.ServerIP.Trim();
            if (listen.Length > 0)
            {
                args.Append(" -ip=").Append(listen);
            }
            args.Append(" \"-config=").Append(setup.Config).Append('"');
            args.Append(" \"-cfg=").Append(setup.Basic).Append('"');
            args.Append(" \"-profiles=").Append(setup.Profiles).Append('"');
            args.Append(" -name=server");
            args.Append(" \"-BEpath=").Append(setup.BattlEye).Append('"');
            // system keeps HiveExt's tbbmalloc.dll from becoming the game allocator. The official Epoch launch does not preload a world; the host is created first.
            string repair = await ClassicServer.RepairWorld(_serverData.ServerID, root, loginAnonymous);
            string steamClient = ClassicServer.DropSteamClient(root);
            string profileNote = ClassicServer.EnsureProfile(setup.Profiles, "server");
            string runtime = ClassicServer.PrepareRuntime(root);
            string battleye = ClassicServer.PlaceBattlEye(root, setup.BattlEye);
            args.Append(" -malloc=system");
            if (!string.IsNullOrWhiteSpace(launchParam))
            {
                args.Append(' ').Append(launchParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ", Steam UDP " + (port + 2) + ", BattlEye RCon UDP " + ClassicServer.RconPort(port).ToString(CultureInfo.InvariantCulture) + ". Mods load as " + modLine.TrimEnd(';') + ". @DayZ_Epoch_Server is last so its scripts stay in charge. Steam app 33930. Players join with DayZ Epoch DGO Edition 1.0.7.3. The admin password is configs\\epoch-admin.txt. Settings, the hive, launcher mods, and RCon are in DayZ Epoch Tools.";
            Notice += listen.Length > 0
                ? " Listening on " + listen + "."
                : " No IP is set, so Arma 2 picks an adapter. The DayZ servers on this machine are started with -ip.";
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

            try
            {
                EpochBug.Collect(_serverData.ServerID);
                Process process = Dedicated.LaunchInConsole(_serverData.ServerID, exe, args.ToString(), root, true);
                if (AllowsEmbedConsole && process != null)
                {
                    ClassicConsole.Follow(process, setup.Profiles, _serverData.ServerID);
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
            string mods = await DayZEpochSetup.RefreshInstalled(_serverData.ServerID, root);
            if (!string.IsNullOrWhiteSpace(mods))
            {
                Error = mods;
                return null;
            }

            DayZClassicMods.Loaded loaded = await DayZClassicMods.Apply(_serverData.ServerID, root, DayZClassicMods.ListPath(_serverData.ServerID, true));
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
            // Operation Arrowhead ships 33930. 224580 is the DayZ Mod app, which is not installed for Epoch, and the server stops after Connected to Steam servers.
            File.WriteAllText(Path.Combine(root, "steam_appid.txt"), "33930", new UTF8Encoding(false));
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

        private static string StockConfig(string existing, string hostname, int slots, int port, int query, string admin)
        {
            return ClassicSettings.Compose(true, existing, hostname, slots, port, query, admin, "DayZ_Epoch_11.Chernarus", null, false);
        }

        /// <summary>
        /// Epoch loads the client pack, then any extra packs, then the server pack.
        /// A -mod in the extra launch parameters is merged into that order.
        /// </summary>
        private static string EpochModLine(string clientMod, string serverMod, IList<string> extras, ref string launchParam)
        {
            var parts = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddMod(parts, seen, clientMod, serverMod);
            if (extras != null)
            {
                foreach (string folder in extras)
                {
                    AddMod(parts, seen, folder, serverMod);
                }
            }

            foreach (string folder in ModsInParameter(launchParam))
            {
                AddMod(parts, seen, folder, serverMod);
            }

            AddMod(parts, seen, serverMod, null);
            launchParam = StripModParameter(launchParam);
            return string.Join(";", parts.ToArray()) + ";";
        }

        private static void AddMod(List<string> parts, HashSet<string> seen, string entry, string reservedServer)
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
            if (reservedServer != null && key.Equals(ModKey(reservedServer), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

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

        private static string Clean(string value)
        {
            return (value ?? string.Empty).Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        }

        private static void SyncConfig(string path, string hostname, int slots, int port, int query)
        {
            ClassicServer.WriteRuntime(path, hostname, slots, port + 2, query, "steamport", "steamqueryport");
        }
    }
}
