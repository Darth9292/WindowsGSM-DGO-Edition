using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class BattlEyeRConInfo
    {
        public bool Ready;
        public bool WroteFile;
        public int Port;
        public string Password;
        public string FilePath;
        public string Detail;
    }

    public static class DayZChatRelay
    {
        private static readonly Regex ChatLine = new Regex(@"^\((Global|Side|Direct|Group|Vehicle|Megaphone|Command)\)\s+\S", RegexOptions.Compiled);
        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Session> ByServer = new Dictionary<string, Session>();
        private static readonly Dictionary<ulong, string> ByChannel = new Dictionary<ulong, string>();

        public static Func<ulong, string, Task> PostToChannel;
        public static Func<string, Task<RconCommandResult>> RestartServer;

        public static BattlEyeRConInfo Prepare(string serverId)
        {
            string path = FindConfig(serverId);
            bool created = false;
            if (path == null)
            {
                path = PreferredConfigPath(serverId);
                created = true;
            }

            var config = new ServerConfig(serverId);
            int gamePort = ParsePort(config.ServerPort);
            int queryPort = ParsePort(config.ServerQueryPort);
            List<string> lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : new List<string>();
            string password = ReadValue(lines, "RConPassword");
            string portText = ReadValue(lines, "RConPort");
            int port = ParsePort(portText);
            bool wrote = created;
            if (string.IsNullOrWhiteSpace(password))
            {
                password = NewPassword();
                Upsert(lines, "RConPassword", password);
                wrote = true;
            }

            int preferred = ChoosePort(gamePort, queryPort);
            bool plusThree = gamePort > 0 && port == gamePort + 3;
            if (port < 1 || port > 65535 || port == gamePort || port == queryPort || plusThree)
            {
                port = preferred;
                Upsert(lines, "RConPort", port.ToString(CultureInfo.InvariantCulture));
                wrote = true;
            }

            if (!string.Equals(ReadValue(lines, "RestrictRCon"), "0", StringComparison.Ordinal))
            {
                // BattlEye's default blocks #shutdown. 0 allows it.
                Upsert(lines, "RestrictRCon", "0");
                wrote = true;
            }

            if (wrote)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllLines(path, lines);
            }

            return new BattlEyeRConInfo
            {
                Ready = true,
                WroteFile = wrote,
                Port = port,
                Password = password,
                FilePath = path,
                Detail = wrote
                    ? "RCon is written in " + path + " on port " + port + ". Restart the server so BattlEye starts listening. This machine is the only one allowed to connect."
                    : "RCon is already set in " + path + " on port " + port + "."
            };
        }

        public static string Describe(string serverId)
        {
            string path = FindConfig(serverId);
            if (path == null)
            {
                return "BattlEye has not written BEServer_x64.cfg yet. Saving the channel creates it. The server has to be restarted afterward.";
            }

            List<string> lines = new List<string>(File.ReadAllLines(path));
            string password = ReadValue(lines, "RConPassword");
            int port = ParsePort(ReadValue(lines, "RConPort"));
            if (string.IsNullOrWhiteSpace(password) || port < 1)
            {
                return "Found " + path + ", and RCon is not turned on in it yet. Saving the channel adds a port and password. Restart the server afterward.";
            }

            return "RCon port " + port + " is set in " + path + ".";
        }

        public static void Start(string serverId, string serverName, ulong channelId, Func<bool> stillRunning, Action<string> log)
        {
            Session previous;
            lock (Gate)
            {
                if (ByServer.TryGetValue(serverId, out previous))
                {
                    previous.Cancel();
                    ByServer.Remove(serverId);
                    Release(previous);
                }

                ulong linked = channelId;
                string taken;
                if (linked != 0 && ByChannel.TryGetValue(linked, out taken) && taken != serverId)
                {
                    Log(log, "Discord channel " + linked + " is already linked to server " + taken + ".");
                    linked = 0;
                }

                var session = new Session(serverId, serverName, linked, stillRunning, log);
                ByServer[serverId] = session;
                if (linked != 0)
                {
                    ByChannel[linked] = serverId;
                }

                Task.Run(() => session.Loop());
            }
        }

        public static void Stop(string serverId)
        {
            lock (Gate)
            {
                Session session;
                if (!ByServer.TryGetValue(serverId, out session))
                {
                    return;
                }

                session.Cancel();
                ByServer.Remove(serverId);
                Release(session);
            }
        }

        public static bool IsLoggedIn(string serverId)
        {
            lock (Gate)
            {
                Session session;
                return ByServer.TryGetValue(serverId, out session) && session.LoggedIn;
            }
        }

        public static async Task<RconCommandResult> CommandAsync(string serverId, string command)
        {
            string cleaned = DayZRcon.Clean(command);
            string rejected = DayZRcon.RejectReason(cleaned);
            if (rejected != null)
            {
                return RconCommandResult.NotSent(rejected);
            }

            if (DayZRcon.IsRestart(cleaned))
            {
                Func<string, Task<RconCommandResult>> restart = RestartServer;
                if (restart == null)
                {
                    return RconCommandResult.NotSent("Restart is not available.");
                }

                return await restart(serverId);
            }

            string maxPing;
            if (DayZRcon.TryMaxPing(serverId, cleaned, out maxPing))
            {
                return new RconCommandResult { Sent = true, Text = maxPing };
            }

            string rewritten;
            string note;
            if (!DayZRcon.TryLiveCommand(cleaned, out rewritten, out note))
            {
                return new RconCommandResult { Sent = true, Text = note };
            }

            cleaned = rewritten;

            Session session;
            lock (Gate)
            {
                ByServer.TryGetValue(serverId, out session);
            }

            if (session == null || !session.LoggedIn)
            {
                return RconCommandResult.NotSent("RCon is not connected. It connects after the server is online. If BattlEye was just given a port, restart the server once.");
            }

            return await session.Command(cleaned);
        }

        private static void Release(Session session)
        {
            string owner;
            if (session.ChannelId != 0 && ByChannel.TryGetValue(session.ChannelId, out owner) && owner == session.ServerId)
            {
                ByChannel.Remove(session.ChannelId);
            }
        }

        public static bool TrySay(string serverId, string text)
        {
            Session session;
            lock (Gate)
            {
                if (!ByServer.TryGetValue(serverId, out session))
                {
                    return false;
                }
            }

            return session.Say(text);
        }

        public static async Task<bool> TryFromDiscord(ulong channelId, string authorName, string text)
        {
            Session session;
            lock (Gate)
            {
                string serverId;
                if (!ByChannel.TryGetValue(channelId, out serverId) || !ByServer.TryGetValue(serverId, out session))
                {
                    return false;
                }
            }

            if (!session.LoggedIn)
            {
                await Post(channelId, "The game is not connected to this channel yet.");
                return true;
            }

            foreach (string line in GameLines(authorName, text))
            {
                session.Say(line);
            }

            return true;
        }

        private static IEnumerable<string> GameLines(string authorName, string text)
        {
            string name = (authorName ?? "Discord").Replace("\r", " ").Replace("\n", " ").Trim();
            if (name.Length == 0)
            {
                name = "Discord";
            }

            if (name.Length > 24)
            {
                name = name.Substring(0, 24);
            }

            string prefix = "[Discord] " + name + ": ";
            var produced = new List<string>();
            string[] rows = (text ?? string.Empty).Replace("\r", string.Empty).Split('\n');
            foreach (string row in rows)
            {
                string part = row.Trim();
                if (part.Length == 0)
                {
                    continue;
                }

                int budget = 120 - prefix.Length;
                if (budget < 24)
                {
                    budget = 24;
                }

                for (int i = 0; i < part.Length && produced.Count < 4;)
                {
                    int take = Math.Min(budget, part.Length - i);
                    string spoken = prefix + part.Substring(i, take);
                    if (spoken.Length > 120)
                    {
                        spoken = spoken.Substring(0, 120);
                    }

                    produced.Add(spoken);
                    i += take;
                }
            }

            return produced;
        }

        private static async Task Post(ulong channelId, string text)
        {
            Func<ulong, string, Task> post = PostToChannel;
            if (post == null || string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            text = text.Replace("@everyone", "@ everyone").Replace("@here", "@ here").Replace("<@", "< @");
            if (text.Length > 1900)
            {
                text = text.Substring(0, 1900);
            }

            try
            {
                await post(channelId, text);
            }
            catch (Exception)
            {
            }
        }

        private static void Log(Action<string> log, string line)
        {
            if (log == null || string.IsNullOrEmpty(line))
            {
                return;
            }

            Application app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => log(line)));
                return;
            }

            log(line);
        }

        public static int ClearStaleCopies(string serverId)
        {
            string directory = ConfigDirectory(serverId);
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                return 0;
            }

            int removed = 0;
            try
            {
                foreach (string file in Directory.EnumerateFiles(directory, "*.cfg"))
                {
                    string name = Path.GetFileName(file);
                    if (name.IndexOf("BEServer", StringComparison.OrdinalIgnoreCase) < 0
                        || name.IndexOf("_active_", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    removed++;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return removed;
        }

        private static string FindConfig(string serverId)
        {
            string directory = ConfigDirectory(serverId);
            foreach (string name in new[] { "BEServer_x64.cfg", "beserver_x64.cfg" })
            {
                string path = Path.Combine(directory, name);
                if (File.Exists(path))
                {
                    return path;
                }
            }

            return null;
        }

        private static string PreferredConfigPath(string serverId)
        {
            return Path.Combine(ConfigDirectory(serverId), "BEServer_x64.cfg");
        }

        /// <summary>
        /// BattlEye loads the cfg that sits next to BEServer_x64.dll. -BEpath moves that folder.
        /// A copy under the profile folder is not the one the server reads.
        /// </summary>
        private static string ConfigDirectory(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            var launch = DayZLaunchLine.Read(new ServerConfig(serverId).ServerParam);
            if (!string.IsNullOrWhiteSpace(launch.BePath))
            {
                string directed = Resolve(root, launch.BePath);
                if (!string.IsNullOrWhiteSpace(directed))
                {
                    return directed;
                }
            }

            var folders = new List<string>
            {
                Path.Combine(root, "battleye"),
                Path.Combine(root, "BattlEye")
            };
            string profiles = Resolve(root, launch.Profiles);
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                folders.Add(Path.Combine(profiles, "BattlEye"));
                folders.Add(Path.Combine(profiles, "battleye"));
            }

            folders.Add(Path.Combine(root, "profiles", "BattlEye"));
            string withDll = null;
            string withCfg = null;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                if (string.IsNullOrWhiteSpace(folder) || !seen.Add(folder) || !Directory.Exists(folder))
                {
                    continue;
                }

                if (withDll == null && HasBattlEyeDll(folder))
                {
                    withDll = folder;
                }

                if (withCfg == null && (File.Exists(Path.Combine(folder, "BEServer_x64.cfg")) || File.Exists(Path.Combine(folder, "beserver_x64.cfg"))))
                {
                    withCfg = folder;
                }
            }

            if (withDll != null)
            {
                return withDll;
            }

            if (withCfg != null)
            {
                return withCfg;
            }

            return Path.Combine(root, "battleye");
        }

        private static List<string> CandidateFolders(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            var launch = DayZLaunchLine.Read(new ServerConfig(serverId).ServerParam);
            var folders = new List<string>();
            if (!string.IsNullOrWhiteSpace(launch.BePath))
            {
                string directed = Resolve(root, launch.BePath);
                if (!string.IsNullOrWhiteSpace(directed))
                {
                    folders.Add(directed);
                }
            }

            folders.Add(Path.Combine(root, "battleye"));
            folders.Add(Path.Combine(root, "BattlEye"));
            string profiles = Resolve(root, launch.Profiles);
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                folders.Add(Path.Combine(profiles, "BattlEye"));
                folders.Add(Path.Combine(profiles, "battleye"));
            }

            folders.Add(Path.Combine(root, "profiles", "BattlEye"));
            return folders;
        }

        private static bool TryReadLive(string serverId, out int port, out string password, out string path)
        {
            port = 0;
            password = null;
            path = null;
            string newest = null;
            DateTime newestTime = DateTime.MinValue;
            foreach (string folder in CandidateFolders(serverId))
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
                {
                    continue;
                }

                string[] files;
                try
                {
                    files = Directory.GetFiles(folder, "*.cfg");
                }
                catch (IOException)
                {
                    continue;
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (string file in files)
                {
                    string name = Path.GetFileName(file);
                    if (name.IndexOf("BEServer", StringComparison.OrdinalIgnoreCase) < 0
                        || name.IndexOf("_active_", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        continue;
                    }

                    DateTime written;
                    try
                    {
                        written = File.GetLastWriteTimeUtc(file);
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    if (newest == null || written > newestTime)
                    {
                        newest = file;
                        newestTime = written;
                    }
                }
            }

            if (newest == null)
            {
                return false;
            }

            List<string> lines;
            try
            {
                lines = new List<string>(File.ReadAllLines(newest));
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }

            int livePort = ParsePort(ReadValue(lines, "RConPort"));
            string livePassword = ReadValue(lines, "RConPassword");
            if (livePort < 1 || livePort > 65535 || string.IsNullOrWhiteSpace(livePassword))
            {
                return false;
            }

            port = livePort;
            password = livePassword;
            path = newest;
            return true;
        }

        private static bool HasBattlEyeDll(string folder)
        {
            return File.Exists(Path.Combine(folder, "BEServer_x64.dll"))
                || File.Exists(Path.Combine(folder, "BEServer.dll"));
        }

        private static string Resolve(string root, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            return Path.IsPathRooted(path) ? path : Path.Combine(root, path);
        }

        private static string ReadValue(List<string> lines, string key)
        {
            foreach (string line in lines)
            {
                string name;
                string value;
                if (TryPair(line, out name, out value) && name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return value;
                }
            }

            return null;
        }

        private static void Upsert(List<string> lines, string key, string value)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                string name;
                string ignored;
                if (TryPair(lines[i], out name, out ignored) && name.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = key + " " + value;
                    return;
                }
            }

            lines.Add(key + " " + value);
        }

        private static bool TryPair(string line, out string key, out string value)
        {
            key = null;
            value = null;
            string trimmed = (line ?? string.Empty).Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith("//"))
            {
                return false;
            }

            int space = trimmed.IndexOfAny(new[] { ' ', '\t' });
            if (space < 0)
            {
                key = trimmed;
                value = string.Empty;
                return true;
            }

            key = trimmed.Substring(0, space);
            value = trimmed.Substring(space + 1).Trim();
            if (value.Length >= 2)
            {
                char quote = value[0];
                if ((quote == '"' || quote == '\'') && value[value.Length - 1] == quote)
                {
                    value = value.Substring(1, value.Length - 2).Trim();
                }
            }

            return true;
        }

        private static int ChoosePort(int gamePort, int queryPort)
        {
            int port = gamePort > 0 ? gamePort + 4 : 2306;
            if (PortConflicts(port, gamePort, queryPort))
            {
                port = gamePort > 0 ? gamePort + 6 : 2308;
            }

            if (PortConflicts(port, gamePort, queryPort))
            {
                port = 2306;
            }

            return port;
        }

        private static bool PortConflicts(int port, int gamePort, int queryPort)
        {
            if (port < 1 || port > 65535)
            {
                return true;
            }

            if (port == gamePort || port == queryPort)
            {
                return true;
            }

            return gamePort > 0 && port == gamePort + 1;
        }

        private static int ParsePort(string value)
        {
            int port;
            return int.TryParse((value ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) ? port : 0;
        }

        private static string NewPassword()
        {
            const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var bytes = new byte[20];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }

            var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i] = alphabet[bytes[i] % alphabet.Length];
            }

            return new string(chars);
        }

        private static bool IsGameChat(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                return false;
            }

            string trimmed = line.Trim();
            if (trimmed.IndexOf("[Discord]", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            return ChatLine.IsMatch(trimmed);
        }

        private sealed class Session
        {
            private readonly string _serverId;
            private readonly string _serverName;
            private readonly Func<bool> _stillRunning;
            private readonly Action<string> _log;
            private readonly CancellationTokenSource _cancel = new CancellationTokenSource();
            private readonly BlockingCollection<string> _chatToDiscord = new BlockingCollection<string>();
            private BattlEyeRCon _rcon;
            private string _password;

            public string ServerId { get; private set; }
            public ulong ChannelId { get; private set; }

            public bool LoggedIn
            {
                get { return _rcon != null && _rcon.LoggedIn; }
            }

            public Session(string serverId, string serverName, ulong channelId, Func<bool> stillRunning, Action<string> log)
            {
                _serverId = serverId;
                ServerId = serverId;
                _serverName = serverName;
                ChannelId = channelId;
                _stillRunning = stillRunning ?? (() => true);
                _log = log;
            }

            public void Cancel()
            {
                _cancel.Cancel();
                BattlEyeRCon rcon = _rcon;
                if (rcon != null)
                {
                    rcon.Dispose();
                }
            }

            public bool Say(string text)
            {
                BattlEyeRCon rcon = _rcon;
                if (rcon == null || !rcon.LoggedIn)
                {
                    return false;
                }

                rcon.Say(text);
                return true;
            }

            public async Task<RconCommandResult> Command(string command)
            {
                BattlEyeRCon rcon = _rcon;
                if (rcon == null || !rcon.LoggedIn)
                {
                    return RconCommandResult.NotSent("RCon is not connected.");
                }

                BattlEyeRCon.Reply reply = await rcon.Submit(command, 8000);
                string text = reply.Text ?? string.Empty;
                if (!string.IsNullOrEmpty(_password))
                {
                    text = text.Replace(_password, "(hidden)");
                }

                if (!reply.Sent)
                {
                    return RconCommandResult.NotSent(string.IsNullOrWhiteSpace(text) ? "RCon is not connected." : text);
                }

                if (!reply.Answered)
                {
                    return new RconCommandResult
                    {
                        Sent = true,
                        Text = string.IsNullOrWhiteSpace(text) ? "BattlEye did not answer." : text
                    };
                }

                if (text.Length == 0)
                {
                    text = "Sent. BattlEye returned no text.";
                }

                return new RconCommandResult { Sent = true, Text = text };
            }

            private bool _saidHello;
            private string _lastError;
            private string _lastLive;
            private readonly DateTime _bootUtc = DateTime.UtcNow;

            public void Loop()
            {
                Task.Run(() => WatchPing());
                Task.Run(() => PostQueuedChat());
                try
                {
                    while (!_cancel.IsCancellationRequested && _stillRunning())
                    {
                        BattlEyeRConInfo info;
                        try
                        {
                            info = Prepare(_serverId);
                        }
                        catch (Exception ex)
                        {
                            Log(_log, "Couldn't read BattlEye config. " + ex.Message);
                            return;
                        }

                        if (info.WroteFile)
                        {
                            Log(_log, info.Detail);
                            return;
                        }

                        var rcon = new BattlEyeRCon();
                        rcon.ServerMessage += OnServerMessage;
                        int port = info.Port;
                        string password = info.Password;
                        string where = info.FilePath;
                        int livePort;
                        string livePassword;
                        string livePath;
                        if (TryReadLive(_serverId, out livePort, out livePassword, out livePath))
                        {
                            port = livePort;
                            password = livePassword;
                            where = livePath;
                            string liveNote = where + ":" + port.ToString(CultureInfo.InvariantCulture);
                            if (_lastLive != liveNote)
                            {
                                Log(_log, "BattlEye is using port " + port + " from " + where + ".");
                                _lastLive = liveNote;
                            }
                        }

                        _password = password;
                        _rcon = rcon;
                        try
                        {
                            if (!_saidHello)
                            {
                                Log(_log, "Waiting for BattlEye RCon on port " + port + ". DayZ has to finish starting before it listens.");
                                Wait(10000);
                                if (_cancel.IsCancellationRequested || !_stillRunning())
                                {
                                    return;
                                }

                                Log(_log, "Connecting RCon for " + _serverName + " on port " + port + ".");
                                if (ChannelId != 0)
                                {
                                    Log(_log, "Game chat will post in Discord when the link is up.");
                                }

                                _saidHello = true;
                            }

                            rcon.Run("127.0.0.1", port, password, _cancel.Token, line =>
                            {
                                if (line != null && line.StartsWith("RCon logged in", StringComparison.Ordinal))
                                {
                                    _lastError = null;
                                }

                                Log(_log, line);
                            }, 20);
                        }
                        catch (OperationCanceledException)
                        {
                            return;
                        }
                        catch (Exception ex)
                        {
                            if (_cancel.IsCancellationRequested)
                            {
                                return;
                            }

                            string message = ex.Message;
                            bool starting = (DateTime.UtcNow - _bootUtc).TotalMinutes < 3;
                            if (message != null && message.IndexOf("did not answer on port", StringComparison.Ordinal) >= 0 && starting)
                            {
                                Log(_log, "Still waiting for BattlEye RCon on port " + port + ".");
                                _lastError = message;
                            }
                            else
                            {
                                if (message != null && message.IndexOf("refused the RCon password", StringComparison.Ordinal) >= 0)
                                {
                                    message = "BattlEye refused the RCon password in " + where + ".";
                                }
                                else if (message != null && message.IndexOf("did not answer on port", StringComparison.Ordinal) >= 0)
                                {
                                    message = "BattlEye RCon did not answer on port " + port + ". The config is " + where + ".";
                                }

                                if (_lastError != message)
                                {
                                    Log(_log, message);
                                    _lastError = message;
                                }
                            }
                        }
                        finally
                        {
                            rcon.ServerMessage -= OnServerMessage;
                            if (ReferenceEquals(_rcon, rcon))
                            {
                                _rcon = null;
                            }

                            rcon.Dispose();
                        }

                        if (_cancel.IsCancellationRequested || !_stillRunning())
                        {
                            return;
                        }

                        Wait(10000);
                    }
                }
                finally
                {
                    _chatToDiscord.CompleteAdding();
                    _cancel.Cancel();
                    lock (Gate)
                    {
                        Session current;
                            if (ByServer.TryGetValue(_serverId, out current) && ReferenceEquals(current, this))
                            {
                                ByServer.Remove(_serverId);
                                Release(this);
                            }
                    }
                }
            }

            private async Task WatchPing()
            {
                while (!_cancel.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(20000, _cancel.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }

                    if (!LoggedIn)
                    {
                        continue;
                    }

                    int max = ServerToolsOptions.Load(_serverId).MaxPing;
                    if (max <= 0)
                    {
                        continue;
                    }

                    try
                    {
                        for (int pass = 0; pass < 8 && !_cancel.IsCancellationRequested; pass++)
                        {
                            RconCommandResult list = await Command("players");
                            if (!list.Sent)
                            {
                                break;
                            }

                            RconPlayer worst = DayZRcon.HighestPing(DayZRcon.ParsePlayers(list.Text), max);
                            if (worst == null)
                            {
                                break;
                            }

                            Log(_log, "Kicking " + worst.Name + ". Ping " + worst.Ping + " is over " + max + ".");
                            await Command("kick " + worst.Slot.ToString(CultureInfo.InvariantCulture) + " Ping " + worst.Ping + " over " + max);
                        }
                    }
                    catch (Exception ex)
                    {
                        if (_cancel.IsCancellationRequested)
                        {
                            return;
                        }

                        Log(_log, ex.Message);
                    }
                }
            }

            private void PostQueuedChat()
            {
                try
                {
                    foreach (string line in _chatToDiscord.GetConsumingEnumerable())
                    {
                        if (_cancel.IsCancellationRequested)
                        {
                            break;
                        }

                        Post(ChannelId, line).GetAwaiter().GetResult();
                    }
                }
                catch (InvalidOperationException)
                {
                }
            }

            private void OnServerMessage(string line)
            {
                if (ChannelId == 0 || !IsGameChat(line) || _cancel.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    _chatToDiscord.Add(line.Trim());
                }
                catch (InvalidOperationException)
                {
                }
            }

            private void Wait(int milliseconds)
            {
                try
                {
                    Task.Delay(milliseconds, _cancel.Token).GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }
}
