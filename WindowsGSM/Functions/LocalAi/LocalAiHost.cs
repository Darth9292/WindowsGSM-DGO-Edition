using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.LocalAi
{
    public static class LocalAiHost
    {
        private static readonly object Gate = new object();
        private static readonly List<TcpListener> Listeners = new List<TcpListener>();
        private static volatile bool _running;
        private static MainWindow _window;
        private static string _status = "AI tools are off.";
        private static bool _localListening;
        private static bool _remoteListening;
        private const int MaxRequestBytes = 2 * 1024 * 1024;

        public static void Attach(MainWindow window)
        {
            _window = window;
            if (LocalAiSettings.Enabled())
            {
                try
                {
                    Start();
                }
                catch (Exception)
                {
                }
            }
        }

        public static void Start()
        {
            lock (Gate)
            {
                if (_running)
                {
                    return;
                }

                int port = LocalAiSettings.Port();
                _localListening = false;
                _remoteListening = false;
                try
                {
                    if (LocalAiSettings.LocalEnabled())
                    {
                        StartListener(IPAddress.Loopback, port);
                        _localListening = true;
                    }

                    if (LocalAiSettings.RemoteEnabled())
                    {
                        IPAddress remote;
                        string bindError = LocalAiSettings.CheckBindAddress(LocalAiSettings.BindAddress());
                        if (bindError == null && IPAddress.TryParse(LocalAiSettings.BindAddress(), out remote))
                        {
                            StartListener(remote, port);
                            _remoteListening = true;
                        }
                    }
                }
                catch (Exception)
                {
                    foreach (TcpListener listener in Listeners)
                    {
                        try
                        {
                            listener.Stop();
                        }
                        catch (Exception)
                        {
                        }
                    }

                    Listeners.Clear();
                    _localListening = false;
                    _remoteListening = false;
                    _running = false;
                    throw;
                }

                _running = Listeners.Count > 0;
                _status = BuildStatus();
            }
        }

        public static void Stop()
        {
            lock (Gate)
            {
                _running = false;
                foreach (TcpListener listener in Listeners)
                {
                    try
                    {
                        listener.Stop();
                    }
                    catch (Exception)
                    {
                    }
                }

                Listeners.Clear();
                LocalAiFirewall.Clear();
                _localListening = false;
                _remoteListening = false;
                _status = "AI tools are off.";
            }
        }

        public static string Status()
        {
            return _status ?? "AI tools are off.";
        }

        public static string Handle(string name, JObject arguments)
        {
            try
            {
                string result = Dispatch(name, arguments ?? new JObject());
                return LocalAiRedact.Apply(result);
            }
            catch (Exception ex)
            {
                return LocalAiRedact.Apply(ex.Message);
            }
        }

        private static void StartListener(IPAddress address, int port)
        {
            var listener = new TcpListener(address, port);
            listener.Start();
            Listeners.Add(listener);
            var thread = new Thread(Listen);
            thread.IsBackground = true;
            thread.Start(listener);
        }

        private static void Listen(object state)
        {
            TcpListener listener = (TcpListener)state;
            while (_running)
            {
                TcpClient client = null;
                try
                {
                    client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(Serve, client);
                }
                catch (Exception)
                {
                    if (client != null)
                    {
                        client.Close();
                    }

                    if (!_running)
                    {
                        return;
                    }
                }
            }
        }

        private static void Serve(object state)
        {
            TcpClient client = (TcpClient)state;
            try
            {
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 30000;
                    stream.WriteTimeout = 30000;
                    string request = string.Empty;
                    string body = string.Empty;
                    string responseBody;
                    int status = 200;
                    try
                    {
                        request = ReadHttp(stream);
                        body = BodyOf(request);
                        if (!ClientAllowed(client))
                        {
                            status = 403;
                            responseBody = "{\"ok\":false,\"error\":\"Remote AI tools accept a private or tunnel address only.\"}";
                            WriteHttp(stream, status, responseBody);
                            return;
                        }

                        if (request == null || !request.StartsWith("POST ", StringComparison.OrdinalIgnoreCase))
                        {
                            status = 405;
                            responseBody = "{\"ok\":false,\"error\":\"AI tools accept POST only.\"}";
                            WriteHttp(stream, status, responseBody);
                            return;
                        }

                        JObject payload = string.IsNullOrWhiteSpace(body) ? new JObject() : JObject.Parse(body);
                        string token = payload.Value<string>("token") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(token))
                        {
                            token = BearerToken(request);
                        }

                        if (!LocalAiSettings.TokenEquals(token, LocalAiSettings.Token()))
                        {
                            status = 401;
                            responseBody = "{\"ok\":false,\"error\":\"The local AI token was refused.\"}";
                        }
                        else
                        {
                            string name = payload.Value<string>("name") ?? string.Empty;
                            JObject arguments = payload["arguments"] as JObject ?? new JObject();
                            string text = Handle(name, arguments);
                            var reply = new JObject();
                            reply["ok"] = true;
                            reply["text"] = text;
                            responseBody = reply.ToString(Formatting.None);
                        }
                    }
                    catch (Exception ex)
                    {
                        status = 400;
                        var reply = new JObject();
                        reply["ok"] = false;
                        reply["error"] = LocalAiRedact.Apply(ex.Message);
                        responseBody = reply.ToString(Formatting.None);
                    }

                    WriteHttp(stream, status, responseBody);
                }
            }
            catch (Exception)
            {
            }
        }

        private static string Dispatch(string name, JObject arguments)
        {
            if (name == "list_servers")
            {
                return ListServers();
            }

            string serverId = arguments.Value<string>("serverId") ?? arguments.Value<string>("server_id");
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return "Pass serverId.";
            }

            string missing = RequireExistingServer(serverId);
            if (missing != null)
            {
                return missing;
            }

            serverId = serverId.Trim();
            arguments["serverId"] = serverId;

            if (name == "server_status")
            {
                return ServerStatus(serverId);
            }

            if (name == "run_start_check")
            {
                return StartCheck(serverId);
            }

            if (name == "read_log")
            {
                return ReadLog(serverId);
            }

            if (name == "list_mission_files")
            {
                return ListMissionFiles(serverId);
            }

            if (name == "read_mission_file")
            {
                return ReadMissionFile(serverId, arguments.Value<string>("path"));
            }

            if (name == "write_mission_file")
            {
                string confirm = arguments.Value<string>("confirm");
                if (string.IsNullOrWhiteSpace(confirm)
                    || !(confirm.Trim().Equals("yes", StringComparison.OrdinalIgnoreCase)
                        || confirm.Trim().Equals("true", StringComparison.OrdinalIgnoreCase)
                        || confirm.Trim() == "1"))
                {
                    return "Pass confirm=yes to write a file on server " + serverId + ".";
                }

                string writePath = arguments.Value<string>("path");
                if (!IsWritableText(writePath))
                {
                    return "That file type cannot be written.";
                }

                return WriteMissionFile(serverId, writePath, arguments.Value<string>("text"));
            }

            string extra = LocalAiActions.TryHandle(_window, name, arguments);
            if (extra != null)
            {
                return extra;
            }

            return "Unknown tool.";
        }

        private static string RequireExistingServer(string serverId)
        {
            if (!ServerPath.IsSafeServerId(serverId))
            {
                return "That server is gone.";
            }

            if (_window == null)
            {
                return "WindowsGSM is not open.";
            }

            bool exists = false;
            _window.Dispatcher.Invoke(delegate
            {
                exists = _window.IsServerExist(serverId.Trim());
            });
            return exists ? null : "That server is gone.";
        }

        private static string ListServers()
        {
            var rows = new JArray();
            string root = ServerPath.Get(ServerPath.FolderName.Servers);
            if (!Directory.Exists(root))
            {
                return rows.ToString(Formatting.None);
            }

            foreach (string dir in Directory.GetDirectories(root))
            {
                string id = Path.GetFileName(dir);
                if (!ServerPath.IsSafeServerId(id))
                {
                    continue;
                }

                string cfg = Path.Combine(dir, "configs", "WindowsGSM.cfg");
                if (!File.Exists(cfg))
                {
                    continue;
                }

                var config = new ServerConfig(id);
                var row = new JObject();
                row["id"] = id;
                row["name"] = config.ServerName;
                row["game"] = config.ServerGame;
                row["status"] = StatusText(id);
                rows.Add(row);
            }

            return rows.ToString(Formatting.None);
        }

        private static string ServerStatus(string serverId)
        {
            var config = new ServerConfig(serverId);
            var row = new JObject();
            row["id"] = serverId;
            row["name"] = config.ServerName;
            row["game"] = config.ServerGame;
            row["status"] = StatusText(serverId);
            row["port"] = config.ServerPort;
            row["queryPort"] = config.ServerQueryPort;
            row["map"] = config.ServerMap;
            if (config.ServerGame == DAYZ.FullName)
            {
                row["mission"] = DayZMissionFiles.MissionName(serverId);
            }
            else if (ClassicServer.IsClassic(config.ServerGame))
            {
                row["mission"] = ClassicMissionFiles.MissionName(serverId, ClassicServer.IsEpoch(config.ServerGame));
            }

            return row.ToString(Formatting.None);
        }

        private static string StartCheck(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame))
            {
                return string.Join(Environment.NewLine, ClassicServer.Check(serverId, config.ServerGame));
            }

            if (config.ServerGame != DAYZ.FullName)
            {
                return "Start check through this tool is for DayZ, DayZ Mod, or DayZ Epoch.";
            }

            IEnumerable<string> others = null;
            if (_window != null)
            {
                others = _window.OtherGamePorts(serverId);
            }

            var lines = new List<string>();
            foreach (DayZCheck check in DayZPreflight.Check(serverId, others))
            {
                lines.Add((check.Problem ? "Problem: " : "Note: ") + check.Text);
            }

            return string.Join(Environment.NewLine, lines.ToArray());
        }

        private static string ReadLog(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (config.ServerGame == DAYZ.FullName)
            {
                return DayZCrashSummary.Summarize(serverId);
            }

            if (ClassicServer.IsClassic(config.ServerGame))
            {
                return ClassicServer.LatestLog(serverId, config.ServerGame);
            }

            return "No DayZ crash summary for this game. Status is " + StatusText(serverId) + ".";
        }

        private static string ListMissionFiles(string serverId)
        {
            var rows = new JArray();
            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame))
            {
                bool epoch = ClassicServer.IsEpoch(config.ServerGame);
                foreach (ClassicMissionFile file in ClassicMissionFiles.List(serverId, epoch))
                {
                    var row = new JObject();
                    row["path"] = file.RelativePath;
                    row["kind"] = file.Kind;
                    row["exists"] = file.Exists;
                    row["bytes"] = file.Bytes;
                    rows.Add(row);
                }

                return rows.ToString(Formatting.None);
            }

            foreach (DayZMissionFile file in DayZMissionFiles.List(serverId))
            {
                var row = new JObject();
                row["path"] = file.RelativePath;
                row["kind"] = file.Kind;
                row["exists"] = file.Exists;
                row["bytes"] = file.Bytes;
                rows.Add(row);
            }

            foreach (DayZExpansionFile file in DayZExpansionFiles.List(serverId))
            {
                var row = new JObject();
                row["path"] = file.RelativePath;
                row["kind"] = file.Kind;
                row["exists"] = file.Exists;
                row["bytes"] = file.Bytes;
                rows.Add(row);
            }

            return rows.ToString(Formatting.None);
        }

        private static string ReadMissionFile(string serverId, string path)
        {
            path = NormalizeToolPath(path);
            string expansion = ResolveExpansionPath(serverId, path);
            if (expansion != null)
            {
                if (!File.Exists(expansion))
                {
                    return "That file is not on disk.";
                }

                string expansionText = File.ReadAllText(expansion);
                if (expansionText.Length > 400000)
                {
                    return expansionText.Substring(0, 400000) + Environment.NewLine + "[truncated]";
                }

                return expansionText;
            }

            string full = ResolveToolPath(serverId, path);
            string secret = SecretFileNote(full, false);
            if (secret != null)
            {
                return secret;
            }

            if (!File.Exists(full))
            {
                return "That file is not on disk.";
            }

            string text = File.ReadAllText(full);
            if (text.Length > 400000)
            {
                return text.Substring(0, 400000) + Environment.NewLine + "[truncated]";
            }

            return text;
        }

        private static string WriteMissionFile(string serverId, string path, string text)
        {
            string relative = NormalizeToolPath(path);
            string expansion = ResolveExpansionPath(serverId, relative);
            if (expansion != null)
            {
                var file = new DayZExpansionFile();
                file.FullPath = expansion;
                file.RelativePath = relative;
                string expansionError = DayZExpansionFiles.SaveRaw(serverId, file, text ?? string.Empty);
                return expansionError ?? "Saved. Restart the server so DayZ loads the change.";
            }

            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame) && IsMissionRelative(relative))
            {
                string classicError = ClassicMissionFiles.Save(serverId, ClassicServer.IsEpoch(config.ServerGame), relative, text ?? string.Empty);
                return classicError ?? "Saved. Restart the server so the mission loads the change.";
            }

            if (IsMissionRelative(relative))
            {
                string error = DayZMissionFiles.Save(serverId, relative, text ?? string.Empty);
                return error ?? "Saved. Restart the server so DayZ loads the change.";
            }

            string full = DayZMissionFiles.ResolveServerPath(serverId, relative);
            if (!DayZMissionFiles.IsAllowedServerFile(serverId, full))
            {
                return "That path is outside this server.";
            }

            string secret = SecretFileNote(full, true);
            if (secret != null)
            {
                return secret;
            }

            string check = DayZMissionFiles.Validate(relative, text ?? string.Empty);
            if (check != null)
            {
                return check;
            }

            if (File.Exists(full))
            {
                string backupRoot = ServerPath.GetServersCache(serverId, "mission-backup");
                string backup = Path.Combine(backupRoot, relative.Replace('/', '\\'));
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.Copy(full, backup, true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllText(full, text ?? string.Empty, new UTF8Encoding(false));
            return "Saved.";
        }

        private static string ResolveToolPath(string serverId, string path)
        {
            string relative = NormalizeToolPath(path);
            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame) && IsMissionRelative(relative))
            {
                return ClassicMissionFiles.Resolve(serverId, ClassicServer.IsEpoch(config.ServerGame), relative);
            }

            if (IsMissionRelative(relative))
            {
                return DayZMissionFiles.ResolveMissionPath(serverId, relative);
            }

            return DayZMissionFiles.ResolveServerPath(serverId, relative);
        }

        private static string ResolveExpansionPath(string serverId, string path)
        {
            string relative = (path ?? string.Empty).Replace('/', '\\');
            if (relative.StartsWith("ExpansionMod\\", StringComparison.OrdinalIgnoreCase))
            {
                if (relative.IndexOf("..", StringComparison.Ordinal) >= 0)
                {
                    throw new InvalidOperationException("That path is outside this server.");
                }

                string root = Path.GetFullPath(DayZExpansionFiles.ProfilesRoot(serverId));
                string full = Path.GetFullPath(Path.Combine(root, relative));
                string prefix = root.TrimEnd('\\') + "\\";
                if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("That path is outside this server.");
                }

                return full;
            }

            return null;
        }

        private static string NormalizeToolPath(string path)
        {
            string relative = (path ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            if (relative.Equals("WindowsGSM.cfg", StringComparison.OrdinalIgnoreCase))
            {
                return "configs\\WindowsGSM.cfg";
            }

            return relative;
        }

        private static bool IsWritableText(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty);
            return ext.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sqf", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".hpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".fsm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ext", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cpp", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsMissionRelative(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative))
            {
                return false;
            }

            if (relative.StartsWith("mpmissions\\", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("configs\\", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("serverfiles\\", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("profiles\\", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return true;
        }

        private static string BuildStatus()
        {
            if (!_running)
            {
                if (LocalAiSettings.RemoteEnabled() && !_remoteListening)
                {
                    return "Remote AI tools could not listen on " + LocalAiSettings.BindAddress() + ". That address has to be on this machine.";
                }

                return "AI tools could not listen.";
            }

            var parts = new List<string>();
            if (_localListening)
            {
                parts.Add("Local AI tools are listening on 127.0.0.1 port " + LocalAiSettings.Port().ToString() + ".");
            }

            if (LocalAiSettings.RemoteEnabled())
            {
                string address = LocalAiSettings.BindAddress();
                if (_remoteListening)
                {
                    bool firewall = LocalAiFirewall.Sync(true, LocalAiSettings.Port());
                    parts.Add("Remote AI tools are listening on " + address + " port " + LocalAiSettings.Port().ToString() + ".");
                    parts.Add(firewall
                        ? "Windows Firewall allows that port from private and tunnel addresses, and blocks it from the public internet."
                        : "Windows Firewall did not add the remote AI rules, so allow that port on the tunnel and keep it off the public internet yourself.");
                    parts.Add("Copy WindowsGSM.Mcp.exe and the AI token to the Cursor PC, then paste the remote Cursor setup from Settings.");
                }
                else
                {
                    LocalAiFirewall.Clear();
                    parts.Add("Remote AI tools could not listen on " + address + ". That address has to be on this machine.");
                }
            }
            else
            {
                LocalAiFirewall.Clear();
            }

            return string.Join(" ", parts.ToArray());
        }

        private static bool ClientAllowed(TcpClient client)
        {
            try
            {
                IPEndPoint local = client.Client.LocalEndPoint as IPEndPoint;
                IPEndPoint remote = client.Client.RemoteEndPoint as IPEndPoint;
                if (local != null && IPAddress.IsLoopback(local.Address))
                {
                    return true;
                }

                return remote != null && LocalAiSettings.ClientAllowed(remote.Address);
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string BearerToken(string request)
        {
            if (string.IsNullOrWhiteSpace(request))
            {
                return string.Empty;
            }

            foreach (string line in request.Split(new[] { "\r\n" }, StringSplitOptions.None))
            {
                if (!line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string value = line.Substring(14).Trim();
                if (value.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
                {
                    return value.Substring(7).Trim();
                }
            }

            return string.Empty;
        }

        private static string SecretFileNote(string fullPath, bool write)
        {
            string name = Path.GetFileName(fullPath ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            if (name.EndsWith("-admin.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-password.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-hive.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("local-ai.token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("modio", StringComparison.OrdinalIgnoreCase)
                || name.Equals("curseforge", StringComparison.OrdinalIgnoreCase)
                || name.Equals("nexus", StringComparison.OrdinalIgnoreCase)
                || name.Equals("abiotic-modio-token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("eco-modio-token", StringComparison.OrdinalIgnoreCase))
            {
                return write
                    ? "That secret file cannot be written through AI tools."
                    : "That secret file cannot be read through AI tools. Hive login is available from read_hive, with the password hidden.";
            }

            if (write && (name.Equals("WindowsGSM.cfg", StringComparison.OrdinalIgnoreCase) || name.Equals("BEServer.cfg", StringComparison.OrdinalIgnoreCase)))
            {
                return "That settings file cannot be written through AI tools. Use the WindowsGSM desks.";
            }

            return null;
        }

        private static string StatusText(string serverId)
        {
            if (_window == null)
            {
                return "unknown";
            }

            try
            {
                int id = int.Parse(serverId);
                MainWindow.ServerMetadata meta;
                if (MainWindow._serverMetadata.TryGetValue(id, out meta) && meta != null)
                {
                    return meta.ServerStatus.ToString();
                }
            }
            catch (Exception)
            {
            }

            return "unknown";
        }

        private static string ReadHttp(NetworkStream stream)
        {
            var buffer = new MemoryStream();
            var chunk = new byte[4096];
            int headerEnd = -1;
            while (headerEnd < 0)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read <= 0)
                {
                    break;
                }

                buffer.Write(chunk, 0, read);
                headerEnd = IndexOf(buffer.ToArray(), new byte[] { 13, 10, 13, 10 });
                if (buffer.Length > MaxRequestBytes)
                {
                    throw new InvalidOperationException("That AI tools request is too large.");
                }
            }

            byte[] all = buffer.ToArray();
            string header = Encoding.UTF8.GetString(all, 0, headerEnd < 0 ? all.Length : headerEnd);
            int length = ContentLength(header);
            if (length < 0 || length > MaxRequestBytes)
            {
                throw new InvalidOperationException("That AI tools request is too large.");
            }

            int bodyStart = headerEnd < 0 ? all.Length : headerEnd + 4;
            while (all.Length - bodyStart < length)
            {
                int read = stream.Read(chunk, 0, chunk.Length);
                if (read <= 0)
                {
                    break;
                }

                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxRequestBytes)
                {
                    throw new InvalidOperationException("That AI tools request is too large.");
                }

                all = buffer.ToArray();
            }

            return Encoding.UTF8.GetString(all);
        }

        private static string BodyOf(string request)
        {
            int split = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return split < 0 ? string.Empty : request.Substring(split + 4);
        }

        private static int ContentLength(string header)
        {
            string[] lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
            foreach (string line in lines)
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int value;
                    if (int.TryParse(line.Substring(15).Trim(), out value))
                    {
                        return value;
                    }
                }
            }

            return 0;
        }

        private static int IndexOf(byte[] data, byte[] needle)
        {
            for (int i = 0; i <= data.Length - needle.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < needle.Length; j++)
                {
                    if (data[i + j] != needle[j])
                    {
                        match = false;
                        break;
                    }
                }

                if (match)
                {
                    return i;
                }
            }

            return -1;
        }

        private static void WriteHttp(NetworkStream stream, int status, string body)
        {
            byte[] payload = Encoding.UTF8.GetBytes(body ?? string.Empty);
            string header = "HTTP/1.1 " + status.ToString() + (status == 200 ? " OK" : " Error") + "\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: " + payload.Length.ToString() + "\r\nConnection: close\r\n\r\n";
            byte[] head = Encoding.ASCII.GetBytes(header);
            stream.Write(head, 0, head.Length);
            stream.Write(payload, 0, payload.Length);
        }
    }
}
