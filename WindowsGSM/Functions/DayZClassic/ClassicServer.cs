using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsGSM.GameServer;
using WindowsGSM.Installer;

namespace WindowsGSM.Functions.DayZClassic
{
    /// <summary>
    /// Shared paths, the query port, and the config files
    /// for Arma 2 DayZ Mod and DayZ Epoch.
    /// </summary>
    internal static class ClassicServer
    {
        private static readonly Regex MotdPattern = new Regex(@"motd\s*\[\s*\]\s*=\s*\{([^}]*)\}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex QuotedPattern = new Regex("\"([^\"]*)\"", RegexOptions.Compiled);

        public static bool IsMod(string game)
        {
            return game == DAYZMOD.FullName;
        }

        public static bool IsEpoch(string game)
        {
            return game == DAYZEPOCH.FullName;
        }

        public static bool IsClassic(string game)
        {
            return IsMod(game) || IsEpoch(game);
        }

        public static string Profile(string serverId, string game)
        {
            return IsEpoch(game) ? DAYZEPOCH.Profile(serverId) : DAYZMOD.Profile(serverId);
        }

        public static string ConfigPath(string serverId, string game)
        {
            string name = IsEpoch(game) ? "chernarus.cfg" : "server.cfg";
            return Path.Combine(Profile(serverId, game), name);
        }

        public static string HivePath(string serverId, string game)
        {
            string name = IsEpoch(game) ? "epoch-hive.txt" : "dayzmod-hive.txt";
            return ServerPath.GetServersConfigs(serverId, name);
        }

        public static string AdminPath(string serverId, string game)
        {
            string name = IsEpoch(game) ? "epoch-admin.txt" : "dayzmod-admin.txt";
            return ServerPath.GetServersConfigs(serverId, name);
        }

        public static string ModsPath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, "dayzmod-mods.txt");
        }

        public static string BattlEyePath(string serverId, string game)
        {
            return Path.Combine(Profile(serverId, game), "BattlEye", "BEServer.cfg");
        }

        /// <summary>
        /// A stop needs the password BattlEye already loaded. The first start writes it from the admin secret.
        /// Arma 2 OA calls BattlEye Init with version 11. This DLL then watches the game port and does not
        /// bind RConPort, so the port written here is the game port and the stop dials that socket.
        /// RConIP is removed. This path does not use it, and 0.0.0.0 did not open a socket.
        /// BattlEye's default RestrictRCon is 1, which blocks kick, ban, and #shutdown, so this writes 0.
        /// </summary>
        public static void FillRconPassword(string serverId, string game, int gamePort)
        {
            string path = BattlEyePath(serverId, game);
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string secretPath = AdminPath(serverId, game);
            string password = Dedicated.ReadSecret(secretPath);
            if (string.IsNullOrWhiteSpace(password))
            {
                password = Dedicated.Token(10);
                Dedicated.WriteSecret(secretPath, password);
            }

            password = password.Trim();
            string portLine = "RConPort " + RconPort(gamePort).ToString(CultureInfo.InvariantCulture);
            var lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path) : new string[0]);
            string logLine = "LogFile " + Path.Combine(directory, "beserver.log");
            bool foundPort = false;
            bool foundPassword = false;
            bool foundRestrict = false;
            bool foundLog = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i] == null ? string.Empty : lines[i].TrimStart();
                if (trimmed.StartsWith("RConPort", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = portLine;
                    foundPort = true;
                }
                else if (trimmed.StartsWith("RConIP", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = null;
                }
                else if (trimmed.StartsWith("LogFile", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = logLine;
                    foundLog = true;
                }
                else if (trimmed.StartsWith("RConPassword", StringComparison.OrdinalIgnoreCase))
                {
                    string rest = trimmed.Substring("RConPassword".Length).Trim();
                    if (rest.Length == 0 || rest.Equals("changeme", StringComparison.OrdinalIgnoreCase) || rest.IndexOf("ChangeMe", StringComparison.Ordinal) >= 0)
                    {
                        lines[i] = "RConPassword " + password;
                    }

                    foundPassword = true;
                }
                else if (trimmed.StartsWith("RestrictRCon", StringComparison.OrdinalIgnoreCase))
                {
                    // BattlEye's default blocks #shutdown. 0 allows it.
                    lines[i] = "RestrictRCon 0";
                    foundRestrict = true;
                }
            }

            lines.RemoveAll(delegate(string line) { return line == null; });
            if (!foundPassword)
            {
                lines.Insert(0, "RConPassword " + password);
            }

            if (!foundPort)
            {
                lines.Add(portLine);
            }

            if (!foundRestrict)
            {
                lines.Add("RestrictRCon 0");
            }

            if (!foundLog)
            {
                lines.Add(logLine);
            }

            File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
            DropActiveConfigs(directory);
            PinConsoleLog(serverId, game);
        }

        /// <summary>
        /// A previous run copies the config to a BEServer_active file and can keep reading that copy.
        /// Removing those copies while the server is stopped makes the next start read BEServer.cfg.
        /// </summary>
        private static void DropActiveConfigs(string directory)
        {
            try
            {
                foreach (string file in Directory.GetFiles(directory, "*_active_*.cfg"))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch (IOException)
                    {
                    }
                    catch (UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (IOException)
            {
            }
        }

        /// <summary>
        /// The profile server_log.txt stopped updating after the first BattlEye start, so later runs
        /// left no record of whether the RCon socket opened. A bare file name can also land beside the
        /// executable. This points logFile at the profile and moves a stuck file out of the way.
        /// </summary>
        private static void PinConsoleLog(string serverId, string game)
        {
            try
            {
                string config = ConfigPath(serverId, game);
                if (!File.Exists(config))
                {
                    return;
                }

                string profile = Profile(serverId, game);
                Directory.CreateDirectory(profile);
                string log = WritableLog(profile);
                string line = "logFile = \"" + log + "\";";
                var lines = new List<string>(File.ReadAllLines(config));
                bool found = false;
                for (int i = 0; i < lines.Count; i++)
                {
                    string trimmed = lines[i] == null ? string.Empty : lines[i].TrimStart();
                    if (trimmed.StartsWith("logFile", StringComparison.OrdinalIgnoreCase))
                    {
                        lines[i] = line;
                        found = true;
                    }
                }

                if (!found)
                {
                    lines.Insert(0, line);
                }

                File.WriteAllLines(config, lines.ToArray(), new UTF8Encoding(false));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static string WritableLog(string profile)
        {
            string main = Path.Combine(profile, "server_log.txt");
            try
            {
                if (File.Exists(main))
                {
                    string previous = Path.Combine(profile, "server_log.prev.txt");
                    if (File.Exists(previous))
                    {
                        File.Delete(previous);
                    }

                    File.Move(main, previous);
                }

                return main;
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return Path.Combine(profile, "server_log-live.txt");
        }

        public static string RconPasswordNote(string serverId, string game)
        {
            string password = Dedicated.ReadSecret(AdminPath(serverId, game));
            if (string.IsNullOrWhiteSpace(password))
            {
                return null;
            }

            password = password.Trim();
            if (password.Length > 32)
            {
                return "The RCon password is longer than 32 characters. BattlEye does not open RCon until it is shorter.";
            }

            for (int i = 0; i < password.Length; i++)
            {
                char c = password[i];
                bool letter = (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');
                bool digit = c >= '0' && c <= '9';
                if (!letter && !digit)
                {
                    return "The RCon password needs letters and numbers only. BattlEye does not open RCon when it contains anything else.";
                }
            }

            return null;
        }

        public static string SteamKey(string game)
        {
            return IsEpoch(game) ? "steamport" : "steamPort";
        }

        public static string QueryKey(string game)
        {
            return IsEpoch(game) ? "steamqueryport" : "steamQueryPort";
        }

        public static int SteamOffset(string game)
        {
            // The query port takes the game port plus 1. Steam takes the next port.
            return 2;
        }

        /// <summary>
        /// Arma 2 OA is game index 0 in BEServer.dll v1.219, and arma2oaserver calls Init with version 11.
        /// That DLL binds its own RCon socket only for game index 2 or higher (DayZ Standalone) or version 16 or higher.
        /// On Arma 2 it watches recvfrom on the game port. Dialing game+4 found no socket.
        /// </summary>
        public static int RconPort(int gamePort)
        {
            if (gamePort < 1)
            {
                gamePort = 2302;
            }

            if (gamePort > 65535)
            {
                return 65535;
            }

            return gamePort;
        }

        /// <summary>
        /// Arma 2 binds the Steam query port to the game port plus 1 and prints that
        /// number as Steam Query Port. A different steamqueryport in the config is ignored.
        /// </summary>
        public static int ResolveQuery(int gamePort, int stored)
        {
            if (gamePort < 1)
            {
                gamePort = 2302;
            }

            int query = gamePort + 1;
            if (query > 65535)
            {
                return 65535;
            }

            return query;
        }

        public static int ApplyQuery(ServerConfig data, int gamePort)
        {
            int stored = Dedicated.Number(data == null ? null : data.ServerQueryPort, 0);
            int query = ResolveQuery(gamePort, stored);
            if (data == null)
            {
                return query;
            }

            string text = query.ToString(CultureInfo.InvariantCulture);
            if (data.ServerQueryPort != text)
            {
                data.ServerQueryPort = text;
                if (!string.IsNullOrWhiteSpace(data.ServerID))
                {
                    ServerConfig.SetSetting(data.ServerID, ServerConfig.SettingName.ServerQueryPort, text);
                }
            }

            return query;
        }

        public static string LiftNote(int gamePort, int stored, int query)
        {
            if (stored <= 0 || stored == query)
            {
                return null;
            }

            return "Query port " + query.ToString(CultureInfo.InvariantCulture) + " replaces " + stored.ToString(CultureInfo.InvariantCulture) + ".";
        }

        public static void WriteRuntime(string path, string hostname, int slots, int steamPort, int queryPort, string steamKey, string queryKey)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            string name = (hostname ?? string.Empty).Replace("\"", string.Empty);
            SetLine(lines, "hostname", "hostname = \"" + name + "\";");
            SetLine(lines, "maxPlayers", "maxPlayers = " + slots.ToString(CultureInfo.InvariantCulture) + ";");
            SetLine(lines, steamKey, steamKey + " = " + steamPort.ToString(CultureInfo.InvariantCulture) + ";");
            SetLine(lines, queryKey, queryKey + " = " + queryPort.ToString(CultureInfo.InvariantCulture) + ";");
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        public static string ReadValue(string path, string key)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string found = KeyOf(raw);
                if (found == null || !found.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                int eq = raw.IndexOf('=');
                string rest = raw.Substring(eq + 1).Trim().TrimEnd(';').Trim();
                if (rest.Length >= 2 && rest.StartsWith("\"", StringComparison.Ordinal) && rest.EndsWith("\"", StringComparison.Ordinal))
                {
                    rest = rest.Substring(1, rest.Length - 2);
                }

                return rest;
            }

            return null;
        }

        public static void SetText(string path, string key, string value, bool quoted)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string rendered = quoted
                ? key + " = \"" + (value ?? string.Empty).Replace("\"", string.Empty) + "\";"
                : key + " = " + (value ?? string.Empty).Trim() + ";";
            var lines = new List<string>(File.ReadAllLines(path));
            SetLine(lines, key, rendered);
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        public static string ReadMotd(string path)
        {
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            Match match = MotdPattern.Match(File.ReadAllText(path));
            if (!match.Success)
            {
                return string.Empty;
            }

            var lines = new List<string>();
            foreach (Match quoted in QuotedPattern.Matches(match.Groups[1].Value))
            {
                lines.Add(quoted.Groups[1].Value);
            }

            return string.Join(Environment.NewLine, lines);
        }

        public static void WriteMotd(string path, string motd)
        {
            if (!File.Exists(path))
            {
                return;
            }

            var parts = new List<string>();
            foreach (string raw in (motd ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                string line = raw.Replace("\"", string.Empty).Trim();
                if (line.Length > 0)
                {
                    parts.Add("\"" + line + "\"");
                }
            }

            if (parts.Count == 0)
            {
                parts.Add("\"\"");
            }

            string rendered = "motd[] = {" + string.Join(",", parts) + "};";
            string text = File.ReadAllText(path);
            if (MotdPattern.IsMatch(text))
            {
                text = MotdPattern.Replace(text, rendered, 1);
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            SetLine(lines, "motd[]", rendered);
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        public static Dictionary<string, string> ReadHive(string path)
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

        public static void WriteHive(string path, bool local, string host, string port, string database, string username, string password)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("# Local=1 starts a database on this PC, on 127.0.0.1 port 3316. Local=0 uses the host below.");
            text.AppendLine(local ? "Local=1" : "Local=0");
            text.Append("Host=").AppendLine(string.IsNullOrWhiteSpace(host) ? "127.0.0.1" : host.Trim());
            text.Append("Port=").AppendLine(string.IsNullOrWhiteSpace(port) ? "3316" : port.Trim());
            text.Append("Database=").AppendLine(database ?? string.Empty);
            text.Append("Username=").AppendLine(username ?? string.Empty);
            text.Append("Password=").AppendLine(password ?? string.Empty);
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        public static List<string> Check(string serverId, string game)
        {
            var notes = new List<string>();
            string root = ServerPath.GetServersServerFiles(serverId);
            if (!File.Exists(Path.Combine(root, "arma2oaserver.exe")))
            {
                notes.Add("arma2oaserver.exe is missing from the server folder.");
            }

            if (IsMod(game))
            {
                if (DAYZMOD.ModFolder(root, "dayz") == null)
                {
                    notes.Add("The DayZ Mod folder is missing. Install needs Arma II: DayZ Mod (224580).");
                }

                if (!File.Exists(Path.Combine(root, "HiveExt.dll")))
                {
                    notes.Add("HiveExt.dll is missing. The next start downloads the official 1.9.0 hive.");
                }

                string hive = DAYZMOD.ModFolder(root, "hive") ?? "@hive";
                if (!File.Exists(Path.Combine(root, hive, "addons", "dayz_server.pbo"))
                    && !File.Exists(Path.Combine(root, hive, "Addons", "dayz_server.pbo")))
                {
                    notes.Add("dayz_server.pbo is missing from @hive. The next start downloads the 1.9.0 server scripts.");
                }
            }

            string config = ConfigPath(serverId, game);
            if (!File.Exists(config))
            {
                notes.Add(Path.GetFileName(config) + " has not been written yet. Start the server once.");
            }

            var data = new ServerConfig(serverId);
            int gamePort = Dedicated.Number(data.ServerPort, 2302);
            int stored = Dedicated.Number(data.ServerQueryPort, 0);
            int query = ResolveQuery(gamePort, stored);
            if (File.Exists(config))
            {
                string written = ReadValue(config, QueryKey(game));
                int cfgQuery;
                if (int.TryParse(written, out cfgQuery) && cfgQuery != query)
                {
                    notes.Add("The config still has query " + cfgQuery.ToString(CultureInfo.InvariantCulture) + ". The next start writes " + query.ToString(CultureInfo.InvariantCulture) + ".");
                }

                string signatures = ReadValue(config, "verifySignatures");
                if (!string.IsNullOrWhiteSpace(signatures) && signatures != "2")
                {
                    notes.Add("verifySignatures is " + signatures + ". 2 refuses a mod that has no signature key.");
                }

                string mission = ReadValue(config, "template");
                if (!string.IsNullOrWhiteSpace(mission) && !MissionOnDisk(root, game, mission))
                {
                    bool hiveMission = IsMod(game) && mission.IndexOf("chernarus", StringComparison.OrdinalIgnoreCase) >= 0;
                    notes.Add(hiveMission || IsEpoch(game)
                        ? "Mission " + mission + " is not in MPMissions yet. The next start puts it there."
                        : "Mission " + mission + " is not in MPMissions. Put that map's mission there, or choose Chernarus in Settings.");
                }
            }

            string keys = Path.Combine(root, "Keys");
            if (!Directory.Exists(keys) || Directory.GetFiles(keys, "*.bikey").Length == 0)
            {
                notes.Add("No signature key is in Keys. Players cannot join while signature checks are on.");
            }

            if (!File.Exists(HivePath(serverId, game)))
            {
                notes.Add("The hive login file has not been written yet.");
            }

            int rconPort;
            string rconPassword;
            if (!ClassicRcon.TryRead(serverId, game, out rconPort, out rconPassword))
            {
                notes.Add("BattlEye RCon is written the next time the server starts.");
            }

            NoteOverlaps(notes, serverId, gamePort, query);
            if (notes.Count == 0)
            {
                notes.Add("Nothing looks wrong.");
            }

            return notes;
        }

        public static string LatestLog(string serverId, string game)
        {
            string profile = Profile(serverId, game);
            string file = NewestRpt(profile);
            if (file == null)
            {
                return "No .rpt log was found in the profile folder yet. Start the server once.";
            }

            return file + Environment.NewLine + Environment.NewLine + Tail(file, 12000);
        }

        private static void NoteOverlaps(List<string> notes, string serverId, int gamePort, int query)
        {
            string servers = Path.Combine(MainWindow.WGSM_PATH, "servers");
            if (!Directory.Exists(servers))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(servers))
            {
                string id = Path.GetFileName(dir);
                if (id == serverId || !File.Exists(Path.Combine(dir, "configs", "WindowsGSM.cfg")))
                {
                    continue;
                }

                var other = new ServerConfig(id);
                int otherGame = Dedicated.Number(other.ServerPort, 0);
                int otherQuery = Dedicated.Number(other.ServerQueryPort, 0);
                if (otherGame == gamePort || otherQuery == query || otherGame == query || otherQuery == gamePort)
                {
                    notes.Add(other.ServerName + " already uses port " + other.ServerPort + " or query " + other.ServerQueryPort + ".");
                }
            }
        }

        private static string NewestRpt(string profile)
        {
            if (!Directory.Exists(profile))
            {
                return null;
            }

            string best = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(profile, "*.rpt", SearchOption.AllDirectories))
            {
                DateTime written = File.GetLastWriteTimeUtc(file);
                if (best == null || written > bestTime)
                {
                    best = file;
                    bestTime = written;
                }
            }

            return best;
        }

        private static string Tail(string path, int maxChars)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long start = stream.Length > maxChars ? stream.Length - maxChars : 0;
                stream.Seek(start, SeekOrigin.Begin);
                var buffer = new byte[stream.Length - start];
                int count = stream.Read(buffer, 0, buffer.Length);
                string text = Encoding.UTF8.GetString(buffer, 0, count);
                int line = text.IndexOf('\n');
                if (start > 0 && line >= 0 && line < text.Length - 1)
                {
                    text = text.Substring(line + 1);
                }

                return text;
            }
        }

        private static void SetLine(List<string> lines, string key, string rendered)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string found = KeyOf(lines[i]);
                if (found != null && found.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = rendered;
                    return;
                }
            }

            int at = lines.Count;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].TrimStart().StartsWith("class ", StringComparison.OrdinalIgnoreCase))
                {
                    at = i;
                    break;
                }
            }

            lines.Insert(at, rendered);
        }

        private static string KeyOf(string line)
        {
            if (line == null)
            {
                return null;
            }

            string trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(";", StringComparison.Ordinal))
            {
                return null;
            }

            int eq = trimmed.IndexOf('=');
            if (eq <= 0)
            {
                return null;
            }

            return trimmed.Substring(0, eq).Trim();
        }

        /// <summary>
        /// Arma 2 opens a display after "Connected to Steam servers".
        /// A basic.cfg with no window size, or exclusive fullscreen, stops there when the machine has no monitor.
        /// </summary>
        public static void WriteBasic(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("language=\"English\";");
            text.AppendLine("adapter=-1;");
            text.AppendLine("3D_Performance=1;");
            text.AppendLine("Resolution_Bpp=32;");
            text.AppendLine("Resolution_W=800;");
            text.AppendLine("Resolution_H=600;");
            text.AppendLine("Windowed=1;");
            text.AppendLine("MinBandwidth=131072;");
            text.AppendLine("MaxBandwidth=2097152000;");
            text.AppendLine("MaxMsgSend=256;");
            text.AppendLine("MaxSizeGuaranteed=512;");
            text.AppendLine("MaxSizeNonguaranteed=256;");
            text.AppendLine("MinErrorToSendNear=0.02;");
            text.AppendLine("MinErrorToSend=0.003;");
            text.AppendLine("MaxCustomFileSize=1310720;");
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        /// <summary>
        /// A current steamclient.dll beside arma2oaserver.exe connects to Steam and then the process stops.
        /// The dedicated server already has steam_api.dll.
        /// </summary>
        public static string DropSteamClient(string root)
        {
            bool removed = false;
            bool stuck = false;
            string[] names = new string[] { "steamclient.dll", "steamclient64.dll" };
            foreach (string name in names)
            {
                string path = Path.Combine(root, name);
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    File.Delete(path);
                    removed = true;
                }
                catch
                {
                    stuck = true;
                }
            }

            if (removed)
            {
                return "Removed steamclient.dll from the server folder. That copy connects to Steam and then the server stops before the mission.";
            }

            if (stuck)
            {
                return "steamclient.dll is still next to arma2oaserver.exe. Stop the server and start it again so the file can be removed.";
            }

            return null;
        }

        public static bool HasPbo(string root, string fileName)
        {
            return FindPbo(root, fileName) != null;
        }

        /// <summary>
        /// Arma 2 stops after Connected to Steam servers when the world opens and d3dx9_43.dll or the 2010 x86 runtime is missing.
        /// The game ships those installers. SteamCMD does not run them.
        /// </summary>
        public static string PrepareRuntime(string root)
        {
            var notes = new List<string>();
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string wow = Path.Combine(windows, "SysWOW64");
            string system = Path.Combine(windows, "System32");
            bool dx31 = DllPresent(wow, system, "d3dx9_31.dll");
            bool dx42 = DllPresent(wow, system, "d3dx9_42.dll");
            bool dx43 = DllPresent(wow, system, "d3dx9_43.dll");
            if (dx31 && dx42 && dx43)
            {
                notes.Add("DirectX d3dx9_43.dll is installed.");
            }
            else
            {
                string setup = FindFile(root, "DXSETUP.exe");
                if (setup == null)
                {
                    notes.Add("DirectX is missing d3dx9_31, d3dx9_42, or d3dx9_43, and the Arma 2 DirectX folder was not found.");
                }
                else
                {
                    string result = RunQuiet(setup, "/silent", 180000);
                    bool ready = DllPresent(wow, system, "d3dx9_31.dll") && DllPresent(wow, system, "d3dx9_42.dll") && DllPresent(wow, system, "d3dx9_43.dll");
                    notes.Add(ready
                        ? "Installed DirectX from the Arma 2 folder."
                        : "DirectX is still missing a d3dx9 file. " + (result ?? "The Arma 2 installer did not finish."));
                }
            }

            if (FindNamed(root, "PhysXLoader.dll") == null)
            {
                notes.Add("PhysXLoader.dll was not found in the server folder.");
            }

            if (!DllPresent(wow, system, "msvcp100.dll") || !DllPresent(wow, system, "msvcr100.dll"))
            {
                string redist = FindNamed(root, "vcredist_x86.exe");
                if (redist == null)
                {
                    notes.Add("Visual C++ 2010 x86 is missing, and vcredist_x86.exe was not in the server folder.");
                }
                else
                {
                    string args = redist.IndexOf("\\2010\\", StringComparison.OrdinalIgnoreCase) >= 0 ? "/q" : "/install /quiet /norestart";
                    string result = RunQuiet(redist, args, 180000);
                    bool ready = DllPresent(wow, system, "msvcp100.dll") && DllPresent(wow, system, "msvcr100.dll");
                    notes.Add(ready
                        ? "Installed Visual C++ x86 from the server folder."
                        : "Visual C++ 2010 x86 is still missing. " + (result ?? "The installer did not finish."));
                }
            }

            string chernarus = FindPbo(root, "chernarus.pbo");
            if (chernarus == null)
            {
                notes.Add("chernarus.pbo was not found. Arma 2 has to be installed into this server before the mission can load.");
            }
            else
            {
                long size = 0;
                try
                {
                    size = new FileInfo(chernarus).Length;
                }
                catch
                {
                }

                notes.Add("chernarus.pbo is " + size.ToString(CultureInfo.InvariantCulture) + " bytes.");
            }

            string display = DirectDisplay.Ensure(root);
            if (!string.IsNullOrWhiteSpace(display))
            {
                notes.Add(display);
            }

            return notes.Count == 0 ? null : string.Join(" ", notes.ToArray());
        }

        /// <summary>
        /// arma2oaserver.exe does not start BattlEye unless BEServer.dll is in Expansion\BattlEye.
        /// -BEpath is only the config folder. The game also copies the DLL there when it starts.
        /// </summary>
        public static string PlaceBattlEye(string root, string bePath)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                return null;
            }

            string source = BattlEyeDll(root);
            if (source == null)
            {
                return "BEServer.dll was not found in the server folder. Arma 2 OA keeps it in Expansion\\BattlEye, and without that file BattlEye never opens RCon.";
            }

            var notes = new List<string>();
            notes.Add("BEServer.dll is " + source + ".");
            string expansion = Directory.Exists(Path.Combine(root, "expansion")) && !Directory.Exists(Path.Combine(root, "Expansion"))
                ? Path.Combine(root, "expansion", "BattlEye")
                : Path.Combine(root, "Expansion", "BattlEye");
            if (Directory.Exists(Path.GetDirectoryName(expansion)))
            {
                string copied = CopyBattlEyeDll(source, Path.Combine(expansion, "BEServer.dll"));
                if (copied != null)
                {
                    notes.Add(copied);
                }
            }

            if (!string.IsNullOrWhiteSpace(bePath))
            {
                string placed = CopyBattlEyeDll(source, Path.Combine(bePath, "BEServer.dll"));
                if (placed != null)
                {
                    notes.Add(placed);
                }
            }

            return string.Join(" ", notes.ToArray());
        }

        private static string BattlEyeDll(string root)
        {
            string[] preferred = new string[]
            {
                Path.Combine(root, "Expansion", "BattlEye", "BEServer.dll"),
                Path.Combine(root, "expansion", "BattlEye", "BEServer.dll"),
                Path.Combine(root, "BattlEye", "BEServer.dll"),
                Path.Combine(root, "BEServer.dll")
            };
            foreach (string path in preferred)
            {
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return FindNamed(root, "BEServer.dll");
        }

        private static string CopyBattlEyeDll(string source, string destination)
        {
            try
            {
                if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                if (File.Exists(destination))
                {
                    return null;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                File.Copy(source, destination, false);
                try
                {
                    File.Delete(destination + ":Zone.Identifier");
                }
                catch
                {
                }

                return "Copied BEServer.dll to " + destination + ".";
            }
            catch
            {
                return "Could not copy BEServer.dll to " + destination + ".";
            }
        }

        /// <summary>
        /// The current Arma 2 depot does not ship empty.pbo. Validating the depot puts steamclient.dll
        /// back beside arma2oaserver.exe and logs into Steam. That copy connects, then the process stops
        /// before the mission, and the other server's repair does it while the first is still connecting.
        /// </summary>
        public static Task<string> RepairWorld(string serverId, string root, bool loginAnonymous)
        {
            string addons = AddonNote(root);
            if (FindPbo(root, "empty.pbo") != null)
            {
                return Task.FromResult(addons);
            }

            return Task.FromResult("empty.pbo is not in the current Arma 2 files. Steam repair is skipped so a login does not interrupt a server that is already starting. " + addons);
        }

        /// <summary>
        /// The server config asks for veteran. Arma waits on a difficulty window when the profile does not define it, and that window is not written to the report.
        /// </summary>
        public static string EnsureProfile(string profiles, string name)
        {
            if (string.IsNullOrWhiteSpace(profiles) || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            string dir = Path.Combine(profiles, "Users", name);
            Directory.CreateDirectory(dir);
            bool cleared = false;
            try
            {
                foreach (string vars in Directory.GetFiles(dir, "*.vars.Arma2OAProfile"))
                {
                    File.Delete(vars);
                    cleared = true;
                }
            }
            catch
            {
            }

            string path = Path.Combine(dir, name + ".Arma2OAProfile");
            bool veteran = false;
            try
            {
                if (File.Exists(path))
                {
                    veteran = File.ReadAllText(path).IndexOf("class veteran", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch
            {
                veteran = false;
            }

            if (!veteran)
            {
                File.WriteAllText(path, ProfileText(), new UTF8Encoding(false));
                return "Replaced the " + name + " profile with veteran difficulty. A half-written profile from the first start was keeping the world from loading.";
            }

            if (cleared)
            {
                return "Cleared the saved Arma window state for " + name + ".";
            }

            return null;
        }

        private static string AddonNote(string root)
        {
            int addons = CountPbos(Path.Combine(root, "Addons"));
            if (addons == 0)
            {
                addons = CountPbos(Path.Combine(root, "addons"));
            }

            int expansion = CountPbos(Path.Combine(root, "Expansion", "Addons"));
            if (expansion == 0)
            {
                expansion = CountPbos(Path.Combine(root, "expansion", "addons"));
            }

            return "Addons has " + addons.ToString(CultureInfo.InvariantCulture) + " pbo files. Expansion Addons has " + expansion.ToString(CultureInfo.InvariantCulture) + " pbo files.";
        }

        private static int CountPbos(string dir)
        {
            if (!Directory.Exists(dir))
            {
                return 0;
            }

            try
            {
                int count = 0;
                foreach (string file in Directory.GetFiles(dir, "*.pbo"))
                {
                    if (!string.IsNullOrEmpty(file))
                    {
                        count++;
                    }
                }

                return count;
            }
            catch
            {
                return 0;
            }
        }

        private static string ProfileText()
        {
            return string.Join(Environment.NewLine, new string[]
            {
                "version=2;",
                "blood=1;",
                "singleVoice=0;",
                "gamma=1;",
                "brightness=1;",
                "difficulty=\"veteran\";",
                "class Difficulties",
                "{",
                "\tclass recruit",
                "\t{",
                "\t\tclass Flags",
                "\t\t{",
                "\t\t\tArmor=1;",
                "\t\t\tFriendlyTag=0;",
                "\t\t\tEnemyTag=0;",
                "\t\t\tMineTag=1;",
                "\t\t\tHUD=1;",
                "\t\t\tHUDPerm=1;",
                "\t\t\tHUDWp=1;",
                "\t\t\tHUDWpPerm=1;",
                "\t\t\tWeaponCursor=1;",
                "\t\t\tAutoAim=0;",
                "\t\t\tAutoGuideAT=0;",
                "\t\t\tClockIndicator=1;",
                "\t\t\t3rdPersonView=1;",
                "\t\t\tUltraAI=0;",
                "\t\t\tCameraShake=0;",
                "\t\t\tUnlimitedSaves=1;",
                "\t\t\tDeathMessages=1;",
                "\t\t\tNetStats=1;",
                "\t\t\tVonID=1;",
                "\t\t\tExtendetInfoType=1;",
                "\t\t};",
                "\t\tskillFriendly=1;",
                "\t\tskillEnemy=0.55;",
                "\t\tprecisionFriendly=1;",
                "\t\tprecisionEnemy=0.4;",
                "\t};",
                "\tclass regular",
                "\t{",
                "\t\tclass Flags",
                "\t\t{",
                "\t\t\tArmor=1;",
                "\t\t\tFriendlyTag=1;",
                "\t\t\tEnemyTag=0;",
                "\t\t\tMineTag=1;",
                "\t\t\tHUD=1;",
                "\t\t\tHUDPerm=1;",
                "\t\t\tHUDWp=1;",
                "\t\t\tHUDWpPerm=1;",
                "\t\t\tWeaponCursor=1;",
                "\t\t\tAutoAim=0;",
                "\t\t\tAutoGuideAT=1;",
                "\t\t\tClockIndicator=1;",
                "\t\t\t3rdPersonView=1;",
                "\t\t\tUltraAI=0;",
                "\t\t\tCameraShake=1;",
                "\t\t\tUnlimitedSaves=1;",
                "\t\t\tDeathMessages=1;",
                "\t\t\tNetStats=1;",
                "\t\t\tVonID=1;",
                "\t\t\tExtendetInfoType=1;",
                "\t\t};",
                "\t\tskillFriendly=1;",
                "\t\tskillEnemy=0.7;",
                "\t\tprecisionFriendly=1;",
                "\t\tprecisionEnemy=0.6;",
                "\t};",
                "\tclass veteran",
                "\t{",
                "\t\tclass Flags",
                "\t\t{",
                "\t\t\tArmor=0;",
                "\t\t\tFriendlyTag=0;",
                "\t\t\tEnemyTag=0;",
                "\t\t\tMineTag=0;",
                "\t\t\tHUD=0;",
                "\t\t\tHUDPerm=0;",
                "\t\t\tHUDWp=0;",
                "\t\t\tHUDWpPerm=0;",
                "\t\t\tWeaponCursor=0;",
                "\t\t\tAutoAim=0;",
                "\t\t\tAutoGuideAT=0;",
                "\t\t\tClockIndicator=0;",
                "\t\t\t3rdPersonView=0;",
                "\t\t\tUltraAI=0;",
                "\t\t\tCameraShake=0;",
                "\t\t\tUnlimitedSaves=0;",
                "\t\t\tDeathMessages=1;",
                "\t\t\tNetStats=1;",
                "\t\t\tVonID=1;",
                "\t\t\tExtendetInfoType=0;",
                "\t\t};",
                "\t\tskillFriendly=1;",
                "\t\tskillEnemy=0.9;",
                "\t\tprecisionFriendly=1;",
                "\t\tprecisionEnemy=0.75;",
                "\t};",
                "\tclass mercenary",
                "\t{",
                "\t\tclass Flags",
                "\t\t{",
                "\t\t\tArmor=0;",
                "\t\t\tFriendlyTag=0;",
                "\t\t\tEnemyTag=0;",
                "\t\t\tMineTag=0;",
                "\t\t\tHUD=0;",
                "\t\t\tHUDPerm=0;",
                "\t\t\tHUDWp=0;",
                "\t\t\tHUDWpPerm=0;",
                "\t\t\tWeaponCursor=0;",
                "\t\t\tAutoAim=0;",
                "\t\t\tAutoGuideAT=0;",
                "\t\t\tClockIndicator=0;",
                "\t\t\t3rdPersonView=0;",
                "\t\t\tUltraAI=1;",
                "\t\t\tCameraShake=1;",
                "\t\t\tUnlimitedSaves=0;",
                "\t\t\tDeathMessages=0;",
                "\t\t\tNetStats=1;",
                "\t\t\tVonID=0;",
                "\t\t\tExtendetInfoType=0;",
                "\t\t};",
                "\t\tskillFriendly=0.85;",
                "\t\tskillEnemy=1;",
                "\t\tprecisionFriendly=0.75;",
                "\t\tprecisionEnemy=0.95;",
                "\t};",
                "};"
            }) + Environment.NewLine;
        }

        private static bool MissionOnDisk(string root, string game, string mission)
        {
            if (MissionInDir(Path.Combine(root, "MPMissions"), mission))
            {
                return true;
            }

            if (!IsMod(game))
            {
                return false;
            }

            string dayz = DAYZMOD.ModFolder(root, "dayz");
            return dayz != null && MissionInDir(Path.Combine(root, dayz, "MPMissions"), mission);
        }

        private static bool MissionInDir(string dir, string mission)
        {
            return File.Exists(Path.Combine(dir, mission, "mission.sqm")) || File.Exists(Path.Combine(dir, mission + ".pbo"));
        }

        private static bool DllPresent(string wow, string system, string name)
        {
            return File.Exists(Path.Combine(wow, name)) || File.Exists(Path.Combine(system, name));
        }

        private static string FindPbo(string root, string fileName)
        {
            string[] dirs = new string[]
            {
                Path.Combine(root, "Addons"),
                Path.Combine(root, "addons"),
                Path.Combine(root, "Expansion", "Addons"),
                Path.Combine(root, "expansion", "addons")
            };
            foreach (string dir in dirs)
            {
                string path = Path.Combine(dir, fileName);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return null;
        }

        private static string FindFile(string root, string fileName)
        {
            string direct = Path.Combine(root, fileName);
            if (File.Exists(direct))
            {
                return direct;
            }

            string[] folders = new string[] { "DirectX", "BattlEye", "Expansion" };
            foreach (string folder in folders)
            {
                string path = Path.Combine(root, folder, fileName);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return FindNamed(root, fileName);
        }

        private static string FindNamed(string root, string fileName)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
                {
                    return file;
                }
            }
            catch
            {
            }

            return null;
        }

        private static string RunQuiet(string exe, string args, int waitMs)
        {
            try
            {
                var info = new ProcessStartInfo();
                info.FileName = exe;
                info.Arguments = args;
                info.WorkingDirectory = Path.GetDirectoryName(exe);
                info.UseShellExecute = false;
                info.CreateNoWindow = true;
                using (Process process = Process.Start(info))
                {
                    if (process == null)
                    {
                        return "the installer did not start";
                    }

                    if (!process.WaitForExit(waitMs))
                    {
                        return "the installer timed out";
                    }

                    if (process.ExitCode == 0 || process.ExitCode == 3010)
                    {
                        return null;
                    }

                    return "the installer exited " + process.ExitCode.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex)
            {
                string message = ex.Message ?? string.Empty;
                if (message.Length > 160)
                {
                    message = message.Substring(0, 160);
                }

                return message;
            }
        }
    }
}
