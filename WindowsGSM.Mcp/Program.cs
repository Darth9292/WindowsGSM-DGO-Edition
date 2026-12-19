using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Mcp
{
    internal static class Program
    {
        private static string _root;
        private static string _url;
        private static string _token;
        private static bool _newlineFraming;

        private static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveJson;
            return Run(args);
        }

        private static Assembly ResolveJson(object sender, ResolveEventArgs args)
        {
            if (new AssemblyName(args.Name).Name != "Newtonsoft.Json")
            {
                return null;
            }

            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("WindowsGSM.Mcp.ReferencesEx.Newtonsoft.Json.dll"))
            {
                if (stream == null)
                {
                    return null;
                }

                byte[] data = new byte[stream.Length];
                stream.Read(data, 0, data.Length);
                return Assembly.Load(data);
            }
        }

        private static int Run(string[] args)
        {
            _root = FindRoot(args);
            _url = FindUrl(args);
            string tokenError = LoadToken(args);
            if (tokenError != null)
            {
                Console.Error.WriteLine(tokenError);
                return 1;
            }

            string urlError = CheckUrl(_url);
            if (urlError != null)
            {
                Console.Error.WriteLine(urlError);
                return 1;
            }
            while (true)
            {
                JObject message = ReadMessage();
                if (message == null)
                {
                    return 0;
                }

                string method = message.Value<string>("method") ?? string.Empty;
                JToken id = message["id"];
                if (method == "initialize")
                {
                    Reply(id, InitializeResult());
                    continue;
                }

                if (method == "notifications/initialized" || method == "initialized")
                {
                    continue;
                }

                if (method == "ping")
                {
                    Reply(id, new JObject());
                    continue;
                }

                if (method == "tools/list")
                {
                    Reply(id, Tools());
                    continue;
                }

                if (method == "tools/call")
                {
                    Reply(id, Call(message["params"] as JObject));
                    continue;
                }

                if (id != null)
                {
                    Error(id, -32601, "Unknown method.");
                }
            }
        }

        private static JObject InitializeResult()
        {
            var result = new JObject();
            result["protocolVersion"] = "2024-11-05";
            var caps = new JObject();
            caps["tools"] = new JObject();
            result["capabilities"] = caps;
            var info = new JObject();
            info["name"] = "windowsgsm-dgo";
            info["version"] = ProductVersion();
            result["serverInfo"] = info;
            return result;
        }

        private static JObject Tools()
        {
            var tools = new JArray();
            tools.Add(Tool("list_servers", "List WindowsGSM servers on this PC.", new JObject()));
            tools.Add(Tool("server_status", "Show one server's name, game, status, ports, and map.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("run_start_check", "Run the start check for a DayZ, DayZ Mod, or DayZ Epoch server.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("read_log", "Read the latest DayZ crash summary and log tail, or the latest DayZ Mod or Epoch server log.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("list_mission_files", "List DayZ mission economy files, Expansion files, DayZ Mod and Epoch mission files, and classic profile files.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("list_files", "List editable files under the mission, configs, profiles, classic epoch-config or dayzmod-config, and top-level serverfiles.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("path", "string", "Optional folder or file prefix, such as epoch-config or db.")), "serverId"));
            tools.Add(Tool("search_files", "Search editable server files. Returns path, line, and a redacted snippet.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("query", "string", "Text or regular expression to find."), Field("path", "string", "Optional folder or file prefix."), Field("regex", "boolean", "True to treat query as a regular expression.")), "serverId", "query"));
            tools.Add(Tool("read_mission_file", "Read a mission, Expansion, profile, or server file. Use offset and limit to walk a large file.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("path", "string", "Mission path such as db\\\\types.xml, or a rooted path such as epoch-config\\\\chernarus.cfg."), Field("offset", "integer", "Character offset to start reading."), Field("limit", "integer", "Maximum characters to return.")), "serverId", "path"));
            tools.Add(Tool("write_mission_file", "Write a mission, Expansion, profile, or server text file. XML and JSON must stay valid. WindowsGSM.cfg and BattlEye cfg cannot be written.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("path", "string", "File path."), Field("text", "string", "Full file text."), Field("confirm", "string", "Pass yes to write.")), "serverId", "path", "text", "confirm"));
            tools.Add(Tool("patch_mission_file", "Replace one unique old_string in a file. Pass confirm=yes. XML and JSON must stay valid.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("path", "string", "File path."), Field("old_string", "string", "Exact text to replace. It must appear once."), Field("new_string", "string", "Replacement text."), Field("confirm", "string", "Pass yes to write.")), "serverId", "path", "old_string", "new_string", "confirm"));
            tools.Add(Tool("list_desks", "List the management desks this server can use.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("read_settings", "Read one server's WindowsGSM settings. The Steam token is hidden.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("write_settings", "Write WindowsGSM settings. GSLT and Discord webhook stay closed. IP, ports, map, and params need the server stopped. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to write."), Field("name", "string", "Server name."), Field("maxPlayers", "string", "Slot count."), Field("map", "string", "Map or mission."), Field("param", "string", "Start parameters."), Field("ip", "string", "Bind IP."), Field("port", "string", "Game port."), Field("queryPort", "string", "Query port."), Field("lanOnly", "boolean", "LAN only switch."), Field("autoStart", "boolean", "Start with WindowsGSM."), Field("autoRestart", "boolean", "Restart after a crash."), Field("autoUpdate", "boolean", "Auto update."), Field("updateOnStart", "boolean", "Update on start."), Field("backupOnStart", "boolean", "Backup on start."), Field("cpuPriority", "string", "CPU priority 0 to 5."), Field("cpuAffinity", "string", "CPU affinity bits.")), "serverId", "confirm"));
            tools.Add(Tool("read_schedule", "Read the restart schedule and the DayZ schedule switches.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("write_schedule", "Write the restart schedule. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to write."), Field("restartCrontab", "boolean", "Use the crontab restart."), Field("crontab", "string", "Crontab line."), Field("autoRestart", "boolean", "Restart after a crash."), Field("updateModsBeforeRestart", "boolean", "Update mods before a scheduled restart."), Field("backupBeforeModUpdate", "boolean", "Backup before a mod update."), Field("restartWarnings", "boolean", "Warn players before a restart.")), "serverId", "confirm"));
            tools.Add(Tool("read_console", "Read the current WindowsGSM console text for one server.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("wait_server", "Wait until a server is Started, Stopped, or Ready. Ready means classic RCon answers or DayZ SA query answers.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("status", "string", "Started, Stopped, or Ready."), Field("timeout", "integer", "Seconds to wait, 1 to 600.")), "serverId"));
            tools.Add(Tool("list_players", "List players on a running server.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("list_bans", "List DayZ ban.txt entries.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("add_ban", "Add a DayZ ban.txt entry. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("steamId", "string", "Steam64 id."), Field("reason", "string", "Ban reason."), Field("confirm", "string", "Pass yes to write.")), "serverId", "steamId", "confirm"));
            tools.Add(Tool("remove_ban", "Remove a DayZ ban.txt entry. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("steamId", "string", "Steam64 id."), Field("confirm", "string", "Pass yes to write.")), "serverId", "steamId", "confirm"));
            tools.Add(Tool("list_be_bans", "List BattlEye bans on a started DayZ, DayZ Mod, Epoch, or Arma 3 server.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("remove_be_ban", "Remove a BattlEye ban by the number from list_be_bans. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("ban", "string", "BattlEye ban number."), Field("confirm", "string", "Pass yes to write.")), "serverId", "ban", "confirm"));
            tools.Add(Tool("read_hive", "Read the DayZ Mod or Epoch hive login. The password is hidden.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("write_hive", "Write the DayZ Mod or Epoch hive login. Pass confirm=yes. Leave password empty to keep the current one.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to write."), Field("local", "boolean", "Use the local hive."), Field("host", "string", "Database host."), Field("port", "string", "Database port."), Field("database", "string", "Database name."), Field("username", "string", "Database user."), Field("password", "string", "Database password. Leave empty to keep the current one.")), "serverId", "confirm"));
            tools.Add(Tool("list_mods", "List workshop, catalog, or DayZ Launcher mods for one server, including installed and enabled classic packs.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("set_mod_enabled", "Enable or disable one installed mod. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("id", "string", "Workshop id, catalog id, or launcher folder."), Field("enabled", "boolean", "True to enable."), Field("confirm", "string", "Pass yes to write.")), "serverId", "id", "confirm"));
            tools.Add(Tool("apply_mods", "Apply the workshop, catalog, or classic launcher mod lists. Classic apply needs the server stopped. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to apply.")), "serverId", "confirm"));
            tools.Add(Tool("update_mods", "Update outdated workshop mods. The server must be stopped. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to update.")), "serverId", "confirm"));
            tools.Add(Tool("start_server", "Start one server. Pass confirm=yes. The reply includes status and a short console or log tail.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to start.")), "serverId", "confirm"));
            tools.Add(Tool("stop_server", "Stop one server. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to stop.")), "serverId", "confirm"));
            tools.Add(Tool("restart_server", "Restart one server. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to restart.")), "serverId", "confirm"));
            tools.Add(Tool("backup_server", "Back up a stopped server. Pass confirm=yes. The reply names the zip when the backup succeeds.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("confirm", "string", "Pass yes to back up.")), "serverId", "confirm"));
            tools.Add(Tool("list_backups", "List WGSM backup zips for one server.", Fields(Field("serverId", "string", "WindowsGSM server id.")), "serverId"));
            tools.Add(Tool("restore_backup", "Restore a stopped server from a WGSM backup zip. This deletes the current server folder. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("backup", "string", "Backup zip name from list_backups."), Field("confirm", "string", "Pass yes to restore.")), "serverId", "backup", "confirm"));
            tools.Add(Tool("send_rcon", "Send a BattlEye or remote command. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("command", "string", "RCon command."), Field("confirm", "string", "Pass yes to send.")), "serverId", "command", "confirm"));
            tools.Add(Tool("kick_player", "Kick a player by the number from list_players. Pass confirm=yes.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("player", "string", "Player number."), Field("reason", "string", "Kick reason."), Field("confirm", "string", "Pass yes to kick.")), "serverId", "player", "confirm"));
            tools.Add(Tool("ban_player", "Ban a player by the number from list_players. Pass confirm=yes. 0 minutes is permanent.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("player", "string", "Player number."), Field("minutes", "string", "Ban length in minutes. 0 is permanent."), Field("reason", "string", "Ban reason."), Field("confirm", "string", "Pass yes to ban.")), "serverId", "player", "confirm"));
            tools.Add(Tool("say_server", "Say a message in game. Pass confirm=yes. Leave player empty to say it to everyone.", Fields(Field("serverId", "string", "WindowsGSM server id."), Field("text", "string", "Message text."), Field("player", "string", "Optional player number."), Field("confirm", "string", "Pass yes to say.")), "serverId", "text", "confirm"));
            var result = new JObject();
            result["tools"] = tools;
            return result;
        }

        private static JObject Call(JObject parameters)
        {
            string name = parameters == null ? string.Empty : parameters.Value<string>("name");
            JObject arguments = parameters == null ? new JObject() : parameters["arguments"] as JObject ?? new JObject();
            string text;
            bool error = false;
            try
            {
                text = Forward(name, arguments);
            }
            catch (Exception ex)
            {
                text = ex.Message;
                error = true;
            }

            var content = new JObject();
            content["type"] = "text";
            content["text"] = text ?? string.Empty;
            var result = new JObject();
            result["content"] = new JArray(content);
            result["isError"] = error;
            return result;
        }

        private static string Forward(string name, JObject arguments)
        {
            string tokenPath = Path.Combine(_root, "configs", "local-ai.token");
            string settingsPath = Path.Combine(_root, "configs", "local-ai.json");
            string token = _token;
            if (string.IsNullOrWhiteSpace(token))
            {
                if (!File.Exists(tokenPath))
                {
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(_url)
                        ? "Turn on Allow AI tools in WindowsGSM Settings first."
                        : "Put local-ai.token next to WindowsGSM.Mcp.exe, or pass --token-file, or set WGSM_AI_TOKEN.");
                }

                token = File.ReadAllText(tokenPath).Trim();
            }

            int port = 18765;
            if (File.Exists(settingsPath))
            {
                JObject settings = JObject.Parse(File.ReadAllText(settingsPath));
                int parsed;
                if (settings["port"] != null && int.TryParse(settings["port"].ToString(), out parsed))
                {
                    port = parsed;
                }
            }

            var payload = new JObject();
            payload["token"] = token;
            payload["name"] = name;
            payload["arguments"] = arguments;
            string body = payload.ToString(Formatting.None);
            string url = string.IsNullOrWhiteSpace(_url) ? "http://127.0.0.1:" + port.ToString() + "/" : _url;
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "POST";
            request.ContentType = "application/json";
            request.Headers["Authorization"] = "Bearer " + token;
            request.Timeout = 600000;
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            request.ContentLength = bytes.Length;
            using (Stream stream = request.GetRequestStream())
            {
                stream.Write(bytes, 0, bytes.Length);
            }

            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    JObject reply = JObject.Parse(reader.ReadToEnd());
                    if (reply.Value<bool?>("ok") == true)
                    {
                        string text = reply.Value<string>("text") ?? string.Empty;
                        if (IsToolFailure(text))
                        {
                            throw new InvalidOperationException(text);
                        }

                        return text;
                    }

                    throw new InvalidOperationException(reply.Value<string>("error") ?? "WindowsGSM refused the call.");
                }
            }
            catch (WebException ex)
            {
                if (ex.Response != null)
                {
                    using (var reader = new StreamReader(ex.Response.GetResponseStream()))
                    {
                        string bodyText = reader.ReadToEnd();
                        try
                        {
                            JObject reply = JObject.Parse(bodyText);
                            throw new InvalidOperationException(reply.Value<string>("error") ?? bodyText);
                        }
                        catch (InvalidOperationException)
                        {
                            throw;
                        }
                        catch (Exception)
                        {
                            throw new InvalidOperationException(bodyText);
                        }
                    }
                }

                throw new InvalidOperationException("WindowsGSM is not listening. Open WindowsGSM and turn on Allow AI tools. On another PC, add a RustDesk TCP tunnel to 127.0.0.1 port 18765.");
            }
        }

        private static JObject Tool(string name, string description, JObject properties, params string[] requiredNames)
        {
            var schema = new JObject();
            schema["type"] = "object";
            schema["properties"] = properties;
            var required = new JArray();
            if (requiredNames == null || requiredNames.Length == 0)
            {
                foreach (JProperty property in properties.Properties())
                {
                    required.Add(property.Name);
                }
            }
            else
            {
                foreach (string requiredName in requiredNames)
                {
                    required.Add(requiredName);
                }
            }

            schema["required"] = required;
            var tool = new JObject();
            tool["name"] = name;
            tool["description"] = description;
            tool["inputSchema"] = schema;
            return tool;
        }

        private static JObject Fields(params JProperty[] fields)
        {
            var properties = new JObject();
            foreach (JProperty field in fields)
            {
                properties.Add(field);
            }

            return properties;
        }

        private static JProperty Field(string name, string type, string description)
        {
            var item = new JObject();
            item["type"] = type;
            item["description"] = description;
            return new JProperty(name, item);
        }

        private static bool IsToolFailure(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            string value = text.Trim();
            if (value.Length > 240 || value.IndexOf('\n') >= 0 || value.IndexOf('\r') >= 0)
            {
                return false;
            }

            if (value.StartsWith("{", StringComparison.Ordinal) || value.StartsWith("[", StringComparison.Ordinal))
            {
                return false;
            }

            return value.StartsWith("Pass ", StringComparison.Ordinal)
                || value.StartsWith("That ", StringComparison.Ordinal)
                || value.StartsWith("Unknown tool", StringComparison.Ordinal)
                || value.StartsWith("WindowsGSM is not open", StringComparison.Ordinal)
                || value.IndexOf("through this tool is", StringComparison.Ordinal) >= 0
                || value.StartsWith("This game has no", StringComparison.Ordinal)
                || value.StartsWith("This server has no", StringComparison.Ordinal)
                || value.StartsWith("Stop the server before", StringComparison.Ordinal)
                || value.IndexOf("did not finish", StringComparison.Ordinal) >= 0
                || value.IndexOf("did not answer", StringComparison.Ordinal) >= 0
                || value.StartsWith("That action is still running", StringComparison.Ordinal)
                || value.StartsWith("Start check through this tool", StringComparison.Ordinal)
                || value.IndexOf(", so there is no player list.", StringComparison.Ordinal) >= 0
                || value.IndexOf(", so RCon was not sent.", StringComparison.Ordinal) >= 0
                || value.StartsWith("No DayZ crash summary", StringComparison.Ordinal);
        }

        private static string ProductVersion()
        {
            foreach (string exe in VersionCandidates())
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
                    {
                        return AssemblyName.GetAssemblyName(exe).Version.ToString();
                    }
                }
                catch (Exception)
                {
                }
            }

            return "unknown";
        }

        private static string[] VersionCandidates()
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string parent = null;
            try
            {
                DirectoryInfo info = Directory.GetParent(baseDir);
                parent = info == null ? null : info.FullName;
            }
            catch (Exception)
            {
            }

            return new string[]
            {
                Path.Combine(baseDir, "WindowsGSM.exe"),
                string.IsNullOrWhiteSpace(_root) ? null : Path.Combine(_root, "WindowsGSM.exe"),
                string.IsNullOrWhiteSpace(parent) ? null : Path.Combine(parent, "WindowsGSM.exe")
            };
        }

        private static string FindRoot(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--root")
                {
                    return Path.GetFullPath(args[i + 1]);
                }
            }

            string env = Environment.GetEnvironmentVariable("WGSM_PATH");
            if (!string.IsNullOrWhiteSpace(env))
            {
                return Path.GetFullPath(env);
            }

            return Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
        }

        private static string FindUrl(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--url")
                {
                    return args[i + 1];
                }
            }

            string env = Environment.GetEnvironmentVariable("WGSM_AI_URL");
            return string.IsNullOrWhiteSpace(env) ? string.Empty : env.Trim();
        }

        private static string CheckUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            Uri parsed;
            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out parsed) || (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps))
            {
                return "AI tools use http://127.0.0.1:18765/ through a RustDesk TCP tunnel.";
            }

            if (parsed.Scheme == Uri.UriSchemeHttps)
            {
                return "AI tools stay on the local tunnel. Use http://127.0.0.1:18765/.";
            }

            string host = parsed.Host;
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                return "AI tools need localhost or 127.0.0.1, not a public name.";
            }

            if (IPAddress.IsLoopback(ip))
            {
                return null;
            }

            return "AI tools stay on 127.0.0.1. Use a RustDesk TCP tunnel instead of a remote address.";
        }

        private static string LoadToken(string[] args)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] != "--token-file")
                {
                    continue;
                }

                string path = ResolveTokenPath(args[i + 1]);
                if (path == null)
                {
                    return "The AI token file was not found. Put local-ai.token next to WindowsGSM.Mcp.exe, or pass the full path to --token-file.";
                }

                _token = File.ReadAllText(path).Trim();
                return string.IsNullOrWhiteSpace(_token) ? "The AI token file is empty." : null;
            }

            string env = Environment.GetEnvironmentVariable("WGSM_AI_TOKEN");
            if (!string.IsNullOrWhiteSpace(env))
            {
                _token = env.Trim();
                return null;
            }

            if (!string.IsNullOrWhiteSpace(_url))
            {
                string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "local-ai.token");
                if (File.Exists(beside))
                {
                    _token = File.ReadAllText(beside).Trim();
                }
            }

            return null;
        }

        private static string ResolveTokenPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            if (File.Exists(path))
            {
                return Path.GetFullPath(path);
            }

            string beside = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
            if (File.Exists(beside))
            {
                return beside;
            }

            if (!string.IsNullOrWhiteSpace(_root))
            {
                string rooted = Path.Combine(_root, path);
                if (File.Exists(rooted))
                {
                    return rooted;
                }
            }

            return null;
        }

        private static JObject ReadMessage()
        {
            Stream input = Console.OpenStandardInput();
            string first = ReadLine(input);
            while (first != null && first.Trim().Length == 0)
            {
                first = ReadLine(input);
            }

            if (first == null)
            {
                return null;
            }

            first = first.Trim();
            if (first.StartsWith("{", StringComparison.Ordinal))
            {
                _newlineFraming = true;
                return JObject.Parse(first);
            }

            _newlineFraming = false;
            int length = 0;
            string line = first;
            while (true)
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line.Substring(15).Trim(), out length);
                }

                if (line.Length == 0)
                {
                    break;
                }

                line = ReadLine(input);
                if (line == null)
                {
                    return null;
                }
            }

            if (length <= 0)
            {
                return null;
            }

            var buffer = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int read = input.Read(buffer, offset, length - offset);
                if (read <= 0)
                {
                    return null;
                }

                offset += read;
            }

            return JObject.Parse(Encoding.UTF8.GetString(buffer));
        }

        private static string ReadLine(Stream input)
        {
            var builder = new StringBuilder();
            while (true)
            {
                int next = input.ReadByte();
                if (next < 0)
                {
                    return builder.Length == 0 ? null : builder.ToString();
                }

                if (next == '\n')
                {
                    return builder.ToString();
                }

                if (next != '\r')
                {
                    builder.Append((char)next);
                }
            }
        }

        private static void Reply(JToken id, JObject result)
        {
            var message = new JObject();
            message["jsonrpc"] = "2.0";
            message["id"] = id;
            message["result"] = result;
            WriteMessage(message);
        }

        private static void Error(JToken id, int code, string text)
        {
            var error = new JObject();
            error["code"] = code;
            error["message"] = text;
            var message = new JObject();
            message["jsonrpc"] = "2.0";
            message["id"] = id;
            message["error"] = error;
            WriteMessage(message);
        }

        private static void WriteMessage(JObject message)
        {
            string json = message.ToString(Formatting.None);
            Stream output = Console.OpenStandardOutput();
            if (_newlineFraming)
            {
                byte[] line = Encoding.UTF8.GetBytes(json + "\n");
                output.Write(line, 0, line.Length);
                output.Flush();
                return;
            }

            byte[] body = Encoding.UTF8.GetBytes(json);
            string header = "Content-Length: " + body.Length.ToString() + "\r\n\r\n";
            byte[] head = Encoding.ASCII.GetBytes(header);
            output.Write(head, 0, head.Length);
            output.Write(body, 0, body.Length);
            output.Flush();
        }
    }
}
