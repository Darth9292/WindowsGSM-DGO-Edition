using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions.Arma3;
using WindowsGSM.Functions.CPU;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.Functions.ModCatalog;
using WindowsGSM.Functions.NuclearOption;
using WindowsGSM.Functions.Workshop;
using WindowsGSM.GameServer;
using WindowsGSM.GameServer.Query;

namespace WindowsGSM.Functions.LocalAi
{
    public static class LocalAiActions
    {
        public static LocalAiResult TryHandle(MainWindow window, string name, JObject arguments)
        {
            if (name == "list_desks")
            {
                return ListDesks(window, ServerId(arguments));
            }

            if (name == "read_settings")
            {
                return ReadSettings(ServerId(arguments));
            }

            if (name == "write_settings")
            {
                return WriteSettings(window, ServerId(arguments), arguments);
            }

            if (name == "read_schedule")
            {
                return ReadSchedule(ServerId(arguments));
            }

            if (name == "write_schedule")
            {
                return WriteSchedule(window, ServerId(arguments), arguments);
            }

            if (name == "read_console")
            {
                return ReadConsole(window, ServerId(arguments));
            }

            if (name == "wait_server")
            {
                return WaitServer(window, ServerId(arguments), arguments);
            }

            if (name == "list_players")
            {
                return ListPlayers(window, ServerId(arguments));
            }

            if (name == "list_bans")
            {
                return ListBans(ServerId(arguments));
            }

            if (name == "add_ban")
            {
                return AddBan(ServerId(arguments), arguments);
            }

            if (name == "remove_ban")
            {
                return RemoveBan(ServerId(arguments), arguments);
            }

            if (name == "list_be_bans")
            {
                return ListBeBans(window, ServerId(arguments));
            }

            if (name == "remove_be_ban")
            {
                return RemoveBeBan(window, ServerId(arguments), arguments);
            }

            if (name == "read_hive")
            {
                return ReadHive(ServerId(arguments));
            }

            if (name == "write_hive")
            {
                return WriteHive(ServerId(arguments), arguments);
            }

            if (name == "list_mods")
            {
                return ListMods(ServerId(arguments));
            }

            if (name == "set_mod_enabled")
            {
                return SetModEnabled(ServerId(arguments), arguments);
            }

            if (name == "apply_mods")
            {
                return ApplyMods(window, ServerId(arguments), arguments);
            }

            if (name == "update_mods")
            {
                return UpdateMods(window, ServerId(arguments), arguments);
            }

            if (name == "start_server")
            {
                return StartServer(window, ServerId(arguments), arguments);
            }

            if (name == "stop_server")
            {
                return StopServer(window, ServerId(arguments), arguments);
            }

            if (name == "restart_server")
            {
                return RestartServer(window, ServerId(arguments), arguments);
            }

            if (name == "backup_server")
            {
                return BackupServer(window, ServerId(arguments), arguments);
            }

            if (name == "list_backups")
            {
                return ListBackups(ServerId(arguments));
            }

            if (name == "restore_backup")
            {
                return RestoreBackup(window, ServerId(arguments), arguments);
            }

            if (name == "send_rcon")
            {
                return SendRcon(window, ServerId(arguments), arguments);
            }

            if (name == "kick_player")
            {
                return KickPlayer(window, ServerId(arguments), arguments);
            }

            if (name == "ban_player")
            {
                return BanPlayer(window, ServerId(arguments), arguments);
            }

            if (name == "say_server")
            {
                return SayServer(window, ServerId(arguments), arguments);
            }

            return null;
        }

        private static LocalAiResult ListDesks(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            var config = new ServerConfig(serverId);
            var row = new JObject();
            row["id"] = serverId;
            row["game"] = config.ServerGame;
            row["status"] = StatusOf(window, serverId);
            var desks = new JArray();
            desks.Add("settings");
            desks.Add("schedule");
            desks.Add("console");
            desks.Add("players");
            desks.Add("start_check");
            desks.Add("log");
            desks.Add("mission_files");
            desks.Add("files");
            desks.Add("backup");
            desks.Add("start");
            desks.Add("stop");
            desks.Add("restart");
            if (config.ServerGame == DAYZ.FullName || ClassicServer.IsClassic(config.ServerGame) || config.ServerGame == ARMA3.FullName || config.ServerGame == NUCLEAROPTION.FullName)
            {
                desks.Add("rcon");
                desks.Add("be_bans");
            }

            if (config.ServerGame == DAYZ.FullName)
            {
                desks.Add("bans");
                desks.Add("expansion");
            }

            if (ClassicServer.IsClassic(config.ServerGame))
            {
                desks.Add("hive");
                desks.Add("classic_mods");
            }

            WorkshopGame workshop;
            if (WorkshopCatalog.TryGet(config.ServerGame, out workshop))
            {
                desks.Add("workshop");
            }

            CatalogGame catalog;
            if (WindowsGSM.Functions.ModCatalog.ModCatalog.TryGet(config.ServerGame, out catalog))
            {
                desks.Add("catalog");
            }

            row["desks"] = desks;
            return LocalAiResult.Success(row.ToString(Formatting.None));
        }

        private static LocalAiResult ReadSettings(string serverId)
        {
            var config = new ServerConfig(serverId);
            var row = new JObject();
            row["id"] = serverId;
            row["name"] = config.ServerName;
            row["game"] = config.ServerGame;
            row["ip"] = config.ServerIP;
            row["lanOnly"] = config.LanOnly;
            row["listen"] = LanOnly.ShownAddress(config);
            row["port"] = config.ServerPort;
            row["queryPort"] = config.ServerQueryPort;
            row["map"] = config.ServerMap;
            row["maxPlayers"] = config.ServerMaxPlayer;
            row["param"] = config.ServerParam;
            row["autoStart"] = config.AutoStart;
            row["autoRestart"] = config.AutoRestart;
            row["autoUpdate"] = config.AutoUpdate;
            row["updateOnStart"] = config.UpdateOnStart;
            row["backupOnStart"] = config.BackupOnStart;
            row["cpuPriority"] = config.CPUPriority;
            row["cpuAffinity"] = config.CPUAffinity;
            row["gslt"] = string.IsNullOrWhiteSpace(config.ServerGSLT) ? string.Empty : "[redacted]";
            return LocalAiResult.Success(row.ToString(Formatting.None));
        }

        private static LocalAiResult WriteSettings(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "write settings for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            if (arguments["gslt"] != null || arguments["discordWebhook"] != null || arguments["discordwebhook"] != null)
            {
                return LocalAiResult.Fail("GSLT and Discord webhook stay on the WindowsGSM desks.");
            }

            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            bool stopped = StatusOf(window, serverId) == "Stopped";
            bool needsStop = arguments["ip"] != null || arguments["port"] != null || arguments["queryPort"] != null || arguments["map"] != null || arguments["param"] != null;
            if (needsStop && !stopped)
            {
                return LocalAiResult.Fail("Stop the server before changing IP, ports, map, or start parameters.");
            }

            if (arguments["name"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerName, arguments.Value<string>("name") ?? string.Empty);
            }

            if (arguments["maxPlayers"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerMaxPlayer, arguments.Value<string>("maxPlayers") ?? string.Empty);
            }

            if (arguments["map"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerMap, arguments.Value<string>("map") ?? string.Empty);
            }

            if (arguments["param"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerParam, arguments.Value<string>("param") ?? string.Empty);
            }

            if (arguments["ip"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerIP, arguments.Value<string>("ip") ?? string.Empty);
            }

            if (arguments["port"] != null)
            {
                string portError = CheckPort(arguments.Value<string>("port"));
                if (portError != null)
                {
                    return LocalAiResult.Fail(portError);
                }

                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerPort, arguments.Value<string>("port").Trim());
            }

            if (arguments["queryPort"] != null)
            {
                string portError = CheckPort(arguments.Value<string>("queryPort"));
                if (portError != null)
                {
                    return LocalAiResult.Fail(portError);
                }

                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerQueryPort, arguments.Value<string>("queryPort").Trim());
            }

            SetFlag(serverId, arguments, "lanOnly", ServerConfig.SettingName.LanOnly);
            SetFlag(serverId, arguments, "autoStart", ServerConfig.SettingName.AutoStart);
            SetFlag(serverId, arguments, "autoRestart", ServerConfig.SettingName.AutoRestart);
            SetFlag(serverId, arguments, "autoUpdate", ServerConfig.SettingName.AutoUpdate);
            SetFlag(serverId, arguments, "updateOnStart", ServerConfig.SettingName.UpdateOnStart);
            SetFlag(serverId, arguments, "backupOnStart", ServerConfig.SettingName.BackupOnStart);

            if (arguments["cpuPriority"] != null)
            {
                int priority;
                if (!int.TryParse(arguments.Value<string>("cpuPriority"), out priority) || priority < 0 || priority > 5)
                {
                    return LocalAiResult.Fail("cpuPriority has to be 0 to 5.");
                }

                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.CPUPriority, priority.ToString());
            }

            if (arguments["cpuAffinity"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.CPUAffinity, Affinity.GetAffinityValidatedString(arguments.Value<string>("cpuAffinity")));
            }

            ReloadSettings(window, serverId);
            return LocalAiResult.Success("Settings saved.");
        }

        private static LocalAiResult ReadSchedule(string serverId)
        {
            var config = new ServerConfig(serverId);
            ServerToolsOptions options = ServerToolsOptions.Load(serverId);
            var row = new JObject();
            row["restartCrontab"] = config.RestartCrontab;
            row["crontab"] = config.CrontabFormat;
            row["autoRestart"] = config.AutoRestart;
            row["updateModsBeforeRestart"] = options.UpdateModsBeforeRestart;
            row["backupBeforeModUpdate"] = options.BackupBeforeModUpdate;
            row["restartWarnings"] = options.RestartWarnings;
            return LocalAiResult.Success(row.ToString(Formatting.None));
        }

        private static LocalAiResult WriteSchedule(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "write the restart schedule for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            if (arguments["restartCrontab"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.RestartCrontab, Flag(arguments, "restartCrontab") ? "1" : "0");
            }

            if (arguments["crontab"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.CrontabFormat, arguments.Value<string>("crontab") ?? "0 6 * * *");
            }

            if (arguments["autoRestart"] != null)
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.AutoRestart, Flag(arguments, "autoRestart") ? "1" : "0");
            }

            ServerToolsOptions options = ServerToolsOptions.Load(serverId);
            if (arguments["updateModsBeforeRestart"] != null)
            {
                options.UpdateModsBeforeRestart = Flag(arguments, "updateModsBeforeRestart");
            }

            if (arguments["backupBeforeModUpdate"] != null)
            {
                options.BackupBeforeModUpdate = Flag(arguments, "backupBeforeModUpdate");
            }

            if (arguments["restartWarnings"] != null)
            {
                options.RestartWarnings = Flag(arguments, "restartWarnings");
            }

            options.Save(serverId);
            ReloadSettings(window, serverId);
            return LocalAiResult.Success("Schedule saved.");
        }

        private static LocalAiResult ReadConsole(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            string text = OnUiText(window, delegate
            {
                int id;
                if (!int.TryParse(serverId, out id) || !MainWindow._serverMetadata.ContainsKey(id) || MainWindow._serverMetadata[id] == null || MainWindow._serverMetadata[id].ServerConsole == null)
                {
                    return Task.FromResult(string.Empty);
                }

                return Task.FromResult(MainWindow._serverMetadata[id].ServerConsole.Get() ?? string.Empty);
            });

            if (string.IsNullOrWhiteSpace(text))
            {
                return LocalAiResult.Success("The console is empty.");
            }

            if (text.Length > 400000)
            {
                return LocalAiResult.Success(text.Substring(text.Length - 400000));
            }

            return LocalAiResult.Success(text);
        }

        private static LocalAiResult WaitServer(MainWindow window, string serverId, JObject arguments)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            string target = (arguments.Value<string>("status") ?? "Ready").Trim();
            if (!target.Equals("Started", StringComparison.OrdinalIgnoreCase)
                && !target.Equals("Stopped", StringComparison.OrdinalIgnoreCase)
                && !target.Equals("Ready", StringComparison.OrdinalIgnoreCase))
            {
                return LocalAiResult.Fail("Pass status Started, Stopped, or Ready.");
            }

            int timeout = 120;
            if (arguments["timeout"] != null)
            {
                int.TryParse(arguments["timeout"].ToString(), out timeout);
            }

            if (timeout < 1)
            {
                timeout = 1;
            }

            if (timeout > 600)
            {
                timeout = 600;
            }

            DateTime until = DateTime.UtcNow.AddSeconds(timeout);
            while (true)
            {
                string status = StatusOf(window, serverId);
                bool reached = target.Equals("Ready", StringComparison.OrdinalIgnoreCase)
                    ? IsReady(window, serverId, status)
                    : status.Equals(target, StringComparison.OrdinalIgnoreCase);
                if (reached)
                {
                    return LocalAiResult.Success(StatusReport(window, serverId, status));
                }

                if (DateTime.UtcNow >= until)
                {
                    return LocalAiResult.Fail("The server did not reach " + target + ". Status is " + status + ".");
                }

                Thread.Sleep(1000);
            }
        }

        private static LocalAiResult ListPlayers(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            ServerSnapshot snap = Snapshot(window, serverId);
            if (snap == null)
            {
                return LocalAiResult.Fail("That server is gone.");
            }

            if (!snap.Started)
            {
                return LocalAiResult.Fail(snap.Name + " is " + snap.Status + ", so there is no player list.");
            }

            return LocalAiResult.Success(Wait(ListPlayersAsync(snap)));
        }

        private static async Task<string> ListPlayersAsync(ServerSnapshot snap)
        {
            if (snap.Game == DAYZ.FullName && DayZChatRelay.IsLoggedIn(snap.Id))
            {
                RconCommandResult result = await DayZChatRelay.CommandAsync(snap.Id, "players");
                return result.Text;
            }

            if (snap.Game == ARMA3.FullName)
            {
                RconCommandResult result = await Arma3Rcon.CommandAsync(snap.Id, "players");
                return result.Text;
            }

            if (ClassicServer.IsClassic(snap.Game))
            {
                RconCommandResult result = await ClassicRcon.CommandAsync(snap.Id, snap.Game, "players");
                return result.Text;
            }

            if (snap.Game == NUCLEAROPTION.FullName)
            {
                RconCommandResult result = await NuclearOptionCommands.CommandAsync(snap.Id, "players");
                return result.Sent ? NuclearOptionCommands.FormatPlayers(result.Text) : result.Text;
            }

            int port;
            if (!int.TryParse(snap.QueryPort, out port))
            {
                return "This server has no query port.";
            }

            string host = string.IsNullOrWhiteSpace(snap.Ip) || snap.Ip == "0.0.0.0" ? "127.0.0.1" : snap.Ip;
            Dictionary<int, (string, long, TimeSpan)> players = await new A2S(host, port, 3).GetPlayer();
            if (players == null)
            {
                return "The server did not answer a player query.";
            }

            if (players.Count == 0)
            {
                return "No players.";
            }

            var lines = new StringBuilder();
            foreach (KeyValuePair<int, (string, long, TimeSpan)> pair in players)
            {
                string name = string.IsNullOrWhiteSpace(pair.Value.Item1) ? "(unnamed)" : pair.Value.Item1;
                lines.Append(name).Append(" ").Append(pair.Value.Item2).AppendLine();
            }

            return lines.ToString().TrimEnd();
        }

        private static LocalAiResult ListBans(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return LocalAiResult.Fail("ban.txt through this tool is the DayZ ban list.");
            }

            var rows = new JArray();
            foreach (DayZBan ban in DayZBanList.Load(serverId))
            {
                var row = new JObject();
                row["steamId"] = ban.SteamId;
                row["reason"] = ban.Reason;
                rows.Add(row);
            }

            return LocalAiResult.Success(rows.ToString(Formatting.None));
        }

        private static LocalAiResult AddBan(string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "add a ban.txt entry on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return LocalAiResult.Fail("ban.txt through this tool is the DayZ ban list.");
            }

            string error = DayZBanList.Add(serverId, arguments.Value<string>("steamId"), arguments.Value<string>("reason"));
            return error == null
                ? LocalAiResult.Success("Banned in ban.txt. It applies the next time they connect.")
                : LocalAiResult.Fail(error);
        }

        private static LocalAiResult RemoveBan(string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "remove a ban.txt entry on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return LocalAiResult.Fail("ban.txt through this tool is the DayZ ban list.");
            }

            return DayZBanList.Remove(serverId, arguments.Value<string>("steamId"))
                ? LocalAiResult.Success("Removed from ban.txt.")
                : LocalAiResult.Fail("No ban for that Steam64 id.");
        }

        private static LocalAiResult ListBeBans(MainWindow window, string serverId)
        {
            return RunServer(window, serverId, "rcon", "bans");
        }

        private static LocalAiResult RemoveBeBan(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "remove a BattlEye ban on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string ban = arguments.Value<string>("ban") ?? arguments.Value<string>("id");
            if (string.IsNullOrWhiteSpace(ban))
            {
                return LocalAiResult.Fail("Pass ban.");
            }

            return RunServer(window, serverId, "rcon", "removeBan " + ban.Trim());
        }

        private static LocalAiResult ReadHive(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (!ClassicServer.IsClassic(config.ServerGame))
            {
                return LocalAiResult.Fail("Hive login through this tool is for DayZ Mod or DayZ Epoch.");
            }

            Dictionary<string, string> hive = ClassicServer.ReadHive(ClassicServer.HivePath(serverId, config.ServerGame));
            var row = new JObject();
            row["local"] = !hive.ContainsKey("Local") || hive["Local"].Trim() != "0";
            row["host"] = Value(hive, "Host");
            row["port"] = Value(hive, "Port");
            row["database"] = Value(hive, "Database");
            row["username"] = Value(hive, "Username");
            row["password"] = string.IsNullOrWhiteSpace(Value(hive, "Password")) ? string.Empty : "[redacted]";
            return LocalAiResult.Success(row.ToString(Formatting.None));
        }

        private static LocalAiResult WriteHive(string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "write the hive login for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (!ClassicServer.IsClassic(config.ServerGame))
            {
                return LocalAiResult.Fail("Hive login through this tool is for DayZ Mod or DayZ Epoch.");
            }

            string path = ClassicServer.HivePath(serverId, config.ServerGame);
            Dictionary<string, string> hive = ClassicServer.ReadHive(path);
            bool local = arguments["local"] == null ? (!hive.ContainsKey("Local") || hive["Local"].Trim() != "0") : Flag(arguments, "local");
            string host = arguments.Value<string>("host") ?? Value(hive, "Host");
            string port = arguments.Value<string>("port") ?? Value(hive, "Port");
            string database = arguments.Value<string>("database") ?? Value(hive, "Database");
            string username = arguments.Value<string>("username") ?? Value(hive, "Username");
            string password = arguments.Value<string>("password");
            if (string.IsNullOrWhiteSpace(password))
            {
                password = Value(hive, "Password");
            }

            ClassicServer.WriteHive(path, local, host, port, database, username, password);
            return LocalAiResult.Success("Hive login saved. Restart the server so the game picks it up.");
        }

        private static LocalAiResult ListMods(string serverId)
        {
            var config = new ServerConfig(serverId);
            var row = new JObject();
            WorkshopGame workshop;
            if (WorkshopCatalog.TryGet(config.ServerGame, out workshop))
            {
                var mods = new JArray();
                foreach (InstalledWorkshopMod mod in new WorkshopModStore().Load(serverId, workshop))
                {
                    var item = new JObject();
                    item["id"] = mod.WorkshopId;
                    item["title"] = string.IsNullOrWhiteSpace(mod.Title) ? mod.FolderName : mod.Title;
                    item["folder"] = mod.FolderName;
                    item["enabled"] = mod.Active;
                    item["category"] = mod.Category;
                    mods.Add(item);
                }

                row["workshop"] = mods;
            }

            CatalogGame catalog;
            if (WindowsGSM.Functions.ModCatalog.ModCatalog.TryGet(config.ServerGame, out catalog))
            {
                var mods = new JArray();
                foreach (CatalogInstall mod in CatalogStore.Load(serverId))
                {
                    var item = new JObject();
                    item["id"] = mod.Id;
                    item["name"] = mod.Name;
                    item["version"] = mod.Version;
                    item["enabled"] = mod.Enabled;
                    item["source"] = mod.Source;
                    mods.Add(item);
                }

                row["catalog"] = mods;
            }

            if (ClassicServer.IsClassic(config.ServerGame))
            {
                row["classic"] = ListClassicMods(serverId, ClassicServer.IsEpoch(config.ServerGame));
            }

            if (row["workshop"] == null && row["catalog"] == null && row["classic"] == null)
            {
                return LocalAiResult.Fail("This game has no workshop, catalog, or DayZ Launcher mod list.");
            }

            return LocalAiResult.Success(row.ToString(Formatting.None));
        }

        private static JArray ListClassicMods(string serverId, bool epoch)
        {
            var mods = new JArray();
            string path = DayZClassicMods.ListPath(serverId, epoch);
            List<string> enabled = DayZClassicMods.ReadEnabled(path);
            string root = ServerPath.GetServersServerFiles(serverId);
            List<DayZClassicMods.LauncherPack> packs;
            try
            {
                packs = DayZClassicMods.CatalogAsync().GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                packs = new List<DayZClassicMods.LauncherPack>();
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DayZClassicMods.LauncherPack pack in packs)
            {
                var item = new JObject();
                item["id"] = pack.Folder;
                item["name"] = pack.Name;
                item["version"] = pack.Version;
                item["folder"] = pack.Folder;
                item["line"] = pack.Line;
                item["enabled"] = ClassicEnabled(pack, enabled);
                item["installed"] = Directory.Exists(Path.Combine(root, "@" + pack.Folder));
                item["hasKey"] = pack.HasKey;
                item["map"] = pack.Map;
                mods.Add(item);
                seen.Add(pack.Folder ?? string.Empty);
                seen.Add(pack.Name ?? string.Empty);
            }

            foreach (string line in enabled)
            {
                if (seen.Contains(line))
                {
                    continue;
                }

                var item = new JObject();
                item["id"] = line;
                item["name"] = line;
                item["enabled"] = true;
                item["installed"] = Directory.Exists(Path.Combine(root, line.StartsWith("@", StringComparison.Ordinal) ? line : "@" + line));
                mods.Add(item);
            }

            return mods;
        }

        private static bool ClassicEnabled(DayZClassicMods.LauncherPack pack, List<string> enabled)
        {
            foreach (string line in enabled)
            {
                if (line.Equals(pack.Line ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    || line.Equals(pack.Name ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    || line.Equals(pack.Folder ?? string.Empty, StringComparison.OrdinalIgnoreCase)
                    || line.Equals("@" + (pack.Folder ?? string.Empty), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static LocalAiResult SetModEnabled(string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "change a mod on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            string id = arguments.Value<string>("id") ?? string.Empty;
            bool enabled = Flag(arguments, "enabled");
            if (string.IsNullOrWhiteSpace(id))
            {
                return LocalAiResult.Fail("Pass id.");
            }

            CatalogGame catalog;
            if (WindowsGSM.Functions.ModCatalog.ModCatalog.TryGet(config.ServerGame, out catalog))
            {
                CatalogInstaller.SetEnabled(serverId, config.ServerGame, id, enabled);
                return LocalAiResult.Success(enabled ? "Catalog mod enabled." : "Catalog mod disabled.");
            }

            WorkshopGame workshop;
            if (WorkshopCatalog.TryGet(config.ServerGame, out workshop))
            {
                var store = new WorkshopModStore();
                List<InstalledWorkshopMod> mods = store.Load(serverId, workshop);
                bool found = false;
                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (string.Equals(mod.WorkshopId, id, StringComparison.OrdinalIgnoreCase) || string.Equals(mod.FolderName, id, StringComparison.OrdinalIgnoreCase))
                    {
                        mod.Active = enabled;
                        found = true;
                    }
                }

                if (!found)
                {
                    return LocalAiResult.Fail("That workshop mod is not installed.");
                }

                store.Save(serverId, mods, workshop.UsesDayZLayout);
                WorkshopLoader.Apply(serverId, config.ServerGame);
                return LocalAiResult.Success(enabled ? "Workshop mod enabled." : "Workshop mod disabled.");
            }

            if (ClassicServer.IsClassic(config.ServerGame))
            {
                string path = DayZClassicMods.ListPath(serverId, ClassicServer.IsEpoch(config.ServerGame));
                List<string> enabledMods = DayZClassicMods.ReadEnabled(path);
                if (enabled)
                {
                    if (!Contains(enabledMods, id))
                    {
                        enabledMods.Add(id);
                    }
                }
                else
                {
                    enabledMods.RemoveAll(item => string.Equals(item, id, StringComparison.OrdinalIgnoreCase));
                }

                DayZClassicMods.WriteSelection(path, enabledMods, DayZClassicMods.AllowUnsigned(path));
                return LocalAiResult.Success(enabled ? "Launcher mod enabled." : "Launcher mod disabled.");
            }

            return LocalAiResult.Fail("This game has no mod manager list.");
        }

        private static LocalAiResult ApplyMods(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "apply the mod lists for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame))
            {
                string missing = RequireServer(window, serverId);
                if (missing != null)
                {
                    return LocalAiResult.Fail(missing);
                }

                if (StatusOf(window, serverId) != "Stopped")
                {
                    return LocalAiResult.Fail("Stop the server before applying launcher mods.");
                }

                DayZClassicMods.Loaded loaded = DayZClassicMods.Apply(serverId, ServerPath.GetServersServerFiles(serverId), DayZClassicMods.ListPath(serverId, ClassicServer.IsEpoch(config.ServerGame))).GetAwaiter().GetResult();
                if (!string.IsNullOrWhiteSpace(loaded.Notice))
                {
                    return LocalAiResult.Fail(loaded.Notice);
                }

                return LocalAiResult.Success(loaded.Folders.Count == 0 ? "Launcher mods applied." : "Launcher mods applied: " + string.Join(", ", loaded.Folders.ToArray()));
            }

            var notes = new List<string>();
            string workshop = WorkshopLoader.Apply(serverId, config.ServerGame);
            if (!string.IsNullOrWhiteSpace(workshop))
            {
                notes.Add(workshop);
            }

            string catalog = CatalogLoader.Apply(serverId, config.ServerGame);
            if (!string.IsNullOrWhiteSpace(catalog))
            {
                notes.Add(catalog);
            }

            return LocalAiResult.Success(notes.Count == 0 ? "Mod lists applied." : string.Join(Environment.NewLine, notes.ToArray()));
        }

        private static LocalAiResult UpdateMods(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "update workshop mods on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            if (StatusOf(window, serverId) != "Stopped")
            {
                return LocalAiResult.Fail("Stop the server before a mod update.");
            }

            var config = new ServerConfig(serverId);
            return LocalAiResult.Success(Wait(WorkshopMaintenance.UpdateOutdatedAsync(serverId, config.ServerGame, null)));
        }

        private static LocalAiResult StartServer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "start server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "start");
        }

        private static LocalAiResult StopServer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "stop server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "stop");
        }

        private static LocalAiResult RestartServer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "restart server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "restart");
        }

        private static LocalAiResult BackupServer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "back up server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "backup");
        }

        private static LocalAiResult ListBackups(string serverId)
        {
            var rows = new JArray();
            string folder = ServerPath.GetBackups(serverId);
            if (!Directory.Exists(folder))
            {
                return LocalAiResult.Success(rows.ToString(Formatting.None));
            }

            string prefix = "WGSM-Backup-Server-" + serverId + "-";
            foreach (FileInfo file in new DirectoryInfo(folder).GetFiles("*.zip"))
            {
                if (!file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var row = new JObject();
                row["name"] = file.Name;
                row["bytes"] = file.Length;
                row["written"] = file.LastWriteTime.ToString("s");
                rows.Add(row);
            }

            return LocalAiResult.Success(rows.ToString(Formatting.None));
        }

        private static LocalAiResult RestoreBackup(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "restore a backup on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            if (StatusOf(window, serverId) != "Stopped")
            {
                return LocalAiResult.Fail("Stop the server before a restore.");
            }

            string backup = arguments.Value<string>("backup") ?? arguments.Value<string>("name");
            string check = CheckBackupName(serverId, backup);
            if (check != null)
            {
                return LocalAiResult.Fail(check);
            }

            return OnUi(window, async delegate
            {
                bool restored = await window.RestoreBackupForTools(serverId, backup);
                return restored
                    ? LocalAiResult.Success("Backup restored.")
                    : LocalAiResult.Fail("The restore did not finish.");
            });
        }

        private static LocalAiResult SendRcon(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "send an RCon command to server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string command = arguments.Value<string>("command");
            if (string.IsNullOrWhiteSpace(command))
            {
                return LocalAiResult.Fail("Pass command.");
            }

            return RunServer(window, serverId, "rcon", command);
        }

        private static LocalAiResult KickPlayer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "kick a player on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string player = arguments.Value<string>("player");
            if (string.IsNullOrWhiteSpace(player))
            {
                return LocalAiResult.Fail("Pass player.");
            }

            string reason = arguments.Value<string>("reason");
            string command = string.IsNullOrWhiteSpace(reason) ? "kick " + player.Trim() : "kick " + player.Trim() + " " + reason.Trim();
            return RunServer(window, serverId, "rcon", command);
        }

        private static LocalAiResult BanPlayer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "ban a player on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string player = arguments.Value<string>("player");
            if (string.IsNullOrWhiteSpace(player))
            {
                return LocalAiResult.Fail("Pass player.");
            }

            string minutes = arguments.Value<string>("minutes");
            if (string.IsNullOrWhiteSpace(minutes))
            {
                minutes = "0";
            }

            string reason = arguments.Value<string>("reason");
            string command = "ban " + player.Trim() + " " + minutes.Trim();
            if (!string.IsNullOrWhiteSpace(reason))
            {
                command += " " + reason.Trim();
            }

            return RunServer(window, serverId, "rcon", command);
        }

        private static LocalAiResult SayServer(MainWindow window, string serverId, JObject arguments)
        {
            LocalAiResult confirm = NeedConfirm(arguments, "say a message on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string text = arguments.Value<string>("text");
            if (string.IsNullOrWhiteSpace(text))
            {
                return LocalAiResult.Fail("Pass text.");
            }

            string player = arguments.Value<string>("player");
            string command = string.IsNullOrWhiteSpace(player) ? "say -1 " + text.Trim() : "say " + player.Trim() + " " + text.Trim();
            return RunServer(window, serverId, "rcon", command);
        }

        private static LocalAiResult RunServer(MainWindow window, string serverId, string action, string command = null)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return LocalAiResult.Fail(missing);
            }

            return OnUi(window, async delegate
            {
                if (!window.IsServerExist(serverId))
                {
                    return LocalAiResult.Fail("That server is gone.");
                }

                if (action == "start")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Stopped)
                    {
                        return LocalAiResult.Fail(window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".");
                    }

                    bool started = await window.StartServerById(serverId, "mcp", "MCP");
                    return started
                        ? LocalAiResult.Success(StatusReport(window, serverId, window.GetServerStatus(serverId).ToString()))
                        : LocalAiResult.Fail("The start did not finish.");
                }

                if (action == "stop")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                    {
                        return LocalAiResult.Fail(window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".");
                    }

                    bool stopped = await window.StopServerById(serverId, "mcp", "MCP");
                    return stopped
                        ? LocalAiResult.Success(StatusReport(window, serverId, window.GetServerStatus(serverId).ToString()))
                        : LocalAiResult.Fail("The stop did not finish. Status is " + window.GetServerStatus(serverId) + ".");
                }

                if (action == "restart")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                    {
                        return LocalAiResult.Fail(window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".");
                    }

                    bool restarted = await window.RestartServerById(serverId, "mcp", "MCP");
                    return restarted
                        ? LocalAiResult.Success(StatusReport(window, serverId, window.GetServerStatus(serverId).ToString()))
                        : LocalAiResult.Fail("The restart did not finish. Status is " + window.GetServerStatus(serverId) + ".");
                }

                if (action == "backup")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Stopped)
                    {
                        return LocalAiResult.Fail("The backup did not finish. The server has to be stopped.");
                    }

                    bool backed = await window.BackupServerForTools(serverId, "MCP backup");
                    if (!backed)
                    {
                        return LocalAiResult.Fail("The backup did not finish.");
                    }

                    string newest = NewestBackup(serverId);
                    return LocalAiResult.Success(string.IsNullOrWhiteSpace(newest) ? "Backup finished." : "Backup finished: " + newest);
                }

                if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                {
                    return LocalAiResult.Fail(window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ", so RCon was not sent.");
                }

                string reply = await window.SendCommandById(serverId, command, "mcp", "MCP");
                return LocalAiResult.Success(string.IsNullOrWhiteSpace(reply) ? "Sent." : reply);
            });
        }

        private static string StatusReport(MainWindow window, string serverId, string status)
        {
            var report = new StringBuilder();
            report.Append("Status is ").Append(status).Append('.');
            string console = ConsoleTail(window, serverId);
            if (!string.IsNullOrWhiteSpace(console))
            {
                report.Append(Environment.NewLine).Append(console);
            }

            string log = LogTail(serverId);
            if (!string.IsNullOrWhiteSpace(log))
            {
                report.Append(Environment.NewLine).Append(log);
            }

            return report.ToString();
        }

        private static string ConsoleTail(MainWindow window, string serverId)
        {
            try
            {
                int id;
                if (!int.TryParse(serverId, out id) || !MainWindow._serverMetadata.ContainsKey(id) || MainWindow._serverMetadata[id] == null || MainWindow._serverMetadata[id].ServerConsole == null)
                {
                    return string.Empty;
                }

                string text = MainWindow._serverMetadata[id].ServerConsole.Get() ?? string.Empty;
                if (text.Length > 2000)
                {
                    return text.Substring(text.Length - 2000);
                }

                return text;
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        private static string LogTail(string serverId)
        {
            try
            {
                var config = new ServerConfig(serverId);
                if (ClassicServer.IsClassic(config.ServerGame))
                {
                    return ClassicServer.LatestLog(serverId, config.ServerGame);
                }

                if (config.ServerGame == DAYZ.FullName)
                {
                    return DayZCrashSummary.SummarizeWithTail(serverId);
                }
            }
            catch (Exception)
            {
            }

            return string.Empty;
        }

        private static bool IsReady(MainWindow window, string serverId, string status)
        {
            if (!status.Equals("Started", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var config = new ServerConfig(serverId);
            try
            {
                if (ClassicServer.IsClassic(config.ServerGame))
                {
                    RconCommandResult result = ClassicRcon.CommandAsync(serverId, config.ServerGame, "players").GetAwaiter().GetResult();
                    return result != null && result.Sent;
                }

                if (config.ServerGame == DAYZ.FullName)
                {
                    int port;
                    if (!int.TryParse(config.ServerQueryPort, out port))
                    {
                        return false;
                    }

                    Dictionary<string, string> info = new A2S("127.0.0.1", port, 3).GetInfo().GetAwaiter().GetResult();
                    return info != null && info.Count > 0;
                }
            }
            catch (Exception)
            {
                return false;
            }

            return true;
        }

        private static string NewestBackup(string serverId)
        {
            string folder = ServerPath.GetBackups(serverId);
            if (!Directory.Exists(folder))
            {
                return null;
            }

            string prefix = "WGSM-Backup-Server-" + serverId + "-";
            FileInfo newest = null;
            foreach (FileInfo file in new DirectoryInfo(folder).GetFiles("*.zip"))
            {
                if (!file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (newest == null || file.LastWriteTime > newest.LastWriteTime)
                {
                    newest = file;
                }
            }

            return newest == null ? null : newest.Name;
        }

        private static string CheckBackupName(string serverId, string backup)
        {
            if (string.IsNullOrWhiteSpace(backup))
            {
                return "Pass backup.";
            }

            backup = backup.Trim();
            if (backup.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || backup.IndexOf('\\') >= 0 || backup.IndexOf('/') >= 0)
            {
                return "That backup name is not valid.";
            }

            string prefix = "WGSM-Backup-Server-" + serverId + "-";
            if (!backup.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !backup.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                return "That backup does not belong to this server.";
            }

            return null;
        }

        private static void ReloadSettings(MainWindow window, string serverId)
        {
            if (window == null)
            {
                return;
            }

            window.Dispatcher.Invoke(delegate
            {
                window.ReloadServerSettings(serverId);
            });
        }

        private static void SetFlag(string serverId, JObject arguments, string name, string setting)
        {
            if (arguments[name] != null)
            {
                ServerConfig.SetSetting(serverId, setting, Flag(arguments, name) ? "1" : "0");
            }
        }

        private static string CheckPort(string value)
        {
            int port;
            if (!int.TryParse(value, out port) || port < 1 || port > 65535)
            {
                return "That port is not valid.";
            }

            return null;
        }

        private static string RequireServer(MainWindow window, string serverId)
        {
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return "Pass serverId.";
            }

            if (window == null)
            {
                return "WindowsGSM is not open.";
            }

            bool exists = false;
            window.Dispatcher.Invoke(delegate
            {
                exists = window.IsServerExist(serverId);
            });
            return exists ? null : "That server is gone.";
        }

        private static ServerSnapshot Snapshot(MainWindow window, string serverId)
        {
            ServerSnapshot snap = null;
            window.Dispatcher.Invoke(delegate
            {
                snap = window.GetServerSnapshot(serverId);
            });
            return snap;
        }

        private static string StatusOf(MainWindow window, string serverId)
        {
            string status = "unknown";
            window.Dispatcher.Invoke(delegate
            {
                status = window.GetServerStatus(serverId).ToString();
            });
            return status;
        }

        private static LocalAiResult OnUi(MainWindow window, Func<Task<LocalAiResult>> work)
        {
            LocalAiResult result = null;
            Exception error = null;
            var done = new ManualResetEventSlim(false);
            window.Dispatcher.BeginInvoke(new Action(async delegate
            {
                try
                {
                    result = await work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    done.Set();
                }
            }));

            if (!done.Wait(TimeSpan.FromMinutes(10)))
            {
                return LocalAiResult.Fail("That action is still running in WindowsGSM.");
            }

            if (error != null)
            {
                throw error;
            }

            return result ?? LocalAiResult.Fail("WindowsGSM refused the call.");
        }

        private static string OnUiText(MainWindow window, Func<Task<string>> work)
        {
            string result = null;
            Exception error = null;
            var done = new ManualResetEventSlim(false);
            window.Dispatcher.BeginInvoke(new Action(async delegate
            {
                try
                {
                    result = await work();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    done.Set();
                }
            }));

            if (!done.Wait(TimeSpan.FromMinutes(10)))
            {
                return "That action is still running in WindowsGSM.";
            }

            if (error != null)
            {
                throw error;
            }

            return result ?? string.Empty;
        }

        private static string Wait(Task<string> task)
        {
            return task.GetAwaiter().GetResult();
        }

        private static LocalAiResult NeedConfirm(JObject arguments, string action)
        {
            if (Confirmed(arguments))
            {
                return null;
            }

            return LocalAiResult.Fail("Pass confirm=yes to " + action + ".");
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

        private static string ServerId(JObject arguments)
        {
            if (arguments == null)
            {
                return string.Empty;
            }

            return arguments.Value<string>("serverId") ?? arguments.Value<string>("server_id") ?? string.Empty;
        }

        private static string Value(Dictionary<string, string> values, string key)
        {
            string value;
            return values != null && values.TryGetValue(key, out value) ? value : string.Empty;
        }

        private static bool Contains(List<string> items, string value)
        {
            foreach (string item in items)
            {
                if (string.Equals(item, value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
