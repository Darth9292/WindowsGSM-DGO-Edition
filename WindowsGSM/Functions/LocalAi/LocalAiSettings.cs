using System;
using System.IO;
using System.Net;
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
            return LocalEnabled() || RemoteEnabled();
        }

        public static bool LocalEnabled()
        {
            JObject document = Read();
            JToken enabled = document["enabled"];
            return enabled != null && enabled.Type == JTokenType.Boolean && (bool)enabled;
        }

        public static bool RemoteEnabled()
        {
            JObject document = Read();
            JToken enabled = document["remoteEnabled"];
            return enabled != null && enabled.Type == JTokenType.Boolean && (bool)enabled;
        }

        public static string BindAddress()
        {
            JObject document = Read();
            JToken address = document["bindAddress"];
            return address == null ? string.Empty : address.ToString().Trim();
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
            document["remoteEnabled"] = RemoteEnabled();
            document["bindAddress"] = BindAddress();
            Write(document);
            if (enabled || RemoteEnabled())
            {
                Token();
            }
        }

        public static string SetRemote(bool enabled, string bindAddress)
        {
            string address = (bindAddress ?? string.Empty).Trim();
            if (enabled)
            {
                string error = CheckBindAddress(address);
                if (error != null)
                {
                    return error;
                }
            }

            JObject document = Read();
            document["enabled"] = LocalEnabled();
            document["port"] = Port();
            document["remoteEnabled"] = enabled;
            document["bindAddress"] = address;
            Write(document);
            if (enabled || LocalEnabled())
            {
                Token();
            }

            return null;
        }

        public static string CheckBindAddress(string address)
        {
            IPAddress ip;
            if (string.IsNullOrWhiteSpace(address) || !IPAddress.TryParse(address, out ip))
            {
                return "Type a private tunnel address such as 192.168.1.10.";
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

            if (bytes[0] == 10)
            {
                return null;
            }

            if (bytes[0] == 192 && bytes[1] == 168)
            {
                return null;
            }

            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            {
                return null;
            }

            if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
            {
                return null;
            }

            return "Remote AI tools stay on a private or tunnel address. A public address is refused.";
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
            document["remoteEnabled"] = false;
            document["bindAddress"] = string.Empty;
            document["port"] = DefaultPort;
            return document;
        }
    }
}
