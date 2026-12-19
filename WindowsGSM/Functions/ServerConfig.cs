using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;

namespace WindowsGSM.Functions
{
    public class ServerConfig
    {
        public static class SettingName
        {
            public const string ServerGame = "servergame";
            public const string ServerName = "servername";
            public const string ServerIP = "serverip";
            public const string ServerPort = "serverport";
            public const string ServerQueryPort = "serverqueryport";
            public const string ServerMap = "servermap";
            public const string ServerMaxPlayer = "servermaxplayer";
            public const string ServerGSLT = "servergslt";
            public const string ServerParam = "serverparam";
            public const string AutoRestart = "autorestart";
            public const string AutoStart = "autostart";
            public const string AutoUpdate = "autoupdate";
            public const string UpdateOnStart = "updateonstart";
            public const string BackupOnStart = "backuponstart";
            public const string DiscordAlert = "discordalert";
            public const string DiscordMessage = "discordmessage";
            public const string DiscordWebhook = "discordwebhook";
            public const string RestartCrontab = "restartcrontab";
            public const string CrontabFormat = "crontabformat";
            public const string EmbedConsole = "embedconsole";
            public const string EmbedConsoleSet = "embedconsoleset";
            public const string AutoStartAlert = "autostartalert";
            public const string AutoRestartAlert = "autorestartalert";
            public const string AutoUpdateAlert = "autoupdatealert";
            public const string RestartCrontabAlert = "restartcrontabalert";
            public const string CrashAlert = "crashalert";
            public const string CPUPriority = "cpupriority";
            public const string CPUAffinity = "cpuaffinity";
            public const string AutoScroll = "autoscroll";
            public const string LanOnly = "lanonly";
        }

        public string ServerID;
        public string ServerGame;
        public string ServerName;
        public string ServerIP;
        public string ServerPort;
        public string ServerQueryPort;
        public string ServerMap;
        public string ServerMaxPlayer;
        public string ServerGSLT;
        public string ServerParam;
        public bool AutoRestart;
        public bool AutoStart;
        public bool AutoUpdate;
        public bool UpdateOnStart;
        public bool BackupOnStart;
        public bool DiscordAlert;
        public string DiscordMessage;
        public string DiscordWebhook;
        public bool RestartCrontab;
        public string CrontabFormat;
        public bool EmbedConsole;
        public bool EmbedConsoleSet;
        public bool AutoStartAlert;
        public bool AutoRestartAlert;
        public bool AutoUpdateAlert;
        public bool RestartCrontabAlert;
        public bool CrashAlert;
        public string CPUPriority;
        public string CPUAffinity;
        public bool AutoScroll;
        public bool LanOnly;
        public string PortNote;

        public ServerConfig(string serverid)
        {
            //Get next available ServerID
            if (string.IsNullOrEmpty(serverid))
            {
                for (int id = 1; id <= MainWindow.MAX_SERVER; id++)
                {
                    string serverid_dir = MainWindow.WGSM_PATH + @"\servers\" + id;
                    if (Directory.Exists(serverid_dir))
                    {
                        string config = MainWindow.WGSM_PATH + @"\servers\" + id + @"\configs\WindowsGSM.cfg";
                        if (!File.Exists(config))
                        {
                            ServerID = id.ToString();
                            break;
                        }
                    }
                    else
                    {
                        ServerID = id.ToString();
                        break;
                    }
                }

                return;
            }

            ServerID = serverid;

            //Get values from configpath
            string configpath = ServerPath.GetServersConfigs(serverid, "WindowsGSM.cfg");
            if (File.Exists(configpath))
            {
                foreach (string line in File.ReadLines(configpath))
                {
                    string[] keyvalue = line.Split(new[] {'='}, 2);
                    if (keyvalue.Length == 2)
                    {
                        keyvalue[1] = keyvalue[1].Substring(1, keyvalue[1].Length - 2);

                        switch (keyvalue[0])
                        {
                            case SettingName.ServerGame: ServerGame = keyvalue[1]; break;
                            case SettingName.ServerName: ServerName = keyvalue[1]; break;
                            case SettingName.ServerIP: ServerIP = keyvalue[1]; break;
                            case SettingName.ServerPort: ServerPort = keyvalue[1]; break;
                            case SettingName.ServerQueryPort: ServerQueryPort = keyvalue[1]; break;
                            case SettingName.ServerMap: ServerMap = keyvalue[1]; break;
                            case SettingName.ServerMaxPlayer: ServerMaxPlayer = keyvalue[1]; break;
                            case SettingName.ServerGSLT: ServerGSLT = keyvalue[1]; break;
                            case SettingName.ServerParam: ServerParam = keyvalue[1]; break;
                            case SettingName.AutoRestart: AutoRestart = keyvalue[1] == "1"; break;
                            case SettingName.AutoStart: AutoStart = keyvalue[1] == "1"; break;
                            case SettingName.AutoUpdate: AutoUpdate = keyvalue[1] == "1"; break;
                            case SettingName.UpdateOnStart: UpdateOnStart = keyvalue[1] == "1"; break;
                            case SettingName.BackupOnStart: BackupOnStart = keyvalue[1] == "1"; break;
                            case SettingName.DiscordAlert: DiscordAlert = keyvalue[1] == "1"; break;
                            case SettingName.DiscordMessage: DiscordMessage = keyvalue[1]; break;
                            case SettingName.DiscordWebhook: DiscordWebhook = keyvalue[1]; break;
                            case SettingName.RestartCrontab: RestartCrontab = keyvalue[1] == "1"; break;
                            case SettingName.CrontabFormat: CrontabFormat = keyvalue[1]; break;
                            case SettingName.EmbedConsole: EmbedConsole = keyvalue[1] == "1"; break;
                            case SettingName.EmbedConsoleSet: EmbedConsoleSet = keyvalue[1] == "1"; break;
                            case SettingName.AutoStartAlert: AutoStartAlert = keyvalue[1] == "1"; break;
                            case SettingName.AutoRestartAlert: AutoRestartAlert = keyvalue[1] == "1"; break;
                            case SettingName.AutoUpdateAlert: AutoUpdateAlert = keyvalue[1] == "1"; break;
                            case SettingName.RestartCrontabAlert: RestartCrontabAlert = keyvalue[1] == "1"; break;
                            case SettingName.CrashAlert: CrashAlert = keyvalue[1] == "1"; break;
                            case SettingName.CPUPriority: CPUPriority = keyvalue[1]; break;
                            case SettingName.CPUAffinity: CPUAffinity = keyvalue[1]; break;
                            case SettingName.AutoScroll: AutoScroll = keyvalue[1] == "1"; break;
                            case SettingName.LanOnly: LanOnly = keyvalue[1] == "1"; break;
                        }
                    }
                }

                if (ClassicGame(ServerGame) && !EmbedConsoleSet)
                {
                    EmbedConsole = true;
                    EmbedConsoleSet = true;
                    try
                    {
                        SetSetting(ServerID, SettingName.EmbedConsole, "1");
                        SetSetting(ServerID, SettingName.EmbedConsoleSet, "1");
                    }
                    catch
                    {
                    }
                }
            }
        }

        public void SetData(string serverGame, string serverName, dynamic gameServer, int preferGame = 0, int preferQuery = 0)
        {
            ServerGame = serverGame;
            ServerName = serverName;
            ServerIP = GetIPAddress();
            int defaultPort = int.Parse(gameServer.Port.ToString());
            int defaultQuery = int.Parse(gameServer.QueryPort.ToString());
            int increment = Convert.ToInt32(gameServer.PortIncrements);
            if (increment < 1)
            {
                increment = 1;
            }

            HashSet<int> used = PortsInUse();
            PortChoice choice;
            if (preferGame > 0 && preferQuery > 0 && BlockFree(serverGame, preferGame, preferQuery, defaultPort, defaultQuery, increment, used))
            {
                choice = new PortChoice
                {
                    GamePort = preferGame,
                    QueryPort = preferQuery,
                    Note = "Imported on port " + preferGame.ToString() + ", query " + preferQuery.ToString() + "."
                };
            }
            else
            {
                choice = OpenedPorts.Choose(serverGame, defaultPort, defaultQuery, increment, used, () => int.Parse(GetAvailablePort(defaultPort.ToString(), increment)));
                if (preferGame > 0 && preferQuery > 0)
                {
                    string taken = "Imported ports " + preferGame.ToString() + " and " + preferQuery.ToString() + " were already in use.";
                    choice.Note = string.IsNullOrEmpty(choice.Note) ? taken : taken + " " + choice.Note;
                }
            }
            ServerPort = choice.GamePort.ToString();
            ServerQueryPort = choice.QueryPort.ToString();
            PortNote = choice.Note;
            ServerMap = gameServer.Defaultmap;
            ServerMaxPlayer = gameServer.Maxplayers;
            ServerGSLT = string.Empty;
            ServerParam = gameServer.Additional;
            EmbedConsole = serverGame == GameServer.DAYZ.FullName || ClassicGame(serverGame) || serverGame == GameServer.NUCLEAROPTION.FullName;
            EmbedConsoleSet = true;

            AutoRestart = false;
            AutoStart = false;
            AutoUpdate = false;
            UpdateOnStart = false;
            BackupOnStart = false;
            DiscordAlert = false;
            DiscordMessage = string.Empty;
            DiscordWebhook = string.Empty;
            RestartCrontab = false;
            CrontabFormat = "0 6 * * *";
            AutoStartAlert = true;
            AutoRestartAlert = true;
            AutoUpdateAlert = true;
            RestartCrontabAlert = true;
            CrashAlert = true;
            CPUPriority = "2";
            CPUAffinity = string.Concat(System.Linq.Enumerable.Repeat("1", Environment.ProcessorCount));
            AutoScroll = true;
            LanOnly = false;
        }

        public bool CreateWindowsGSMConfig()
        {
            CreateServerDirectory();

            string configpath = ServerPath.GetServersConfigs(ServerID, "WindowsGSM.cfg");
            if (!File.Exists(configpath))
            {
                File.Create(configpath).Dispose();

                using (TextWriter textwriter = new StreamWriter(configpath))
                {
                    textwriter.WriteLine($"{SettingName.ServerGame}=\"{ServerGame}\"");
                    textwriter.WriteLine($"{SettingName.ServerName}=\"{ServerName}\"");
                    textwriter.WriteLine($"{SettingName.ServerIP}=\"{ServerIP}\"");
                    textwriter.WriteLine($"{SettingName.ServerPort}=\"{ServerPort}\"");
                    textwriter.WriteLine($"{SettingName.ServerQueryPort}=\"{ServerQueryPort}\"");
                    textwriter.WriteLine($"{SettingName.ServerMap}=\"{ServerMap}\"");
                    textwriter.WriteLine($"{SettingName.ServerMaxPlayer}=\"{ServerMaxPlayer}\"");
                    textwriter.WriteLine($"{SettingName.ServerGSLT}=\"{ServerGSLT}\"");
                    textwriter.WriteLine($"{SettingName.ServerParam}=\"{ServerParam}\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.CPUPriority}=\"{CPUPriority}\"");
                    textwriter.WriteLine($"{SettingName.CPUAffinity}=\"{CPUAffinity}\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.AutoRestart}=\"0\"");
                    textwriter.WriteLine($"{SettingName.AutoStart}=\"0\"");
                    textwriter.WriteLine($"{SettingName.AutoUpdate}=\"0\"");
                    textwriter.WriteLine($"{SettingName.UpdateOnStart}=\"0\"");
                    textwriter.WriteLine($"{SettingName.BackupOnStart}=\"0\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.DiscordAlert}=\"0\"");
                    textwriter.WriteLine($"{SettingName.DiscordMessage}=\"{DiscordMessage}\"");
                    textwriter.WriteLine($"{SettingName.DiscordWebhook}=\"{DiscordWebhook}\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.RestartCrontab}=\"0\"");
                    textwriter.WriteLine($"{SettingName.CrontabFormat}=\"{CrontabFormat}\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.EmbedConsole}=\"{(EmbedConsole ? "1" : "0")}\"");
                    textwriter.WriteLine($"{SettingName.EmbedConsoleSet}=\"1\"");
                    textwriter.WriteLine($"{SettingName.AutoScroll}=\"{(AutoScroll ? "1" : "0")}\"");
                    textwriter.WriteLine($"{SettingName.LanOnly}=\"{(LanOnly ? "1" : "0")}\"");
                    textwriter.WriteLine(string.Empty);
                    textwriter.WriteLine($"{SettingName.AutoStartAlert}=\"1\"");
                    textwriter.WriteLine($"{SettingName.AutoRestartAlert}=\"1\"");
                    textwriter.WriteLine($"{SettingName.AutoUpdateAlert}=\"1\"");
                    textwriter.WriteLine($"{SettingName.RestartCrontabAlert}=\"1\"");
                    textwriter.WriteLine($"{SettingName.CrashAlert}=\"1\"");
                }

                return true;
            }

            return false;
        }

        public void CreateServerDirectory()
        {
            Directory.CreateDirectory(ServerPath.GetServers(ServerID));
            Directory.CreateDirectory(ServerPath.GetServersConfigs(ServerID));
            Directory.CreateDirectory(ServerPath.GetServersServerFiles(ServerID));
        }

        public bool DeleteServerDirectory()
        {
            string serverid_dir = ServerPath.GetServers(ServerID);
            if (Directory.Exists(serverid_dir) && ServerID != null && ServerID != string.Empty)
            {
                try
                {
                    Directory.Delete(serverid_dir, true);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            return false;
        }

        public string GetIPAddress()
        {
            using (Socket socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, 0))
            {
                socket.Connect("8.8.8.8", 65530);
                IPEndPoint endPoint = socket.LocalEndPoint as IPEndPoint;
                return endPoint.Address.ToString();
            }
        }

        public string GetAvailablePort(string defaultport, int increment)
        {
            MainWindow WindowsGSM = (MainWindow)System.Windows.Application.Current.MainWindow;

            int[] portlist = new int[WindowsGSM.ServerGrid.Items.Count];

            for (int i = 0; i < WindowsGSM.ServerGrid.Items.Count; i++)
            {
                ServerTable row = WindowsGSM.ServerGrid.Items[i] as ServerTable;
                portlist[i] = int.Parse(string.IsNullOrWhiteSpace(row.Port) ? "0" : row.Port);
            }

            Array.Sort(portlist);

            int port = int.Parse(defaultport);
            for (int i = 0; i < WindowsGSM.ServerGrid.Items.Count; i++)
            {
                if (port == portlist[i] || port == 27020) //SourceTV port 27020
                {
                    port += increment;
                }
            }

            return port.ToString();
        }

        private static bool BlockFree(string game, int gamePort, int queryPort, int defaultGame, int defaultQuery, int increment, HashSet<int> used)
        {
            var probe = new HashSet<int>();
            OpenedPorts.Claim(probe, game, gamePort, queryPort, defaultGame, defaultQuery, increment);
            foreach (int port in probe)
            {
                if (used != null && used.Contains(port))
                {
                    return false;
                }
            }

            return probe.Count > 0;
        }

        private HashSet<int> PortsInUse()
        {
            var used = new HashSet<int>();
            var window = System.Windows.Application.Current?.MainWindow as MainWindow;
            if (window?.ServerGrid == null)
            {
                return used;
            }

            foreach (object item in window.ServerGrid.Items)
            {
                var row = item as ServerTable;
                if (row == null || !int.TryParse(row.Port, out int gamePort))
                {
                    continue;
                }

                int.TryParse(row.QueryPort, out int queryPort);
                int defaultGame = gamePort;
                int defaultQuery = queryPort > 0 ? queryPort : gamePort;
                int increment = 1;
                try
                {
                    dynamic server = GameServer.Data.Class.Get(row.Game, null, window.PluginsList);
                    if (server != null)
                    {
                        defaultGame = int.Parse(server.Port.ToString());
                        defaultQuery = int.Parse(server.QueryPort.ToString());
                        increment = Convert.ToInt32(server.PortIncrements);
                    }
                }
                catch
                {
                    // A plugin that cannot be loaded still keeps its saved game and query ports.
                }

                OpenedPorts.Claim(used, row.Game, gamePort, queryPort, defaultGame, defaultQuery, increment);
            }

            return used;
        }

        public string GetRCONPassword()
        {
            string allowedChars = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNOPQRSTUVWXYZ0123456789!@$?_-";
            char[] chars = new char[12];
            Random rd = new Random();

            for (int i = 0; i < 12; i++)
            {
                chars[i] = allowedChars[rd.Next(0, allowedChars.Length)];
            }

            return new string(chars);
        }

        public static string GetSetting(string serverId, string settingName)
        {
            string configFile = ServerPath.GetServersConfigs(serverId, "WindowsGSM.cfg");

            if (File.Exists(configFile))
            {
                //Read the config lines
                string[] lines = File.ReadAllLines(configFile);

                //Read all lines
                foreach (string line in lines)
                {
                    string[] keyvalue = line.Split(new char[] { '=' }, 2);
                    if (keyvalue.Length == 2)
                    {
                        if (settingName == keyvalue[0])
                        {
                            return keyvalue[1].Substring(1, keyvalue[1].Length - 2);
                        }
                    }
                }
            }

            return string.Empty;
        }

        private static bool ClassicGame(string game)
        {
            return game == GameServer.DAYZMOD.FullName || game == GameServer.DAYZEPOCH.FullName;
        }

        public static void SetSetting(string serverId, string settingName, string data)
        {
            string configFile = ServerPath.GetServersConfigs(serverId, "WindowsGSM.cfg");

            if (File.Exists(configFile))
            {
                bool saved = false;

                //Read the config lines
                string[] lines = File.ReadAllLines(configFile);

                //Overwrite the config file
                File.Create(configFile).Dispose();

                //Create the TextWriter
                using (TextWriter textwriter = new StreamWriter(configFile))
                {
                    //Write lines
                    foreach (string line in lines)
                    {
                        string[] keyvalue = line.Split(new[] { '=' }, 2);
                        if (keyvalue.Length == 2 && settingName == keyvalue[0])
                        {
                            textwriter.WriteLine($"{settingName}=\"{data}\"");
                            saved = true;
                        }
                        else
                        {
                            textwriter.WriteLine(line);
                        }
                    }

                    if (!saved)
                    {
                        textwriter.WriteLine($"{settingName}=\"{data}\"");
                    }
                }
            }
        }
    }
}
