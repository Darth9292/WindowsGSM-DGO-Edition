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
            tools.Add(Tool("server_status", "Show one server's name, game, status, ports, and map.", Props("serverId")));
            tools.Add(Tool("run_start_check", "Run the start check for a DayZ, DayZ Mod, or DayZ Epoch server.", Props("serverId")));
            tools.Add(Tool("read_log", "Read the latest DayZ log summary, or the latest DayZ Mod or Epoch server log.", Props("serverId")));
            tools.Add(Tool("list_mission_files", "List DayZ mission economy files, Expansion files, or DayZ Mod and Epoch mission files.", Props("serverId")));
            tools.Add(Tool("read_mission_file", "Read a mission, Expansion, or server file. Pass serverId and path.", Props("serverId", "path")));
            tools.Add(Tool("write_mission_file", "Write a mission, Expansion, or server text file. Pass serverId, path, text, and confirm=yes. XML and JSON must stay valid.", Optional("serverId", "path", "text", "confirm"), "serverId", "path", "text"));
            tools.Add(Tool("list_desks", "List the management desks this server can use.", Props("serverId")));
            tools.Add(Tool("read_settings", "Read one server's WindowsGSM settings. The Steam token is hidden.", Props("serverId")));
            tools.Add(Tool("read_schedule", "Read the restart schedule and the DayZ schedule switches.", Props("serverId")));
            tools.Add(Tool("write_schedule", "Write the restart schedule. Pass confirm=yes.", Optional("serverId", "confirm", "restartCrontab", "crontab", "autoRestart", "updateModsBeforeRestart", "backupBeforeModUpdate", "restartWarnings"), "serverId"));
            tools.Add(Tool("read_console", "Read the current WindowsGSM console text for one server.", Props("serverId")));
            tools.Add(Tool("list_players", "List players on a running server.", Props("serverId")));
            tools.Add(Tool("list_bans", "List DayZ ban.txt entries.", Props("serverId")));
            tools.Add(Tool("add_ban", "Add a DayZ ban.txt entry. Pass confirm=yes.", Optional("serverId", "steamId", "reason", "confirm"), "serverId", "steamId"));
            tools.Add(Tool("remove_ban", "Remove a DayZ ban.txt entry. Pass confirm=yes.", Optional("serverId", "steamId", "confirm"), "serverId", "steamId"));
            tools.Add(Tool("read_hive", "Read the DayZ Mod or Epoch hive login. The password is hidden.", Props("serverId")));
            tools.Add(Tool("write_hive", "Write the DayZ Mod or Epoch hive login. Pass confirm=yes. Leave password empty to keep the current one.", Optional("serverId", "confirm", "local", "host", "port", "database", "username", "password"), "serverId"));
            tools.Add(Tool("list_mods", "List workshop, catalog, or DayZ Launcher mods for one server.", Props("serverId")));
            tools.Add(Tool("set_mod_enabled", "Enable or disable one installed mod. Pass confirm=yes.", Optional("serverId", "id", "enabled", "confirm"), "serverId", "id"));
            tools.Add(Tool("apply_mods", "Apply the workshop and catalog mod lists. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("update_mods", "Update outdated workshop mods. The server must be stopped. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("start_server", "Start one server. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("stop_server", "Stop one server. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("restart_server", "Restart one server. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("backup_server", "Back up a stopped server. Pass confirm=yes.", Optional("serverId", "confirm"), "serverId"));
            tools.Add(Tool("send_rcon", "Send a BattlEye or remote command. Pass confirm=yes.", Optional("serverId", "command", "confirm"), "serverId", "command"));
            tools.Add(Tool("kick_player", "Kick a player by the number from list_players. Pass confirm=yes.", Optional("serverId", "player", "reason", "confirm"), "serverId", "player"));
            tools.Add(Tool("ban_player", "Ban a player by the number from list_players. Pass confirm=yes. 0 minutes is permanent.", Optional("serverId", "player", "minutes", "reason", "confirm"), "serverId", "player"));
            tools.Add(Tool("say_server", "Say a message in game. Pass confirm=yes. Leave player empty to say it to everyone.", Optional("serverId", "text", "player", "confirm"), "serverId", "text"));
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
                        ? "Turn on Allow local AI tools in WindowsGSM Settings first."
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
                        return reply.Value<string>("text") ?? string.Empty;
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

                throw new InvalidOperationException("WindowsGSM is not listening. Open WindowsGSM and turn on Allow local AI tools, or Allow remote AI tools on the VPS.");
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

        private static JObject Props(params string[] names)
        {
            var properties = new JObject();
            foreach (string name in names)
            {
                var item = new JObject();
                item["type"] = "string";
                properties[name] = item;
            }

            return properties;
        }

        private static JObject Optional(params string[] names)
        {
            return Props(names);
        }

        private static string ProductVersion()
        {
            try
            {
                string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "WindowsGSM.exe");
                if (File.Exists(exe))
                {
                    return AssemblyName.GetAssemblyName(exe).Version.ToString();
                }
            }
            catch (Exception)
            {
            }

            return "1.0.0";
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
                return "Remote AI tools use an http address on a private or tunnel IP, for example http://192.168.1.10:18765/.";
            }

            if (parsed.Scheme == Uri.UriSchemeHttps)
            {
                return "Remote AI tools stay on the private tunnel. Use http on that tunnel address.";
            }

            string host = parsed.Host;
            if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            IPAddress ip;
            if (!IPAddress.TryParse(host, out ip))
            {
                return "Remote AI tools need the private or tunnel IP, not a public name.";
            }

            if (IPAddress.IsLoopback(ip))
            {
                return null;
            }

            byte[] bytes = ip.GetAddressBytes();
            if (bytes.Length != 4)
            {
                return "Remote AI tools listen on an IPv4 private or tunnel address.";
            }

            if (bytes[0] == 10 || (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127))
            {
                return null;
            }

            return "Remote AI tools stay on a private or tunnel address. A public address is refused.";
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
            string header = ReadHeader(input);
            if (header == null)
            {
                return null;
            }

            int length = 0;
            foreach (string line in header.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                {
                    int.TryParse(line.Substring(15).Trim(), out length);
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

        private static string ReadHeader(Stream input)
        {
            var builder = new StringBuilder();
            int prev = 0;
            while (true)
            {
                int next = input.ReadByte();
                if (next < 0)
                {
                    return builder.Length == 0 ? null : builder.ToString();
                }

                builder.Append((char)next);
                if (prev == '\n' && next == '\n')
                {
                    return builder.ToString();
                }

                if (builder.Length >= 4 && builder.ToString(builder.Length - 4, 4) == "\r\n\r\n")
                {
                    return builder.ToString();
                }

                prev = next;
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
            byte[] body = Encoding.UTF8.GetBytes(json);
            string header = "Content-Length: " + body.Length.ToString() + "\r\n\r\n";
            byte[] head = Encoding.ASCII.GetBytes(header);
            Stream output = Console.OpenStandardOutput();
            output.Write(head, 0, head.Length);
            output.Write(body, 0, body.Length);
            output.Flush();
        }
    }
}
