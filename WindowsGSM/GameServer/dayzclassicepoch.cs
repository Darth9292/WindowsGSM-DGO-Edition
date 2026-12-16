using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZClassic;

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
        // Game, query, Steam, and BattlEye RCon. Query is the game port plus 1, because Arma 2 binds that port itself.
        // Steam is the game port plus 2. RCon is the game port plus 3.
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
            var modLine = new StringBuilder();
            modLine.Append(setup.ClientMod).Append(';').Append(setup.ServerMod).Append(';');
            foreach (string folder in mods.Folders)
            {
                modLine.Append(Path.Combine(root, folder)).Append(';');
            }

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
            string profileNote = ClassicServer.EnsureProfile(setup.Profiles, "server");
            string runtime = ClassicServer.PrepareRuntime(root);
            string battleye = ClassicServer.PlaceBattlEye(root, setup.BattlEye);
            args.Append(" -malloc=system");
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            Notice = "Game UDP " + port + ", query UDP " + query + ", Steam UDP " + (port + 2) + ", BattlEye RCon UDP " + (port + 3) + ". Steam app 33930. Players join from DayZ Launcher with DayZ Epoch 1.0.7.1. The admin password is configs\\epoch-admin.txt. Settings, the hive, launcher mods, and RCon are in DayZ Epoch Tools.";
            Notice += listen.Length > 0
                ? " Listening on " + listen + "."
                : " No IP is set, so Arma 2 picks an adapter. The DayZ servers on this machine are started with -ip.";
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
                return Dedicated.Launch(_serverData.ServerID, exe, args.ToString(), root, false, false, true);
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
            hostname = Clean(hostname);
            if (hostname.Length == 0)
            {
                hostname = "DayZ Epoch";
            }

            string password = ReadPlain(existing, "password", string.Empty);
            string savedAdmin = ReadPlain(existing, "passwordAdmin", string.Empty);
            if (savedAdmin.Length > 0)
            {
                admin = savedAdmin;
            }

            admin = Clean(admin);
            if (admin.Length == 0)
            {
                admin = "changeme";
            }

            string mission = ClassToken(ReadPlain(existing, "template", "DayZ_Epoch_11.Chernarus"));
            if (mission.Length == 0)
            {
                mission = "DayZ_Epoch_11.Chernarus";
            }

            string difficulty = ClassToken(ReadPlain(existing, "difficulty", "veteran"));
            if (difficulty.Length == 0)
            {
                difficulty = "veteran";
            }

            var text = new StringBuilder();
            Quote(text, "hostname", hostname);
            Quote(text, "password", password);
            Quote(text, "passwordAdmin", admin);
            Number(text, "maxPlayers", slots);
            Number(text, "steamport", port + 2);
            Number(text, "steamqueryport", query);
            text.AppendLine();
            text.AppendLine(Motd(existing));
            Number(text, "motdInterval", ReadInt(existing, "motdInterval", 0));
            text.AppendLine();
            Quote(text, "logFile", Or(ReadPlain(existing, "logFile", "server_log.txt"), "server_log.txt"));
            Number(text, "voteThreshold", ReadInt(existing, "voteThreshold", 2));
            Number(text, "voteMissionPlayers", ReadInt(existing, "voteMissionPlayers", 999));
            Quote(text, "timeStampFormat", Or(ReadPlain(existing, "timeStampFormat", "short"), "short"));
            text.AppendLine();
            Number(text, "vonCodecQuality", ReadInt(existing, "vonCodecQuality", 11));
            Number(text, "disableVoN", ReadInt(existing, "disableVoN", 0));
            Number(text, "kickduplicate", ReadInt(existing, "kickduplicate", 1));
            Number(text, "verifySignatures", ReadInt(existing, "verifySignatures", 2));
            Number(text, "persistent", ReadInt(existing, "persistent", 1));
            Number(text, "BattlEye", ReadInt(existing, "BattlEye", 1));
            Quote(text, "doubleIdDetected", ReadPlain(existing, "doubleIdDetected", string.Empty));
            text.AppendLine();
            Quote(text, "onUserConnected", ReadPlain(existing, "onUserConnected", string.Empty));
            Quote(text, "onUserDisconnected", ReadPlain(existing, "onUserDisconnected", string.Empty));
            Quote(text, "onUnsignedData", Or(ReadPlain(existing, "onUnsignedData", "kick (_this select 0)"), "kick (_this select 0)"));
            Quote(text, "onHackedData", Or(ReadPlain(existing, "onHackedData", "kick (_this select 0)"), "kick (_this select 0)"));
            Quote(text, "onDifferentData", ReadPlain(existing, "onDifferentData", string.Empty));
            text.AppendLine();
            Quote(text, "regularCheck", ReadPlain(existing, "regularCheck", string.Empty));
            Number(text, "requiredBuild", ReadInt(existing, "requiredBuild", 144629));
            text.AppendLine("class Missions");
            text.AppendLine("{");
            text.AppendLine("    class Mission1");
            text.AppendLine("    {");
            text.Append("        template = \"").Append(mission).AppendLine("\";");
            text.Append("        difficulty = \"").Append(difficulty).AppendLine("\";");
            text.AppendLine("    };");
            text.AppendLine("};");
            return text.ToString();
        }

        private static string Motd(string path)
        {
            var parts = new List<string>();
            foreach (string raw in (ClassicServer.ReadMotd(path) ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                string line = Clean(raw);
                if (line.Length > 0)
                {
                    parts.Add("\"" + line + "\"");
                }
            }

            if (parts.Count == 0)
            {
                parts.Add("\"DayZ Epoch\"");
                parts.Add("\"Have fun!\"");
            }

            return "motd[] = {" + string.Join(",", parts.ToArray()) + "};";
        }

        private static string ReadPlain(string path, string key, string fallback)
        {
            string value = ClassicServer.ReadValue(path, key);
            if (value == null)
            {
                value = fallback;
            }

            return Clean(value);
        }

        private static int ReadInt(string path, string key, int fallback)
        {
            int value;
            if (!int.TryParse(ClassicServer.ReadValue(path, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return fallback;
            }

            return value;
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        private static string Clean(string value)
        {
            return (value ?? string.Empty).Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        }

        private static string ClassToken(string value)
        {
            return (value ?? string.Empty).Replace("{", string.Empty).Replace("}", string.Empty).Replace(";", string.Empty).Trim();
        }

        private static void Quote(StringBuilder text, string key, string value)
        {
            text.Append(key).Append(" = \"").Append(value ?? string.Empty).AppendLine("\";");
        }

        private static void Number(StringBuilder text, string key, int value)
        {
            text.Append(key).Append(" = ").Append(value.ToString(CultureInfo.InvariantCulture)).AppendLine(";");
        }

        private static void SyncConfig(string path, string hostname, int slots, int port, int query)
        {
            ClassicServer.WriteRuntime(path, hostname, slots, port + 2, query, "steamport", "steamqueryport");
        }
    }
}
