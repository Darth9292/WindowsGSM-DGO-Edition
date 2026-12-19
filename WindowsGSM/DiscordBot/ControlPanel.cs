using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Discord;
using Discord.WebSocket;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.Functions.NuclearOption;
using WindowsGSM.Functions.Workshop;
using WindowsGSM.GameServer;
using WindowsGSM.GameServer.Query;

namespace WindowsGSM.DiscordBot
{
    class ControlPanel
    {
        private const int PageSize = 25;
        private readonly DiscordSocketClient _client;
        private readonly Dictionary<ulong, PanelState> _states = new Dictionary<ulong, PanelState>();
        private readonly SemaphoreSlim _paint = new SemaphoreSlim(1, 1);
        private IMessageChannel _dashboardChannel;
        private ulong _dashboardMessageId;
        private int _dashboardStarted;

        public ControlPanel(DiscordSocketClient client)
        {
            _client = client;
            _client.ButtonExecuted += OnButton;
            _client.SelectMenuExecuted += OnSelect;
            _client.ModalSubmitted += OnModal;
        }

        public void StartDashboard(CancellationToken token)
        {
            if (Interlocked.Exchange(ref _dashboardStarted, 1) == 1)
            {
                return;
            }

            Task.Run(async () =>
            {
                try
                {
                    await EnsureDashboard();
                    while (!token.IsCancellationRequested)
                    {
                        int seconds = Configs.GetDashboardRefreshRate();
                        if (seconds < 10)
                        {
                            seconds = 10;
                        }

                        await Task.Delay(TimeSpan.FromSeconds(seconds), token);
                        await RefreshDashboard();
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch
                {
                }
            });
        }

        public async Task Post(IMessageChannel channel, ulong userId)
        {
            var state = new PanelState { Kind = "home", FilterUser = userId };
            PanelView view = await Build(state, userId);
            IUserMessage message = await channel.SendMessageAsync(embed: view.Embed, components: view.Components);
            Remember(message.Id, state);
        }

        private async Task OnButton(SocketMessageComponent component)
        {
            if (component.Data.CustomId == null || !component.Data.CustomId.StartsWith("wgsm|"))
            {
                return;
            }

            try
            {
                await HandleButton(component);
            }
            catch (Exception ex)
            {
                await Fail(component, ex.Message);
            }
        }

        private async Task OnSelect(SocketMessageComponent component)
        {
            if (component.Data.CustomId == null || !component.Data.CustomId.StartsWith("wgsm|"))
            {
                return;
            }

            try
            {
                await HandleSelect(component);
            }
            catch (Exception ex)
            {
                await Fail(component, ex.Message);
            }
        }

        private async Task OnModal(SocketModal modal)
        {
            if (modal.Data.CustomId == null || !modal.Data.CustomId.StartsWith("wgsm|"))
            {
                return;
            }

            try
            {
                await HandleModal(modal);
            }
            catch (Exception ex)
            {
                if (!modal.HasResponded)
                {
                    await modal.RespondAsync(ex.Message, ephemeral: true);
                }
            }
        }

        private async Task HandleButton(SocketMessageComponent component)
        {
            ulong userId = component.User.Id;
            if (!IsAdmin(userId))
            {
                await component.RespondAsync("You don't have permission to use this panel.", ephemeral: true);
                return;
            }

            string[] parts = Split(component.Data.CustomId);
            string verb = At(parts, 1);
            if (verb == "stats")
            {
                await component.DeferAsync(true);
                await component.FollowupAsync(embed: await StatsEmbed(), ephemeral: true);
                return;
            }

            if (verb == "cmds")
            {
                await component.RespondAsync("Typed commands still work. Send `" + Configs.GetBotPrefix() + "wgsm commands` for the full list. This panel runs the same actions.", ephemeral: true);
                return;
            }

            string serverId = ServerIdOf(parts);
            if (serverId.Length > 0 && !CanUse(userId, serverId))
            {
                await component.RespondAsync("You don't have permission on server " + serverId + ".", ephemeral: true);
                return;
            }

            if (verb == "form")
            {
                await component.RespondWithModalAsync(BuildModal(parts));
                return;
            }

            await component.DeferAsync();
            PanelState state = StateFor(component.Message.Id, userId);
            string note = null;
            if (verb == "home")
            {
                state.Kind = "home";
                state.Page = ParseInt(At(parts, 2));
                state.ServerId = null;
                state.Selection = null;
                state.Note = null;
            }
            else if (verb == "srv")
            {
                state.Kind = "server";
                state.ServerId = At(parts, 2);
                state.Selection = null;
                state.Note = null;
            }
            else if (verb == "view")
            {
                state.Kind = At(parts, 2);
                state.ServerId = At(parts, 3);
                state.Page = ParseInt(At(parts, 4));
                state.Selection = At(parts, 5);
                state.Note = null;
            }
            else if (verb == "ask")
            {
                state.Kind = "confirm";
                state.ServerId = At(parts, 3);
                state.Selection = At(parts, 2) + "|" + At(parts, 4);
            }
            else if (verb == "act" || verb == "yes")
            {
                note = await RunAction(verb == "yes" ? At(parts, 2) : At(parts, 2), At(parts, 3), At(parts, 4), component.User, state);
            }

            if (!string.IsNullOrWhiteSpace(note))
            {
                state.Note = note;
            }

            await Show(component, state, userId);
        }

        private async Task HandleSelect(SocketMessageComponent component)
        {
            ulong userId = component.User.Id;
            if (!IsAdmin(userId))
            {
                await component.RespondAsync("You don't have permission to use this panel.", ephemeral: true);
                return;
            }

            string selected = component.Data.Values == null ? string.Empty : component.Data.Values.FirstOrDefault() ?? string.Empty;
            string[] parts = Split(component.Data.CustomId);
            string kind = At(parts, 2);
            string serverId = At(parts, 3);
            if (kind != "srv" && !CanUse(userId, serverId))
            {
                await component.RespondAsync("You don't have permission on server " + serverId + ".", ephemeral: true);
                return;
            }

            if (kind == "srv" && !CanUse(userId, selected))
            {
                await component.RespondAsync("You don't have permission on server " + selected + ".", ephemeral: true);
                return;
            }

            await component.DeferAsync();
            PanelState state = StateFor(component.Message.Id, userId);
            if (kind == "srv")
            {
                state.Kind = "server";
                state.ServerId = selected;
                state.Selection = null;
                state.Page = 0;
            }
            else
            {
                state.Kind = kind == "ply" ? "players" : kind == "prf" ? "profiles" : kind == "ban" ? "bans" : "bebans";
                state.ServerId = serverId;
                state.Selection = selected;
                state.Page = ParseInt(At(parts, 4));
            }

            await Show(component, state, userId);
        }

        private async Task HandleModal(SocketModal modal)
        {
            ulong userId = modal.User.Id;
            if (!IsAdmin(userId))
            {
                await modal.RespondAsync("You don't have permission to use this panel.", ephemeral: true);
                return;
            }

            string[] parts = Split(modal.Data.CustomId);
            string serverId = At(parts, 3);
            if (!CanUse(userId, serverId))
            {
                await modal.RespondAsync("You don't have permission on server " + serverId + ".", ephemeral: true);
                return;
            }

            await modal.DeferAsync();
            string form = At(parts, 2);
            string extra = At(parts, 4);
            string a = ModalValue(modal, "a");
            string b = ModalValue(modal, "b");
            string c = ModalValue(modal, "c");
            string note;
            PanelState state = StateFor(modal.Message == null ? 0 : modal.Message.Id, userId);
            state.ServerId = serverId;
            if (form == "kick")
            {
                note = await RconLine(serverId, modal.User, "kick " + extra + (a.Length == 0 ? string.Empty : " " + a));
                state.Kind = "players";
                state.Selection = extra;
            }
            else if (form == "ban")
            {
                ServerSnapshot banServer = null;
                await OnUi(window =>
                {
                    banServer = window.GetServerSnapshot(serverId);
                    return Task.FromResult(0);
                });
                if (banServer != null && banServer.Game == NUCLEAROPTION.FullName)
                {
                    note = await RconLine(serverId, modal.User, b.Length == 0 ? "ban " + extra : "ban " + extra + " " + b);
                }
                else
                {
                    int minutes;
                    if (!int.TryParse(a.Trim(), out minutes) || minutes < 0 || minutes > 525600)
                    {
                        note = "Minutes has to be a number from 0 to 525600. 0 stays until you remove it.";
                    }
                    else
                    {
                        note = await RconLine(serverId, modal.User, "ban " + extra + " " + minutes.ToString(CultureInfo.InvariantCulture) + (b.Length == 0 ? string.Empty : " " + b));
                    }
                }

                state.Kind = "players";
                state.Selection = extra;
            }
            else if (form == "tell")
            {
                if (a.Trim().Length == 0)
                {
                    note = "Type a message.";
                }
                else
                {
                    ServerSnapshot tellServer = null;
                    await OnUi(window =>
                    {
                        tellServer = window.GetServerSnapshot(serverId);
                        return Task.FromResult(0);
                    });
                    note = tellServer != null && tellServer.Game == NUCLEAROPTION.FullName
                        ? await RconLine(serverId, modal.User, "say " + a.Trim())
                        : await RconLine(serverId, modal.User, "say " + extra + " " + a.Trim());
                }
                state.Kind = extra == "-1" ? "rcon" : "players";
                state.Selection = extra == "-1" ? null : extra;
            }
            else if (form == "cmd")
            {
                note = await RconLine(serverId, modal.User, a);
                state.Kind = "rcon";
            }
            else if (form == "ping")
            {
                note = await RconLine(serverId, modal.User, "maxping " + a.Trim());
                state.Kind = "rcon";
            }
            else if (form == "txt")
            {
                note = await OnUi(async window =>
                {
                    ServerSnapshot snap = window.GetServerSnapshot(serverId);
                    if (snap != null && snap.Game == NUCLEAROPTION.FullName)
                    {
                        Log(window, modal.User, "ban_list", serverId);
                        string id = a.Trim();
                        if (id.Length == 0)
                        {
                            return "Type a Steam ID.";
                        }

                        if (snap.Started)
                        {
                            RconCommandResult result = await NuclearOptionCommands.CommandAsync(serverId, b.Trim().Length == 0 ? "ban " + id : "ban " + id + " " + b.Trim());
                            return result.Text;
                        }

                        string path = NuclearOptionConfig.BanFile(serverId);
                        string current = NuclearOptionConfig.ReadIdFile(path);
                        string line = b.Trim().Length == 0 ? id : id + " // " + b.Trim();
                        if (current.IndexOf(id, StringComparison.Ordinal) < 0)
                        {
                            NuclearOptionConfig.WriteIdFile(path, current + line + Environment.NewLine);
                        }

                        return "Banned " + id + " in ban_list.txt. It applies the next time the server starts.";
                    }

                    Log(window, modal.User, "ban.txt", serverId);
                    string error = DayZBanList.Add(serverId, a.Trim(), b.Trim());
                    return error ?? ("Banned " + a.Trim() + " in ban.txt. It applies the next time they connect.");
                });
                state.Kind = "bans";
            }
            else if (form == "guid")
            {
                int minutes;
                if (!int.TryParse(b.Trim(), out minutes) || minutes < 0 || minutes > 525600)
                {
                    note = "Minutes has to be a number from 0 to 525600. 0 is permanent.";
                }
                else
                {
                    note = await RconLine(serverId, modal.User, "addBan " + a.Trim() + " " + minutes.ToString(CultureInfo.InvariantCulture) + (c.Length == 0 ? string.Empty : " " + c));
                }

                state.Kind = "bebans";
            }
            else if (form == "save")
            {
                note = await SaveProfile(serverId, a, modal.User);
                state.Kind = "profiles";
            }
            else
            {
                note = "That form is not set up.";
                state.Kind = "server";
            }

            state.Note = note;
            if (modal.Message == null)
            {
                await modal.FollowupAsync(state.Note ?? "Done.", ephemeral: true);
                return;
            }

            await Show(modal, state, userId);
        }

        private async Task<string> RunAction(string action, string serverId, string extra, SocketUser user, PanelState state)
        {
            if (action == "start")
            {
                state.Kind = "server";
                state.ServerId = serverId;
                return await OnUi(async window =>
                {
                    if (!window.IsServerExist(serverId))
                    {
                        return "That server is gone.";
                    }

                    MainWindow.ServerStatus status = window.GetServerStatus(serverId);
                    if (status != MainWindow.ServerStatus.Stopped)
                    {
                        return window.GetServerName(serverId) + " is " + status + ".";
                    }

                    Log(window, user, "start", serverId);
                    bool ok = await window.StartServerById(serverId, user.Id.ToString(), user.Username);
                    return ok ? "Started." : "The start did not finish.";
                });
            }

            if (action == "stop" || action == "restart")
            {
                state.Kind = "server";
                state.ServerId = serverId;
                return await OnUi(async window =>
                {
                    if (!window.IsServerExist(serverId))
                    {
                        return "That server is gone.";
                    }

                    MainWindow.ServerStatus status = window.GetServerStatus(serverId);
                    if (status != MainWindow.ServerStatus.Started)
                    {
                        return window.GetServerName(serverId) + " is " + status + ".";
                    }

                    Log(window, user, action, serverId);
                    bool ok = action == "stop"
                        ? await window.StopServerById(serverId, user.Id.ToString(), user.Username)
                        : await window.RestartServerById(serverId, user.Id.ToString(), user.Username);
                    if (!ok)
                    {
                        return "That did not finish.";
                    }

                    if (action != "stop")
                    {
                        return "Restarted.";
                    }

                    ServerSnapshot stopped = window.GetServerSnapshot(serverId);
                    if (stopped != null && stopped.Game == DAYZ.FullName)
                    {
                        return "Stopped. DayZ was asked to save first.";
                    }

                    if (stopped != null && ClassicServer.IsClassic(stopped.Game))
                    {
                        return "Stopped. The server was asked to shut down first.";
                    }

                    return "Stopped.";
                });
            }

            if (action == "backup")
            {
                state.Kind = "server";
                state.ServerId = serverId;
                return await OnUi(async window =>
                {
                    Log(window, user, "backup", serverId);
                    bool ok = await window.BackupServerById(serverId, user.Id.ToString(), user.Username);
                    return ok ? "Backup finished." : "The backup did not finish. The server has to be stopped.";
                });
            }

            if (action == "update")
            {
                state.Kind = "server";
                state.ServerId = serverId;
                return await OnUi(async window =>
                {
                    ServerSnapshot snap = window.GetServerSnapshot(serverId);
                    if (snap == null)
                    {
                        return "That server is gone.";
                    }

                    if (!snap.Stopped)
                    {
                        return snap.Name + " is " + snap.Status + ". Stop it before a Steam update.";
                    }

                    Log(window, user, "update", serverId);
                    bool ok = await window.UpdateServerById(serverId, user.Id.ToString(), user.Username);
                    return ok ? "Steam update finished." : "The Steam update did not finish.";
                });
            }

            if (action == "shutdown")
            {
                state.Kind = "server";
                state.ServerId = serverId;
                return await OnUi(async window =>
                {
                    Log(window, user, "shutdown", serverId);
                    ServerSnapshot snap = window.GetServerSnapshot(serverId);
                    await window.StopFromTools(serverId);
                    return snap != null && snap.Game == NUCLEAROPTION.FullName
                        ? "Stopping the server. Nuclear Option has no remote shutdown."
                        : "Shutting down so characters can save.";
                });
            }

            if (action == "status" || action == "preflight" || action == "crash" || action == "modcheck")
            {
                state.Kind = action == "modcheck" ? "mods" : "server";
                state.ServerId = serverId;
                return await Describe(action, serverId);
            }

            if (action == "modupdate")
            {
                state.Kind = "mods";
                state.ServerId = serverId;
                return await UpdateMods(serverId, user);
            }

            if (action == "lock" || action == "unlock")
            {
                state.Kind = "rcon";
                state.ServerId = serverId;
                return await RconLine(serverId, user, action == "lock" ? "#lock" : "#unlock");
            }

            if (action == "unban")
            {
                state.Kind = "bans";
                state.ServerId = serverId;
                state.Selection = null;
                return await OnUi(async window =>
                {
                    Log(window, user, "unban", serverId);
                    ServerSnapshot snap = window.GetServerSnapshot(serverId);
                    if (snap != null && snap.Game == NUCLEAROPTION.FullName)
                    {
                        if (snap.Started)
                        {
                            RconCommandResult result = await NuclearOptionCommands.CommandAsync(serverId, "unban " + extra);
                            return result.Text;
                        }

                        string path = NuclearOptionConfig.BanFile(serverId);
                        var kept = new StringBuilder();
                        bool found = false;
                        foreach (string raw in NuclearOptionConfig.ReadIdFile(path).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string line = raw.Trim();
                            string id = line.Split(new[] { ' ' }, 2)[0];
                            if (id == extra)
                            {
                                found = true;
                                continue;
                            }

                            kept.AppendLine(line);
                        }

                        if (!found)
                        {
                            return "No ban for " + extra + ".";
                        }

                        NuclearOptionConfig.WriteIdFile(path, kept.ToString());
                        return "Removed " + extra + " from ban_list.txt.";
                    }

                    bool removed = DayZBanList.Remove(serverId, extra);
                    return removed ? "Removed " + extra + " from ban.txt." : "No ban for " + extra + ".";
                });
            }

            if (action == "beunban")
            {
                state.Kind = "bebans";
                state.ServerId = serverId;
                state.Selection = null;
                return await RconLine(serverId, user, "removeBan " + extra);
            }

            if (action == "apply" || action == "delprof")
            {
                state.Kind = "profiles";
                state.ServerId = serverId;
                state.Selection = null;
                return action == "apply" ? await ApplyProfile(serverId, extra, user) : await DeleteProfile(serverId, extra, user);
            }

            state.Kind = "server";
            state.ServerId = serverId;
            return null;
        }

        private async Task Show(SocketInteraction interaction, PanelState state, ulong userId)
        {
            PanelView view = await Build(state, userId);
            if (interaction is SocketMessageComponent component && component.Message != null)
            {
                Remember(component.Message.Id, state);
            }
            else if (interaction is SocketModal modal && modal.Message != null)
            {
                Remember(modal.Message.Id, state);
            }

            await interaction.ModifyOriginalResponseAsync(properties =>
            {
                properties.Embeds = new Embed[] { view.Embed };
                properties.Components = view.Components;
                properties.Content = string.Empty;
            });
        }

        private async Task EnsureDashboard()
        {
            ulong channelId;
            if (!ulong.TryParse(Configs.GetDashboardChannel(), NumberStyles.Integer, CultureInfo.InvariantCulture, out channelId) || channelId == 0)
            {
                return;
            }

            IMessageChannel channel = _client.GetChannel(channelId) as IMessageChannel;
            if (channel == null)
            {
                channel = await _client.Rest.GetChannelAsync(channelId) as IMessageChannel;
            }

            if (channel == null)
            {
                return;
            }

            var state = new PanelState { Kind = "home" };
            ulong existingId;
            ulong.TryParse(Configs.GetPanelMessageId(), NumberStyles.Integer, CultureInfo.InvariantCulture, out existingId);
            if (existingId != 0)
            {
                IUserMessage existing = await channel.GetMessageAsync(existingId) as IUserMessage;
                if (existing != null && _client.CurrentUser != null && existing.Author.Id == _client.CurrentUser.Id)
                {
                    _dashboardChannel = channel;
                    _dashboardMessageId = existing.Id;
                    Remember(existing.Id, state);
                    await PaintMessage(existing, state, 0);
                    return;
                }
            }

            PanelView view = await Build(state, 0);
            IUserMessage created = await channel.SendMessageAsync(embed: view.Embed, components: view.Components);
            _dashboardChannel = channel;
            _dashboardMessageId = created.Id;
            Remember(created.Id, state);
            Configs.SetPanelMessageId(created.Id.ToString(CultureInfo.InvariantCulture));
        }

        private async Task RefreshDashboard()
        {
            if (_dashboardChannel == null || _dashboardMessageId == 0)
            {
                return;
            }

            PanelState state;
            lock (_states)
            {
                if (!_states.TryGetValue(_dashboardMessageId, out state) || state.Kind != "home")
                {
                    return;
                }
            }

            IUserMessage message = await _dashboardChannel.GetMessageAsync(_dashboardMessageId) as IUserMessage;
            if (message == null)
            {
                return;
            }

            await PaintMessage(message, state, 0);
        }

        private async Task PaintMessage(IUserMessage message, PanelState state, ulong userId)
        {
            PanelView view = await Build(state, userId);
            await _paint.WaitAsync();
            try
            {
                await message.ModifyAsync(properties =>
                {
                    properties.Embeds = new Embed[] { view.Embed };
                    properties.Components = view.Components;
                    properties.Content = string.Empty;
                });
            }
            finally
            {
                _paint.Release();
            }
        }

        private async Task<PanelView> Build(PanelState state, ulong actingUser)
        {
            ulong filter = state.FilterUser != 0 ? state.FilterUser : actingUser;
            if (state.Kind == "home")
            {
                return await HomeView(state, filter);
            }

            if (state.Kind == "confirm")
            {
                return ConfirmView(state);
            }

            ServerSnapshot snap = await OnUi(window => Task.FromResult(window.GetServerSnapshot(state.ServerId)));
            if (snap == null)
            {
                state.Kind = "home";
                state.Note = "That server is gone.";
                return await HomeView(state, filter);
            }

            if (state.Kind == "players")
            {
                return await PlayersView(state, snap);
            }

            if (state.Kind == "rcon")
            {
                return RconView(state, snap);
            }

            if (state.Kind == "mods")
            {
                return ModsView(state, snap);
            }

            if (state.Kind == "profiles")
            {
                return ProfilesView(state, snap);
            }

            if (state.Kind == "bans")
            {
                return BansView(state, snap);
            }

            if (state.Kind == "bebans")
            {
                return await BeBansView(state, snap);
            }

            return ServerView(state, snap);
        }

        private async Task<PanelView> HomeView(PanelState state, ulong filterUser)
        {
            List<ServerLine> servers = await ServerLines(filterUser);
            int pages = Math.Max(1, (servers.Count + PageSize - 1) / PageSize);
            if (state.Page < 0)
            {
                state.Page = 0;
            }

            if (state.Page >= pages)
            {
                state.Page = pages - 1;
            }

            var shown = servers.Skip(state.Page * PageSize).Take(PageSize).ToList();
            var body = new StringBuilder();
            if (servers.Count == 0)
            {
                body.Append("No servers you can control are set up yet.");
            }
            else
            {
                foreach (ServerLine line in shown)
                {
                    body.Append('`').Append(line.Id).Append("` ").Append(line.Status).Append("  ").Append(line.Name).Append('\n');
                }
            }

            var embed = Box("WindowsGSM", body.ToString().TrimEnd(), state.Note);
            embed.WithFooter("Pick a server. The buttons cover start, stop, mods, players, and DayZ RCon. Typed commands still work.", null);
            var components = new ComponentBuilder();
            int buttonRow = 0;
            if (shown.Count > 0)
            {
                var menu = new SelectMenuBuilder()
                    .WithCustomId(Id("wgsm", "sel", "srv", state.Page.ToString(CultureInfo.InvariantCulture)))
                    .WithPlaceholder("Open a server")
                    .WithMinValues(1)
                    .WithMaxValues(1);
                foreach (ServerLine line in shown)
                {
                    menu.AddOption(Clip(line.Id + " · " + line.Name, 100), line.Id, MenuNote(line.Status));
                }

                components.WithSelectMenu(menu, 0);
                buttonRow = 1;
            }

            components.WithButton(Button("Refresh", Id("wgsm", "home", state.Page.ToString(CultureInfo.InvariantCulture)), ButtonStyle.Secondary, false), buttonRow);
            components.WithButton(Button("Machine", Id("wgsm", "stats"), ButtonStyle.Secondary, false), buttonRow);
            components.WithButton(Button("Commands", Id("wgsm", "cmds"), ButtonStyle.Secondary, false), buttonRow);
            if (pages > 1)
            {
                components.WithButton(Button("Previous", Id("wgsm", "home", Math.Max(0, state.Page - 1).ToString(CultureInfo.InvariantCulture)), ButtonStyle.Secondary, state.Page == 0), buttonRow);
                components.WithButton(Button("Next", Id("wgsm", "home", Math.Min(pages - 1, state.Page + 1).ToString(CultureInfo.InvariantCulture)), ButtonStyle.Secondary, state.Page >= pages - 1), buttonRow);
            }

            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView ServerView(PanelState state, ServerSnapshot snap)
        {
            bool dayz = snap.Game == DAYZ.FullName;
            bool nuclear = snap.Game == NUCLEAROPTION.FullName;
            bool rconGame = dayz || ClassicServer.IsClassic(snap.Game) || nuclear;
            bool workshop = WorkshopCatalog.TryGet(snap.Game, out _);
            var body = new StringBuilder();
            body.Append(snap.Name).Append(" is ").Append(snap.Status).Append(".\n");
            body.Append(snap.Game).Append('\n');
            body.Append("Game port ").Append(snap.Port).Append(", query port ").Append(snap.QueryPort).Append('.');
            var embed = Box(snap.Name, body.ToString(), state.Note);
            var components = new ComponentBuilder();
            components.WithButton(Button("Start", Id("wgsm", "act", "start", snap.Id), ButtonStyle.Success, !snap.Stopped), 0);
            components.WithButton(Button("Stop", Id("wgsm", "ask", "stop", snap.Id), ButtonStyle.Danger, !snap.Started), 0);
            components.WithButton(Button("Restart", Id("wgsm", "ask", "restart", snap.Id), ButtonStyle.Primary, !snap.Started), 0);
            components.WithButton(Button("Backup", Id("wgsm", "act", "backup", snap.Id), ButtonStyle.Secondary, !snap.Stopped), 0);
            components.WithButton(Button("Steam update", Id("wgsm", "ask", "update", snap.Id), ButtonStyle.Secondary, !snap.Stopped), 0);
            components.WithButton(Button("Status", Id("wgsm", "act", "status", snap.Id), ButtonStyle.Primary, false), 1);
            components.WithButton(Button("Players", Id("wgsm", "view", "players", snap.Id, "0"), ButtonStyle.Primary, !snap.Started), 1);
            components.WithButton(Button("Mods", Id("wgsm", "view", "mods", snap.Id, "0"), ButtonStyle.Primary, !workshop), 1);
            components.WithButton(Button("Check mods", Id("wgsm", "act", "modcheck", snap.Id), ButtonStyle.Secondary, !workshop), 1);
            components.WithButton(Button("Update mods", Id("wgsm", "ask", "modupdate", snap.Id), ButtonStyle.Secondary, !workshop || !snap.Stopped), 1);
            components.WithButton(Button("Start check", Id("wgsm", "act", "preflight", snap.Id), ButtonStyle.Secondary, !dayz && !nuclear), 2);
            components.WithButton(Button("Last crash", Id("wgsm", "act", "crash", snap.Id), ButtonStyle.Secondary, !dayz), 2);
            components.WithButton(Button("Ban.txt", Id("wgsm", "view", "bans", snap.Id, "0"), ButtonStyle.Secondary, !dayz && !nuclear), 2);
            components.WithButton(Button("Profiles", Id("wgsm", "view", "profiles", snap.Id, "0"), ButtonStyle.Secondary, !workshop), 2);
            components.WithButton(Button("RCon", Id("wgsm", "view", "rcon", snap.Id, "0"), ButtonStyle.Danger, !rconGame), 2);
            components.WithButton(Button("Refresh", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), 3);
            components.WithButton(Button("All servers", Id("wgsm", "home", "0"), ButtonStyle.Secondary, false), 3);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private async Task<PanelView> PlayersView(PanelState state, ServerSnapshot snap)
        {
            List<PlayerPick> players = await LoadPlayers(snap);
            int pages = Math.Max(1, (players.Count + PageSize - 1) / PageSize);
            if (state.Page < 0 || state.Page >= pages)
            {
                state.Page = 0;
            }

            var page = players.Skip(state.Page * PageSize).Take(PageSize).ToList();
            var body = new StringBuilder();
            if (!snap.Started)
            {
                body.Append(snap.Name).Append(" is ").Append(snap.Status).Append('.');
            }
            else if (players.Count == 0)
            {
                body.Append("No players.");
            }
            else
            {
                foreach (PlayerPick player in page)
                {
                    body.Append(player.Line).Append('\n');
                }
            }

            bool classic = ClassicServer.IsClassic(snap.Game);
            bool nuclear = snap.Game == NUCLEAROPTION.FullName;
            bool rcon = classic || nuclear ? snap.Started : snap.Game == DAYZ.FullName && DayZChatRelay.IsLoggedIn(snap.Id);
            if (snap.Started && snap.Game == DAYZ.FullName && !rcon)
            {
                body.Append("\n\nKick and ban use the BattlEye numbers. RCon is not connected yet.");
            }

            var embed = Box(snap.Name + " players", body.ToString().TrimEnd(), state.Note);
            var components = new ComponentBuilder();
            int row = 0;
            if (page.Count > 0 && page[0].Slot != null)
            {
                var menu = new SelectMenuBuilder()
                    .WithCustomId(Id("wgsm", "sel", "ply", snap.Id, state.Page.ToString(CultureInfo.InvariantCulture)))
                    .WithPlaceholder("Select a player")
                    .WithMinValues(1)
                    .WithMaxValues(1);
                foreach (PlayerPick player in page)
                {
                    menu.AddOption(Clip(player.Label, 100), player.Slot, null, null, player.Slot == state.Selection);
                }

                components.WithSelectMenu(menu, row);
                row++;
            }

            bool picked = !string.IsNullOrEmpty(state.Selection);
            components.WithButton(Button("Kick", Id("wgsm", "form", "kick", snap.Id, state.Selection ?? "0"), ButtonStyle.Danger, !picked), row);
            components.WithButton(Button("Ban", Id("wgsm", "form", "ban", snap.Id, state.Selection ?? "0"), ButtonStyle.Danger, !picked), row);
            components.WithButton(Button("Tell", Id("wgsm", "form", "tell", snap.Id, state.Selection ?? "0"), ButtonStyle.Primary, !picked), row);
            components.WithButton(Button("Say to all", Id("wgsm", "form", "tell", snap.Id, "-1"), ButtonStyle.Primary, !rcon), row);
            row++;
            components.WithButton(Button("Refresh", Id("wgsm", "view", "players", snap.Id, state.Page.ToString(CultureInfo.InvariantCulture), state.Selection), ButtonStyle.Secondary, false), row);
            components.WithButton(Button("Back", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), row);
            if (pages > 1)
            {
                components.WithButton(Button("Previous", Id("wgsm", "view", "players", snap.Id, Math.Max(0, state.Page - 1).ToString(CultureInfo.InvariantCulture)), ButtonStyle.Secondary, state.Page == 0), row);
                components.WithButton(Button("Next", Id("wgsm", "view", "players", snap.Id, Math.Min(pages - 1, state.Page + 1).ToString(CultureInfo.InvariantCulture)), ButtonStyle.Secondary, state.Page >= pages - 1), row);
            }

            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView RconView(PanelState state, ServerSnapshot snap)
        {
            bool classic = ClassicServer.IsClassic(snap.Game);
            bool nuclear = snap.Game == NUCLEAROPTION.FullName;
            string body = nuclear
                ? (snap.Started
                    ? "Remote commands use TCP on the game port plus 2. Kick and ban use the player number or the Steam ID. Chat goes to everyone. Stop ends the process."
                    : snap.Name + " is " + snap.Status + ".")
                : classic
                ? (snap.Started
                    ? "RCon uses the game port. Player numbers change when someone reconnects, so refresh the player list before a kick or a ban."
                    : snap.Name + " is " + snap.Status + ".")
                : DayZChatRelay.IsLoggedIn(snap.Id)
                    ? "RCon is connected. Player numbers change when someone reconnects, so refresh the player list before a kick or a ban."
                    : snap.Started
                        ? "RCon is not connected yet. Start the server from WindowsGSM and give BattlEye a moment."
                        : snap.Name + " is " + snap.Status + ".";
            var embed = Box(snap.Name + " RCon", body, state.Note);
            bool ready = snap.Started && (snap.Game == DAYZ.FullName || classic || nuclear);
            var components = new ComponentBuilder();
            components.WithButton(Button("Lock", Id("wgsm", "act", "lock", snap.Id), ButtonStyle.Secondary, !ready || nuclear), 0);
            components.WithButton(Button("Unlock", Id("wgsm", "act", "unlock", snap.Id), ButtonStyle.Secondary, !ready || nuclear), 0);
            components.WithButton(Button("Shutdown", Id("wgsm", "ask", "shutdown", snap.Id), ButtonStyle.Danger, !ready), 0);
            components.WithButton(Button("Say", Id("wgsm", "form", "tell", snap.Id, "-1"), ButtonStyle.Primary, !ready), 0);
            components.WithButton(Button("Command", Id("wgsm", "form", "cmd", snap.Id), ButtonStyle.Primary, !ready), 0);
            components.WithButton(Button("Max ping", Id("wgsm", "form", "ping", snap.Id), ButtonStyle.Secondary, !ready || classic || nuclear), 1);
            components.WithButton(Button("Players", Id("wgsm", "view", "players", snap.Id, "0"), ButtonStyle.Primary, !snap.Started), 1);
            components.WithButton(Button("BattlEye bans", Id("wgsm", "view", "bebans", snap.Id, "0"), ButtonStyle.Secondary, !ready), 1);
            components.WithButton(Button("Refresh", Id("wgsm", "view", "rcon", snap.Id, "0"), ButtonStyle.Secondary, false), 1);
            components.WithButton(Button("Back", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), 1);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView ModsView(PanelState state, ServerSnapshot snap)
        {
            WorkshopGame game;
            var body = new StringBuilder();
            if (!WorkshopCatalog.TryGet(snap.Game, out game))
            {
                body.Append("Steam Workshop is not set up for ").Append(snap.Game).Append('.');
            }
            else
            {
                List<InstalledWorkshopMod> mods = new WorkshopModStore().Load(snap.Id, game);
                int count = 0;
                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (!mod.Active)
                    {
                        continue;
                    }

                    count++;
                    body.Append(count).Append(". ").Append(string.IsNullOrWhiteSpace(mod.Title) ? mod.FolderName : mod.Title).Append('\n');
                }

                if (count == 0)
                {
                    body.Append("No mods are enabled.");
                }
            }

            var embed = Box(snap.Name + " mods", body.ToString().TrimEnd(), state.Note);
            bool workshop = WorkshopCatalog.TryGet(snap.Game, out _);
            var components = new ComponentBuilder();
            components.WithButton(Button("Refresh", Id("wgsm", "view", "mods", snap.Id, "0"), ButtonStyle.Secondary, false), 0);
            components.WithButton(Button("Check updates", Id("wgsm", "act", "modcheck", snap.Id), ButtonStyle.Primary, !workshop), 0);
            components.WithButton(Button("Update outdated", Id("wgsm", "ask", "modupdate", snap.Id), ButtonStyle.Danger, !workshop || !snap.Stopped), 0);
            components.WithButton(Button("Profiles", Id("wgsm", "view", "profiles", snap.Id, "0"), ButtonStyle.Secondary, !workshop), 0);
            components.WithButton(Button("Back", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), 0);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView ProfilesView(PanelState state, ServerSnapshot snap)
        {
            List<string> names = WorkshopCatalog.TryGet(snap.Game, out _) ? ModProfiles.Names(snap.Id) : new List<string>();
            var body = new StringBuilder();
            if (names.Count == 0)
            {
                body.Append("No profiles saved. Save stores who is enabled and the load order.");
            }
            else
            {
                for (int i = 0; i < names.Count && i < PageSize; i++)
                {
                    body.Append(i + 1).Append(". ").Append(names[i]).Append('\n');
                }
            }

            var embed = Box(snap.Name + " profiles", body.ToString().TrimEnd(), state.Note);
            var components = new ComponentBuilder();
            int row = 0;
            if (names.Count > 0)
            {
                var menu = new SelectMenuBuilder()
                    .WithCustomId(Id("wgsm", "sel", "prf", snap.Id))
                    .WithPlaceholder("Select a profile")
                    .WithMinValues(1)
                    .WithMaxValues(1);
                int limit = Math.Min(names.Count, PageSize);
                for (int i = 0; i < limit; i++)
                {
                    string index = i.ToString(CultureInfo.InvariantCulture);
                    menu.AddOption(Clip(names[i], 100), index, null, null, index == state.Selection);
                }

                components.WithSelectMenu(menu, row);
                row++;
            }

            bool picked = !string.IsNullOrEmpty(state.Selection);
            components.WithButton(Button("Apply", Id("wgsm", "act", "apply", snap.Id, state.Selection ?? "0"), ButtonStyle.Success, !picked), row);
            components.WithButton(Button("Delete", Id("wgsm", "ask", "delprof", snap.Id, state.Selection ?? "0"), ButtonStyle.Danger, !picked), row);
            components.WithButton(Button("Save current", Id("wgsm", "form", "save", snap.Id), ButtonStyle.Primary, false), row);
            components.WithButton(Button("Back", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), row);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView BansView(PanelState state, ServerSnapshot snap)
        {
            List<DayZBan> bans = snap.Game == DAYZ.FullName ? DayZBanList.Load(snap.Id) : new List<DayZBan>();
            if (snap.Game == NUCLEAROPTION.FullName)
            {
                foreach (string raw in NuclearOptionConfig.ReadIdFile(NuclearOptionConfig.BanFile(snap.Id)).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string line = raw.Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }

                    string[] parts = line.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                    bans.Add(new DayZBan
                    {
                        SteamId = parts[0],
                        Reason = parts.Length > 1 ? parts[1].TrimStart('/', ' ') : string.Empty
                    });
                }
            }

            var body = new StringBuilder();
            if (snap.Game != DAYZ.FullName && snap.Game != NUCLEAROPTION.FullName)
            {
                body.Append("ban.txt here is the DayZ ban list.");
            }
            else if (bans.Count == 0)
            {
                body.Append(snap.Game == NUCLEAROPTION.FullName
                    ? "No bans in ban_list.txt."
                    : "No bans in ban.txt. These apply the next time that player connects. A live ban is on RCon.");
            }
            else
            {
                int limit = Math.Min(bans.Count, 40);
                for (int i = 0; i < limit; i++)
                {
                    body.Append(bans[i].SteamId);
                    if (!string.IsNullOrWhiteSpace(bans[i].Reason))
                    {
                        body.Append(" — ").Append(bans[i].Reason);
                    }

                    body.Append('\n');
                }

                if (bans.Count > limit)
                {
                    body.Append("And ").Append(bans.Count - limit).Append(" more.");
                }
            }

            var embed = Box(snap.Name + " ban.txt", body.ToString().TrimEnd(), state.Note);
            var components = new ComponentBuilder();
            int row = 0;
            var choices = bans.Take(PageSize).Where(ban => !string.IsNullOrWhiteSpace(ban.SteamId)).ToList();
            if (choices.Count > 0)
            {
                var menu = new SelectMenuBuilder()
                    .WithCustomId(Id("wgsm", "sel", "ban", snap.Id))
                    .WithPlaceholder("Select a Steam64 to remove")
                    .WithMinValues(1)
                    .WithMaxValues(1);
                var seenBans = new HashSet<string>();
                foreach (DayZBan ban in choices)
                {
                    if (!seenBans.Add(ban.SteamId))
                    {
                        continue;
                    }

                    menu.AddOption(Clip(ban.SteamId, 100), ban.SteamId, MenuNote(ban.Reason), null, ban.SteamId == state.Selection);
                }

                components.WithSelectMenu(menu, row);
                row++;
            }

            bool picked = !string.IsNullOrEmpty(state.Selection);
            components.WithButton(Button("Remove", Id("wgsm", "act", "unban", snap.Id, state.Selection ?? "0"), ButtonStyle.Danger, !picked), row);
            components.WithButton(Button("Add ban", Id("wgsm", "form", "txt", snap.Id), ButtonStyle.Primary, snap.Game != DAYZ.FullName && snap.Game != NUCLEAROPTION.FullName), row);
            components.WithButton(Button("BattlEye bans", Id("wgsm", "view", "bebans", snap.Id, "0"), ButtonStyle.Secondary, snap.Game != DAYZ.FullName && !ClassicServer.IsClassic(snap.Game)), row);
            components.WithButton(Button("Refresh", Id("wgsm", "view", "bans", snap.Id, "0"), ButtonStyle.Secondary, false), row);
            components.WithButton(Button("Back", Id("wgsm", "srv", snap.Id), ButtonStyle.Secondary, false), row);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private async Task<PanelView> BeBansView(PanelState state, ServerSnapshot snap)
        {
            string raw = "RCon is not connected.";
            List<RconBan> bans = new List<RconBan>();
            if (snap.Started && snap.Game == DAYZ.FullName && DayZChatRelay.IsLoggedIn(snap.Id))
            {
                RconCommandResult result = await DayZChatRelay.CommandAsync(snap.Id, "bans");
                raw = result.Text;
                bans = DayZRcon.ParseBans(result.Text);
            }
            else if (snap.Started && ClassicServer.IsClassic(snap.Game))
            {
                RconCommandResult result = await ClassicRcon.CommandAsync(snap.Id, snap.Game, "bans");
                raw = result.Text;
                bans = DayZRcon.ParseBans(result.Text);
            }
            else if (!snap.Started)
            {
                raw = snap.Name + " is " + snap.Status + ".";
            }

            var body = new StringBuilder();
            if (bans.Count == 0)
            {
                body.Append(raw);
            }
            else
            {
                foreach (RconBan ban in bans.Take(40))
                {
                    body.Append(ban.Slot).Append(". ").Append(ban.Identity).Append(" — ").Append(ban.TimeLeft);
                    if (!string.IsNullOrWhiteSpace(ban.Reason))
                    {
                        body.Append(" — ").Append(ban.Reason);
                    }

                    body.Append('\n');
                }
            }

            var embed = Box(snap.Name + " BattlEye bans", body.ToString().TrimEnd(), state.Note);
            var components = new ComponentBuilder();
            int row = 0;
            if (bans.Count > 0)
            {
                var menu = new SelectMenuBuilder()
                    .WithCustomId(Id("wgsm", "sel", "be", snap.Id))
                    .WithPlaceholder("Select a ban to remove")
                    .WithMinValues(1)
                    .WithMaxValues(1);
                foreach (RconBan ban in bans.Take(PageSize))
                {
                    string slot = ban.Slot.ToString(CultureInfo.InvariantCulture);
                    menu.AddOption(Clip(slot + " · " + ban.Identity, 100), slot, MenuNote(ban.Reason), null, slot == state.Selection);
                }

                components.WithSelectMenu(menu, row);
                row++;
            }

            bool picked = !string.IsNullOrEmpty(state.Selection);
            components.WithButton(Button("Remove", Id("wgsm", "act", "beunban", snap.Id, state.Selection ?? "0"), ButtonStyle.Danger, !picked), row);
            components.WithButton(Button("Ban GUID or IP", Id("wgsm", "form", "guid", snap.Id), ButtonStyle.Primary, !snap.Started), row);
            components.WithButton(Button("Refresh", Id("wgsm", "view", "bebans", snap.Id, "0"), ButtonStyle.Secondary, false), row);
            components.WithButton(Button("Back", Id("wgsm", "view", "rcon", snap.Id, "0"), ButtonStyle.Secondary, false), row);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private PanelView ConfirmView(PanelState state)
        {
            string action = state.Selection ?? string.Empty;
            int bar = action.IndexOf('|');
            string name = bar < 0 ? action : action.Substring(0, bar);
            string extra = bar < 0 ? string.Empty : action.Substring(bar + 1);
            string body = "Do this?";
            string no = Id("wgsm", "srv", state.ServerId);
            if (name == "stop")
            {
                body = "Stop this server? DayZ is asked to save first.";
            }
            else if (name == "restart")
            {
                body = "Restart this server?";
            }
            else if (name == "update")
            {
                body = "Run a Steam update? The server stays stopped until it finishes.";
            }
            else if (name == "modupdate")
            {
                body = "Back up this stopped server, then download every outdated workshop mod? This can take a long time.";
            }
            else if (name == "shutdown")
            {
                body = "Ask DayZ to save, then stop the server?";
            }
            else if (name == "delprof")
            {
                body = "Delete that mod profile?";
                no = Id("wgsm", "view", "profiles", state.ServerId, "0", extra);
            }

            var embed = Box("Confirm", body, null);
            var components = new ComponentBuilder();
            components.WithButton(Button("Confirm", Id("wgsm", "yes", name, state.ServerId, extra), ButtonStyle.Danger, false), 0);
            components.WithButton(Button("Cancel", no, ButtonStyle.Secondary, false), 0);
            return new PanelView { Embed = embed.Build(), Components = components.Build() };
        }

        private Modal BuildModal(string[] parts)
        {
            string form = At(parts, 2);
            string serverId = At(parts, 3);
            string extra = At(parts, 4);
            var modal = new ModalBuilder().WithCustomId(Id("wgsm", "form", form, serverId, extra));
            if (form == "kick")
            {
                modal.WithTitle("Kick player " + extra);
                modal.AddTextInput(InputBuilder(Input("a", "Reason", false, "optional", 80)), 0);
            }
            else if (form == "ban")
            {
                modal.WithTitle("Ban player " + extra);
                bool nuclear = false;
                try
                {
                    nuclear = new ServerConfig(serverId).ServerGame == NUCLEAROPTION.FullName;
                }
                catch
                {
                }

                if (nuclear)
                {
                    modal.AddTextInput(InputBuilder(Input("b", "Reason", false, "optional. Nuclear Option bans stay until they are removed", 80)), 0);
                }
                else
                {
                    modal.AddTextInput(InputBuilder(Input("a", "Minutes", true, "1440, 0 is permanent", 6)), 0);
                    modal.AddTextInput(InputBuilder(Input("b", "Reason", false, "optional", 80)), 1);
                }
            }
            else if (form == "tell")
            {
                modal.WithTitle(extra == "-1" ? "Say to everyone" : "Tell player " + extra);
                modal.AddTextInput(InputBuilder(Input("a", "Message", true, null, 200)), 0);
            }
            else if (form == "cmd")
            {
                modal.WithTitle("BattlEye command");
                modal.AddTextInput(InputBuilder(Input("a", "Command", true, "players", 200)), 0);
            }
            else if (form == "ping")
            {
                modal.WithTitle("Max ping");
                modal.AddTextInput(InputBuilder(Input("a", "Limit", true, "200, or 0 to turn it off", 6)), 0);
            }
            else if (form == "txt")
            {
                modal.WithTitle("Add ban.txt entry");
                modal.AddTextInput(InputBuilder(Input("a", "Steam64", true, "17 digits", 20)), 0);
                modal.AddTextInput(InputBuilder(Input("b", "Reason", false, "optional", 80)), 1);
            }
            else if (form == "guid")
            {
                modal.WithTitle("BattlEye ban");
                modal.AddTextInput(InputBuilder(Input("a", "GUID or IP", true, null, 32)), 0);
                modal.AddTextInput(InputBuilder(Input("b", "Minutes", true, "0 is permanent", 6)), 1);
                modal.AddTextInput(InputBuilder(Input("c", "Reason", false, "optional", 80)), 2);
            }
            else
            {
                modal.WithTitle("Save mod profile");
                modal.AddTextInput(InputBuilder(Input("a", "Profile name", true, null, 60)), 0);
            }

            return modal.Build();
        }

        private async Task<string> Describe(string action, string serverId)
        {
            if (action == "modcheck")
            {
                return await OnUi(async window =>
                {
                    ServerSnapshot snap = window.GetServerSnapshot(serverId);
                    if (snap == null || !WorkshopCatalog.TryGet(snap.Game, out _))
                    {
                        return "Steam Workshop is not set up for this game.";
                    }

                    string text = await Task.Run(() => WorkshopMaintenance.CheckOutdated(serverId, snap.Game));
                    await RefreshModWindow(serverId);
                    return text;
                });
            }

            return await OnUi(async window =>
            {
                ServerSnapshot snap = window.GetServerSnapshot(serverId);
                if (snap == null)
                {
                    return "That server is gone.";
                }

                if (action == "preflight")
                {
                    if (snap.Game == NUCLEAROPTION.FullName)
                    {
                        return string.Join("\n", NuclearOptionPreflight.Check(serverId));
                    }

                    if (snap.Game != DAYZ.FullName)
                    {
                        return "The start check is for DayZ or Nuclear Option.";
                    }

                    var lines = new StringBuilder();
                    foreach (DayZCheck check in DayZPreflight.Check(serverId, window.OtherGamePorts(serverId)))
                    {
                        lines.Append(check.Problem ? "Problem: " : "Note: ").Append(check.Text).Append("\n\n");
                    }

                    return lines.ToString().Trim();
                }

                if (action == "crash")
                {
                    return snap.Game == DAYZ.FullName ? DayZCrashSummary.Summarize(serverId) : "The crash summary reads a DayZ .RPT log.";
                }

                if (!snap.Started)
                {
                    return snap.Name + " is " + snap.Status + ". Game port " + snap.Port + ", query port " + snap.QueryPort + ".";
                }

                Dictionary<string, string> info = null;
                try
                {
                    int port;
                    if (int.TryParse(snap.QueryPort, out port))
                    {
                        string host = string.IsNullOrWhiteSpace(snap.Ip) || snap.Ip == "0.0.0.0" ? "127.0.0.1" : snap.Ip;
                        info = await new A2S(host, port, 3).GetInfo();
                    }
                }
                catch
                {
                    info = null;
                }

                if (info == null)
                {
                    return "The process is started, but nothing answered on query port " + snap.QueryPort + ".";
                }

                string name = Value(info, "Name", snap.Name);
                return name + " is up on " + Value(info, "Map", "unknown") + ". Players " + Value(info, "Players", "?") + "/" + Value(info, "MaxPlayers", snap.MaxPlayers) + ".";
            });
        }

        private async Task<string> UpdateMods(string serverId, SocketUser user)
        {
            return await OnUi(async window =>
            {
                ServerSnapshot snap = window.GetServerSnapshot(serverId);
                if (snap == null || !WorkshopCatalog.TryGet(snap.Game, out _))
                {
                    return "Steam Workshop is not set up for this game.";
                }

                if (!snap.Stopped)
                {
                    return "Stop the server before updating mods.";
                }

                Log(window, user, "modupdate", serverId);
                if (ServerToolsOptions.Load(serverId).BackupBeforeModUpdate)
                {
                    bool backedUp = await window.BackupServerForTools(serverId, " | Before Discord mod update");
                    if (!backedUp)
                    {
                        return "The backup did not finish. Mods were not changed.";
                    }
                }

                string summary = await WorkshopMaintenance.UpdateOutdatedAsync(serverId, snap.Game, line => window.Log(serverId, "[Mods] " + line));
                await RefreshModWindow(serverId);
                return summary + " Start the server when you want the new mods loaded.";
            });
        }

        private async Task<string> RconLine(string serverId, SocketUser user, string command)
        {
            return await OnUi(async window =>
            {
                ServerSnapshot snap = window.GetServerSnapshot(serverId);
                if (snap == null || (snap.Game != DAYZ.FullName && !ClassicServer.IsClassic(snap.Game) && snap.Game != NUCLEAROPTION.FullName))
                {
                    return "RCon controls are for DayZ, DayZ Mod, DayZ Epoch, and Nuclear Option.";
                }

                if (!snap.Started)
                {
                    return snap.Name + " is " + snap.Status + ".";
                }

                if (DayZRcon.IsShutdown(command) || (snap.Game == NUCLEAROPTION.FullName && NuclearOptionCommands.IsShutdown(command)))
                {
                    Log(window, user, "shutdown", serverId);
                    await window.StopFromTools(serverId);
                    return snap.Game == NUCLEAROPTION.FullName
                        ? "Stopping the server. Nuclear Option has no remote shutdown."
                        : "Shutting down so characters can save.";
                }

                Log(window, user, "rcon", serverId);
                RconCommandResult result = ClassicServer.IsClassic(snap.Game)
                    ? await ClassicRcon.CommandAsync(serverId, snap.Game, command)
                    : snap.Game == NUCLEAROPTION.FullName
                        ? await NuclearOptionCommands.CommandAsync(serverId, command)
                        : await DayZChatRelay.CommandAsync(serverId, command);
                return result.Text;
            });
        }

        private async Task<List<PlayerPick>> LoadPlayers(ServerSnapshot snap)
        {
            var list = new List<PlayerPick>();
            if (!snap.Started)
            {
                return list;
            }

            if (snap.Game == NUCLEAROPTION.FullName)
            {
                RconCommandResult result = await NuclearOptionCommands.CommandAsync(snap.Id, "players");
                foreach (NuclearPlayer player in NuclearOptionRemote.ParsePlayers(BodyOf(result.Text)))
                {
                    string slot = string.IsNullOrWhiteSpace(player.PlayerIndex) || player.PlayerIndex == "0" ? player.SteamId : player.PlayerIndex;
                    list.Add(new PlayerPick
                    {
                        Slot = slot,
                        Label = slot + " " + player.SteamId,
                        Line = slot + ". " + player.SteamId + (string.IsNullOrWhiteSpace(player.Faction) ? string.Empty : " — " + player.Faction)
                    });
                }

                if (list.Count == 0 && !string.IsNullOrWhiteSpace(result.Text))
                {
                    list.Add(new PlayerPick { Line = result.Text });
                }

                return list;
            }

            if ((snap.Game == DAYZ.FullName && DayZChatRelay.IsLoggedIn(snap.Id)) || ClassicServer.IsClassic(snap.Game))
            {
                RconCommandResult result = ClassicServer.IsClassic(snap.Game)
                    ? await ClassicRcon.CommandAsync(snap.Id, snap.Game, "players")
                    : await DayZChatRelay.CommandAsync(snap.Id, "players");
                foreach (RconPlayer player in DayZRcon.ParsePlayers(result.Text))
                {
                    string slot = player.Slot.ToString(CultureInfo.InvariantCulture);
                    list.Add(new PlayerPick
                    {
                        Slot = slot,
                        Label = slot + " · " + player.Name + " · " + player.Ping + "ms",
                        Line = slot + ". " + player.Name + " — " + player.Ping + "ms"
                    });
                }

                if (list.Count == 0 && !string.IsNullOrWhiteSpace(result.Text))
                {
                    list.Add(new PlayerPick { Line = result.Text });
                }

                return list;
            }

            try
            {
                int port;
                if (!int.TryParse(snap.QueryPort, out port))
                {
                    return list;
                }

                string host = string.IsNullOrWhiteSpace(snap.Ip) || snap.Ip == "0.0.0.0" ? "127.0.0.1" : snap.Ip;
                Dictionary<int, (string, long, TimeSpan)> players = await new A2S(host, port, 3).GetPlayer();
                if (players == null)
                {
                    return list;
                }

                foreach (KeyValuePair<int, (string, long, TimeSpan)> pair in players)
                {
                    string name = string.IsNullOrWhiteSpace(pair.Value.Item1) ? "(unnamed)" : pair.Value.Item1;
                    list.Add(new PlayerPick { Label = name, Line = name + " — " + FormatTime(pair.Value.Item3) });
                }
            }
            catch (Exception ex)
            {
                list.Add(new PlayerPick { Line = "The player query failed. " + ex.Message });
            }

            return list;
        }

        private async Task<string> SaveProfile(string serverId, string name, SocketUser user)
        {
            return await OnUi(window =>
            {
                ServerSnapshot snap = window.GetServerSnapshot(serverId);
                WorkshopGame game;
                if (snap == null || !WorkshopCatalog.TryGet(snap.Game, out game))
                {
                    return Task.FromResult("Steam Workshop is not set up for this game.");
                }

                Log(window, user, "profile save", serverId);
                var store = new WorkshopModStore();
                string error = ModProfiles.Save(serverId, name, store.Load(serverId, game));
                return Task.FromResult(error ?? ("Saved profile " + ModProfiles.Safe(name) + "."));
            });
        }

        private async Task<string> ApplyProfile(string serverId, string indexText, SocketUser user)
        {
            return await OnUi(async window =>
            {
                string name = ProfileName(serverId, indexText);
                if (name == null)
                {
                    return "Pick a profile first.";
                }

                ServerSnapshot snap = window.GetServerSnapshot(serverId);
                WorkshopGame game;
                if (snap == null || !WorkshopCatalog.TryGet(snap.Game, out game))
                {
                    return "Steam Workshop is not set up for this game.";
                }

                Log(window, user, "profile apply", serverId);
                var store = new WorkshopModStore();
                string error;
                List<InstalledWorkshopMod> ordered = ModProfiles.Apply(serverId, name, store.Load(serverId, game), out error);
                if (ordered == null)
                {
                    return error;
                }

                store.Save(serverId, ordered, game.UsesDayZLayout);
                await RefreshModWindow(serverId);
                return "Applied profile " + name + ". Restart the server to load that order.";
            });
        }

        private async Task<string> DeleteProfile(string serverId, string indexText, SocketUser user)
        {
            return await OnUi(window =>
            {
                string name = ProfileName(serverId, indexText);
                if (name == null)
                {
                    return Task.FromResult("Pick a profile first.");
                }

                Log(window, user, "profile delete", serverId);
                string error = ModProfiles.Delete(serverId, name);
                return Task.FromResult(error ?? ("Deleted profile " + name + "."));
            });
        }

        private static string ProfileName(string serverId, string indexText)
        {
            int index;
            if (!int.TryParse(indexText, out index))
            {
                return null;
            }

            List<string> names = ModProfiles.Names(serverId);
            if (index < 0 || index >= names.Count)
            {
                return null;
            }

            return names[index];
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

        private async Task<List<ServerLine>> ServerLines(ulong filterUser)
        {
            List<(string, string, string)> rows = await OnUi(window => Task.FromResult(window.GetServerList()));
            var lines = new List<ServerLine>();
            if (rows == null)
            {
                return lines;
            }

            foreach ((string, string, string) row in rows)
            {
                if (filterUser != 0 && !CanUse(filterUser, row.Item1))
                {
                    continue;
                }

                lines.Add(new ServerLine { Id = row.Item1, Status = row.Item2, Name = row.Item3 });
            }

            return lines;
        }

        private async Task<Embed> StatsEmbed()
        {
            var system = new SystemMetrics();
            await Task.Run(() =>
            {
                system.GetCPUStaticInfo();
                system.GetRAMStaticInfo();
                system.GetDiskStaticInfo();
            });
            double cpu = await Task.Run(() => system.GetCPUUsage());
            double ram = await Task.Run(() => system.GetRAMUsage());
            double disk = await Task.Run(() => system.GetDiskUsage());
            (int servers, int started, int players) = await OnUi(window => Task.FromResult((window.GetServerCount(), window.GetStartedServerCount(), window.GetActivePlayers())));
            var embed = new EmbedBuilder
            {
                Title = Environment.MachineName,
                Color = Color.Blue,
                Description = "Servers " + started + " running / " + servers + " installed. Players " + players + "."
            };
            embed.AddField("CPU", Math.Round(cpu).ToString(CultureInfo.InvariantCulture) + "% " + system.CPUType, false);
            embed.AddField("Memory", Math.Round(ram).ToString(CultureInfo.InvariantCulture) + "% " + SystemMetrics.GetMemoryRatioString(ram, system.RAMTotalSize), false);
            embed.AddField("Disk", Math.Round(disk).ToString(CultureInfo.InvariantCulture) + "% " + SystemMetrics.GetDiskRatioString(disk, system.DiskTotalSize), false);
            return embed.Build();
        }

        private PanelState StateFor(ulong messageId, ulong userId)
        {
            PanelState state = null;
            if (messageId != 0)
            {
                lock (_states)
                {
                    _states.TryGetValue(messageId, out state);
                }
            }

            if (state == null)
            {
                state = new PanelState();
            }

            if (state.FilterUser == 0 && messageId != _dashboardMessageId)
            {
                state.FilterUser = userId;
            }

            return state;
        }

        private void Remember(ulong messageId, PanelState state)
        {
            lock (_states)
            {
                _states[messageId] = state;
            }
        }

        private static async Task Fail(SocketMessageComponent component, string message)
        {
            string text = string.IsNullOrWhiteSpace(message) ? "That button failed." : message;
            if (!component.HasResponded)
            {
                await component.RespondAsync(text, ephemeral: true);
                return;
            }

            try
            {
                await component.FollowupAsync(text, ephemeral: true);
            }
            catch
            {
            }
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

        private static string MenuNote(string text)
        {
            string clipped = Clip(text, 100);
            return string.IsNullOrWhiteSpace(clipped) ? null : clipped;
        }

        private static void Log(MainWindow window, SocketUser user, string action, string serverId)
        {
            window.DiscordBotLog("Discord panel: " + action + " | " + user.Username + " | server " + serverId);
        }

        private static bool IsAdmin(ulong userId)
        {
            return Configs.GetBotAdminIds().Contains(userId.ToString(CultureInfo.InvariantCulture));
        }

        private static bool CanUse(ulong userId, string serverId)
        {
            if (!IsAdmin(userId))
            {
                return false;
            }

            List<string> servers = Configs.GetServerIdsByAdminId(userId.ToString(CultureInfo.InvariantCulture));
            return servers.Contains("0") || servers.Contains(serverId);
        }

        private static async Task<T> OnUi<T>(Func<MainWindow, Task<T>> work)
        {
            if (Application.Current == null)
            {
                return default(T);
            }

            return await Application.Current.Dispatcher.Invoke(async () =>
            {
                var window = Application.Current.MainWindow as MainWindow;
                if (window == null)
                {
                    return default(T);
                }

                return await work(window);
            });
        }

        private static ModalValueInput Input(string customId, string label, bool required, string placeholder, int max)
        {
            return new ModalValueInput(customId, label, required, placeholder, max);
        }

        private static TextInputBuilder InputBuilder(ModalValueInput input)
        {
            var builder = new TextInputBuilder()
                .WithCustomId(input.CustomId)
                .WithLabel(Clip(input.Label, 45))
                .WithStyle(TextInputStyle.Short)
                .WithRequired(input.Required)
                .WithMaxLength(input.Max);
            if (!string.IsNullOrWhiteSpace(input.Placeholder))
            {
                builder.WithPlaceholder(Clip(input.Placeholder, 100));
            }

            return builder;
        }

        private static string ModalValue(SocketModal modal, string customId)
        {
            foreach (SocketMessageComponentData component in modal.Data.Components)
            {
                if (component.CustomId == customId)
                {
                    return (component.Value ?? string.Empty).Trim();
                }
            }

            return string.Empty;
        }

        private static EmbedBuilder Box(string title, string body, string note)
        {
            var embed = new EmbedBuilder
            {
                Title = Clip(string.IsNullOrWhiteSpace(title) ? "WindowsGSM" : title, 250),
                Description = Clip(string.IsNullOrWhiteSpace(body) ? "None." : body, 3500),
                Color = Color.Teal
            };
            if (!string.IsNullOrWhiteSpace(note))
            {
                embed.AddField("Result", Clip(note, 1024));
            }

            return embed;
        }

        private static ButtonBuilder Button(string label, string customId, ButtonStyle style, bool disabled)
        {
            return new ButtonBuilder()
                .WithLabel(Clip(label, 80))
                .WithCustomId(string.IsNullOrEmpty(customId) ? "wgsm|noop" : customId)
                .WithStyle(style)
                .WithDisabled(disabled);
        }

        private static string Id(params string[] parts)
        {
            return string.Join("|", parts.Select(part => part ?? string.Empty).ToArray());
        }

        private static string[] Split(string customId)
        {
            return (customId ?? string.Empty).Split('|');
        }

        private static string At(string[] parts, int index)
        {
            return index >= 0 && index < parts.Length ? parts[index] : string.Empty;
        }

        private static string ServerIdOf(string[] parts)
        {
            string verb = At(parts, 1);
            if (verb == "srv")
            {
                return At(parts, 2);
            }

            if (verb == "view")
            {
                return At(parts, 3);
            }

            if (verb == "act" || verb == "yes" || verb == "ask" || verb == "form")
            {
                return At(parts, 3);
            }

            return string.Empty;
        }

        private static int ParseInt(string text)
        {
            int value;
            return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) ? value : 0;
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
                return (int)time.TotalHours + "h " + time.Minutes.ToString("00", CultureInfo.InvariantCulture) + "m";
            }

            return time.Minutes + "m " + time.Seconds.ToString("00", CultureInfo.InvariantCulture) + "s";
        }

        private static string Clip(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, Math.Max(0, max - 3)) + "...";
        }

        private sealed class PanelState
        {
            public ulong FilterUser;
            public string Kind = "home";
            public string ServerId;
            public int Page;
            public string Selection;
            public string Note;
        }

        private sealed class PanelView
        {
            public Embed Embed;
            public MessageComponent Components;
        }

        private sealed class ServerLine
        {
            public string Id;
            public string Status;
            public string Name;
        }

        private sealed class PlayerPick
        {
            public string Slot;
            public string Label;
            public string Line;
        }

        private sealed class ModalValueInput
        {
            public ModalValueInput(string customId, string label, bool required, string placeholder, int max)
            {
                CustomId = customId;
                Label = label;
                Required = required;
                Placeholder = placeholder;
                Max = max;
            }

            public string CustomId;
            public string Label;
            public bool Required;
            public string Placeholder;
            public int Max;
        }
    }
}
