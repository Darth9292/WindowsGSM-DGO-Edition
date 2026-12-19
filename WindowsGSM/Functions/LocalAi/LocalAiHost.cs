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
        private static bool _listening;
        private const int MaxRequestBytes = 2 * 1024 * 1024;

        public static void Attach(MainWindow window)
        {
            _window = window;
            LocalAiFirewall.Clear();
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
                _listening = false;
                LocalAiFirewall.Clear();
                try
                {
                    if (LocalAiSettings.Enabled())
                    {
                        StartListener(IPAddress.Loopback, port);
                        _listening = true;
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
                    _listening = false;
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
                _listening = false;
                _status = "AI tools are off.";
            }
        }

        public static string Status()
        {
            return _status ?? "AI tools are off.";
        }

        public static string Handle(string name, JObject arguments)
        {
            return HandleResult(name, arguments).ReplyText();
        }

        public static LocalAiResult HandleResult(string name, JObject arguments)
        {
            LocalAiResult result = Dispatch(name, arguments ?? new JObject());
            result.Text = LocalAiRedact.Apply(result.Text);
            return result;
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
                            responseBody = "{\"ok\":false,\"error\":\"AI tools accept a local connection only. Use a RustDesk TCP tunnel to 127.0.0.1.\"}";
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
                            LocalAiResult result = HandleResult(name, arguments);
                            var reply = new JObject();
                            if (!result.Ok)
                            {
                                reply["ok"] = false;
                                reply["error"] = result.Text;
                            }
                            else
                            {
                                reply["ok"] = true;
                                reply["text"] = result.Text;
                            }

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

        private static LocalAiResult Dispatch(string name, JObject arguments)
        {
            if (name == "list_servers")
            {
                return LocalAiResult.Success(ListServers());
            }

            string serverId = arguments.Value<string>("serverId") ?? arguments.Value<string>("server_id");
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return LocalAiResult.Fail("Pass serverId.");
            }

            string missing = RequireExistingServer(serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            serverId = serverId.Trim();
            arguments["serverId"] = serverId;

            if (name == "server_status")
            {
                return LocalAiResult.Success(ServerStatus(serverId));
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
                return LocalAiResult.Success(ListMissionFiles(serverId));
            }

            if (name == "list_files")
            {
                return LocalAiFiles.List(serverId, arguments.Value<string>("path"));
            }

            if (name == "search_files")
            {
                return LocalAiFiles.Search(serverId, arguments.Value<string>("query"), arguments.Value<string>("path"), Flag(arguments, "regex"));
            }

            if (name == "read_mission_file")
            {
                return LocalAiFiles.Read(serverId, arguments.Value<string>("path"), arguments);
            }

            if (name == "write_mission_file")
            {
                if (!Confirmed(arguments))
                {
                    return LocalAiResult.Fail("Pass confirm=yes to write a file on server " + serverId + ".");
                }

                string writePath = arguments.Value<string>("path");
                if (!LocalAiFiles.IsWritableText(writePath))
                {
                    return LocalAiResult.Fail("That file type cannot be written.");
                }

                return WriteMissionFile(serverId, writePath, arguments.Value<string>("text"));
            }

            if (name == "patch_mission_file")
            {
                if (!Confirmed(arguments))
                {
                    return LocalAiResult.Fail("Pass confirm=yes to patch a file on server " + serverId + ".");
                }

                return PatchMissionFile(serverId, arguments);
            }

            LocalAiResult extra = LocalAiActions.TryHandle(_window, name, arguments);
            if (extra != null)
            {
                return extra;
            }

            return LocalAiResult.Fail("Unknown tool.");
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

        private static bool Confirmed(JObject arguments)
        {
            if (arguments == null || arguments["confirm"] == null)
            {
                return false;
            }

            string value = arguments["confirm"].ToString().Trim();
            return value.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value == "1";
        }

        private static bool Flag(JObject arguments, string name)
        {
            if (arguments == null || arguments[name] == null)
            {
                return false;
            }

            string value = arguments[name].ToString().Trim();
            return value.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value == "1";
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

        private static LocalAiResult StartCheck(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame))
            {
                return LocalAiResult.Success(string.Join(Environment.NewLine, ClassicServer.Check(serverId, config.ServerGame)));
            }

            if (config.ServerGame != DAYZ.FullName)
            {
                return LocalAiResult.Fail("Start check through this tool is for DayZ, DayZ Mod, or DayZ Epoch.");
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

            return LocalAiResult.Success(string.Join(Environment.NewLine, lines.ToArray()));
        }

        private static LocalAiResult ReadLog(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (config.ServerGame == DAYZ.FullName)
            {
                return LocalAiResult.Success(DayZCrashSummary.SummarizeWithTail(serverId));
            }

            if (ClassicServer.IsClassic(config.ServerGame))
            {
                return LocalAiResult.Success(ClassicServer.LatestLog(serverId, config.ServerGame));
            }

            return LocalAiResult.Fail("No DayZ crash summary for this game. Status is " + StatusText(serverId) + ".");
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

                AddProfileFiles(rows, ClassicServer.Profile(serverId, config.ServerGame), epoch ? "epoch-config" : "dayzmod-config");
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

            string serverCfg = Path.Combine(ServerPath.GetServersServerFiles(serverId), "serverDZ.cfg");
            var cfgRow = new JObject();
            cfgRow["path"] = "serverfiles\\serverDZ.cfg";
            cfgRow["kind"] = "config";
            cfgRow["exists"] = File.Exists(serverCfg);
            cfgRow["bytes"] = File.Exists(serverCfg) ? new FileInfo(serverCfg).Length : 0;
            rows.Add(cfgRow);

            return rows.ToString(Formatting.None);
        }

        private static void AddProfileFiles(JArray rows, string folder, string prefix)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories))
            {
                if (!LocalAiFiles.IsWritableText(file) || LocalAiFiles.SecretNote(file, false) != null)
                {
                    continue;
                }

                string relative = prefix + "\\" + file.Substring(folder.TrimEnd('\\').Length).TrimStart('\\');
                var row = new JObject();
                row["path"] = relative;
                row["kind"] = "profile";
                row["exists"] = true;
                row["bytes"] = new FileInfo(file).Length;
                rows.Add(row);
            }
        }

        private static LocalAiResult PatchMissionFile(string serverId, JObject arguments)
        {
            string path = arguments.Value<string>("path");
            if (!LocalAiFiles.IsWritableText(path))
            {
                return LocalAiResult.Fail("That file type cannot be written.");
            }

            string full;
            LocalAiResult error;
            string current = LocalAiFiles.ReadFull(serverId, path, out full, out error);
            if (error != null)
            {
                return error;
            }

            string patchError;
            string next = LocalAiFiles.ApplyPatch(current, arguments.Value<string>("old_string"), arguments.Value<string>("new_string"), out patchError);
            if (patchError != null)
            {
                return LocalAiResult.Fail(patchError);
            }

            return WriteMissionFile(serverId, path, next);
        }

        private static LocalAiResult WriteMissionFile(string serverId, string path, string text)
        {
            string relative = LocalAiFiles.Normalize(path);
            string expansion = LocalAiFiles.ResolveExpansionPath(serverId, relative);
            if (expansion != null)
            {
                string expansionSecret = LocalAiFiles.SecretNote(expansion, true);
                if (expansionSecret != null)
                {
                    return LocalAiResult.Fail(expansionSecret);
                }

                var file = new DayZExpansionFile();
                file.FullPath = expansion;
                file.RelativePath = relative;
                string expansionError = DayZExpansionFiles.SaveRaw(serverId, file, text ?? string.Empty);
                return expansionError == null
                    ? LocalAiResult.Success("Saved. Restart the server so DayZ loads the change.")
                    : LocalAiResult.Fail(expansionError);
            }

            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame) && LocalAiFiles.IsMissionRelative(relative))
            {
                string classicFull = ClassicMissionFiles.Resolve(serverId, ClassicServer.IsEpoch(config.ServerGame), relative);
                string classicSecret = LocalAiFiles.SecretNote(classicFull, true);
                if (classicSecret != null)
                {
                    return LocalAiResult.Fail(classicSecret);
                }

                string classicError = ClassicMissionFiles.Save(serverId, ClassicServer.IsEpoch(config.ServerGame), relative, text ?? string.Empty);
                return classicError == null
                    ? LocalAiResult.Success("Saved. Restart the server so the mission loads the change.")
                    : LocalAiResult.Fail(classicError);
            }

            if (LocalAiFiles.IsMissionRelative(relative))
            {
                string missionFull = DayZMissionFiles.ResolveMissionPath(serverId, relative);
                string missionSecret = LocalAiFiles.SecretNote(missionFull, true);
                if (missionSecret != null)
                {
                    return LocalAiResult.Fail(missionSecret);
                }

                string error = DayZMissionFiles.Save(serverId, relative, text ?? string.Empty);
                return error == null
                    ? LocalAiResult.Success("Saved. Restart the server so DayZ loads the change.")
                    : LocalAiResult.Fail(error);
            }

            string full = LocalAiFiles.ResolveServerPath(serverId, relative);
            if (!LocalAiFiles.IsAllowed(serverId, full))
            {
                return LocalAiResult.Fail("That path is outside this server.");
            }

            string secret = LocalAiFiles.SecretNote(full, true);
            if (secret != null)
            {
                return LocalAiResult.Fail(secret);
            }

            string check = DayZMissionFiles.Validate(relative, text ?? string.Empty);
            if (check != null)
            {
                return LocalAiResult.Fail(check);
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
            return LocalAiResult.Success("Saved.");
        }

        private static string BuildStatus()
        {
            if (!_running || !_listening)
            {
                return "AI tools could not listen.";
            }

            return "AI tools are listening on 127.0.0.1 port " + LocalAiSettings.Port().ToString() + ". For another PC, add a RustDesk TCP tunnel to that port.";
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
