using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MahApps.Metro.Controls;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.GameServer.Query;

namespace WindowsGSM
{
    public partial class DayZToolsWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly List<SettingEditor> _editors = new List<SettingEditor>();
        private readonly List<TextBlock> _headers = new List<TextBlock>();
        private bool _rconBusy;
        private readonly ObservableCollection<BanRow> _bans = new ObservableCollection<BanRow>();
        private DayZConfigDocument _document = new DayZConfigDocument();
        private string _serverParam = string.Empty;

        public string ServerId { get { return _serverId; } }

        public DayZToolsWindow(string serverId, string serverName)
        {
            _serverId = serverId;
            InitializeComponent();
            Title = "DayZ Tools - " + serverName;
            BanGrid.ItemsSource = _bans;
            BuildSettings();
            LoadSettings();
            LoadBans();
            LoadSchedule();
            LoadChat();
            LoadRcon();
            LoadEconomyUi();
            ReloadExpansion();
            CrashBox.Text = DayZCrashSummary.Summarize(serverId);
        }

        private void BuildSettings()
        {
            string group = null;
            TextBlock header = null;
            foreach (DayZSetting setting in DayZSetting.All)
            {
                if (group != setting.Group)
                {
                    group = setting.Group;
                    header = new TextBlock
                    {
                        Text = setting.Group,
                        FontSize = 16,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 10, 0, 6)
                    };
                    _headers.Add(header);
                    SettingsStack.Children.Add(header);
                }

                var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
                var title = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
                title.Inlines.Add(new System.Windows.Documents.Run(setting.Label));
                if (!setting.InStockExample)
                {
                    var badge = new System.Windows.Documents.Run("   Not in the stock example")
                    {
                        FontStyle = FontStyles.Italic,
                        FontWeight = FontWeights.Normal
                    };
                    badge.SetResourceReference(TextElementForeground(), "MahApps.Brushes.Accent");
                    title.Inlines.Add(badge);
                }

                panel.Children.Add(title);
                panel.Children.Add(new TextBlock
                {
                    Text = setting.Description,
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.85,
                    Margin = new Thickness(0, 2, 0, 4)
                });

                var editor = new SettingEditor { Setting = setting, Panel = panel, Header = header };
                if (setting.Kind == DayZValueKind.Bool01 || setting.Kind == DayZValueKind.BoolTF || setting.Kind == DayZValueKind.LaunchBool)
                {
                    editor.Box = new CheckBox { Content = setting.Kind == DayZValueKind.BoolTF ? "On (true)" : "On" };
                    if (!setting.InStockExample && setting.Kind != DayZValueKind.LaunchBool)
                    {
                        editor.Box.IsThreeState = true;
                        editor.Box.ToolTip = "A square means this line is not in the file, so the game uses its own default. Click to turn it on or off.";
                    }

                    panel.Children.Add(editor.Box);
                }
                else if (setting.Kind == DayZValueKind.Choice)
                {
                    editor.Choice = new ComboBox { IsEditable = false, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
                    if (!setting.InStockExample)
                    {
                        editor.Choice.ToolTip = "Leave this unselected and the line stays out of the file, so the game uses its own default.";
                    }
                    if (setting.Choices != null)
                    {
                        foreach (string choice in setting.Choices)
                        {
                            editor.Choice.Items.Add(choice);
                        }
                    }

                    panel.Children.Add(editor.Choice);
                }
                else
                {
                    editor.Text = new TextBox { MinHeight = setting.Kind == DayZValueKind.Motd ? 72 : 26, AcceptsReturn = setting.Kind == DayZValueKind.Motd, TextWrapping = TextWrapping.Wrap };
                    if (setting.Kind == DayZValueKind.LaunchText && !string.IsNullOrWhiteSpace(setting.DefaultValue))
                    {
                        TextBoxHelper.SetWatermark(editor.Text, "Suggested " + setting.DefaultValue);
                    }
                    else if (setting.Key == "clientPort")
                    {
                        editor.Text.IsReadOnly = true;
                        editor.Text.ToolTip = "Follows the game port. Game port 2302 keeps client port 2303.";
                    }
                    else if (!setting.InStockExample && setting.Kind != DayZValueKind.GamePort && setting.Kind != DayZValueKind.QueryPort)
                    {
                        string hint = string.IsNullOrWhiteSpace(setting.DefaultValue)
                            ? "Leave empty for the game default"
                            : "Leave empty for the game default. Example " + setting.DefaultValue;
                        TextBoxHelper.SetWatermark(editor.Text, hint);
                    }

                    panel.Children.Add(editor.Text);
                }

                _editors.Add(editor);
                SettingsStack.Children.Add(panel);
            }

            SettingEditor gamePortEditor = Find("gamePort");
            SettingEditor clientPortEditor = Find("clientPort");
            if (gamePortEditor != null && gamePortEditor.Text != null && clientPortEditor != null && clientPortEditor.Text != null)
            {
                gamePortEditor.Text.TextChanged += (sender, args) => ShowClientPort(gamePortEditor, clientPortEditor);
            }
        }

        private static void ShowClientPort(SettingEditor gamePort, SettingEditor clientPort)
        {
            clientPort.Text.Text = DayZConfigFile.ClientPortFor(gamePort.Current()) ?? string.Empty;
        }

        private static System.Windows.DependencyProperty TextElementForeground()
        {
            return System.Windows.Documents.TextElement.ForegroundProperty;
        }

        private void LoadSettings()
        {
            _document = DayZConfigFile.Load(_serverId);
            var config = new ServerConfig(_serverId);
            _serverParam = config.ServerParam ?? string.Empty;
            DayZLaunchState launch = DayZLaunchLine.Read(_serverParam);
            foreach (SettingEditor editor in _editors)
            {
                string loaded = LoadedValue(editor.Setting, config, launch);
                editor.Loaded = loaded ?? string.Empty;
                editor.Present = IsPresent(editor.Setting, launch);
                editor.Set(editor.Loaded);
            }

            string shown = DayZSharedSettings.ChooseShownMission(config.ServerMap, _document.MissionTemplate);
            SettingEditor missionEditor = Find("missionTemplate");
            if (missionEditor != null && !string.IsNullOrEmpty(shown))
            {
                if (!string.Equals(config.ServerMap, shown, StringComparison.OrdinalIgnoreCase))
                {
                    ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, shown);
                }

                if (!string.Equals(missionEditor.Loaded, shown, StringComparison.OrdinalIgnoreCase))
                {
                    missionEditor.Loaded = shown;
                    missionEditor.Present = true;
                    missionEditor.Set(shown);
                }
            }
        }

        public void ReloadFromDisk()
        {
            LoadSettings();
            LoadEconomyUi();
            StatusText.Text = "Reloaded. Edit Config saved the shared ports, mission, and launch line.";
        }

        public void ShowSharedMission(string mission)
        {
            SettingEditor editor = Find("missionTemplate");
            if (editor == null || editor.Changed() || string.IsNullOrWhiteSpace(mission))
            {
                return;
            }

            if (string.Equals(editor.Current().Trim(), mission.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            editor.Loaded = mission.Trim();
            editor.Present = true;
            editor.Set(editor.Loaded);
        }

        private string LoadedValue(DayZSetting setting, ServerConfig config, DayZLaunchState launch)
        {
            switch (setting.Key)
            {
                case "gamePort": return config.ServerPort;
                case "config": return launch.Config;
                case "profiles": return launch.Profiles;
                case "limitFPS": return launch.LimitFps;
                case "cpuCount": return launch.CpuCount;
                case "BEpath": return launch.BePath;
                case "storage": return launch.Storage;
                case "doLogs": return launch.DoLogs ? "1" : "0";
                case "adminLog": return launch.AdminLog ? "1" : "0";
                case "netLog": return launch.NetLog ? "1" : "0";
                case "freezeCheck": return launch.FreezeCheck ? "1" : "0";
                case "filePatching": return launch.FilePatching ? "1" : "0";
                case "noFilePatching": return launch.NoFilePatching ? "1" : "0";
                case "missionTemplate": return string.IsNullOrWhiteSpace(_document.MissionTemplate) ? setting.DefaultValue : _document.MissionTemplate;
                case "steamQueryPort":
                    return _document.Values.ContainsKey("steamQueryPort") ? _document.Values["steamQueryPort"] : config.ServerQueryPort;
                case "maxPlayers":
                    if (_document.Values.ContainsKey("maxPlayers"))
                    {
                        return _document.Values["maxPlayers"];
                    }

                    return string.IsNullOrWhiteSpace(config.ServerMaxPlayer) ? setting.DefaultValue : config.ServerMaxPlayer;
                case "clientPort":
                    return DayZConfigFile.ClientPortFor(config.ServerPort) ?? string.Empty;
            }

            if (_document.Values.ContainsKey(setting.Key))
            {
                return _document.Values[setting.Key];
            }

            // A sample in the catalog is not a value this server is using. Leave the box empty so a save does not write it.
            if (!setting.InStockExample)
            {
                return string.Empty;
            }

            return setting.DefaultValue ?? string.Empty;
        }

        private bool IsPresent(DayZSetting setting, DayZLaunchState launch)
        {
            switch (setting.Key)
            {
                case "gamePort": return true;
                case "config": return launch.ConfigWasPresent;
                case "profiles": return !string.IsNullOrWhiteSpace(launch.Profiles);
                case "limitFPS": return !string.IsNullOrWhiteSpace(launch.LimitFps);
                case "cpuCount": return !string.IsNullOrWhiteSpace(launch.CpuCount);
                case "BEpath": return !string.IsNullOrWhiteSpace(launch.BePath);
                case "storage": return !string.IsNullOrWhiteSpace(launch.Storage);
                case "doLogs": return launch.DoLogs;
                case "adminLog": return launch.AdminLog;
                case "netLog": return launch.NetLog;
                case "freezeCheck": return launch.FreezeCheck;
                case "filePatching": return launch.FilePatching;
                case "noFilePatching": return launch.NoFilePatching;
                case "missionTemplate": return !string.IsNullOrWhiteSpace(_document.MissionTemplate);
                default: return _document.Values.ContainsKey(setting.Key);
            }
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            string problem = Validate();
            if (problem != null)
            {
                StatusText.Text = problem;
                return;
            }

            var written = new List<DayZSetting>();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            SettingEditor gamePort = Find("gamePort");
            SettingEditor queryPort = Find("steamQueryPort");
            SettingEditor mission = Find("missionTemplate");
            bool writeAll = WriteAllBox.IsChecked == true;
            foreach (SettingEditor editor in _editors)
            {
                DayZSetting setting = editor.Setting;
                if (setting.Kind == DayZValueKind.LaunchText || setting.Kind == DayZValueKind.LaunchBool || setting.Kind == DayZValueKind.GamePort || setting.Kind == DayZValueKind.Mission)
                {
                    continue;
                }

                string current = editor.Current().Trim();
                if (setting.Key == "clientPort")
                {
                    current = DayZConfigFile.ClientPortFor(gamePort.Current()) ?? string.Empty;
                }

                bool structural = setting.Kind == DayZValueKind.Bool01 || setting.Kind == DayZValueKind.BoolTF || setting.Kind == DayZValueKind.Number || setting.Kind == DayZValueKind.Choice;
                bool write = setting.Kind == DayZValueKind.QueryPort
                    || editor.Present
                    || editor.Changed()
                    || (writeAll && structural && current.Length > 0 && setting.Key != "clientPort");
                if (current.Length == 0)
                {
                    write = false;
                }

                if (setting.Key == "clientPort" && current.Length > 0)
                {
                    write = true;
                }

                if (!write)
                {
                    continue;
                }

                values[setting.Key] = current;
                written.Add(setting);
            }

            string missionTemplate = null;
            if (mission != null && mission.Changed() && mission.Current().Trim().Length > 0)
            {
                missionTemplate = mission.Current().Trim();
            }
            else if (mission != null && !mission.Changed() && mission.Present)
            {
                missionTemplate = mission.Loaded;
            }

            DayZConfigFile.Save(_serverId, _document, written, values, missionTemplate);

            var state = new DayZLaunchState
            {
                Config = ValueOr("config", "serverDZ.cfg"),
                Profiles = ValueOr("profiles", string.Empty),
                LimitFps = ValueOr("limitFPS", string.Empty),
                CpuCount = ValueOr("cpuCount", string.Empty),
                BePath = ValueOr("BEpath", string.Empty),
                Storage = ValueOr("storage", string.Empty),
                DoLogs = On("doLogs"),
                AdminLog = On("adminLog"),
                NetLog = On("netLog"),
                FreezeCheck = On("freezeCheck"),
                FilePatching = On("filePatching"),
                NoFilePatching = On("noFilePatching")
            };
            string savedParam = DayZLaunchLine.Write(_serverParam, state);
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerParam, savedParam);
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerPort, gamePort.Current().Trim());
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerQueryPort, queryPort.Current().Trim());
            SettingEditor slots = Find("maxPlayers");
            if (slots != null && values.ContainsKey("maxPlayers"))
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMaxPlayer, slots.Current().Trim());
            }

            string effectiveMission = missionTemplate;
            if (string.IsNullOrWhiteSpace(effectiveMission) && mission != null && mission.Present)
            {
                effectiveMission = mission.Loaded;
            }

            DayZSharedSettings.MirrorMissionFromTools(_serverId, effectiveMission, ref savedParam);
            _serverParam = savedParam;

            var main = Owner as MainWindow;
            if (main != null)
            {
                main.ApplyEndpointFromConfig(_serverId);
            }

            LoadSettings();
            LoadEconomyUi();
            string kept = mission != null && mission.Present && mission.Changed() && mission.Current().Trim().Length == 0
                ? " The mission box was empty, so the existing mission block was kept."
                : string.Empty;
            StatusText.Text = "Saved " + written.Count + " config lines. Restart the server before they apply. Game port " + gamePort.Current().Trim() + ", Steam query port " + queryPort.Current().Trim() + "." + kept;
        }

        private string Validate()
        {
            foreach (SettingEditor editor in _editors)
            {
                string current = editor.Current().Trim();
                bool numeric = editor.Setting.Kind == DayZValueKind.Number
                    || editor.Setting.Kind == DayZValueKind.GamePort
                    || editor.Setting.Kind == DayZValueKind.QueryPort
                    || editor.Setting.Key == "limitFPS"
                    || editor.Setting.Key == "cpuCount";
                if (!numeric || current.Length == 0)
                {
                    continue;
                }

                if (!Regex.IsMatch(current, @"^\d+$"))
                {
                    return editor.Setting.Label + " needs a whole number.";
                }
            }

            int game = ParsePort(Find("gamePort").Current());
            int query = ParsePort(Find("steamQueryPort").Current());
            if (game < 1 || game > 65535)
            {
                return "The game port has to be between 1 and 65535.";
            }

            if (query < 1 || query > 65535)
            {
                return "The Steam query port has to be between 1 and 65535.";
            }

            if (game == query)
            {
                return "The game port and the Steam query port have to be different, or the server will not show in the browser.";
            }

            var main = Owner as MainWindow;
            IEnumerable<string> others = main == null ? null : main.OtherGamePorts(_serverId);
            SettingEditor instance = Find("instanceId");
            int clientCheck = game > 0 && game < 65535 ? game + 1 : 0;
            string instanceCheck = instance != null && instance.Changed() ? instance.Current() : null;
            foreach (string message in DayZPreflight.Overlaps(_serverId, game, query, clientCheck, instanceCheck, others))
            {
                return message;
            }

            string fps = ValueOr("limitFPS", string.Empty);
            int fpsValue;
            if (int.TryParse(fps, out fpsValue) && fpsValue > 200)
            {
                return "The FPS cap cannot be above 200.";
            }

            return null;
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            MessageBoxResult choice = MessageBox.Show(
                this,
                "Reset this server's DayZ settings to the stock file?\n\nJoin and admin passwords are cleared. Rules, time, and the mission go back to the stock file, so the mission becomes dayzOffline.chernarusplus. Every line that is not in that file is removed. The launch line goes back to the new-server line.\n\nThe server name, game port, query port, player slots, instance id, and mod list stay, so the save folder is not moved.",
                "Reset to stock",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (choice != MessageBoxResult.Yes)
            {
                return;
            }

            var config = new ServerConfig(_serverId);
            DayZConfigDocument current = DayZConfigFile.Load(_serverId);
            string hostname = current.Values.ContainsKey("hostname") && !string.IsNullOrWhiteSpace(current.Values["hostname"])
                ? current.Values["hostname"]
                : config.ServerName;
            string instanceId = current.Values.ContainsKey("instanceId") ? current.Values["instanceId"] : null;
            DayZConfigFile.WriteStock(_serverId, hostname, config.ServerMaxPlayer, config.ServerQueryPort, instanceId, config.ServerPort);

            string param = "-config=serverDZ.cfg -profiles=profile -doLogs -adminLog -freezeCheck";
            param = DayZLaunchLine.SetList(param, "mod", DayZLaunchLine.List(config.ServerParam, "mod"));
            param = DayZLaunchLine.SetList(param, "serverMod", DayZLaunchLine.List(config.ServerParam, "serverMod"));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerParam, param);
            DayZSharedSettings.MirrorMissionFromTools(_serverId, DayZSharedSettings.DefaultMission, ref param);
            _serverParam = param;

            var main = Owner as MainWindow;
            if (main != null)
            {
                main.ApplyEndpointFromConfig(_serverId);
            }

            LoadSettings();
            StatusText.Text = "Settings are back to the stock file. The server name, ports, player slots, instance id, and mods were kept. The client port is the game port plus one. Restart the server before this applies.";
        }

        private void ReloadSettings_Click(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            StatusText.Text = "Reloaded from serverDZ.cfg and the launch line.";
        }

        private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = SettingsSearchBox.Text.Trim();
            var visibleHeaders = new HashSet<TextBlock>();
            foreach (SettingEditor editor in _editors)
            {
                bool show = text.Length == 0
                    || editor.Setting.Label.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || editor.Setting.Key.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || editor.Setting.Group.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || editor.Setting.Description.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
                editor.Panel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show && editor.Header != null)
                {
                    visibleHeaders.Add(editor.Header);
                }
            }

            foreach (TextBlock header in _headers)
            {
                header.Visibility = visibleHeaders.Contains(header) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void RunCheck_Click(object sender, RoutedEventArgs e)
        {
            var main = Owner as MainWindow;
            IEnumerable<string> others = main == null ? null : main.OtherGamePorts(_serverId);
            List<DayZCheck> checks = DayZPreflight.Check(_serverId, others);
            var lines = new List<string>();
            foreach (DayZCheck check in checks)
            {
                lines.Add((check.Problem ? "Problem: " : "Note: ") + check.Text);
            }

            CheckOutput.Text = string.Join(Environment.NewLine + Environment.NewLine, lines);
            StatusText.Text = "Start check finished.";
        }

        private async void RefreshPlayers_Click(object sender, RoutedEventArgs e)
        {
            var config = new ServerConfig(_serverId);
            string ip = LanOnly.ShownAddress(config);
            if (string.IsNullOrWhiteSpace(ip) || ip == "0.0.0.0")
            {
                ip = "127.0.0.1";
            }

            int port;
            if (!int.TryParse(config.ServerQueryPort, out port))
            {
                PlayerQueryText.Text = "This server has no query port.";
                return;
            }

            PlayerQueryText.Text = "Asking " + ip + ":" + port + " for the player list.";
            Dictionary<int, (string, long, TimeSpan)> players;
            try
            {
                var query = new A2S(ip, port, 3);
                players = await query.GetPlayer();
            }
            catch (Exception ex)
            {
                PlayerQueryText.Text = "The query failed. " + ex.Message;
                return;
            }

            var rows = new List<PlayerRow>();
            if (players != null)
            {
                foreach (KeyValuePair<int, (string, long, TimeSpan)> pair in players)
                {
                    rows.Add(new PlayerRow
                    {
                        Name = string.IsNullOrWhiteSpace(pair.Value.Item1) ? "(unnamed)" : pair.Value.Item1,
                        Score = pair.Value.Item2.ToString(CultureInfo.InvariantCulture),
                        Time = FormatTime(pair.Value.Item3)
                    });
                }
            }

            PlayerGrid.ItemsSource = rows;
            PlayerQueryText.Text = players == null
                ? "The server did not answer a player query on " + ip + ":" + port + "."
                : rows.Count + " player" + (rows.Count == 1 ? "" : "s") + " on " + ip + ":" + port + ".";
        }

        private void LoadBans()
        {
            _bans.Clear();
            foreach (DayZBan ban in DayZBanList.Load(_serverId))
            {
                _bans.Add(new BanRow { SteamId = ban.SteamId, Reason = ban.Reason });
            }

            BanPathText.Text = "File: " + DayZBanList.BanFile(_serverId);
        }

        private void AddBan_Click(object sender, RoutedEventArgs e)
        {
            string id = (BanIdBox.Text ?? string.Empty).Trim();
            if (!Regex.IsMatch(id, @"^\d{17}$"))
            {
                StatusText.Text = "A Steam64 id is 17 digits.";
                return;
            }

            foreach (BanRow row in _bans)
            {
                if (row.SteamId == id)
                {
                    row.Reason = BanReasonBox.Text.Trim();
                    BanGrid.Items.Refresh();
                    BanIdBox.Clear();
                    BanReasonBox.Clear();
                    StatusText.Text = "Updated that ban. Save bans to write the file.";
                    return;
                }
            }

            _bans.Add(new BanRow { SteamId = id, Reason = BanReasonBox.Text.Trim() });
            BanIdBox.Clear();
            BanReasonBox.Clear();
            StatusText.Text = "Added to the list. Save bans to write the file. A player who is already on stays until restart.";
        }

        private void RemoveBan_Click(object sender, RoutedEventArgs e)
        {
            var row = BanGrid.SelectedItem as BanRow;
            if (row == null)
            {
                StatusText.Text = "Select a ban first.";
                return;
            }

            _bans.Remove(row);
            StatusText.Text = "Removed from the list. Save bans to write the file.";
        }

        private void SaveBans_Click(object sender, RoutedEventArgs e)
        {
            BanGrid.CommitEdit(DataGridEditingUnit.Row, true);
            var bans = new List<DayZBan>();
            foreach (BanRow row in _bans)
            {
                string id = (row.SteamId ?? string.Empty).Trim();
                if (!Regex.IsMatch(id, @"^\d{17}$"))
                {
                    StatusText.Text = "Every ban needs a 17-digit Steam64 id. One of them is \"" + id + "\".";
                    return;
                }

                bans.Add(new DayZBan { SteamId = id, Reason = row.Reason });
            }

            DayZBanList.Save(_serverId, bans);
            LoadBans();
            StatusText.Text = "Saved " + bans.Count + " ban" + (bans.Count == 1 ? "" : "s") + ". A player who is already connected stays until the server restarts. A live kick or BattlEye ban is on the RCon tab.";
        }

        private void ReadCrash_Click(object sender, RoutedEventArgs e)
        {
            CrashBox.Text = DayZCrashSummary.Summarize(_serverId);
            StatusText.Text = "Read the newest .RPT log.";
        }

        private void LoadChat()
        {
            ServerToolsOptions options = ServerToolsOptions.Load(_serverId);
            ChatRelayBox.IsChecked = options.ChatRelay;
            ChatChannelBox.Text = options.ChatChannelId ?? string.Empty;
            ChatRconText.Text = DayZChatRelay.Describe(_serverId);
        }

        private void SaveChat_Click(object sender, RoutedEventArgs e)
        {
            string channelId = (ChatChannelBox.Text ?? string.Empty).Trim();
            bool enabled = ChatRelayBox.IsChecked == true;
            if (enabled && !Regex.IsMatch(channelId, @"^\d{15,22}$"))
            {
                StatusText.Text = "Paste the Discord channel ID. Turn on Developer Mode, right-click the channel, and choose Copy ID.";
                return;
            }

            var main = Owner as MainWindow;
            if (enabled && main != null)
            {
                string owner = main.ChatChannelOwner(channelId, _serverId);
                if (!string.IsNullOrWhiteSpace(owner))
                {
                    StatusText.Text = "That channel is already linked to " + owner + ".";
                    return;
                }
            }

            ServerToolsOptions options = ServerToolsOptions.Load(_serverId);
            options.ChatRelay = enabled;
            options.ChatChannelId = channelId;
            options.Save(_serverId);
            if (!enabled)
            {
                if (main != null)
                {
                    main.RefreshDayZChat(_serverId);
                }
                else
                {
                    DayZChatRelay.Stop(_serverId);
                }

                ChatRconText.Text = DayZChatRelay.Describe(_serverId);
                StatusText.Text = "Game chat is not linked. RCon stays up while the server is running.";
                return;
            }

            try
            {
                BattlEyeRConInfo info = DayZChatRelay.Prepare(_serverId);
                ChatRconText.Text = info.Detail;
                if (main != null && !info.WroteFile)
                {
                    main.RefreshDayZChat(_serverId);
                }
                else
                {
                    DayZChatRelay.Stop(_serverId);
                }

                StatusText.Text = info.WroteFile
                    ? "Saved. " + info.Detail
                    : "Saved. Messages in that channel go into the game, and game chat is posted back there.";
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void LoadSchedule()
        {
            ServerToolsOptions options = ServerToolsOptions.Load(_serverId);
            UpdateModsBox.IsChecked = options.UpdateModsBeforeRestart;
            BackupBeforeModsBox.IsChecked = options.BackupBeforeModUpdate;
            WarningsBox.IsChecked = options.RestartWarnings;
        }

        private void SaveSchedule_Click(object sender, RoutedEventArgs e)
        {
            ServerToolsOptions options = ServerToolsOptions.Load(_serverId);
            options.UpdateModsBeforeRestart = UpdateModsBox.IsChecked == true;
            options.BackupBeforeModUpdate = BackupBeforeModsBox.IsChecked == true;
            options.RestartWarnings = WarningsBox.IsChecked == true;
            options.Save(_serverId);
            StatusText.Text = options.UpdateModsBeforeRestart
                ? (options.BackupBeforeModUpdate
                    ? "Saved. The next scheduled restart will back up the server and update outdated mods first."
                    : "Saved. The next scheduled restart will update outdated mods without a backup.")
                : "Saved. Scheduled restarts will not update mods.";
        }

        private SettingEditor Find(string key)
        {
            foreach (SettingEditor editor in _editors)
            {
                if (editor.Setting.Key == key)
                {
                    return editor;
                }
            }

            return null;
        }

        private string ValueOr(string key, string fallback)
        {
            SettingEditor editor = Find(key);
            if (editor == null)
            {
                return fallback;
            }

            string value = editor.Current().Trim();
            return value.Length == 0 ? fallback : value;
        }

        private bool On(string key)
        {
            SettingEditor editor = Find(key);
            return editor != null && editor.Box != null && editor.Box.IsChecked == true;
        }

        private static int ParsePort(string value)
        {
            int port;
            return int.TryParse((value ?? string.Empty).Trim(), out port) ? port : 0;
        }

        private static string FormatTime(TimeSpan time)
        {
            if (time.TotalHours >= 1)
            {
                return (int)time.TotalHours + "h " + time.Minutes.ToString("00") + "m";
            }

            return time.Minutes + "m " + time.Seconds.ToString("00") + "s";
        }

        private void LoadRcon()
        {
            RconMinutes.Text = "1440";
            if (DayZChatRelay.IsLoggedIn(_serverId))
            {
                RconStatus.Text = "Connected. Refresh to load players. The number changes when someone reconnects, so refresh again before a kick or a ban.";
                return;
            }

            var main = Owner as MainWindow;
            ServerSnapshot snap = main == null ? null : main.GetServerSnapshot(_serverId);
            RconStatus.Text = snap != null && snap.Started
                ? "Waiting for BattlEye. " + DayZChatRelay.Describe(_serverId)
                : "RCon connects when this server is running. " + DayZChatRelay.Describe(_serverId);
        }

        private async void RconRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_rconBusy)
            {
                StatusText.Text = "Wait for the last RCon command to finish.";
                return;
            }

            _rconBusy = true;
            try
            {
                RconStatus.Text = "Asking BattlEye.";
                RconCommandResult players = await DayZChatRelay.CommandAsync(_serverId, "players");
                if (!players.Sent)
                {
                    RconOutput.Text = players.Text;
                    RconStatus.Text = players.Text;
                    RconPlayerGrid.ItemsSource = null;
                    RconBanGrid.ItemsSource = null;
                    return;
                }

                RconCommandResult bans = await DayZChatRelay.CommandAsync(_serverId, "bans");
                Note(players);
                Note(bans);
                List<RconPlayer> people = DayZRcon.ParsePlayers(players.Text);
                List<RconBan> list = DayZRcon.ParseBans(bans.Text);
                RconPlayerGrid.ItemsSource = people;
                RconBanGrid.ItemsSource = list;
                RconOutput.Text = players.Text + Environment.NewLine + Environment.NewLine + bans.Text;
                RconStatus.Text = people.Count + " online in the RCon list. " + list.Count + " BattlEye ban" + (list.Count == 1 ? "" : "s") + ". Refresh again before a kick or a ban.";
            }
            finally
            {
                _rconBusy = false;
            }
        }

        private async void RconKick_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer row = ((FrameworkElement)sender).DataContext as RconPlayer;
            if (row == null)
            {
                return;
            }

            string reason = (RconReason.Text ?? string.Empty).Trim();
            string command = "kick " + row.Slot.ToString(CultureInfo.InvariantCulture);
            if (reason.Length > 0)
            {
                command += " " + DayZRcon.Clean(reason);
            }

            RconCommandResult kicked = await Run(command);
            if (kicked != null)
            {
                await RefreshLists();
                StatusText.Text = kicked.Text;
            }
        }

        private async void RconBan_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer row = ((FrameworkElement)sender).DataContext as RconPlayer;
            if (row == null)
            {
                return;
            }

            int minutes;
            if (!int.TryParse((RconMinutes.Text ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) || minutes < 0 || minutes > 525600)
            {
                StatusText.Text = "Ban minutes should be a number from 0 to 525600. 0 is permanent.";
                return;
            }

            string reason = (RconReason.Text ?? string.Empty).Trim();
            string command = "ban " + row.Slot.ToString(CultureInfo.InvariantCulture) + " " + minutes.ToString(CultureInfo.InvariantCulture);
            if (reason.Length > 0)
            {
                command += " " + DayZRcon.Clean(reason);
            }

            RconCommandResult banned = await Run(command);
            if (banned != null)
            {
                await RefreshLists();
                StatusText.Text = banned.Text;
            }
        }

        private async void RconTell_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer row = ((FrameworkElement)sender).DataContext as RconPlayer;
            if (row == null)
            {
                return;
            }

            string text = DayZRcon.Clean(RconTell.Text);
            if (text.Length == 0)
            {
                StatusText.Text = "Type the message to send to that player.";
                return;
            }

            await Run("say " + row.Slot.ToString(CultureInfo.InvariantCulture) + " " + text);
        }

        private async void RconRemoveBan_Click(object sender, RoutedEventArgs e)
        {
            var row = RconBanGrid.SelectedItem as RconBan;
            if (row == null)
            {
                StatusText.Text = "Select a BattlEye ban first. Refresh if the numbers look old.";
                return;
            }

            if (await Run("removeBan " + row.Slot.ToString(CultureInfo.InvariantCulture)) is RconCommandResult removed)
            {
                await RefreshLists();
                StatusText.Text = removed.Text;
            }
        }

        private async void RconLock_Click(object sender, RoutedEventArgs e)
        {
            await Run("#lock");
        }

        private async void RconUnlock_Click(object sender, RoutedEventArgs e)
        {
            await Run("#unlock");
        }

        private async void RconShutdown_Click(object sender, RoutedEventArgs e)
        {
            await ShutdownServer();
        }

        private void RconCommand_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                RconSend_Click(sender, e);
            }
        }

        private async void RconSend_Click(object sender, RoutedEventArgs e)
        {
            if (DayZRcon.IsShutdown(RconCommand.Text))
            {
                await ShutdownServer();
                return;
            }

            await Run(RconCommand.Text);
        }

        private async Task ShutdownServer()
        {
            var main = Owner as MainWindow;
            if (main == null)
            {
                StatusText.Text = "The main window is not available.";
                return;
            }

            MessageBoxResult choice = MessageBox.Show(
                this,
                "Shut the DayZ server down? The game saves characters, then WindowsGSM marks it stopped. If it does not exit, the process is closed.",
                "Shut down",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Warning);
            if (choice != MessageBoxResult.OK)
            {
                return;
            }

            StatusText.Text = "Asking DayZ to save and stop.";
            await main.StopDayZFromTools(_serverId);
            RconStatus.Text = "Stop finished. RCon connects again the next time the server is online.";
            StatusText.Text = "Stop finished.";
        }

        private async Task<RconCommandResult> Run(string command)
        {
            if (_rconBusy)
            {
                StatusText.Text = "Wait for the last RCon command to finish.";
                return null;
            }

            _rconBusy = true;
            try
            {
                RconCommandResult result = await DayZChatRelay.CommandAsync(_serverId, command);
                Note(result);
                RconOutput.Text = result.Text;
                StatusText.Text = result.Sent ? "RCon answered." : result.Text;
                return result.Sent ? result : null;
            }
            finally
            {
                _rconBusy = false;
            }
        }

        private async Task RefreshLists()
        {
            RconCommandResult players = await DayZChatRelay.CommandAsync(_serverId, "players");
            RconCommandResult bans = await DayZChatRelay.CommandAsync(_serverId, "bans");
            RconPlayerGrid.ItemsSource = DayZRcon.ParsePlayers(players.Text);
            RconBanGrid.ItemsSource = DayZRcon.ParseBans(bans.Text);
            RconOutput.Text = players.Text + Environment.NewLine + Environment.NewLine + bans.Text;
        }

        private void Note(RconCommandResult result)
        {
            var main = Owner as MainWindow;
            if (main == null || result == null)
            {
                return;
            }

            string text = result.Text ?? string.Empty;
            main.Log(_serverId, "[RCon] " + (text.Length <= 300 ? text : "Reply is " + text.Length + " characters, shown in DayZ Tools."));
        }

        private sealed class SettingEditor
        {
            public DayZSetting Setting;
            public StackPanel Panel;
            public TextBlock Header;
            public string Loaded;
            public bool Present;
            public TextBox Text;
            public CheckBox Box;
            public ComboBox Choice;

            public string Current()
            {
                if (Box != null)
                {
                    if (Box.IsChecked == null)
                    {
                        return string.Empty;
                    }

                    bool on = Box.IsChecked == true;
                    if (Setting.Kind == DayZValueKind.BoolTF)
                    {
                        return on ? "true" : "false";
                    }

                    return on ? "1" : "0";
                }

                if (Choice != null)
                {
                    return Choice.SelectedItem == null ? string.Empty : Choice.SelectedItem.ToString();
                }

                return Text == null ? string.Empty : Text.Text ?? string.Empty;
            }

            public bool Changed()
            {
                if (Box != null && Box.IsThreeState)
                {
                    bool hadValue = !string.IsNullOrWhiteSpace(Loaded);
                    bool hasValue = Box.IsChecked != null;
                    if (!hadValue && !hasValue)
                    {
                        return false;
                    }

                    if (hadValue != hasValue)
                    {
                        return true;
                    }
                }

                if (Setting.Kind == DayZValueKind.Bool01 || Setting.Kind == DayZValueKind.BoolTF || Setting.Kind == DayZValueKind.LaunchBool)
                {
                    return DayZConfigFile.IsTrue(Current()) != DayZConfigFile.IsTrue(Loaded);
                }

                return !string.Equals(Current().Trim(), (Loaded ?? string.Empty).Trim(), StringComparison.Ordinal);
            }

            public void Set(string value)
            {
                if (Box != null)
                {
                    if (Box.IsThreeState && string.IsNullOrWhiteSpace(value))
                    {
                        Box.IsChecked = null;
                        return;
                    }

                    Box.IsChecked = DayZConfigFile.IsTrue(value);
                    return;
                }

                if (Choice != null)
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        Choice.SelectedIndex = -1;
                        return;
                    }

                    if (!Choice.Items.Contains(value))
                    {
                        Choice.Items.Add(value);
                    }

                    Choice.SelectedItem = value;
                    return;
                }

                if (Text != null)
                {
                    Text.Text = value ?? string.Empty;
                }
            }
        }
    }

    public sealed class BanRow
    {
        public string SteamId { get; set; }
        public string Reason { get; set; }
    }

    public sealed class PlayerRow
    {
        public string Name { get; set; }
        public string Score { get; set; }
        public string Time { get; set; }
    }
}
