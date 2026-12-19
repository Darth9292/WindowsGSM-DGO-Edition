using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Discord;
using Discord.WebSocket;
using WindowsGSM.Functions.Arma3;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.Functions.NuclearOption;
using WindowsGSM.Functions.Workshop;
using WindowsGSM.GameServer;
using WindowsGSM.GameServer.Query;

namespace WindowsGSM.DiscordBot
{
    static class ServerToolsCommands
    {
        public static async Task Run(SocketMessage message, string verb, string serverId, string payload)
        {
            await Application.Current.Dispatcher.Invoke(async () =>
            {
                MainWindow window = (MainWindow)Application.Current.MainWindow;
                if (!window.IsServerExist(serverId))
                {
                    await message.Channel.SendMessageAsync("Server (ID: " + serverId + ") does not exist.");
                    return;
                }

                window.DiscordBotLog("Discord: " + verb + " | " + message.Author.Username + " | server " + serverId);
                ServerSnapshot server = window.GetServerSnapshot(serverId);
                switch (verb)
                {
                    case "status": await Status(message, server); break;
                    case "players": await Players(message, server); break;
                    case "mods": await Mods(message, server); break;
                    case "modcheck": await ModCheck(message, server); break;
                    case "modupdate": await ModUpdate(message, window, server); break;
                    case "preflight": await Preflight(message, window, server); break;
                    case "crash": await Crash(message, server); break;
                    case "bans": await Bans(message, server); break;
                    case "ban": await Ban(message, server, payload); break;
                    case "unban": await Unban(message, server, payload); break;
                    case "profiles": await Profiles(message, server); break;
                    case "profile": await Profile(message, server, payload); break;
                    case "rcon": await Rcon(message, window, server, payload); break;
                    case "kick": await Kick(message, server, payload); break;
                    case "beban": await BeBan(message, server, payload); break;
                    case "addban": await AddBan(message, server, payload); break;
                    case "bebans": await BeBans(message, server); break;
                    case "beunban": await BeUnban(message, server, payload); break;
                    case "lock": await Direct(message, server, "#lock"); break;
                    case "unlock": await Direct(message, server, "#unlock"); break;
                    case "sayto": await SayTo(message, server, payload); break;
                    default: await message.Channel.SendMessageAsync("Unknown command."); break;
                }
            });
        }

        private static async Task Status(SocketMessage message, ServerSnapshot server)
        {
            if (!server.Started)
            {
                await Send(message, server.Name, server.Name + " is " + server.Status + ". Game port " + server.Port + ", query port " + server.QueryPort + ".");
                return;
            }

            Dictionary<string, string> info = await QueryInfo(server);
            if (info == null)
            {
                await Send(message, server.Name, "The process is started, but nothing answered on query port " + QueryAddress(server) + ". The game port is " + server.Port + ".");
                return;
            }

            string name = Value(info, "Name", server.Name);
            string map = Value(info, "Map", "unknown");
            string players = Value(info, "Players", "?");
            string max = Value(info, "MaxPlayers", server.MaxPlayers);
            await Send(message, name, name + " is up on " + map + ". Players " + players + "/" + max + ". Game port " + server.Port + ", query port " + server.QueryPort + ".");
        }

        private static async Task Players(SocketMessage message, ServerSnapshot server)
        {
            if (!server.Started)
            {
                await Send(message, server.Name, server.Name + " is " + server.Status + ", so there is no player list.");
                return;
            }

            if (server.Game == DAYZ.FullName && DayZChatRelay.IsLoggedIn(server.Id))
            {
                RconCommandResult result = await DayZChatRelay.CommandAsync(server.Id, "players");
                await Send(message, server.Name, "RCon list. The number is what kick and ban use.\n" + result.Text);
                return;
            }

            if (server.Game == ARMA3.FullName)
            {
                RconCommandResult result = await Arma3Rcon.CommandAsync(server.Id, "players");
                await Send(message, server.Name, result.Text);
                return;
            }

            if (ClassicServer.IsClassic(server.Game))
            {
                RconCommandResult result = await ClassicRcon.CommandAsync(server.Id, server.Game, "players");
                await Send(message, server.Name, "RCon list. The number is what kick and ban use.\n" + result.Text);
                return;
            }

            if (server.Game == NUCLEAROPTION.FullName)
            {
                RconCommandResult result = await NuclearOptionCommands.CommandAsync(server.Id, "players");
                string list = result.Sent ? NuclearOptionCommands.FormatPlayers(BodyOf(result.Text)) : result.Text;
                if (string.IsNullOrWhiteSpace(list))
                {
                    list = string.IsNullOrWhiteSpace(result.Text) ? "No players." : result.Text;
                }

                await Send(message, server.Name, "Remote list. The number or the Steam ID is what kick and ban use.\n" + list);
                return;
            }

            Dictionary<int, (string, long, TimeSpan)> players;
            try
            {
                int port;
                if (!int.TryParse(server.QueryPort, out port))
                {
                    await Send(message, server.Name, "This server has no query port.");
                    return;
                }

                var query = new A2S(QueryHost(server), port, 3);
                players = await query.GetPlayer();
            }
            catch (Exception ex)
            {
                await Send(message, server.Name, "The player query failed. " + ex.Message);
                return;
            }

            if (players == null)
            {
                await Send(message, server.Name, "The server did not answer a player query on " + QueryAddress(server) + ".");
                return;
            }

            if (players.Count == 0)
            {
                await Send(message, server.Name, "No players on " + QueryAddress(server) + ".");
                return;
            }

            var lines = new StringBuilder();
            foreach (KeyValuePair<int, (string, long, TimeSpan)> pair in players)
            {
                string name = string.IsNullOrWhiteSpace(pair.Value.Item1) ? "(unnamed)" : pair.Value.Item1;
                lines.Append(name).Append(" — ").Append(pair.Value.Item2).Append(" — ").Append(FormatTime(pair.Value.Item3)).Append('\n');
            }

            await Send(message, server.Name, lines.ToString().TrimEnd());
        }

        private static async Task Mods(SocketMessage message, ServerSnapshot server)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(server.Game, out game))
            {
                await Send(message, server.Name, "Steam Workshop is not set up for " + server.Game + ".");
                return;
            }

            List<InstalledWorkshopMod> mods = new WorkshopModStore().Load(server.Id, game);
            var lines = new StringBuilder();
            int count = 0;
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (!mod.Active)
                {
                    continue;
                }

                count++;
                lines.Append(count).Append(". ").Append(string.IsNullOrWhiteSpace(mod.Title) ? mod.FolderName : mod.Title);
                if (game.UsesDayZLayout)
                {
                    lines.Append(" — ").Append(string.IsNullOrWhiteSpace(mod.Category) ? WorkshopModStore.ClientAndServer : mod.Category);
                }

                lines.Append('\n');
            }

            await Send(message, server.Name, count == 0 ? "No mods are enabled." : lines.ToString().TrimEnd());
        }

        private static async Task ModCheck(SocketMessage message, ServerSnapshot server)
        {
            if (!WorkshopCatalog.TryGet(server.Game, out _))
            {
                await Send(message, server.Name, "Steam Workshop is not set up for " + server.Game + ".");
                return;
            }

            string text = await Task.Run(() => WorkshopMaintenance.CheckOutdated(server.Id, server.Game));
            await RefreshModWindow(server.Id);
            await Send(message, server.Name, text);
        }

        private static async Task ModUpdate(SocketMessage message, MainWindow window, ServerSnapshot server)
        {
            if (!WorkshopCatalog.TryGet(server.Game, out _))
            {
                await Send(message, server.Name, "Steam Workshop is not set up for " + server.Game + ".");
                return;
            }

            if (!server.Stopped)
            {
                await Send(message, server.Name, "Stop the server before updating mods. A running server locks the files.");
                return;
            }

            if (ServerToolsOptions.Load(server.Id).BackupBeforeModUpdate)
            {
                await message.Channel.SendMessageAsync("Backing up " + server.Name + ", then updating outdated mods. This can take a long time.");
                bool backedUp = await window.BackupServerForTools(server.Id, " | Before Discord mod update");
                if (!backedUp)
                {
                    await message.Channel.SendMessageAsync("The backup did not finish. Mods were not changed.");
                    return;
                }
            }
            else
            {
                await message.Channel.SendMessageAsync("Backup is off, so " + server.Name + " is updating outdated mods now.");
            }

            string summary = await WorkshopMaintenance.UpdateOutdatedAsync(server.Id, server.Game, line => window.Log(server.Id, "[Mods] " + line));
            await RefreshModWindow(server.Id);
            await Send(message, server.Name, summary + " Start the server when you want the new mods loaded.");
        }

        private static async Task Preflight(SocketMessage message, MainWindow window, ServerSnapshot server)
        {
            if (server.Game == ARMA3.FullName)
            {
                var armaLines = new StringBuilder();
                foreach (DayZCheck check in Arma3Preflight.Check(server.Id, window.OtherGamePorts(server.Id)))
                {
                    armaLines.Append(check.Problem ? "Problem: " : "Note: ").Append(check.Text).Append("\n\n");
                }

                await Send(message, server.Name, armaLines.ToString().Trim());
                return;
            }

            if (server.Game == NUCLEAROPTION.FullName)
            {
                await Send(message, server.Name, string.Join("\n", NuclearOptionPreflight.Check(server.Id)));
                return;
            }

            if (server.Game != DAYZ.FullName)
            {
                await Send(message, server.Name, "The start check is for DayZ, Arma 3, or Nuclear Option.");
                return;
            }

            var lines = new StringBuilder();
            foreach (DayZCheck check in DayZPreflight.Check(server.Id, window.OtherGamePorts(server.Id)))
            {
                lines.Append(check.Problem ? "Problem: " : "Note: ").Append(check.Text).Append("\n\n");
            }

            await Send(message, server.Name, lines.ToString().Trim());
        }

        private static async Task Crash(SocketMessage message, ServerSnapshot server)
        {
            if (server.Game != DAYZ.FullName)
            {
                await Send(message, server.Name, "The crash summary reads a DayZ .RPT log.");
                return;
            }

            await Send(message, server.Name, DayZCrashSummary.Summarize(server.Id));
        }

        private static async Task Bans(SocketMessage message, ServerSnapshot server)
        {
            if (server.Game == NUCLEAROPTION.FullName)
            {
                string nuclearBans = NuclearOptionConfig.ReadIdFile(NuclearOptionConfig.BanFile(server.Id)).Trim();
                await Send(message, server.Name, nuclearBans.Length == 0 ? "No bans in ban_list.txt." : nuclearBans);
                return;
            }

            if (server.Game != DAYZ.FullName)
            {
                await Send(message, server.Name, "ban.txt here is the DayZ ban list.");
                return;
            }

            List<DayZBan> bans = DayZBanList.Load(server.Id);
            if (bans.Count == 0)
            {
                await Send(message, server.Name, "No bans in " + DayZBanList.BanFile(server.Id) + ".");
                return;
            }

            var lines = new StringBuilder();
            foreach (DayZBan ban in bans)
            {
                lines.Append(ban.SteamId);
                if (!string.IsNullOrWhiteSpace(ban.Reason))
                {
                    lines.Append(" — ").Append(ban.Reason);
                }

                lines.Append('\n');
            }

            await Send(message, server.Name, lines.ToString().TrimEnd());
        }

        private static async Task Ban(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (server.Game == NUCLEAROPTION.FullName)
            {
                await NuclearBan(message, server, payload);
                return;
            }

            if (server.Game != DAYZ.FullName)
            {
                await Send(message, server.Name, "This ban list is for DayZ.");
                return;
            }

            int space = (payload ?? string.Empty).IndexOf(' ');
            string steamId = space < 0 ? (payload ?? string.Empty).Trim() : payload.Substring(0, space).Trim();
            string reason = space < 0 ? string.Empty : payload.Substring(space + 1).Trim();
            string error = DayZBanList.Add(server.Id, steamId, reason);
            if (error != null)
            {
                await Send(message, server.Name, error + " Usage: ban <server id> <steam64> [reason]");
                return;
            }

            await Send(message, server.Name, "Banned " + steamId + " in ban.txt. It applies the next time they connect. beban bans whoever is online right now.");
        }

        private static async Task Unban(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (server.Game == NUCLEAROPTION.FullName)
            {
                await NuclearUnban(message, server, payload);
                return;
            }

            if (server.Game != DAYZ.FullName)
            {
                await Send(message, server.Name, "This ban list is for DayZ.");
                return;
            }

            string steamId = (payload ?? string.Empty).Trim();
            if (!DayZBanList.Remove(server.Id, steamId))
            {
                await Send(message, server.Name, "No ban for " + steamId + ".");
                return;
            }

            await Send(message, server.Name, "Removed " + steamId + " from ban.txt.");
        }

        private static async Task Profiles(SocketMessage message, ServerSnapshot server)
        {
            if (!WorkshopCatalog.TryGet(server.Game, out _))
            {
                await Send(message, server.Name, "Steam Workshop is not set up for " + server.Game + ".");
                return;
            }

            List<string> names = ModProfiles.Names(server.Id);
            await Send(message, server.Name, names.Count == 0 ? "No mod profiles saved." : string.Join("\n", names));
        }

        private static async Task Rcon(SocketMessage message, MainWindow window, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            if (DayZRcon.IsShutdown(payload))
            {
                await message.Channel.SendMessageAsync("Shutting " + server.Name + " down so characters can save.");
                await window.StopFromTools(server.Id);
                return;
            }

            await Direct(message, server, payload);
        }

        private static async Task Kick(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            string number;
            string reason;
            SplitOnce(payload, out number, out reason);
            if (server.Game == NUCLEAROPTION.FullName)
            {
                if (number.Length == 0)
                {
                    await Send(message, server.Name, "Usage: kick <server id> <player# or steam id>.");
                    return;
                }

                await Direct(message, server, "kick " + number);
                return;
            }

            int slot;
            if (!int.TryParse(number, out slot) || slot < 0)
            {
                await Send(message, server.Name, "Usage: kick <server id> <player#> [reason]. The number is the left column from players.");
                return;
            }

            string command = "kick " + slot.ToString();
            if (reason.Length > 0)
            {
                command += " " + reason;
            }

            await Direct(message, server, command);
        }

        private static async Task BeBan(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            string[] parts = (payload ?? string.Empty).Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            int slot;
            int minutes;
            if (parts.Length < 2 || !int.TryParse(parts[0], out slot) || slot < 0 || !int.TryParse(parts[1], out minutes) || minutes < 0 || minutes > 525600)
            {
                await Send(message, server.Name, "Usage: beban <server id> <player#> <minutes> [reason]. 0 minutes is permanent.");
                return;
            }

            string command = "ban " + slot.ToString() + " " + minutes.ToString();
            if (parts.Length == 3)
            {
                command += " " + parts[2];
            }

            await Direct(message, server, command);
        }

        private static async Task AddBan(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            string[] parts = (payload ?? string.Empty).Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            int minutes;
            if (parts.Length < 2 || !IsGuidOrIp(parts[0]) || !int.TryParse(parts[1], out minutes) || minutes < 0 || minutes > 525600)
            {
                await Send(message, server.Name, "Usage: addban <server id> <guid or ip> <minutes> [reason]. 0 minutes is permanent.");
                return;
            }

            string command = "addBan " + parts[0] + " " + minutes.ToString();
            if (parts.Length == 3)
            {
                command += " " + parts[2];
            }

            await Direct(message, server, command);
        }

        private static async Task BeBans(SocketMessage message, ServerSnapshot server)
        {
            await Direct(message, server, "bans");
        }

        private static async Task BeUnban(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            int slot;
            if (!int.TryParse((payload ?? string.Empty).Trim(), out slot) || slot < 0)
            {
                await Send(message, server.Name, "Usage: beunban <server id> <ban#>. The number is the left column from bebans.");
                return;
            }

            await Direct(message, server, "removeBan " + slot.ToString());
        }

        private static async Task SayTo(SocketMessage message, ServerSnapshot server, string payload)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            string target;
            string text;
            SplitOnce(payload, out target, out text);
            if (server.Game == NUCLEAROPTION.FullName)
            {
                if (text.Length == 0)
                {
                    await Send(message, server.Name, "Usage: sayto <server id> <-1 or player#> <message>. Nuclear Option chat goes to everyone.");
                    return;
                }

                await Direct(message, server, "say " + text);
                return;
            }

            int slot;
            bool everyone = target == "-1";
            bool one = int.TryParse(target, out slot) && slot >= 0;
            if ((!everyone && !one) || text.Length == 0)
            {
                await Send(message, server.Name, "Usage: sayto <server id> <-1 or player#> <message>. -1 talks to everyone.");
                return;
            }

            await Direct(message, server, "say " + target + " " + text);
        }

        private static async Task Direct(SocketMessage message, ServerSnapshot server, string command)
        {
            if (!await Ready(message, server))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(command))
            {
                await Send(message, server.Name, "Usage: rcon <server id> <command>.");
                return;
            }

            RconCommandResult result;
            if (ClassicServer.IsClassic(server.Game))
            {
                result = await ClassicRcon.CommandAsync(server.Id, server.Game, command);
            }
            else if (server.Game == NUCLEAROPTION.FullName)
            {
                result = await NuclearOptionCommands.CommandAsync(server.Id, command);
            }
            else
            {
                result = await DayZChatRelay.CommandAsync(server.Id, command);
            }

            await Send(message, server.Name, result.Text);
        }

        private static async Task<bool> Ready(SocketMessage message, ServerSnapshot server)
        {
            if (server.Game != DAYZ.FullName && !ClassicServer.IsClassic(server.Game) && server.Game != NUCLEAROPTION.FullName)
            {
                await Send(message, server.Name, "RCon controls are for DayZ, DayZ Mod, DayZ Epoch, and Nuclear Option.");
                return false;
            }

            if (!server.Started)
            {
                await Send(message, server.Name, server.Name + " is " + server.Status + ".");
                return false;
            }

            return true;
        }

        private static async Task NuclearBan(SocketMessage message, ServerSnapshot server, string payload)
        {
            string steamId;
            string reason;
            SplitOnce(payload, out steamId, out reason);
            if (steamId.Length == 0)
            {
                await Send(message, server.Name, "Usage: ban <server id> <steam64 or player#> [reason].");
                return;
            }

            if (!server.Started)
            {
                string id = steamId;
                string line = reason.Length == 0 ? id : id + " // " + reason;
                string path = NuclearOptionConfig.BanFile(server.Id);
                string current = NuclearOptionConfig.ReadIdFile(path);
                if (current.IndexOf(id, StringComparison.Ordinal) < 0)
                {
                    NuclearOptionConfig.WriteIdFile(path, current + line + Environment.NewLine);
                }

                await Send(message, server.Name, "Banned " + id + " in ban_list.txt. It applies the next time the server starts.");
                return;
            }

            await Direct(message, server, reason.Length == 0 ? "ban " + steamId : "ban " + steamId + " " + reason);
        }

        private static async Task NuclearUnban(SocketMessage message, ServerSnapshot server, string payload)
        {
            string steamId = (payload ?? string.Empty).Trim();
            if (steamId.Length == 0)
            {
                await Send(message, server.Name, "Usage: unban <server id> <steam64>.");
                return;
            }

            if (!server.Started)
            {
                string path = NuclearOptionConfig.BanFile(server.Id);
                var kept = new System.Text.StringBuilder();
                bool found = false;
                foreach (string raw in NuclearOptionConfig.ReadIdFile(path).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    string id = line.Split(new[] { ' ' }, 2)[0];
                    if (id == steamId)
                    {
                        found = true;
                        continue;
                    }

                    kept.AppendLine(line);
                }

                if (!found)
                {
                    await Send(message, server.Name, "No ban for " + steamId + ".");
                    return;
                }

                NuclearOptionConfig.WriteIdFile(path, kept.ToString());
                await Send(message, server.Name, "Removed " + steamId + " from ban_list.txt.");
                return;
            }

            await Direct(message, server, "unban " + steamId);
        }

        private static string BodyOf(string summary)
        {
            if (string.IsNullOrWhiteSpace(summary))
            {
                return string.Empty;
            }

            int split = summary.IndexOf('\n');
            return split < 0 ? string.Empty : summary.Substring(split + 1).Trim();
        }

        private static void SplitOnce(string payload, out string head, out string rest)
        {
            string text = (payload ?? string.Empty).Trim();
            int space = text.IndexOf(' ');
            if (space < 0)
            {
                head = text;
                rest = string.Empty;
                return;
            }

            head = text.Substring(0, space).Trim();
            rest = text.Substring(space + 1).Trim();
        }

        private static bool IsGuidOrIp(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (value.Length == 32)
            {
                for (int i = 0; i < value.Length; i++)
                {
                    char c = value[i];
                    bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                    if (!hex)
                    {
                        return false;
                    }
                }

                return true;
            }

            string[] octets = value.Split('.');
            if (octets.Length != 4)
            {
                return false;
            }

            foreach (string octet in octets)
            {
                int number;
                if (!int.TryParse(octet, out number) || number < 0 || number > 255 || octet.Length == 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static async Task Profile(SocketMessage message, ServerSnapshot server, string payload)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(server.Game, out game))
            {
                await Send(message, server.Name, "Steam Workshop is not set up for " + server.Game + ".");
                return;
            }

            string text = payload ?? string.Empty;
            int space = text.IndexOf(' ');
            string action = space < 0 ? text.Trim() : text.Substring(0, space).Trim();
            string name = space < 0 ? string.Empty : text.Substring(space + 1).Trim();
            var store = new WorkshopModStore();
            List<InstalledWorkshopMod> mods = store.Load(server.Id, game);
            if (action == "save")
            {
                string error = ModProfiles.Save(server.Id, name, mods);
                await Send(message, server.Name, error ?? "Saved profile " + ModProfiles.Safe(name) + ".");
                return;
            }

            if (action == "delete")
            {
                string error = ModProfiles.Delete(server.Id, name);
                await Send(message, server.Name, error ?? "Deleted profile " + ModProfiles.Safe(name) + ".");
                return;
            }

            if (action == "apply")
            {
                string error;
                List<InstalledWorkshopMod> ordered = ModProfiles.Apply(server.Id, name, mods, out error);
                if (ordered == null)
                {
                    await Send(message, server.Name, error);
                    return;
                }

                store.Save(server.Id, ordered, game.UsesDayZLayout);
                await RefreshModWindow(server.Id);
                int missing = 0;
                foreach (InstalledWorkshopMod mod in ordered)
                {
                    if (!mod.FilesPresent)
                    {
                        missing++;
                    }
                }

                string applied = "Applied profile " + ModProfiles.Safe(name) + ".";
                applied += missing > 0
                    ? " " + missing + " of those mods are not on disk yet. Update them to download the files."
                    : " Restart the server to load that order.";
                await Send(message, server.Name, applied);
                return;
            }

            await Send(message, server.Name, "Usage: profile <server id> save|apply|delete <name>");
        }

        private static async Task RefreshModWindow(string serverId)
        {
            foreach (Window open in Application.Current.Windows)
            {
                var modWindow = open as ModManagerWindow;
                if (modWindow != null && modWindow.ServerId == serverId)
                {
                    await modWindow.ReloadFromDisk();
                }
            }
        }

        private static async Task<Dictionary<string, string>> QueryInfo(ServerSnapshot server)
        {
            try
            {
                int port;
                if (!int.TryParse(server.QueryPort, out port))
                {
                    return null;
                }

                return await new A2S(QueryHost(server), port, 3).GetInfo();
            }
            catch
            {
                return null;
            }
        }

        private static string QueryHost(ServerSnapshot server)
        {
            if (string.IsNullOrWhiteSpace(server.Ip) || server.Ip == "0.0.0.0")
            {
                return "127.0.0.1";
            }

            return server.Ip;
        }

        private static string QueryAddress(ServerSnapshot server)
        {
            return QueryHost(server) + ":" + server.QueryPort;
        }

        private static string Value(Dictionary<string, string> info, string key, string fallback)
        {
            string value;
            if (info != null && info.TryGetValue(key, out value) && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            return string.IsNullOrWhiteSpace(fallback) ? "?" : fallback;
        }

        private static string FormatTime(TimeSpan time)
        {
            if (time.TotalHours >= 1)
            {
                return (int)time.TotalHours + "h " + time.Minutes.ToString("00") + "m";
            }

            return time.Minutes + "m " + time.Seconds.ToString("00") + "s";
        }

        private static async Task Send(SocketMessage message, string title, string body)
        {
            var embed = new EmbedBuilder
            {
                Title = Clip(string.IsNullOrWhiteSpace(title) ? "Server" : title, 250),
                Description = Clip(string.IsNullOrWhiteSpace(body) ? "None." : body, 4000),
                Color = Color.Teal
            };
            await message.Channel.SendMessageAsync(embed: embed.Build());
        }

        private static string Clip(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, max - 3) + "...";
        }
    }
}
