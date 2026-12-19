using Discord;
using Discord.WebSocket;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using WindowsGSM.Functions;

namespace WindowsGSM.DiscordBot
{
    class Commands
    {
        private readonly DiscordSocketClient _client;
        private readonly ControlPanel _panel;

        public Commands(DiscordSocketClient client, ControlPanel panel)
        {
            _client = client;
            _panel = panel;
            _client.MessageReceived += CommandReceivedAsync;
            WindowsGSM.Functions.DayZ.DayZChatRelay.PostToChannel = PostChatAsync;
        }

        private async Task PostChatAsync(ulong channelId, string text)
        {
            IMessageChannel channel = _client.GetChannel(channelId) as IMessageChannel;
            if (channel == null)
            {
                channel = await _client.Rest.GetChannelAsync(channelId) as IMessageChannel;
            }

            if (channel == null)
            {
                return;
            }

            await channel.SendMessageAsync(text);
        }

        private static bool IsWgsmCommand(string content, string prefix)
        {
            if (string.IsNullOrEmpty(content))
            {
                return false;
            }

            string head = (prefix ?? string.Empty) + "wgsm";
            return content == head || content.StartsWith(head + " ", StringComparison.Ordinal);
        }

        private static string CleanMentions(SocketMessage message)
        {
            string text = message.Content ?? string.Empty;
            var userMessage = message as SocketUserMessage;
            if (userMessage == null)
            {
                return text;
            }

            foreach (SocketUser user in userMessage.MentionedUsers)
            {
                text = text.Replace("<@" + user.Id + ">", "@" + user.Username);
                text = text.Replace("<@!" + user.Id + ">", "@" + user.Username);
            }

            return text;
        }

        private async Task CommandReceivedAsync(SocketMessage message)
        {
            // The bot should never respond to itself.
            if (message.Author.Id == _client.CurrentUser.Id) { return; }

            List<string> adminIds = Configs.GetBotAdminIds();
            bool isAdmin = adminIds.Contains(message.Author.Id.ToString());
            string prefix = Configs.GetBotPrefix();
            bool command = IsWgsmCommand(message.Content, prefix);
            if (!message.Author.IsBot && !(isAdmin && command))
            {
                string name = message.Author.Username;
                var guildUser = message.Author as SocketGuildUser;
                if (guildUser != null && !string.IsNullOrWhiteSpace(guildUser.Nickname))
                {
                    name = guildUser.Nickname;
                }

                if (await WindowsGSM.Functions.DayZ.DayZChatRelay.TryFromDiscord(message.Channel.Id, name, CleanMentions(message)))
                {
                    return;
                }
            }

            if (!isAdmin) { return; }

            // Return if the message is not WindowsGSM prefix
            var commandLen = prefix.Length + 4;
            if (message.Content == null || message.Content.Length < commandLen) { return; }
            if (message.Content.Length == commandLen && message.Content == $"{prefix}wgsm")
            {
                await _panel.Post(message.Channel, message.Author.Id);
                return;
            }

            if (message.Content.Length >= commandLen + 1 && message.Content.Substring(0, commandLen + 1) == $"{prefix}wgsm ")
            {
                string body = message.Content.Substring(commandLen + 1).Trim();
                if (body.Length == 0)
                {
                    await _panel.Post(message.Channel, message.Author.Id);
                    return;
                }

                int splitAt = body.IndexOf(' ');
                string verb = (splitAt < 0 ? body : body.Substring(0, splitAt)).ToLowerInvariant();
                string after = splitAt < 0 ? string.Empty : body.Substring(splitAt + 1).Trim();
                List<string> serverIds = Configs.GetServerIdsByAdminId(message.Author.Id.ToString());
                if (verb == "commands" || verb == "help")
                {
                    await SendHelpEmbed(message);
                    return;
                }

                if (verb == "panel")
                {
                    await _panel.Post(message.Channel, message.Author.Id);
                    return;
                }

                if (verb == "check")
                {
                    await message.Channel.SendMessageAsync(serverIds.Contains("0")
                        ? "You have full permission. Send `" + prefix + "wgsm` for the button panel."
                        : "You have permission on servers (`" + string.Join(",", serverIds.ToArray()) + "`). Send `" + prefix + "wgsm` for the button panel.");
                    return;
                }

                if (verb == "stats")
                {
                    await Action_Stats(message);
                    return;
                }

                if (verb == "list")
                {
                    if (serverIds.Contains("0"))
                    {
                        await Action_List(message);
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync("You don't have permission to access.");
                    }

                    return;
                }

                if (!IsServerCommand(verb))
                {
                    await SendHelpEmbed(message);
                    return;
                }

                int idSplit = after.IndexOf(' ');
                string serverId = idSplit < 0 ? after : after.Substring(0, idSplit);
                string payload = idSplit < 0 ? string.Empty : after.Substring(idSplit + 1).Trim();
                int parsedId;
                if (!int.TryParse(serverId, out parsedId))
                {
                    await message.Channel.SendMessageAsync(Usage(prefix, verb));
                    return;
                }

                if (!serverIds.Contains("0") && !serverIds.Contains(serverId))
                {
                    await message.Channel.SendMessageAsync("You don't have permission to access.");
                    return;
                }

                switch (verb)
                {
                    case "start": await Action_Start(message, body); break;
                    case "stop": await Action_Stop(message, body); break;
                    case "restart": await Action_Restart(message, body); break;
                    case "send": await Action_SendCommand(message, body); break;
                    case "backup": await Action_Backup(message, body); break;
                    case "update": await Action_Update(message, body); break;
                    default: await ServerToolsCommands.Run(message, verb, serverId, payload); break;
                }
            }
        }

        private async Task Action_List(SocketMessage message)
        {
            await Application.Current.Dispatcher.Invoke(async () =>
            {
                MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;

                var list = WindowsGSM.GetServerList();

                string ids = string.Empty;
                string status = string.Empty;
                string servers = string.Empty;

                foreach ((string id, string state, string server) in list)
                {
                    ids += $"`{id}`\n";
                    status += $"`{state}`\n";
                    servers += $"`{server}`\n";
                }

                var embed = new EmbedBuilder { Color = Color.Teal };
                embed.AddField("ID", ids, inline: true);
                embed.AddField("Status", status, inline: true);
                embed.AddField("Server Name", servers, inline: true);

                await message.Channel.SendMessageAsync(embed: embed.Build());
            });
        }

        private async Task Action_Start(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length == 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Stopped)
                        {
                            bool started = await WindowsGSM.StartServerById(args[1], message.Author.Id.ToString(), message.Author.Username);
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) {(started ? "Started" : "Fail to Start")}.");
                        }
                        else if (serverStatus == MainWindow.ServerStatus.Started)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) already Started.");
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus.ToString()} state, not able to start.");
                        }

                        await SendServerEmbed(message, Color.Green, args[1], WindowsGSM.GetServerStatus(args[1]).ToString(), WindowsGSM.GetServerName(args[1]));
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm start `<SERVERID>`");
            }
        }

        private async Task Action_Stop(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length == 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Started)
                        {
                            bool started = await WindowsGSM.StopServerById(args[1], message.Author.Id.ToString(), message.Author.Username);
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) {(started ? "Stopped" : "Fail to Stop")}.");
                        }
                        else if (serverStatus == MainWindow.ServerStatus.Stopped)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) already Stopped.");
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus.ToString()} state, not able to stop.");
                        }

                        await SendServerEmbed(message, Color.Orange, args[1], WindowsGSM.GetServerStatus(args[1]).ToString(), WindowsGSM.GetServerName(args[1]));
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm stop `<SERVERID>`");
            }
        }

        private async Task Action_Restart(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length == 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Started)
                        {
                            bool started = await WindowsGSM.RestartServerById(args[1], message.Author.Id.ToString(), message.Author.Username);
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) {(started ? "Restarted" : "Fail to Restart")}.");
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus.ToString()} state, not able to restart.");
                        }

                        await SendServerEmbed(message, Color.Blue, args[1], WindowsGSM.GetServerStatus(args[1]).ToString(), WindowsGSM.GetServerName(args[1]));
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm restart `<SERVERID>`");
            }
        }

        private async Task Action_SendCommand(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length >= 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Started)
                        {
                            string sendCommand = command.Substring(args[1].Length + 6);
                            string reply = await WindowsGSM.SendCommandById(args[1], sendCommand, message.Author.Id.ToString(), message.Author.Username);
                            if (string.IsNullOrEmpty(reply))
                            {
                                await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) Command sent. | `{sendCommand}`");
                            }
                            else
                            {
                                if (reply.Length > 1800)
                                {
                                    reply = reply.Substring(0, 1800);
                                }

                                await message.Channel.SendMessageAsync(reply);
                            }
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus.ToString()} state, not able to send command.");
                        }
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm send `<SERVERID>` `<COMMAND>`");
            }
        }

        private async Task Action_Backup(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length >= 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Stopped)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) Backup started - this may take some time.");
                            bool backuped = await WindowsGSM.BackupServerById(args[1], message.Author.Id.ToString(), message.Author.Username);
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) {(backuped ? "Backup Complete" : "Fail to Backup")}.");
                        }
                        else if (serverStatus == MainWindow.ServerStatus.Backuping)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) already Backuping.");
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus.ToString()} state, not able to backup.");
                        }
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm backup `<SERVERID>`");
            }
        }

        private async Task Action_Update(SocketMessage message, string command)
        {
            string[] args = command.Split(' ');
            if (args.Length >= 2 && int.TryParse(args[1], out int i))
            {
                await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    if (WindowsGSM.IsServerExist(args[1]))
                    {
                        MainWindow.ServerStatus serverStatus = WindowsGSM.GetServerStatus(args[1]);
                        if (serverStatus == MainWindow.ServerStatus.Stopped)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) Update started - this may take some time.");
                            bool updated = await WindowsGSM.UpdateServerById(args[1], message.Author.Id.ToString(), message.Author.Username);
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) {(updated ? "Updated" : "Fail to Update")}.");
                        }
                        else if (serverStatus == MainWindow.ServerStatus.Updating)
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) already Updating.");
                        }
                        else
                        {
                            await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) currently in {serverStatus} state, not able to update.");
                        }
                    }
                    else
                    {
                        await message.Channel.SendMessageAsync($"Server (ID: {args[1]}) does not exists.");
                    }
                });
            }
            else
            {
                await message.Channel.SendMessageAsync($"Usage: {Configs.GetBotPrefix()}wgsm update `<SERVERID>`");
            }
        }

        private async Task Action_Stats(SocketMessage message)
        {
            var system = new SystemMetrics();
            await Task.Run(() => system.GetCPUStaticInfo());
            await Task.Run(() => system.GetRAMStaticInfo());
            await Task.Run(() => system.GetDiskStaticInfo());

            await message.Channel.SendMessageAsync(embed: (await GetMessageEmbed(system)).Build());
        }

        private async Task SendServerEmbed(SocketMessage message, Color color, string serverId, string serverStatus, string serverName)
        {
            var embed = new EmbedBuilder { Color = color };
            embed.AddField("ID", serverId, inline: true);
            embed.AddField("Status", serverStatus, inline: true);
            embed.AddField("Server Name", serverName, inline: true);

            await message.Channel.SendMessageAsync(embed: embed.Build());
        }

        private async Task SendHelpEmbed(SocketMessage message)
        {
            string prefix = Configs.GetBotPrefix();
            var embed = new EmbedBuilder
            {
                Title = "Available Commands",
                Description = "Send `" + prefix + "wgsm` for the button panel. These typed commands do the same work.",
                Color = Color.Teal
            };
            embed.AddField("Command", $"{prefix}wgsm check\n{prefix}wgsm list\n{prefix}wgsm start <server id>\n{prefix}wgsm stop <server id>\n{prefix}wgsm restart <server id>\n{prefix}wgsm update <server id>\n{prefix}wgsm send <server id> <command>\n{prefix}wgsm backup <server id>\n{prefix}wgsm stats", inline: true);
            embed.AddField("Usage", "Check which servers you can control\nPrint the server list\nStart a stopped server\nStop a running server. DayZ is asked to save first\nRestart a running server\nUpdate the game server files\nSend a console line. On DayZ this is BattlEye RCon and the reply comes back\nBack up a stopped server\nCPU, memory, and disk on this machine", inline: true);
            await message.Channel.SendMessageAsync(embed: embed.Build());

            var tools = new EmbedBuilder { Title = "Server tools", Color = Color.Teal };
            tools.AddField("Command", $"{prefix}wgsm status <server id>\n{prefix}wgsm players <server id>\n{prefix}wgsm mods <server id>\n{prefix}wgsm modcheck <server id>\n{prefix}wgsm modupdate <server id>\n{prefix}wgsm preflight <server id>\n{prefix}wgsm crash <server id>\n{prefix}wgsm bans <server id>\n{prefix}wgsm ban <server id> <steam64> <reason>\n{prefix}wgsm unban <server id> <steam64>\n{prefix}wgsm profiles <server id>\n{prefix}wgsm profile <server id> save|apply|delete <name>", inline: true);
            tools.AddField("Usage", "Query name, map, and player count\nOn DayZ, BattlEye numbers for kick and ban. On Nuclear Option, the player number or Steam ID. Otherwise names from the query port\nEnabled mods, in load order\nMods with a newer Steam version\nBack up, then update those mods. Server must be stopped\nDayZ or Nuclear Option start check\nNewest DayZ crash log, in one sentence\nDayZ ban.txt, or Nuclear Option ban_list.txt\nAdd a ban. DayZ applies it on the next connection. Nuclear Option applies it now when the server is up\nRemove a ban\nList mod load-order profiles\nSave, apply, or delete a load-order profile", inline: true);
            await message.Channel.SendMessageAsync(embed: tools.Build());

            var rcon = new EmbedBuilder { Title = "DayZ RCon", Color = Color.Teal };
            rcon.AddField("Command", $"{prefix}wgsm rcon <server id> <command>\n{prefix}wgsm kick <server id> <player#> [reason]\n{prefix}wgsm beban <server id> <player#> <minutes> [reason]\n{prefix}wgsm addban <server id> <guid or ip> <minutes> [reason]\n{prefix}wgsm bebans <server id>\n{prefix}wgsm beunban <server id> <ban#>\n{prefix}wgsm lock <server id>\n{prefix}wgsm unlock <server id>\n{prefix}wgsm sayto <server id> <-1 or player#> <message>", inline: true);
            rcon.AddField("Usage", "Any BattlEye command. The reply is posted back. #restart restarts the server, #kick kicks, and maxping 200 kicks anyone with a higher ping. Nuclear Option takes players, say, kick, ban, unban, reload-config, or a remote command name\nKick someone who is online. Nuclear Option also takes a Steam ID\nBan who is online. 0 minutes is permanent. Nuclear Option bans stay until they are removed\nBan a GUID or IP that is offline\nList BattlEye bans\nRemove a BattlEye ban by its number\nStop new players joining\nLet new players join\nMessage everyone, or one player. Nuclear Option chat goes to everyone", inline: true);
            await message.Channel.SendMessageAsync(embed: rcon.Build());
        }

        private static bool IsServerCommand(string verb)
        {
            switch (verb)
            {
                case "start":
                case "stop":
                case "restart":
                case "send":
                case "backup":
                case "update":
                case "status":
                case "players":
                case "mods":
                case "modcheck":
                case "modupdate":
                case "preflight":
                case "crash":
                case "bans":
                case "ban":
                case "unban":
                case "profiles":
                case "profile":
                case "rcon":
                case "kick":
                case "beban":
                case "addban":
                case "bebans":
                case "beunban":
                case "lock":
                case "unlock":
                case "sayto":
                    return true;
                default:
                    return false;
            }
        }

        private static string Usage(string prefix, string verb)
        {
            if (verb == "send")
            {
                return "Usage: " + prefix + "wgsm send <server id> <command>";
            }

            if (verb == "ban")
            {
                return "Usage: " + prefix + "wgsm ban <server id> <steam64> [reason]";
            }

            if (verb == "unban")
            {
                return "Usage: " + prefix + "wgsm unban <server id> <steam64>";
            }

            if (verb == "profile")
            {
                return "Usage: " + prefix + "wgsm profile <server id> save|apply|delete <name>";
            }

            if (verb == "rcon")
            {
                return "Usage: " + prefix + "wgsm rcon <server id> <command>";
            }

            if (verb == "kick")
            {
                return "Usage: " + prefix + "wgsm kick <server id> <player#> [reason]";
            }

            if (verb == "beban")
            {
                return "Usage: " + prefix + "wgsm beban <server id> <player#> <minutes> [reason]";
            }

            if (verb == "addban")
            {
                return "Usage: " + prefix + "wgsm addban <server id> <guid or ip> <minutes> [reason]";
            }

            if (verb == "beunban")
            {
                return "Usage: " + prefix + "wgsm beunban <server id> <ban#>";
            }

            if (verb == "sayto")
            {
                return "Usage: " + prefix + "wgsm sayto <server id> <-1 or player#> <message>";
            }

            return "Usage: " + prefix + "wgsm " + verb + " <server id>";
        }

        private string GetProgressBar(double progress)
        {
            // ▌ // ▋ // █ // Which one is the best?
            const int MAX_BLOCK = 23;
            string display = $" {(int)progress}% ";

            int startIndex = MAX_BLOCK / 2 - display.Length / 2;
            string progressBar = string.Concat(Enumerable.Repeat("█", (int)(progress / 100 * MAX_BLOCK))).PadRight(MAX_BLOCK).Remove(startIndex, display.Length).Insert(startIndex, display);

            return $"**`{progressBar}`**";
        }

        private string GetActivePlayersString(int activePlayers)
        {
            const int MAX_BLOCK = 23;
            string display = $" {activePlayers} ";

            int startIndex = MAX_BLOCK / 2 - display.Length / 2;
            string activePlayersString = string.Concat(Enumerable.Repeat(" ", MAX_BLOCK)).Remove(startIndex, display.Length).Insert(startIndex, display);

            return $"**`{activePlayersString}`**";
        }

        private async Task<(int, int, int)> GetGameServerDashBoardDetails()
        {
            if (Application.Current != null)
            {
                return await Application.Current.Dispatcher.Invoke(async () =>
                {
                    MainWindow WindowsGSM = (MainWindow)Application.Current.MainWindow;
                    return (WindowsGSM.GetServerCount(), WindowsGSM.GetStartedServerCount(), WindowsGSM.GetActivePlayers());
                });
            }

            return (0, 0, 0);
        }

        private async Task<EmbedBuilder> GetMessageEmbed(SystemMetrics system)
        {
            var embed = new EmbedBuilder
            {
                Title = ":small_orange_diamond: System Metrics",
                Description = $"Server name: {Environment.MachineName}",
                Color = Color.Blue
            };

            embed.AddField("CPU", GetProgressBar(await Task.Run(() => system.GetCPUUsage())), true);
            double ramUsage = await Task.Run(() => system.GetRAMUsage());
            embed.AddField("Memory: " + SystemMetrics.GetMemoryRatioString(ramUsage, system.RAMTotalSize), GetProgressBar(ramUsage), true);
            double diskUsage = await Task.Run(() => system.GetDiskUsage());
            embed.AddField("Disk: " + SystemMetrics.GetDiskRatioString(diskUsage, system.DiskTotalSize), GetProgressBar(diskUsage), true);

            (int serverCount, int startedCount, int activePlayers) = await GetGameServerDashBoardDetails();
            embed.AddField($"Servers: {serverCount}/{MainWindow.MAX_SERVER}", GetProgressBar(serverCount * 100 / MainWindow.MAX_SERVER), true);
            embed.AddField($"Online: {startedCount}/{serverCount}", GetProgressBar((serverCount == 0) ? 0 : startedCount * 100 / serverCount), true);
            embed.AddField("Active Players", GetActivePlayersString(activePlayers), true);

            embed.WithFooter(new EmbedFooterBuilder().WithIconUrl("https://github.com/WindowsGSM/WindowsGSM/raw/master/WindowsGSM/Images/WindowsGSM.png").WithText($"WindowsGSM {MainWindow.WGSM_VERSION} | System Metrics"));
            embed.WithCurrentTimestamp();

            return embed;
        }
    }
}
