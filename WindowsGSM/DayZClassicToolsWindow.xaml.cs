using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MahApps.Metro.Controls.Dialogs;
using MahApps.Metro.Controls;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.GameServer;

namespace WindowsGSM
{
    public partial class DayZClassicToolsWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly string _game;
        private readonly bool _epoch;
        private readonly List<ModRow> _mods = new List<ModRow>();
        private readonly List<SettingEditor> _editors = new List<SettingEditor>();
        private readonly List<TextBlock> _headers = new List<TextBlock>();
        private bool _rconBusy;
        private bool _modsBusy;

        public string ServerId { get { return _serverId; } }

        public void ReloadFromDisk()
        {
            LoadAll();
            LoadClassicEconomy();
            StatusText.Text = "Reloaded. Edit Config saved the shared ports, mission, and launch line.";
        }

        public DayZClassicToolsWindow(string serverId, string serverName, bool epoch)
        {
            _serverId = serverId;
            _epoch = epoch;
            _game = epoch ? DAYZEPOCH.FullName : DAYZMOD.FullName;
            InitializeComponent();
            if (!_epoch)
            {
                FileBugButton.Visibility = Visibility.Collapsed;
            }

            Title = (epoch ? "DayZ Epoch Tools - " : "DayZ Mod Tools - ") + serverName;
            BuildSettings();
            ModsHint.Text = epoch
                ? "The official Epoch client loads first. Checked packs load after it, and @DayZ_Epoch_Server loads last. Panthera, Lingor, Namalsk, Taviana, and Sahrani download their Epoch mission into MPMissions. One checked map becomes the selected mission. More than one leaves Chernarus selected until you change it in Settings."
                : "Checked packs load after @hive and @dayz. DayZ Origins is listed twice because both versions are still published. A pack with no key stays off the mod line unless you allow those packs. A map still needs its own mission in MPMissions. Chernarus stays the mission until you change it in Settings.";
            LoadAll();
            Loaded += async (sender, args) => await LoadCatalogAsync();
            LoadRconStatus();
            LoadClassicEconomy();
            LogBox.Text = ClassicServer.LatestLog(_serverId, _game);
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            StatusText.Text = "Reloaded from the config.";
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            string problem = ValidateSettings();
            if (problem != null)
            {
                StatusText.Text = problem;
                return;
            }

            WriteSettings(false);
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            string mission = _epoch ? "DayZ_Epoch_11.Chernarus" : "dayz.chernarus";
            MessageBoxResult choice = MessageBox.Show(
                this,
                "Reset this server's config to the stock file?\n\nThe join password is cleared. The admin password stays, because BattlEye RCon and #login use it. The mission becomes " + mission + ". Lines that are not in the stock file are removed.\n\nThe server name, game port, and player slots stay.",
                "Reset to stock",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (choice != MessageBoxResult.Yes)
            {
                return;
            }

            WriteSettings(true);
        }

        private void SaveHive_Click(object sender, RoutedEventArgs e)
        {
            ClassicServer.WriteHive(
                ClassicServer.HivePath(_serverId, _game),
                HiveLocalBox.IsChecked == true,
                HiveHostBox.Text,
                HivePortBox.Text,
                HiveDatabaseBox.Text,
                HiveUserBox.Text,
                HivePasswordBox.Text);
            StatusText.Text = "Hive login saved. Restart the server so the game picks it up.";
        }

        private void SaveMods_Click(object sender, RoutedEventArgs e)
        {
            if (!SaveModList())
            {
                return;
            }

            StatusText.Text = "Mod list saved. The next start downloads anything that is not on disk yet. Restart after a download.";
            ModsStatus.Text = StatusText.Text;
        }

        private async void DownloadMods_Click(object sender, RoutedEventArgs e)
        {
            if (_modsBusy || !SaveModList())
            {
                return;
            }

            _modsBusy = true;
            try
            {
                ModsStatus.Text = "Downloading checked packs.";
                string root = ServerPath.GetServersServerFiles(_serverId);
                DayZClassicMods.Loaded loaded = await DayZClassicMods.Apply(_serverId, root, DayZClassicMods.ListPath(_serverId, ClassicServer.IsEpoch(_game)));
                RefreshDisk();
                ModsStatus.Text = string.IsNullOrWhiteSpace(loaded.Notice) ? "Download finished." : loaded.Notice;
                StatusText.Text = ModsStatus.Text;
            }
            finally
            {
                _modsBusy = false;
            }
        }

        private bool SaveModList()
        {
            if (_mods.Count == 0)
            {
                StatusText.Text = "The DayZ Launcher list is not loaded yet.";
                return false;
            }

            var lines = new List<string>();
            foreach (ModRow row in _mods)
            {
                if (row.Enabled)
                {
                    lines.Add(row.Line);
                }
            }

            bool allow = AllowUnsignedBox.IsChecked == true;
            string path = DayZClassicMods.ListPath(_serverId, ClassicServer.IsEpoch(_game));
            DayZClassicMods.WriteSelection(path, lines, allow);
            string config = ClassicServer.ConfigPath(_serverId, _game);
            string signatures = allow ? "0" : "2";
            SetEditor("verifySignatures", signatures);
            if (File.Exists(config))
            {
                ClassicServer.SetText(config, "verifySignatures", signatures, false);
            }

            return true;
        }

        private async Task LoadCatalogAsync()
        {
            ModsStatus.Text = "Loading the DayZ Launcher list.";
            string path = DayZClassicMods.ListPath(_serverId, ClassicServer.IsEpoch(_game));
            AllowUnsignedBox.IsChecked = DayZClassicMods.AllowUnsigned(path);
            List<string> enabled = DayZClassicMods.ReadEnabled(path);
            List<DayZClassicMods.LauncherPack> packs = await DayZClassicMods.CatalogAsync();
            if (packs.Count == 0)
            {
                ModsStatus.Text = "The DayZ Launcher list could not be reached.";
                return;
            }

            string root = ServerPath.GetServersServerFiles(_serverId);
            _mods.Clear();
            foreach (DayZClassicMods.LauncherPack pack in packs)
            {
                var notes = new List<string>();
                if (!pack.HasKey)
                {
                    notes.Add("No signature key. Stays off the mod line until you allow packs with no key.");
                }

                if (pack.Map && ClassicServer.IsEpoch(_game) && DayZClassicMissions.KnownMap(pack.Folder))
                {
                    notes.Add("This map's Epoch mission is downloaded into MPMissions.");
                }
                else if (pack.Map)
                {
                    notes.Add("A mission inside this pack is copied into MPMissions. One map selects that mission. More than one leaves Chernarus selected until Settings chooses one.");
                }

                _mods.Add(new ModRow
                {
                    Enabled = IsChecked(pack, packs, enabled),
                    Name = pack.Name,
                    Version = pack.Version,
                    Size = SizeText(pack.Bytes),
                    Key = pack.HasKey ? "Yes" : "No",
                    Disk = Directory.Exists(Path.Combine(root, "@" + pack.Folder)) ? "Yes" : "No",
                    Note = string.Join(" ", notes),
                    Line = pack.Line.Trim(),
                    Folder = pack.Folder
                });
            }

            ModsGrid.ItemsSource = null;
            ModsGrid.ItemsSource = _mods;
            ModsStatus.Text = packs.Count.ToString(CultureInfo.InvariantCulture) + " packs on the DayZ Launcher list.";
        }

        private void RefreshDisk()
        {
            string root = ServerPath.GetServersServerFiles(_serverId);
            foreach (ModRow row in _mods)
            {
                row.Disk = Directory.Exists(Path.Combine(root, "@" + row.Folder)) ? "Yes" : "No";
            }
        }

        private static bool IsChecked(DayZClassicMods.LauncherPack pack, List<DayZClassicMods.LauncherPack> packs, List<string> enabled)
        {
            foreach (string line in enabled)
            {
                if (line.Equals(pack.Line.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                if (!line.Equals(pack.Name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                DayZClassicMods.LauncherPack best = pack;
                foreach (DayZClassicMods.LauncherPack other in packs)
                {
                    if (other.Name.Equals(pack.Name, StringComparison.OrdinalIgnoreCase) && CompareVersion(other.Version, best.Version) > 0)
                    {
                        best = other;
                    }
                }

                if (ReferenceEquals(best, pack))
                {
                    return true;
                }
            }

            return false;
        }

        private static int CompareVersion(string left, string right)
        {
            string[] a = (left ?? string.Empty).Split('.');
            string[] b = (right ?? string.Empty).Split('.');
            int count = a.Length > b.Length ? a.Length : b.Length;
            for (int i = 0; i < count; i++)
            {
                int av = 0;
                int bv = 0;
                if (i < a.Length)
                {
                    int.TryParse(a[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out av);
                }

                if (i < b.Length)
                {
                    int.TryParse(b[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out bv);
                }

                if (av != bv)
                {
                    return av.CompareTo(bv);
                }
            }

            return 0;
        }

        private static string SizeText(long bytes)
        {
            if (bytes >= 1024L * 1024L * 1024L)
            {
                return (bytes / (1024d * 1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            }

            return (bytes / (1024d * 1024d)).ToString("0", CultureInfo.InvariantCulture) + " MB";
        }

        private void RunCheck_Click(object sender, RoutedEventArgs e)
        {
            CheckOutput.Text = string.Join(System.Environment.NewLine, ClassicServer.Check(_serverId, _game));
            StatusText.Text = "Start check finished.";
        }

        private void ReadLog_Click(object sender, RoutedEventArgs e)
        {
            LogBox.Text = ClassicServer.LatestLog(_serverId, _game);
            StatusText.Text = "Log loaded.";
        }

        private async void FileBug_Click(object sender, RoutedEventArgs e)
        {
            if (!_epoch)
            {
                return;
            }

            List<EpochBug.Report> reports = EpochBug.Pending(_serverId);
            if (reports.Count == 0)
            {
                StatusText.Text = "No new in-game bug reports.";
                return;
            }

            BugReport.Text issue = EpochBug.ToGitHub(MainWindow.WGSM_VERSION, reports);
            bool copied = false;
            try
            {
                if (!string.IsNullOrEmpty(issue.ZipPath) && File.Exists(issue.ZipPath))
                {
                    var files = new System.Collections.Specialized.StringCollection();
                    files.Add(issue.ZipPath);
                    Clipboard.SetFileDropList(files);
                    copied = true;
                }
            }
            catch
            {
            }

            string count = reports.Count.ToString(CultureInfo.InvariantCulture);
            string note = copied
                ? count + " in-game bug reports are in the log zip. On the GitHub page, click the text and press Ctrl+V."
                : "The log zip could not be copied. The GitHub page will still open.";
            await this.ShowMessageAsync("File on GitHub", note);
            if (copied)
            {
                foreach (EpochBug.Report report in reports)
                {
                    EpochBug.MarkFiled(_serverId, report.Key);
                }
            }

            try
            {
                Process.Start(issue.Url);
            }
            catch
            {
            }

            StatusText.Text = "Opened the GitHub form with " + count + " reports.";
        }

        private void LoadAll()
        {
            LoadSettings();
            Dictionary<string, string> hive = ClassicServer.ReadHive(ClassicServer.HivePath(_serverId, _game));
            HiveLocalBox.IsChecked = !hive.ContainsKey("Local") || hive["Local"].Trim() != "0";
            HiveHostBox.Text = Value(hive, "Host", "127.0.0.1");
            HivePortBox.Text = Value(hive, "Port", "3316");
            HiveDatabaseBox.Text = Value(hive, "Database", ClassicServer.IsEpoch(_game) ? "epoch" : "dayzmod");
            HiveUserBox.Text = Value(hive, "Username", ClassicServer.IsEpoch(_game) ? "epoch" : "dayzhivemind");
            HivePasswordBox.Text = Value(hive, "Password", string.Empty);
        }

        private void LoadRconStatus()
        {
            int port;
            string password;
            if (ClassicRcon.TryRead(_serverId, _game, out port, out password))
            {
                RconStatus.Text = "RCon is UDP " + port.ToString(CultureInfo.InvariantCulture) + " after the next start. Kick, ban, and shutdown use it. The password stays in BattlEye\\BEServer.cfg.";
            }
            else
            {
                RconStatus.Text = "RCon is written the next time the server starts.";
            }
        }

        private async void RconRefresh_Click(object sender, RoutedEventArgs e)
        {
            await RunRcon(new[] { "players", "bans" }, true);
        }

        private async void RconLock_Click(object sender, RoutedEventArgs e)
        {
            await RunRcon(new[] { "#lock" }, false);
        }

        private async void RconUnlock_Click(object sender, RoutedEventArgs e)
        {
            await RunRcon(new[] { "#unlock" }, false);
        }

        private async void RconShutdown_Click(object sender, RoutedEventArgs e)
        {
            var main = Owner as MainWindow;
            if (main == null)
            {
                return;
            }

            await main.SendCommandById(_serverId, "#shutdown", "0", "DayZ Classic Tools");
            StatusText.Text = "Shutdown sent.";
        }

        private async void RconSend_Click(object sender, RoutedEventArgs e)
        {
            await RunRcon(new[] { RconCommand.Text }, false);
        }

        private async void RconCommand_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                await RunRcon(new[] { RconCommand.Text }, false);
            }
        }

        private async void RconKick_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer player = PlayerFrom(sender);
            if (player == null)
            {
                return;
            }

            string reason = string.IsNullOrWhiteSpace(RconReason.Text) ? string.Empty : " " + RconReason.Text.Trim();
            await RunRcon(new[] { "kick " + player.Slot.ToString(CultureInfo.InvariantCulture) + reason }, false);
        }

        private async void RconBan_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer player = PlayerFrom(sender);
            if (player == null)
            {
                return;
            }

            string minutes = string.IsNullOrWhiteSpace(RconMinutes.Text) ? "0" : RconMinutes.Text.Trim();
            string reason = string.IsNullOrWhiteSpace(RconReason.Text) ? string.Empty : " " + RconReason.Text.Trim();
            await RunRcon(new[] { "ban " + player.Slot.ToString(CultureInfo.InvariantCulture) + " " + minutes + reason }, false);
        }

        private async void RconTell_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer player = PlayerFrom(sender);
            if (player == null || string.IsNullOrWhiteSpace(RconTell.Text))
            {
                return;
            }

            await RunRcon(new[] { "say " + player.Slot.ToString(CultureInfo.InvariantCulture) + " " + RconTell.Text.Trim() }, false);
        }

        private async void RconRemoveBan_Click(object sender, RoutedEventArgs e)
        {
            var ban = RconBanGrid.SelectedItem as RconBan;
            if (ban == null)
            {
                return;
            }

            await RunRcon(new[] { "removeBan " + ban.Slot.ToString(CultureInfo.InvariantCulture) }, false);
        }

        private RconPlayer PlayerFrom(object sender)
        {
            var button = sender as Button;
            if (button == null)
            {
                return null;
            }

            return button.DataContext as RconPlayer;
        }

        private async Task RunRcon(string[] commands, bool fillGrids)
        {
            if (_rconBusy)
            {
                return;
            }

            _rconBusy = true;
            try
            {
                List<RconCommandResult> results = await ClassicRcon.CommandsAsync(_serverId, _game, commands);
                var output = new StringBuilder();
                foreach (RconCommandResult result in results)
                {
                    if (output.Length > 0)
                    {
                        output.AppendLine();
                    }

                    output.Append(result.Text);
                }

                RconOutput.Text = output.ToString().Trim();
                if (fillGrids && results.Count >= 2)
                {
                    RconPlayerGrid.ItemsSource = DayZRcon.ParsePlayers(results[0].Text);
                    RconBanGrid.ItemsSource = DayZRcon.ParseBans(results[1].Text);
                }

                StatusText.Text = results.Count > 0 && results[0].Sent ? "RCon answered." : "RCon did not complete.";
            }
            finally
            {
                _rconBusy = false;
            }
        }

        private void BuildSettings()
        {
            string group = null;
            TextBlock header = null;
            foreach (ClassicSettings.Item setting in ClassicSettings.All)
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
                if (setting.Kind != ClassicSettings.Kind.Port && !setting.Stock(_epoch))
                {
                    var badge = new System.Windows.Documents.Run("   Not in the stock file")
                    {
                        FontStyle = FontStyles.Italic,
                        FontWeight = FontWeights.Normal
                    };
                    badge.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "MahApps.Brushes.Accent");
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
                if (setting.Kind == ClassicSettings.Kind.Bool)
                {
                    editor.Box = new CheckBox { Content = "On" };
                    if (!setting.Stock(_epoch))
                    {
                        editor.Box.IsThreeState = true;
                        editor.Box.ToolTip = "A square means this line is not in the file. Click to turn it on or off.";
                    }

                    panel.Children.Add(editor.Box);
                }
                else if (setting.Kind != ClassicSettings.Kind.Port)
                {
                    bool multiline = setting.Kind == ClassicSettings.Kind.Motd || setting.Kind == ClassicSettings.Kind.Script;
                    editor.Text = new TextBox { MinHeight = multiline ? 72 : 26, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap };
                    if (setting.Kind == ClassicSettings.Kind.Number || setting.Kind == ClassicSettings.Kind.Decimal)
                    {
                        editor.Text.Width = 160;
                        editor.Text.HorizontalAlignment = HorizontalAlignment.Left;
                    }

                    if (!setting.Stock(_epoch))
                    {
                        TextBoxHelper.SetWatermark(editor.Text, "Leave empty to leave this line out of the file");
                    }

                    panel.Children.Add(editor.Text);
                }
                else
                {
                    editor.Text = new TextBox { Height = 26, Width = 120, HorizontalAlignment = HorizontalAlignment.Left };
                    panel.Children.Add(editor.Text);
                    editor.Derived = new TextBlock { Opacity = 0.85, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                    panel.Children.Add(editor.Derived);
                    editor.Text.TextChanged += (sender, args) => ShowDerived(editor);
                }

                _editors.Add(editor);
                SettingsStack.Children.Add(panel);
            }
        }

        private void LoadSettings()
        {
            var config = new ServerConfig(_serverId);
            string path = ClassicServer.ConfigPath(_serverId, _game);
            int gamePort = Dedicated.Number(config.ServerPort, _epoch ? 2302 : 2302);
            int stored = Dedicated.Number(config.ServerQueryPort, 0);
            int query = ClassicServer.ResolveQuery(gamePort, stored);
            foreach (SettingEditor editor in _editors)
            {
                string loaded = ShownValue(editor.Setting, config, path, gamePort);
                editor.Loaded = loaded ?? string.Empty;
                editor.Present = Present(editor.Setting, path);
                editor.Set(editor.Loaded);
            }

            SettingEditor portEditor = Editor("gamePort");
            if (portEditor != null)
            {
                ShowDerived(portEditor);
            }

            string note = ClassicServer.LiftNote(gamePort, stored, query);
            if (!string.IsNullOrWhiteSpace(note))
            {
                StatusText.Text = note;
            }
        }

        private string ShownValue(ClassicSettings.Item setting, ServerConfig config, string path, int gamePort)
        {
            switch (setting.Key)
            {
                case "gamePort":
                    return gamePort.ToString(CultureInfo.InvariantCulture);
                case "hostname":
                    return First(ClassicServer.ReadValue(path, "hostname"), config.ServerName);
                case "passwordAdmin":
                    return First(ClassicServer.ReadValue(path, "passwordAdmin"), Dedicated.ReadSecret(ClassicServer.AdminPath(_serverId, _game)));
                case "maxPlayers":
                    return First(ClassicServer.ReadValue(path, "maxPlayers"), config.ServerMaxPlayer);
                case "template":
                    return First(ClassicServer.ReadValue(path, "template"), config.ServerMap);
                case "motd":
                    return ClassicServer.ReadMotd(path);
            }

            string value = ClassicServer.ReadValue(path, setting.Key);
            if (value != null)
            {
                return value;
            }

            if (!setting.Stock(_epoch))
            {
                return string.Empty;
            }

            return setting.Fallback(_epoch) ?? string.Empty;
        }

        private bool Present(ClassicSettings.Item setting, string path)
        {
            if (setting.Key == "gamePort" || setting.Key == "hostname" || setting.Key == "maxPlayers")
            {
                return true;
            }

            if (setting.Key == "motd")
            {
                return ClassicServer.ReadMotd(path).Length > 0;
            }

            return ClassicServer.ReadValue(path, setting.Key) != null;
        }

        private void WriteSettings(bool reset)
        {
            string config = ClassicServer.ConfigPath(_serverId, _game);
            if (!File.Exists(config))
            {
                StatusText.Text = Path.GetFileName(config) + " is not written yet. Start the server once, then save.";
                return;
            }

            var configData = new ServerConfig(_serverId);
            int gamePort = Dedicated.Number(configData.ServerPort, 2302);
            int slots = Dedicated.Number(configData.ServerMaxPlayer, 50);
            string hostname = configData.ServerName;
            string mission = configData.ServerMap;
            bool keptEmptyMission = false;
            Dictionary<string, string> overlay = null;
            if (!reset)
            {
                SettingEditor portEditor = Editor("gamePort");
                SettingEditor slotEditor = Editor("maxPlayers");
                SettingEditor nameEditor = Editor("hostname");
                SettingEditor missionEditor = Editor("template");
                keptEmptyMission = missionEditor != null && missionEditor.Present && missionEditor.Changed() && missionEditor.Current().Trim().Length == 0;
                int.TryParse(portEditor.Current().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort);
                int.TryParse(slotEditor.Current().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out slots);
                hostname = (nameEditor.Current() ?? string.Empty).Replace("\"", string.Empty).Trim();
                mission = (missionEditor.Current() ?? string.Empty).Replace("\"", string.Empty).Trim();
                overlay = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                bool writeAll = WriteAllBox.IsChecked == true;
                foreach (SettingEditor editor in _editors)
                {
                    if (editor.Setting.Kind == ClassicSettings.Kind.Port)
                    {
                        continue;
                    }

                    string current = (editor.Current() ?? string.Empty).Replace("\r", string.Empty).Trim();
                    if (editor.Setting.Kind != ClassicSettings.Kind.Motd && editor.Setting.Kind != ClassicSettings.Kind.Script)
                    {
                        current = current.Replace("\"", string.Empty).Replace("\n", string.Empty).Trim();
                    }

                    bool structural = editor.Setting.Kind == ClassicSettings.Kind.Bool || editor.Setting.Kind == ClassicSettings.Kind.Number || editor.Setting.Kind == ClassicSettings.Kind.Decimal;
                    bool write = editor.Present || editor.Changed() || (writeAll && structural && current.Length > 0);
                    if (current.Length == 0 && !editor.Setting.Stock(_epoch))
                    {
                        write = editor.Present && editor.Changed();
                    }

                    if (!write)
                    {
                        continue;
                    }

                    overlay[editor.Setting.Key] = current;
                }
            }

            if (string.IsNullOrWhiteSpace(hostname))
            {
                hostname = _epoch ? "DayZ Epoch" : "DayZ Mod";
            }

            int query = ClassicServer.ResolveQuery(gamePort, 0);
            string admin = Dedicated.ReadSecret(ClassicServer.AdminPath(_serverId, _game));
            if (!reset && overlay != null && overlay.ContainsKey("passwordAdmin") && overlay["passwordAdmin"].Trim().Length > 0)
            {
                admin = overlay["passwordAdmin"].Trim();
                Dedicated.WriteSecret(ClassicServer.AdminPath(_serverId, _game), admin);
            }

            string body = ClassicSettings.Compose(_epoch, config, hostname, slots, gamePort, query, admin, mission, overlay, reset);
            File.WriteAllText(config, body, new UTF8Encoding(false));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerName, hostname);
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerPort, gamePort.ToString(CultureInfo.InvariantCulture));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerQueryPort, query.ToString(CultureInfo.InvariantCulture));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMaxPlayer, slots.ToString(CultureInfo.InvariantCulture));
            if (!reset && !string.IsNullOrWhiteSpace(mission))
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, mission);
            }

            if (reset)
            {
                string stockMission = _epoch ? "DayZ_Epoch_11.Chernarus" : "dayz.chernarus";
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, stockMission);
            }

            var main = Owner as MainWindow;
            if (main != null)
            {
                main.ApplyClassicFromTools(_serverId);
            }

            LoadSettings();
            string keptMission = keptEmptyMission
                ? " The mission box was empty, so the mission already in the file was kept."
                : string.Empty;
            StatusText.Text = reset
                ? "Settings are back to the stock file. The server name, game port, player slots, and admin password were kept. Restart the server before this applies."
                : "Saved. Query UDP " + query.ToString(CultureInfo.InvariantCulture) + ", Steam UDP " + (gamePort + 2).ToString(CultureInfo.InvariantCulture) + ", RCon UDP " + ClassicServer.RconPort(gamePort).ToString(CultureInfo.InvariantCulture) + ". Restart the server before this applies." + keptMission;
        }

        private string ValidateSettings()
        {
            foreach (SettingEditor editor in _editors)
            {
                string current = editor.Current().Trim();
                if (current.Length == 0)
                {
                    continue;
                }

                if (editor.Setting.Kind == ClassicSettings.Kind.Number || editor.Setting.Kind == ClassicSettings.Kind.Port)
                {
                    if (!Regex.IsMatch(current, @"^\d+$"))
                    {
                        return editor.Setting.Label + " needs a whole number.";
                    }
                }

                if (editor.Setting.Kind == ClassicSettings.Kind.Decimal && !Regex.IsMatch(current, @"^\d+(\.\d+)?$"))
                {
                    return editor.Setting.Label + " needs a number such as 0.33.";
                }
            }

            int gamePort;
            int slots;
            if (!int.TryParse(Editor("gamePort").Current().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort) || gamePort < 1 || gamePort > 65535)
            {
                return "The game port has to be from 1 to 65535.";
            }

            if (!int.TryParse(Editor("maxPlayers").Current().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out slots) || slots < 1 || slots > 999)
            {
                return "Max players has to be a number.";
            }

            return null;
        }

        private void SettingsSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = SettingsSearchBox.Text.Trim();
            var visible = new HashSet<TextBlock>();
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
                    visible.Add(editor.Header);
                }
            }

            foreach (TextBlock header in _headers)
            {
                header.Visibility = visible.Contains(header) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void ShowDerived(SettingEditor editor)
        {
            if (editor.Derived == null)
            {
                return;
            }

            int gamePort;
            if (!int.TryParse(editor.Text.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort))
            {
                editor.Derived.Text = "Query, Steam, and BattlEye RCon follow the game port.";
                return;
            }

            int query = ClassicServer.ResolveQuery(gamePort, 0);
            editor.Derived.Text = "Query UDP " + query.ToString(CultureInfo.InvariantCulture) + ". Arma 2 uses this port, and the log calls it Steam Query Port. Steam UDP " + (gamePort + ClassicServer.SteamOffset(_game)).ToString(CultureInfo.InvariantCulture) + ". BattlEye RCon UDP " + ClassicServer.RconPort(gamePort).ToString(CultureInfo.InvariantCulture) + ".";
        }

        private void SetEditor(string key, string value)
        {
            SettingEditor editor = Editor(key);
            if (editor == null)
            {
                return;
            }

            editor.Loaded = value ?? string.Empty;
            editor.Present = !string.IsNullOrEmpty(value);
            editor.Set(editor.Loaded);
        }

        private SettingEditor Editor(string key)
        {
            foreach (SettingEditor editor in _editors)
            {
                if (editor.Setting.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return editor;
                }
            }

            return null;
        }

        private static string First(string primary, string fallback)
        {
            return string.IsNullOrWhiteSpace(primary) ? (fallback ?? string.Empty) : primary;
        }

        private static string Value(Dictionary<string, string> values, string key, string fallback)
        {
            string found;
            if (values != null && values.TryGetValue(key, out found) && !string.IsNullOrWhiteSpace(found))
            {
                return found;
            }

            return fallback;
        }

        private sealed class SettingEditor
        {
            public ClassicSettings.Item Setting;
            public StackPanel Panel;
            public TextBlock Header;
            public TextBlock Derived;
            public string Loaded;
            public bool Present;
            public TextBox Text;
            public CheckBox Box;

            public string Current()
            {
                if (Box != null)
                {
                    if (Box.IsChecked == null)
                    {
                        return string.Empty;
                    }

                    return Box.IsChecked == true ? "1" : "0";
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

                if (Box != null)
                {
                    return DayZConfigFile.IsTrue(Current()) != DayZConfigFile.IsTrue(Loaded);
                }

                return !string.Equals((Current() ?? string.Empty).Trim(), (Loaded ?? string.Empty).Trim(), StringComparison.Ordinal);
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

                if (Text != null)
                {
                    Text.Text = value ?? string.Empty;
                }
            }
        }
    }

    public sealed class ModRow : INotifyPropertyChanged
    {
        private string _disk;

        public event PropertyChangedEventHandler PropertyChanged;

        public bool Enabled { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Size { get; set; }
        public string Key { get; set; }
        public string Note { get; set; }
        public string Line { get; set; }
        public string Folder { get; set; }

        public string Disk
        {
            get { return _disk; }
            set
            {
                _disk = value;
                if (PropertyChanged != null)
                {
                    PropertyChanged(this, new PropertyChangedEventArgs("Disk"));
                }
            }
        }
    }
}
