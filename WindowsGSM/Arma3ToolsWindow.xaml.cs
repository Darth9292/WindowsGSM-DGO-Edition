using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using MahApps.Metro.Controls;
using WindowsGSM.Functions;
using WindowsGSM.Functions.Arma3;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM
{
    public partial class Arma3ToolsWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly List<SettingEditor> _editors = new List<SettingEditor>();
        private readonly List<TextBlock> _headers = new List<TextBlock>();
        private readonly ObservableCollection<Arma3Ban> _bans = new ObservableCollection<Arma3Ban>();
        private Arma3Document _document = new Arma3Document();
        private bool _rconBusy;

        public string ServerId { get { return _serverId; } }

        public Arma3ToolsWindow(string serverId, string serverName)
        {
            _serverId = serverId;
            InitializeComponent();
            Title = "Arma 3 Tools - " + serverName;
            BanGrid.ItemsSource = _bans;
            BuildSettings();
            LoadSettings();
            LoadBans();
            LoadRconStatus();
        }

        private void BuildSettings()
        {
            string group = null;
            TextBlock header = null;
            foreach (Arma3Setting setting in Arma3Setting.All)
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
                title.Inlines.Add(new Run(setting.Label));
                if (!setting.InStockExample)
                {
                    var badge = new Run("   Not in the official example")
                    {
                        FontStyle = FontStyles.Italic,
                        FontWeight = FontWeights.Normal
                    };
                    badge.SetResourceReference(TextElement.ForegroundProperty, "MahApps.Brushes.Accent");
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
                if (setting.Kind == Arma3ValueKind.Bool01 || setting.Kind == Arma3ValueKind.BoolTF)
                {
                    editor.Box = new CheckBox { IsThreeState = !setting.InStockExample };
                    panel.Children.Add(editor.Box);
                }
                else if (setting.Kind == Arma3ValueKind.Choice && setting.Choices != null && setting.Choices.Length > 0)
                {
                    var combo = new ComboBox { IsEditable = false, Height = 26 };
                    combo.Items.Add(string.Empty);
                    foreach (string choice in setting.Choices)
                    {
                        if (choice.Length > 0)
                        {
                            combo.Items.Add(choice);
                        }
                    }

                    editor.Combo = combo;
                    panel.Children.Add(combo);
                }
                else if (setting.Kind == Arma3ValueKind.Motd)
                {
                    editor.Area = new TextBox { AcceptsReturn = true, Height = 80, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
                    panel.Children.Add(editor.Area);
                }
                else
                {
                    editor.Input = new TextBox { Height = 26, VerticalContentAlignment = VerticalAlignment.Center };
                    panel.Children.Add(editor.Input);
                }

                _editors.Add(editor);
                SettingsStack.Children.Add(panel);
            }
        }

        private void LoadSettings()
        {
            _document = Arma3ConfigFile.Load(_serverId);
            var config = new ServerConfig(_serverId);
            foreach (SettingEditor editor in _editors)
            {
                string value = ValueOf(editor.Setting, config);
                editor.Set(value);
            }
        }

        private string ValueOf(Arma3Setting setting, ServerConfig config)
        {
            if (setting.Kind == Arma3ValueKind.GamePort)
            {
                return config.ServerPort;
            }

            if (setting.Kind == Arma3ValueKind.Mission)
            {
                return string.IsNullOrWhiteSpace(_document.MissionTemplate) ? null : _document.MissionTemplate;
            }

            if (setting.Key == "difficulty")
            {
                return _document.Difficulty;
            }

            if (setting.Kind == Arma3ValueKind.Network)
            {
                string network;
                return _document.Network.TryGetValue(setting.Key, out network) ? network : null;
            }

            string value;
            return _document.Values.TryGetValue(setting.Key, out value) ? value : null;
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var network = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string mission = _document.MissionTemplate;
            string difficulty = _document.Difficulty;
            string gamePort = null;
            string slots = null;
            foreach (SettingEditor editor in _editors)
            {
                string current = editor.Current();
                if (editor.Setting.Kind == Arma3ValueKind.GamePort)
                {
                    gamePort = current;
                    continue;
                }

                if (editor.Setting.Kind == Arma3ValueKind.Mission)
                {
                    if (!string.IsNullOrWhiteSpace(current))
                    {
                        mission = current.Trim();
                    }

                    continue;
                }

                if (editor.Setting.Key == "difficulty")
                {
                    if (!string.IsNullOrWhiteSpace(current))
                    {
                        difficulty = current.Trim();
                    }

                    continue;
                }

                if (string.IsNullOrWhiteSpace(current))
                {
                    continue;
                }

                if (!WriteAllBox.IsChecked.GetValueOrDefault() && !editor.Changed() && !_document.Values.ContainsKey(editor.Setting.Key) && !_document.Network.ContainsKey(editor.Setting.Key))
                {
                    continue;
                }

                if (editor.Setting.Kind == Arma3ValueKind.Network)
                {
                    network[editor.Setting.Key] = current.Trim();
                }
                else
                {
                    values[editor.Setting.Key] = editor.Setting.Kind == Arma3ValueKind.Motd ? current : current.Trim();
                }

                if (editor.Setting.Key == "maxPlayers")
                {
                    slots = current.Trim();
                }
            }

            if (!string.IsNullOrWhiteSpace(gamePort))
            {
                int port;
                if (!int.TryParse(gamePort.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) || port < 1 || port > 65535)
                {
                    StatusText.Text = "The game port has to be a number from 1 to 65535.";
                    return;
                }

                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerPort, port.ToString(CultureInfo.InvariantCulture));
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerQueryPort, (port + 1).ToString(CultureInfo.InvariantCulture));
            }

            if (!string.IsNullOrWhiteSpace(slots))
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMaxPlayer, slots);
            }

            if (!string.IsNullOrWhiteSpace(mission))
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, mission);
            }

            Arma3ConfigFile.Save(_serverId, _document, values, network, mission, difficulty);
            LoadSettings();
            StatusText.Text = "Saved server.cfg and basic.cfg. Restart the server to apply them.";
        }

        private void ReloadSettings_Click(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            StatusText.Text = "Reloaded from server.cfg and basic.cfg.";
        }

        private void ResetSettings_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("Rewrite server.cfg and basic.cfg to the official example? The name, slots, admin password, and mission stay.", "Arma 3 Tools", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            {
                return;
            }

            var config = new ServerConfig(_serverId);
            string admin;
            _document.Values.TryGetValue("passwordAdmin", out admin);
            if (string.IsNullOrWhiteSpace(admin))
            {
                admin = Arma3ConfigFile.ReadAdmin(_serverId);
            }

            if (File.Exists(Arma3ConfigFile.BasicPath(_serverId)))
            {
                File.Delete(Arma3ConfigFile.BasicPath(_serverId));
            }

            Arma3ConfigFile.WriteStock(_serverId, config.ServerName, config.ServerMaxPlayer, string.IsNullOrWhiteSpace(_document.MissionTemplate) ? config.ServerMap : _document.MissionTemplate, string.IsNullOrWhiteSpace(_document.Difficulty) ? "Regular" : _document.Difficulty, admin);
            LoadSettings();
            StatusText.Text = "Reset to the official example.";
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
                    || editor.Setting.Group.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0;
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

        private void RunCheck_Click(object sender, RoutedEventArgs e)
        {
            var main = Owner as MainWindow;
            List<DayZCheck> checks = Arma3Preflight.Check(_serverId, main == null ? null : main.OtherGamePorts(_serverId));
            var lines = new StringBuilder();
            foreach (DayZCheck check in checks)
            {
                lines.Append(check.Problem ? "Problem: " : "Note: ").Append(check.Text).AppendLine().AppendLine();
            }

            CheckOutput.Text = lines.ToString().Trim();
            StatusText.Text = "Start check finished.";
        }

        private void LoadBans()
        {
            _bans.Clear();
            foreach (Arma3Ban ban in Arma3BanList.Load(_serverId))
            {
                _bans.Add(ban);
            }

            BanPathText.Text = Arma3BanList.BanFile(_serverId);
        }

        private void AddBan_Click(object sender, RoutedEventArgs e)
        {
            _bans.Add(new Arma3Ban { Identity = BanIdBox.Text.Trim(), Reason = BanReasonBox.Text.Trim() });
            BanIdBox.Clear();
            BanReasonBox.Clear();
        }

        private void RemoveBan_Click(object sender, RoutedEventArgs e)
        {
            var selected = BanGrid.SelectedItem as Arma3Ban;
            if (selected != null)
            {
                _bans.Remove(selected);
            }
        }

        private void SaveBans_Click(object sender, RoutedEventArgs e)
        {
            Arma3BanList.Save(_serverId, new List<Arma3Ban>(_bans));
            LoadBans();
            StatusText.Text = "Saved ban.txt.";
        }

        private void ReadLog_Click(object sender, RoutedEventArgs e)
        {
            string profile = Path.Combine(ServerPath.GetServersServerFiles(_serverId), "profile");
            if (!Directory.Exists(profile))
            {
                LogBox.Text = "No profile folder yet. Start the server once.";
                return;
            }

            string newest = null;
            DateTime stamp = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(profile, "*.rpt", SearchOption.AllDirectories))
            {
                DateTime written = File.GetLastWriteTimeUtc(file);
                if (written >= stamp)
                {
                    stamp = written;
                    newest = file;
                }
            }

            if (newest == null)
            {
                LogBox.Text = "No .rpt log in the profile folder yet.";
                return;
            }

            LogBox.Text = newest + Environment.NewLine + Environment.NewLine + Tail(newest);
        }

        private static string Tail(string path)
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                long start = Math.Max(0, stream.Length - 20000);
                stream.Seek(start, SeekOrigin.Begin);
                using (var reader = new StreamReader(stream))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private void LoadRconStatus()
        {
            int port;
            string password;
            if (Arma3Rcon.TryRead(_serverId, out port, out password))
            {
                RconStatus.Text = "RCon listens on 127.0.0.1:" + port + " after the server is running. The password stays in BattlEye\\BEServer_x64.cfg.";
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

        private async void RconShutdown_Click(object sender, RoutedEventArgs e)
        {
            var main = Owner as MainWindow;
            if (main == null)
            {
                return;
            }

            await main.SendCommandById(_serverId, "#shutdown", "0", "Arma 3 Tools");
            StatusText.Text = "Shutdown sent.";
        }

        private async void RconKick_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer player = PlayerFrom(sender);
            if (player == null)
            {
                return;
            }

            string reason = string.IsNullOrWhiteSpace(RconReason.Text) ? string.Empty : " " + RconReason.Text.Trim();
            await RunRcon(new[] { "kick " + player.Slot + reason }, false);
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
            await RunRcon(new[] { "ban " + player.Slot + " " + minutes + reason }, false);
        }

        private async void RconTell_Click(object sender, RoutedEventArgs e)
        {
            RconPlayer player = PlayerFrom(sender);
            if (player == null || string.IsNullOrWhiteSpace(RconTell.Text))
            {
                return;
            }

            await RunRcon(new[] { "say " + player.Slot + " " + RconTell.Text.Trim() }, false);
        }

        private async void RconRemoveBan_Click(object sender, RoutedEventArgs e)
        {
            var ban = RconBanGrid.SelectedItem as RconBan;
            if (ban == null)
            {
                return;
            }

            await RunRcon(new[] { "removeBan " + ban.Slot }, false);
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
                List<RconCommandResult> results = await Arma3Rcon.CommandsAsync(_serverId, commands);
                var output = new StringBuilder();
                for (int i = 0; i < results.Count; i++)
                {
                    output.Append(commands[i]).AppendLine();
                    output.AppendLine(results[i].Text);
                    output.AppendLine();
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

        private sealed class SettingEditor
        {
            public Arma3Setting Setting;
            public StackPanel Panel;
            public TextBlock Header;
            public TextBox Input;
            public TextBox Area;
            public ComboBox Combo;
            public CheckBox Box;
            private string _loaded;

            public void Set(string value)
            {
                _loaded = value;
                if (Box != null)
                {
                    if (value == null && Box.IsThreeState)
                    {
                        Box.IsChecked = null;
                        return;
                    }

                    Box.IsChecked = value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
                    return;
                }

                if (Combo != null)
                {
                    Combo.SelectedItem = value ?? string.Empty;
                    if (Combo.SelectedItem == null)
                    {
                        Combo.Text = value ?? string.Empty;
                    }

                    return;
                }

                if (Area != null)
                {
                    Area.Text = value ?? string.Empty;
                    return;
                }

                Input.Text = value ?? string.Empty;
            }

            public string Current()
            {
                if (Box != null)
                {
                    if (Box.IsChecked == null)
                    {
                        return null;
                    }

                    bool on = Box.IsChecked.GetValueOrDefault();
                    if (Setting.Kind == Arma3ValueKind.BoolTF)
                    {
                        return on ? "true" : "false";
                    }

                    return on ? "1" : "0";
                }

                if (Combo != null)
                {
                    return Combo.SelectedItem as string ?? Combo.Text;
                }

                if (Area != null)
                {
                    return Area.Text;
                }

                return Input.Text;
            }

            public bool Changed()
            {
                return !string.Equals(Current() ?? string.Empty, _loaded ?? string.Empty, StringComparison.Ordinal);
            }
        }
    }
}
