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
        public static string TryHandle(MainWindow window, string name, JObject arguments)
        {
            if (name == "list_desks")
            {
                return ListDesks(window, ServerId(arguments));
            }

            if (name == "read_settings")
            {
                return ReadSettings(ServerId(arguments));
            }

            if (name == "read_schedule")
            {
                return ReadSchedule(ServerId(arguments));
            }

            if (name == "write_schedule")
            {
                return WriteSchedule(ServerId(arguments), arguments);
            }

            if (name == "read_console")
            {
                return ReadConsole(window, ServerId(arguments));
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
                return ApplyMods(ServerId(arguments), arguments);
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

        private static string ListDesks(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return missing;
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
            desks.Add("backup");
            desks.Add("start");
            desks.Add("stop");
            desks.Add("restart");
            if (config.ServerGame == DAYZ.FullName || ClassicServer.IsClassic(config.ServerGame) || config.ServerGame == ARMA3.FullName || config.ServerGame == NUCLEAROPTION.FullName)
            {
                desks.Add("rcon");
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
            return row.ToString(Formatting.None);
        }

        private static string ReadSettings(string serverId)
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
            row["gslt"] = string.IsNullOrWhiteSpace(config.ServerGSLT) ? string.Empty : "[redacted]";
            return row.ToString(Formatting.None);
        }

        private static string ReadSchedule(string serverId)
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
            return row.ToString(Formatting.None);
        }

        private static string WriteSchedule(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "write the restart schedule for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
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
            return "Schedule saved.";
        }

        private static string ReadConsole(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return missing;
            }

            string text = OnUi(window, delegate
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
                return "The console is empty.";
            }

            if (text.Length > 400000)
            {
                return text.Substring(text.Length - 400000);
            }

            return text;
        }

        private static string ListPlayers(MainWindow window, string serverId)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return missing;
            }

            ServerSnapshot snap = Snapshot(window, serverId);
            if (snap == null)
            {
                return "That server is gone.";
            }

            if (!snap.Started)
            {
                return snap.Name + " is " + snap.Status + ", so there is no player list.";
            }

            return Wait(ListPlayersAsync(snap));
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

        private static string ListBans(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return "ban.txt through this tool is the DayZ ban list.";
            }

            var rows = new JArray();
            foreach (DayZBan ban in DayZBanList.Load(serverId))
            {
                var row = new JObject();
                row["steamId"] = ban.SteamId;
                row["reason"] = ban.Reason;
                rows.Add(row);
            }

            return rows.ToString(Formatting.None);
        }

        private static string AddBan(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "add a ban.txt entry on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return "ban.txt through this tool is the DayZ ban list.";
            }

            string error = DayZBanList.Add(serverId, arguments.Value<string>("steamId"), arguments.Value<string>("reason"));
            return error ?? "Banned in ban.txt. It applies the next time they connect.";
        }

        private static string RemoveBan(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "remove a ban.txt entry on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (config.ServerGame != DAYZ.FullName)
            {
                return "ban.txt through this tool is the DayZ ban list.";
            }

            return DayZBanList.Remove(serverId, arguments.Value<string>("steamId"))
                ? "Removed from ban.txt."
                : "No ban for that Steam64 id.";
        }

        private static string ReadHive(string serverId)
        {
            var config = new ServerConfig(serverId);
            if (!ClassicServer.IsClassic(config.ServerGame))
            {
                return "Hive login through this tool is for DayZ Mod or DayZ Epoch.";
            }

            Dictionary<string, string> hive = ClassicServer.ReadHive(ClassicServer.HivePath(serverId, config.ServerGame));
            var row = new JObject();
            row["local"] = !hive.ContainsKey("Local") || hive["Local"].Trim() != "0";
            row["host"] = Value(hive, "Host");
            row["port"] = Value(hive, "Port");
            row["database"] = Value(hive, "Database");
            row["username"] = Value(hive, "Username");
            row["password"] = string.IsNullOrWhiteSpace(Value(hive, "Password")) ? string.Empty : "[redacted]";
            return row.ToString(Formatting.None);
        }

        private static string WriteHive(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "write the hive login for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            if (!ClassicServer.IsClassic(config.ServerGame))
            {
                return "Hive login through this tool is for DayZ Mod or DayZ Epoch.";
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
            return "Hive login saved. Restart the server so the game picks it up.";
        }

        private static string ListMods(string serverId)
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
                var mods = new JArray();
                foreach (string folder in DayZClassicMods.ReadEnabled(DayZClassicMods.ListPath(serverId, ClassicServer.IsEpoch(config.ServerGame))))
                {
                    mods.Add(folder);
                }

                row["classic"] = mods;
            }

            if (row["workshop"] == null && row["catalog"] == null && row["classic"] == null)
            {
                return "This game has no workshop, catalog, or DayZ Launcher mod list.";
            }

            return row.ToString(Formatting.None);
        }

        private static string SetModEnabled(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "change a mod on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
            string id = arguments.Value<string>("id") ?? string.Empty;
            bool enabled = Flag(arguments, "enabled");
            if (string.IsNullOrWhiteSpace(id))
            {
                return "Pass id.";
            }

            CatalogGame catalog;
            if (WindowsGSM.Functions.ModCatalog.ModCatalog.TryGet(config.ServerGame, out catalog))
            {
                CatalogInstaller.SetEnabled(serverId, config.ServerGame, id, enabled);
                return enabled ? "Catalog mod enabled." : "Catalog mod disabled.";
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
                    return "That workshop mod is not installed.";
                }

                store.Save(serverId, mods, workshop.UsesDayZLayout);
                WorkshopLoader.Apply(serverId, config.ServerGame);
                return enabled ? "Workshop mod enabled." : "Workshop mod disabled.";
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
                return enabled ? "Launcher mod enabled." : "Launcher mod disabled.";
            }

            return "This game has no mod manager list.";
        }

        private static string ApplyMods(string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "apply the mod lists for server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            var config = new ServerConfig(serverId);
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

            return notes.Count == 0 ? "Mod lists applied." : string.Join(Environment.NewLine, notes.ToArray());
        }

        private static string UpdateMods(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "update workshop mods on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return missing;
            }

            if (StatusOf(window, serverId) != "Stopped")
            {
                return "Stop the server before a mod update.";
            }

            var config = new ServerConfig(serverId);
            return Wait(WorkshopMaintenance.UpdateOutdatedAsync(serverId, config.ServerGame, null));
        }

        private static string StartServer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "start server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "start");
        }

        private static string StopServer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "stop server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "stop");
        }

        private static string RestartServer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "restart server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "restart");
        }

        private static string BackupServer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "back up server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            return RunServer(window, serverId, "backup");
        }

        private static string SendRcon(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "send an RCon command to server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string command = arguments.Value<string>("command");
            if (string.IsNullOrWhiteSpace(command))
            {
                return "Pass command.";
            }

            return RunServer(window, serverId, "rcon", command);
        }

        private static string KickPlayer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "kick a player on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string player = arguments.Value<string>("player");
            if (string.IsNullOrWhiteSpace(player))
            {
                return "Pass player.";
            }

            string reason = arguments.Value<string>("reason");
            string command = string.IsNullOrWhiteSpace(reason) ? "kick " + player.Trim() : "kick " + player.Trim() + " " + reason.Trim();
            return RunServer(window, serverId, "rcon", command);
        }

        private static string BanPlayer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "ban a player on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string player = arguments.Value<string>("player");
            if (string.IsNullOrWhiteSpace(player))
            {
                return "Pass player.";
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

        private static string SayServer(MainWindow window, string serverId, JObject arguments)
        {
            string confirm = NeedConfirm(arguments, "say a message on server " + serverId);
            if (confirm != null)
            {
                return confirm;
            }

            string text = arguments.Value<string>("text");
            if (string.IsNullOrWhiteSpace(text))
            {
                return "Pass text.";
            }

            string player = arguments.Value<string>("player");
            string command = string.IsNullOrWhiteSpace(player) ? "say -1 " + text.Trim() : "say " + player.Trim() + " " + text.Trim();
            return RunServer(window, serverId, "rcon", command);
        }

        private static string RunServer(MainWindow window, string serverId, string action, string command = null)
        {
            string missing = RequireServer(window, serverId);
            if (missing != null)
            {
                return missing;
            }

            return OnUi(window, async delegate
            {
                if (!window.IsServerExist(serverId))
                {
                    return "That server is gone.";
                }

                if (action == "start")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Stopped)
                    {
                        return window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".";
                    }

                    bool started = await window.StartServerById(serverId, "mcp", "MCP");
                    return started ? "Started." : "The start did not finish.";
                }

                if (action == "stop")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                    {
                        return window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".";
                    }

                    bool stopped = await window.StopServerById(serverId, "mcp", "MCP");
                    return stopped ? "Stopped." : "The stop did not finish. Status is " + window.GetServerStatus(serverId) + ".";
                }

                if (action == "restart")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                    {
                        return window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ".";
                    }

                    bool restarted = await window.RestartServerById(serverId, "mcp", "MCP");
                    return restarted ? "Restarted." : "The restart did not finish. Status is " + window.GetServerStatus(serverId) + ".";
                }

                if (action == "backup")
                {
                    if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Stopped)
                    {
                        return "The backup did not finish. The server has to be stopped.";
                    }

                    bool backed = await window.BackupServerById(serverId, "mcp", "MCP");
                    return backed ? "Backup finished." : "The backup did not finish. The server has to be stopped.";
                }

                if (window.GetServerStatus(serverId) != MainWindow.ServerStatus.Started)
                {
                    return window.GetServerName(serverId) + " is " + window.GetServerStatus(serverId) + ", so RCon was not sent.";
                }

                string reply = await window.SendCommandById(serverId, command, "mcp", "MCP");
                return string.IsNullOrWhiteSpace(reply) ? "Sent." : reply;
            });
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

        private static string OnUi(MainWindow window, Func<Task<string>> work)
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

        private static string NeedConfirm(JObject arguments, string action)
        {
            if (Confirmed(arguments))
            {
                return null;
            }

            return "Pass confirm=yes to " + action + ".";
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
