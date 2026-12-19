using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Official Nuclear Option dedicated server (Steam app 3930080).
    /// Each server keeps its own DedicatedServerConfig.json, so two servers do not share the AppData copy.
    /// </summary>
    class NUCLEAROPTION
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Nuclear Option Dedicated Server";
        public string StartPath = "NuclearOptionServer.exe";
        public bool AllowsEmbedConsole = true;
        public int PortIncrements = 3;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "7777";
        public string QueryPort = "7778";
        public string Defaultmap = "Escalation";
        public string Maxplayers = "16";
        public string Additional = string.Empty;

        public string AppId = "3930080";

        public NUCLEAROPTION(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            try
            {
                EnsureConfig();
            }
            catch (Exception ex)
            {
                Notice = "Could not write DedicatedServerConfig.json. " + ex.Message;
            }
        }

        public async Task<Process> Start()
        {
            string exePath = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exePath))
            {
                Error = StartPath + " not found (" + exePath + ")";
                return null;
            }

            try
            {
                EnsureConfig();
            }
            catch (Exception ex)
            {
                Notice = "Could not update DedicatedServerConfig.json. " + ex.Message;
            }

            int gamePort = PortOr(_serverData.ServerPort, 7777);
            int queryPort = PortOr(_serverData.ServerQueryPort, 7778);
            int remotePort = gamePort + 2;
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            var args = new StringBuilder();
            args.Append("-logFile ").Append(Quote("logs/windowsgsm.log"));
            args.Append(" -limitframerate 30");
            args.Append(" -DedicatedServer ").Append(Quote(ConfigPath()));
            args.Append(" -ServerRemoteCommands ").Append(remotePort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(_serverData.ServerParam))
            {
                args.Append(' ').Append(_serverData.ServerParam.Trim());
            }

            string ports = "Game UDP " + gamePort + ", query UDP " + queryPort + ", remote commands TCP " + remotePort + ". Open both UDP ports. Missions, bans, and the other settings are in Nuclear Option Tools.";
            Notice = string.IsNullOrWhiteSpace(Notice) ? ports : Notice + " " + ports;

            Process process;
            try
            {
                process = new Process
                {
                    StartInfo =
                    {
                        WorkingDirectory = root,
                        FileName = exePath,
                        Arguments = args.ToString(),
                        WindowStyle = ProcessWindowStyle.Minimized,
                        UseShellExecute = false
                    },
                    EnableRaisingEvents = true
                };
                process.Start();
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }

            if (AllowsEmbedConsole)
            {
                LogFollow.Start(process, Path.Combine(root, "logs"), _serverData.ServerID);
            }

            return process;
        }

        public async Task Stop(Process process)
        {
            await Task.Run(() =>
            {
                if (process == null)
                {
                    return;
                }

                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }
                }
                catch (Exception)
                {
                }
            });
        }

        public async Task<Process> Install()
        {
            var steamCMD = new Installer.SteamCMD();
            Process process = await steamCMD.Install(_serverData.ServerID, string.Empty, AppId, true, loginAnonymous);
            Error = steamCMD.Error;
            return process;
        }

        public async Task<Process> Update(bool validate = false, string custom = null)
        {
            var result = await Installer.SteamCMD.UpdateEx(_serverData.ServerID, AppId, validate, custom: custom, loginAnonymous: loginAnonymous);
            Error = result.Item2;
            return result.Item1;
        }

        public bool IsInstallValid()
        {
            return File.Exists(ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath));
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find " + StartPath;
            return File.Exists(Path.Combine(path, StartPath));
        }

        public string GetLocalBuild()
        {
            return new Installer.SteamCMD().GetLocalBuild(_serverData.ServerID, AppId);
        }

        public async Task<string> GetRemoteBuild()
        {
            return await new Installer.SteamCMD().GetRemoteBuild(AppId);
        }

        private string ConfigPath()
        {
            return ServerPath.GetServersServerFiles(_serverData.ServerID, "DedicatedServerConfig.json");
        }

        private void EnsureConfig()
        {
            string root = ServerPath.GetServersServerFiles(_serverData.ServerID);
            Directory.CreateDirectory(root);
            Directory.CreateDirectory(Path.Combine(root, "missions"));
            Directory.CreateDirectory(Path.Combine(root, "logs"));

            string path = ConfigPath();
            bool created = !File.Exists(path);
            JObject config;
            if (!created)
            {
                config = JObject.Parse(File.ReadAllText(path));
            }
            else
            {
                config = DefaultConfig();
            }

            int players = 16;
            int.TryParse(_serverData.ServerMaxPlayer, out players);
            if (players < 1)
            {
                players = 16;
            }

            config["ServerName"] = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Nuclear Option Server" : _serverData.ServerName;
            config["MaxPlayers"] = players;
            config["Port"] = Override(PortOr(_serverData.ServerPort, 7777));
            config["QueryPort"] = Override(PortOr(_serverData.ServerQueryPort, 7778));
            if (config["MissionDirectory"] == null || string.IsNullOrWhiteSpace(config["MissionDirectory"].ToString()))
            {
                config["MissionDirectory"] = Path.Combine(root, "missions").Replace('\\', '/');
            }

            if (config["BanListPaths"] == null)
            {
                config["BanListPaths"] = new JArray("ban_list.txt");
            }

            Functions.NuclearOption.NuclearOptionConfig.FillMissing(config);

            if (created)
            {
                ApplyMap(config);
            }
            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));

            string ban = Path.Combine(root, "ban_list.txt");
            if (!File.Exists(ban))
            {
                File.WriteAllText(ban, string.Empty, new UTF8Encoding(false));
            }

            if (players > 16)
            {
                Notice = "More than 16 players shows a performance warning in the Nuclear Option server list.";
            }
        }

        private void ApplyMap(JObject config)
        {
            string map = (_serverData.ServerMap ?? string.Empty).Trim();
            if (map.Length == 0)
            {
                return;
            }

            JArray rotation = config["MissionRotation"] as JArray;
            if (rotation == null)
            {
                rotation = new JArray();
                config["MissionRotation"] = rotation;
            }

            if (rotation.Count == 0)
            {
                rotation.Add(Mission(map, WorkshopId(map) ? "Workshop" : "BuiltIn"));
                return;
            }

            JObject first = rotation[0] as JObject;
            if (first == null)
            {
                rotation[0] = Mission(map, WorkshopId(map) ? "Workshop" : "BuiltIn");
                return;
            }

            JObject key = first["Key"] as JObject;
            if (key == null)
            {
                key = new JObject();
                first["Key"] = key;
            }

            key["Group"] = WorkshopId(map) ? "Workshop" : "BuiltIn";
            key["Name"] = map;
            if (first["MaxTime"] == null)
            {
                first["MaxTime"] = 7200.0;
            }
        }

        private static JObject DefaultConfig()
        {
            return new JObject
            {
                ["ModdedServer"] = false,
                ["Hidden"] = false,
                ["ServerName"] = "Nuclear Option Server",
                ["Port"] = Override(7777),
                ["QueryPort"] = Override(7778),
                ["Password"] = "",
                ["MaxPlayers"] = 16,
                ["BanListPaths"] = new JArray("ban_list.txt"),
                ["DisableErrorKick"] = false,
                ["ErrorKickImmuneListPaths"] = new JArray(),
                ["StaffListPaths"] = new JArray(),
                ["IdleBypass"] = false,
                ["NoPlayerStopTime"] = 30.0,
                ["PostMissionDelay"] = 30.0,
                ["EnableTacviewRecording"] = false,
                ["TacviewExportPath"] = "",
                ["RotationType"] = 0,
                ["MissionRotation"] = new JArray(
                    Mission("Escalation", "BuiltIn"),
                    Mission("Terminal Control", "BuiltIn"),
                    Mission("Cold Front", "BuiltIn")),
                ["VoteKick"] = new JObject
                {
                    ["Enabled"] = true,
                    ["PassRatio"] = 0.6,
                    ["MinVotes"] = 3,
                    ["AutoBanThreshold"] = 3,
                    ["VoteDuration"] = 45.0,
                    ["ResolutionDisplayTime"] = 20.0,
                    ["NewVoteLockout"] = 10.0,
                    ["RequesterCooldown"] = 300.0
                }
            };
        }

        private static JObject Mission(string name, string group)
        {
            return new JObject
            {
                ["Key"] = new JObject
                {
                    ["Group"] = group,
                    ["Name"] = name
                },
                ["MaxTime"] = 7200.0
            };
        }

        private static JObject Override(int port)
        {
            return new JObject
            {
                ["IsOverride"] = true,
                ["Value"] = port
            };
        }

        private static int PortOr(string raw, int fallback)
        {
            int port;
            if (int.TryParse(raw, out port) && port > 0 && port <= 65535)
            {
                return port;
            }

            return fallback;
        }

        private static bool WorkshopId(string map)
        {
            if (map.Length < 4)
            {
                return false;
            }

            for (int i = 0; i < map.Length; i++)
            {
                if (map[i] < '0' || map[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", string.Empty) + "\"";
        }

        private static class LogFollow
        {
            public static void Start(Process process, string directory, string serverId)
            {
                var console = new ServerConsole(serverId);
                Task.Run(() => Read(process, directory, console));
            }

            private static async Task Read(Process process, string directory, ServerConsole console)
            {
                console.Publish("[WindowsGSM] Waiting for the Nuclear Option log in " + directory);
                string current = null;
                long offset = 0;
                var pending = new StringBuilder();
                var bytes = new byte[8192];
                try
                {
                    while (process != null && !process.HasExited)
                    {
                        string active = Newest(directory);
                        if (active != null)
                        {
                            ReadFile(active, ref current, ref offset, pending, bytes, console);
                        }

                        await Task.Delay(500);
                    }

                    string last = Newest(directory);
                    if (last != null)
                    {
                        ReadFile(last, ref current, ref offset, pending, bytes, console);
                    }
                }
                catch (Exception)
                {
                }

                if (pending.Length > 0)
                {
                    console.Publish(pending.ToString().TrimEnd('\r').TrimStart('\uFEFF'));
                }
            }

            private static void ReadFile(string active, ref string current, ref long offset, StringBuilder pending, byte[] bytes, ServerConsole console)
            {
                try
                {
                    using (var stream = new FileStream(active, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        if (!string.Equals(active, current, StringComparison.OrdinalIgnoreCase) || stream.Length < offset)
                        {
                            current = active;
                            offset = 0;
                            pending.Clear();
                            console.Publish("[WindowsGSM] Reading " + Path.GetFileName(active));
                        }

                        stream.Position = offset;
                        int read;
                        while ((read = stream.Read(bytes, 0, bytes.Length)) > 0)
                        {
                            string chunk = Encoding.UTF8.GetString(bytes, 0, read);
                            for (int i = 0; i < chunk.Length; i++)
                            {
                                if (chunk[i] == '\n')
                                {
                                    console.Publish(pending.ToString().TrimEnd('\r').TrimStart('\uFEFF'));
                                    pending.Clear();
                                }
                                else
                                {
                                    pending.Append(chunk[i]);
                                }
                            }

                            offset = stream.Position;
                        }
                    }
                }
                catch (IOException)
                {
                }
            }

            private static string Newest(string directory)
            {
                if (!Directory.Exists(directory))
                {
                    return null;
                }

                string preferred = Path.Combine(directory, "windowsgsm.log");
                if (File.Exists(preferred))
                {
                    return preferred;
                }

                string newest = null;
                DateTime stamp = DateTime.MinValue;
                foreach (string file in Directory.GetFiles(directory, "*.log"))
                {
                    DateTime written;
                    try
                    {
                        written = File.GetLastWriteTimeUtc(file);
                    }
                    catch (IOException)
                    {
                        continue;
                    }

                    if (newest == null || written > stamp)
                    {
                        newest = file;
                        stamp = written;
                    }
                }

                return newest;
            }
        }
    }
}
