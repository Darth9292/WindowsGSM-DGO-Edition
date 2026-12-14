using System;
using System.IO;
using Newtonsoft.Json;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class ServerToolsOptions
    {
        public bool UpdateModsBeforeRestart { get; set; }
        public bool BackupBeforeModUpdate { get; set; } = true;
        public bool RestartWarnings { get; set; } = true;
        public bool ChatRelay { get; set; }
        public string ChatChannelId { get; set; }
        public int MaxPing { get; set; }

        public static ServerToolsOptions Load(string serverId)
        {
            string path = PathFor(serverId);
            if (!File.Exists(path))
            {
                return new ServerToolsOptions();
            }

            try
            {
                return JsonConvert.DeserializeObject<ServerToolsOptions>(File.ReadAllText(path)) ?? new ServerToolsOptions();
            }
            catch (Exception)
            {
                return new ServerToolsOptions();
            }
        }

        public void Save(string serverId)
        {
            string path = PathFor(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonConvert.SerializeObject(this, Formatting.Indented));
        }

        private static string PathFor(string serverId)
        {
            return Path.Combine(ServerPath.GetServersConfigs(serverId), "server-tools.json");
        }
    }

    public sealed class ServerSnapshot
    {
        public string Id;
        public string Name;
        public string Game;
        public string Status;
        public string Ip;
        public string Port;
        public string QueryPort;
        public string MaxPlayers;
        public bool Stopped;
        public bool Started;
    }
}
