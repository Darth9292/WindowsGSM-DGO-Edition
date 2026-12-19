using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using WindowsGSM.Functions.Arma3;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions
{
    /// <summary>
    /// Keeps a test or solo server on this machine and the local network.
    /// The saved Server IP is left alone. The switch is off until someone turns it on.
    /// </summary>
    public static class LanOnly
    {
        public static bool Enabled(ServerConfig config)
        {
            return config != null && config.LanOnly;
        }

        public static bool Enabled(string serverId)
        {
            return new ServerConfig(serverId).LanOnly;
        }

        public static string ShownAddress(ServerConfig config)
        {
            if (config == null)
            {
                return string.Empty;
            }

            if (!config.LanOnly)
            {
                return config.ServerIP ?? string.Empty;
            }

            return ListenAddress(config.ServerIP);
        }

        public static string ListenAddress(string savedIp)
        {
            string saved = Clean(savedIp);
            if (IsPrivate(saved) && IsLocal(saved))
            {
                return saved;
            }

            string route = RouteAddress();
            if (IsPrivate(route))
            {
                return route;
            }

            string found = FirstPrivate();
            if (!string.IsNullOrEmpty(found))
            {
                return found;
            }

            return "127.0.0.1";
        }

        public static void ApplyBind(ServerConfig config)
        {
            if (!Enabled(config))
            {
                return;
            }

            config.ServerIP = ListenAddress(config.ServerIP);
        }

        public static string PrepareStart(ServerConfig config)
        {
            if (config == null)
            {
                return string.Empty;
            }

            if (!config.LanOnly)
            {
                ClearFirewall(config.ServerID);
                return string.Empty;
            }

            ApplyBind(config);
            ApplyGame(config);
            bool blocked = SetFirewall(config, true);
            string address = config.ServerIP ?? "127.0.0.1";
            if (address == "127.0.0.1")
            {
                if (!blocked)
                {
                    return "Listening on this PC only. Windows Firewall did not add the LAN only block, so the internet may still reach these ports.";
                }

                return "Listening on this PC only. No local network address was found, so other computers cannot join until one is available.";
            }

            if (!blocked)
            {
                return "Listening on " + address + ". Windows Firewall did not add the LAN only block, so the internet may still reach these ports.";
            }

            return "Listening on " + address + ". Other computers on this network can join. The internet cannot.";
        }

        public static void SyncFirewall(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (config.LanOnly)
            {
                SetFirewall(config, true);
            }
            else
            {
                ClearFirewall(serverId);
            }
        }

        public static void ClearFirewall(string serverId)
        {
            WindowsFirewall.RemoveLanRules(serverId);
        }

        public static string SourceLanArg(ServerConfig config, string current)
        {
            if (!Enabled(config))
            {
                return string.Empty;
            }

            return " +sv_lan 1";
        }

        private static void ApplyGame(ServerConfig config)
        {
            if (config.ServerGame == ARMA3.FullName)
            {
                WriteArma3Lan(config.ServerID);
            }
        }

        private static void WriteArma3Lan(string serverId)
        {
            string path = Arma3ConfigFile.ConfigPath(serverId);
            if (!File.Exists(path))
            {
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            SetCfg(lines, "loopback", "0");
            SetCfg(lines, "upnp", "0");
            File.WriteAllLines(path, lines, new UTF8Encoding(false));
        }

        private static void SetCfg(List<string> lines, string key, string value)
        {
            string written = key + " = " + value + ";";
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase) && (trimmed.Length == key.Length || trimmed[key.Length] == ' ' || trimmed[key.Length] == '='))
                {
                    lines[i] = written;
                    return;
                }
            }

            lines.Add(written);
        }

        private static bool SetFirewall(ServerConfig config, bool lanOnly)
        {
            if (!lanOnly)
            {
                ClearFirewall(config.ServerID);
                return true;
            }

            return WindowsFirewall.SetLanRules(config.ServerID, PortsFor(config));
        }

        private static List<int> PortsFor(ServerConfig config)
        {
            var ports = new List<int>();
            int game = ParsePort(config.ServerPort);
            int query = ParsePort(config.ServerQueryPort);
            AddPort(ports, game);
            AddPort(ports, query);

            if (config.ServerGame == DAYZ.FullName)
            {
                if (game > 0)
                {
                    AddPort(ports, game + 1);
                    int rcon = game + 4;
                    if (rcon == query)
                    {
                        rcon = game + 6;
                    }

                    AddPort(ports, rcon);
                }

                return ports;
            }

            int extra = ExtraPorts(config.ServerGame);
            if (extra < 1)
            {
                extra = 1;
                try
                {
                    dynamic gameServer = GameServer.Data.Class.Get(config.ServerGame, pluginList: null);
                    if (gameServer != null)
                    {
                        extra = Convert.ToInt32(gameServer.PortIncrements);
                    }
                }
                catch
                {
                    extra = 1;
                }
            }

            if (game > 0)
            {
                for (int i = 1; i < extra; i++)
                {
                    AddPort(ports, game + i);
                }
            }

            return ports;
        }

        private static int ExtraPorts(string game)
        {
            if (game == DAYZ.FullName)
            {
                return 5;
            }

            if (game == ARMA3.FullName)
            {
                return 6;
            }

            if (game == DAYZMOD.FullName || game == DAYZEPOCH.FullName)
            {
                return 4;
            }

            if (game == NUCLEAROPTION.FullName)
            {
                return 3;
            }

            return 0;
        }

        private static void AddPort(List<int> ports, int port)
        {
            if (port < 1 || port > 65535 || ports.Contains(port))
            {
                return;
            }

            ports.Add(port);
        }

        private static int ParsePort(string text)
        {
            int port;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            {
                return port;
            }

            return 0;
        }

        private static string RouteAddress()
        {
            try
            {
                using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
                {
                    socket.Connect("8.8.8.8", 65530);
                    IPEndPoint endPoint = socket.LocalEndPoint as IPEndPoint;
                    return endPoint == null ? string.Empty : endPoint.Address.ToString();
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string FirstPrivate()
        {
            string fallback = null;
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
                        if (!IsPrivate(text) || text.StartsWith("127.", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (text.StartsWith("192.168.", StringComparison.Ordinal))
                        {
                            return text;
                        }

                        if (fallback == null)
                        {
                            fallback = text;
                        }
                    }
                }
            }
            catch
            {
            }

            return fallback;
        }

        private static bool IsLocal(string ip)
        {
            if (string.IsNullOrEmpty(ip))
            {
                return false;
            }

            try
            {
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up)
                    {
                        continue;
                    }

                    foreach (UnicastIPAddressInformation address in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork && address.Address.ToString() == ip)
                        {
                            return true;
                        }
                    }
                }
            }
            catch
            {
            }

            return false;
        }

        public static bool IsPrivate(string ip)
        {
            IPAddress address;
            if (!IPAddress.TryParse(ip, out address) || address.AddressFamily != AddressFamily.InterNetwork)
            {
                return false;
            }

            byte[] bytes = address.GetAddressBytes();
            if (bytes[0] == 10 || bytes[0] == 127)
            {
                return true;
            }

            if (bytes[0] == 192 && bytes[1] == 168)
            {
                return true;
            }

            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
            {
                return true;
            }

            if (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
            {
                return true;
            }

            if (bytes[0] == 169 && bytes[1] == 254)
            {
                return true;
            }

            return false;
        }

        private static string Clean(string value)
        {
            return value == null ? string.Empty : value.Trim().Trim('"');
        }
    }
}
