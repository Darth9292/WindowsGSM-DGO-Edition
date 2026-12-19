using System;
using System.IO;
using System.Net;
using System.Text;
using Newtonsoft.Json.Linq;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.LocalAi
{
    public static class LocalAiSettings
    {
        public const int DefaultPort = 18765;

        public static string SettingsPath()
        {
            return ServerPath.Get(ServerPath.FolderName.Configs, "local-ai.json");
        }

        public static string TokenPath()
        {
            return ServerPath.Get(ServerPath.FolderName.Configs, "local-ai.token");
        }

        public static bool Enabled()
        {
            JObject document = Read();
            return Flag(document, "enabled") || Flag(document, "remoteEnabled");
        }

        public static int Port()
        {
            JObject document = Read();
            JToken port = document["port"];
            int value;
            if (port != null && int.TryParse(port.ToString(), out value) && value > 0 && value < 65536)
            {
                return value;
            }

            return DefaultPort;
        }

        public static string Token()
        {
            string token = Dedicated.ReadSecret(TokenPath());
            if (!string.IsNullOrWhiteSpace(token))
            {
                return token;
            }

            token = Dedicated.Token(24);
            Dedicated.WriteSecret(TokenPath(), token);
            return token;
        }

        public static void SetEnabled(bool enabled)
        {
            JObject document = Read();
            document["enabled"] = enabled;
            document["port"] = Port();
            document.Remove("remoteEnabled");
            document.Remove("bindAddress");
            Write(document);
            if (enabled)
            {
                Token();
            }
        }

        public static bool ClientAllowed(IPAddress address)
        {
            if (address == null)
            {
                return false;
            }

            if (address.IsIPv4MappedToIPv6)
            {
                address = address.MapToIPv4();
            }

            return IPAddress.IsLoopback(address);
        }

        public static bool TokenEquals(string left, string right)
        {
            byte[] a = Encoding.UTF8.GetBytes(left ?? string.Empty);
            byte[] b = Encoding.UTF8.GetBytes(right ?? string.Empty);
            int diff = a.Length ^ b.Length;
            int length = Math.Min(a.Length, b.Length);
            for (int i = 0; i < length; i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0 && a.Length > 0;
        }

        public static string CursorConfig(bool rustdesk)
        {
            string exe = Path.Combine(MainWindow.WGSM_PATH ?? string.Empty, "WindowsGSM.Mcp.exe");
            var server = new JObject();
            server["command"] = rustdesk ? "WindowsGSM.Mcp.exe" : exe;
            if (rustdesk)
            {
                var args = new JArray();
                args.Add("--url");
                args.Add("http://127.0.0.1:" + Port().ToString() + "/");
                server["args"] = args;
            }

            var servers = new JObject();
            servers["windowsgsm-dgo"] = server;
            var root = new JObject();
            root["mcpServers"] = servers;
            return root.ToString();
        }

        private static bool Flag(JObject document, string name)
        {
            JToken enabled = document[name];
            return enabled != null && enabled.Type == JTokenType.Boolean && (bool)enabled;
        }

        private static void Write(JObject document)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath()));
            File.WriteAllText(SettingsPath(), document.ToString());
        }

        private static JObject Read()
        {
            try
            {
                if (File.Exists(SettingsPath()))
                {
                    return JObject.Parse(File.ReadAllText(SettingsPath()));
                }
            }
            catch (Exception)
            {
            }

            var document = new JObject();
            document["enabled"] = false;
            document["port"] = DefaultPort;
            return document;
        }
    }
}
