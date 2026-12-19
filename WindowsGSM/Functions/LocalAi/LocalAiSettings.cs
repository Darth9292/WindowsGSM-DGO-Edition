using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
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
                return "Remote AI tools need a private or tunnel address. Local AI tools already listen on this PC.";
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

            if (IPAddress.IsLoopback(address))
            {
                return true;
            }

            return CheckBindAddress(address.ToString()) == null && !IPAddress.IsLoopback(address);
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

        public static string SuggestedBind()
        {
            string saved = BindAddress();
            if (CheckBindAddress(saved) == null && saved != "127.0.0.1" && !saved.StartsWith("127.", StringComparison.Ordinal))
            {
                return saved;
            }

            string fallback = string.Empty;
            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    {
                        continue;
                    }

                    foreach (UnicastIPAddressInformation address in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (address.Address.AddressFamily != AddressFamily.InterNetwork)
                        {
                            continue;
                        }

                        string text = address.Address.ToString();
                        if (CheckBindAddress(text) != null || text.StartsWith("127.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (text.StartsWith("192.168.", StringComparison.Ordinal) || text.StartsWith("100.", StringComparison.Ordinal))
                        {
                            return text;
                        }

                        if (fallback.Length == 0)
                        {
                            fallback = text;
                        }
                    }
                }
            }
            catch (Exception)
            {
            }

            return fallback;
        }

        public static string CursorConfig(bool remote)
        {
            return CursorConfig(remote, BindAddress());
        }

        public static string CursorConfig(bool remote, string address)
        {
            string exe = Path.Combine(MainWindow.WGSM_PATH ?? string.Empty, "WindowsGSM.Mcp.exe");
            var server = new JObject();
            server["command"] = remote ? "WindowsGSM.Mcp.exe" : exe;
            if (remote)
            {
                if (CheckBindAddress(address) != null || string.IsNullOrWhiteSpace(address))
                {
                    address = SuggestedBind();
                }

                var args = new JArray();
                args.Add("--url");
                args.Add("http://" + address + ":" + Port().ToString() + "/");
                server["args"] = args;
            }

            var servers = new JObject();
            servers["windowsgsm-dgo"] = server;
            var root = new JObject();
            root["mcpServers"] = servers;
            return root.ToString();
        }

        public static string CheckClientUrl(string url)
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

            return CheckBindAddress(ip.ToString());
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
