using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
        private readonly List<ModRow> _mods = new List<ModRow>();
        private bool _rconBusy;
        private bool _modsBusy;

        public string ServerId { get { return _serverId; } }

        public DayZClassicToolsWindow(string serverId, string serverName, bool epoch)
        {
            _serverId = serverId;
            _game = epoch ? DAYZEPOCH.FullName : DAYZMOD.FullName;
            InitializeComponent();
            Title = (epoch ? "DayZ Epoch Tools - " : "DayZ Mod Tools - ") + serverName;
            ModsHint.Text = epoch
                ? "The official Epoch client stays loaded. Checked packs are added after it. Panthera, Lingor, Namalsk, Taviana, and Sahrani download their Epoch mission into MPMissions. One checked map becomes the selected mission. More than one leaves Chernarus selected until you change it in Settings."
                : "Checked packs load after @hive and @dayz. DayZ Origins is listed twice because both versions are still published. A pack with no key stays off the mod line unless you allow those packs. A map still needs its own mission in MPMissions. Chernarus stays the mission until you change it in Settings.";
            LoadAll();
            Loaded += async (sender, args) => await LoadCatalogAsync();
            LoadRconStatus();
            LogBox.Text = ClassicServer.LatestLog(_serverId, _game);
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            LoadAll();
            StatusText.Text = "Reloaded.";
        }

        private void GamePortBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ShowDerivedPorts();
        }

        private void SaveSettings_Click(object sender, RoutedEventArgs e)
        {
            string config = ClassicServer.ConfigPath(_serverId, _game);
            if (!File.Exists(config))
            {
                StatusText.Text = Path.GetFileName(config) + " is not written yet. Start the server once, then save.";
                return;
            }

            int gamePort;
            int slots;
            if (!int.TryParse(GamePortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort) || gamePort < 1 || gamePort > 65535)
            {
                StatusText.Text = "The game port has to be from 1 to 65535.";
                return;
            }

            if (!int.TryParse(SlotsBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out slots) || slots < 1 || slots > 999)
            {
                StatusText.Text = "Max players has to be a number.";
                return;
            }

            int typed;
            int.TryParse(QueryPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out typed);
            int query = ClassicServer.ResolveQuery(gamePort, typed);
            string hostname = (HostNameBox.Text ?? string.Empty).Replace("\"", string.Empty).Trim();
            if (hostname.Length == 0)
            {
                hostname = ClassicServer.IsEpoch(_game) ? "DayZ Epoch" : "DayZ Mod";
            }

            string mission = (MissionBox.Text ?? string.Empty).Replace("\"", string.Empty).Trim();
            ClassicServer.WriteRuntime(
                config,
                hostname,
                slots,
                gamePort + ClassicServer.SteamOffset(_game),
                query,
                ClassicServer.SteamKey(_game),
                ClassicServer.QueryKey(_game));
            ClassicServer.SetText(config, "password", PasswordBox.Text ?? string.Empty, true);
            string admin = (AdminBox.Text ?? string.Empty).Replace("\"", string.Empty).Trim();
            if (admin.Length > 0)
            {
                ClassicServer.SetText(config, "passwordAdmin", admin, true);
                Dedicated.WriteSecret(ClassicServer.AdminPath(_serverId, _game), admin);
            }

            if (mission.Length > 0)
            {
                ClassicServer.SetText(config, "template", mission, true);
            }

            string difficulty = (DifficultyBox.Text ?? string.Empty).Replace("\"", string.Empty).Trim();
            if (difficulty.Length > 0 || ClassicServer.ReadValue(config, "difficulty") != null)
            {
                ClassicServer.SetText(config, "difficulty", difficulty, true);
            }

            string build = (BuildBox.Text ?? string.Empty).Trim();
            if (build.Length > 0 || ClassicServer.ReadValue(config, "requiredBuild") != null)
            {
                ClassicServer.SetText(config, "requiredBuild", build.Length == 0 ? "0" : build, false);
            }

            ClassicServer.WriteMotd(config, MotdBox.Text);
            ClassicServer.SetText(config, "verifySignatures", string.IsNullOrWhiteSpace(SignaturesBox.Text) ? "2" : SignaturesBox.Text.Trim(), false);
            ClassicServer.SetText(config, "BattlEye", BattlEyeBox.IsChecked == true ? "1" : "0", false);
            ClassicServer.SetText(config, "persistent", PersistentBox.IsChecked == true ? "1" : "0", false);

            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerName, hostname);
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerPort, gamePort.ToString(CultureInfo.InvariantCulture));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerQueryPort, query.ToString(CultureInfo.InvariantCulture));
            ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMaxPlayer, slots.ToString(CultureInfo.InvariantCulture));
            if (mission.Length > 0)
            {
                ServerConfig.SetSetting(_serverId, ServerConfig.SettingName.ServerMap, mission);
            }

            var main = Owner as MainWindow;
            if (main != null)
            {
                main.ApplyClassicFromTools(_serverId);
            }

            LoadAll();
            string note = "Saved. Restart the server to apply it.";
            if (typed > 0 && typed != query)
            {
                note = "Query port " + query.ToString(CultureInfo.InvariantCulture) + " replaces " + typed.ToString(CultureInfo.InvariantCulture) + ". " + note;
            }

            StatusText.Text = note;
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
            if (File.Exists(config))
            {
                ClassicServer.SetText(config, "verifySignatures", allow ? "0" : "2", false);
                SignaturesBox.Text = allow ? "0" : "2";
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
                    notes.Add("The mission stays Chernarus until that map's mission is in MPMissions.");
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

        private void LoadAll()
        {
            var config = new ServerConfig(_serverId);
            string path = ClassicServer.ConfigPath(_serverId, _game);
            int gamePort = Dedicated.Number(config.ServerPort, 2302);
            int stored = Dedicated.Number(config.ServerQueryPort, 0);
            int query = ClassicServer.ResolveQuery(gamePort, stored);
            HostNameBox.Text = First(ClassicServer.ReadValue(path, "hostname"), config.ServerName);
            PasswordBox.Text = ClassicServer.ReadValue(path, "password") ?? string.Empty;
            AdminBox.Text = First(ClassicServer.ReadValue(path, "passwordAdmin"), Dedicated.ReadSecret(ClassicServer.AdminPath(_serverId, _game)));
            SlotsBox.Text = First(ClassicServer.ReadValue(path, "maxPlayers"), config.ServerMaxPlayer);
            GamePortBox.Text = gamePort.ToString(CultureInfo.InvariantCulture);
            QueryPortBox.Text = query.ToString(CultureInfo.InvariantCulture);
            MissionBox.Text = First(ClassicServer.ReadValue(path, "template"), config.ServerMap);
            DifficultyBox.Text = ClassicServer.ReadValue(path, "difficulty") ?? string.Empty;
            BuildBox.Text = ClassicServer.ReadValue(path, "requiredBuild") ?? string.Empty;
            MotdBox.Text = ClassicServer.ReadMotd(path);
            SignaturesBox.Text = First(ClassicServer.ReadValue(path, "verifySignatures"), "2");
            BattlEyeBox.IsChecked = First(ClassicServer.ReadValue(path, "BattlEye"), "1") != "0";
            PersistentBox.IsChecked = First(ClassicServer.ReadValue(path, "persistent"), "1") != "0";
            ShowDerivedPorts();
            if (stored > 0 && stored != query)
            {
                StatusText.Text = ClassicServer.LiftNote(gamePort, stored, query);
            }

            Dictionary<string, string> hive = ClassicServer.ReadHive(ClassicServer.HivePath(_serverId, _game));
            HiveLocalBox.IsChecked = !hive.ContainsKey("Local") || hive["Local"].Trim() != "0";
            HiveHostBox.Text = Value(hive, "Host", "127.0.0.1");
            HivePortBox.Text = Value(hive, "Port", "3316");
            HiveDatabaseBox.Text = Value(hive, "Database", ClassicServer.IsEpoch(_game) ? "epoch" : "dayzmod");
            HiveUserBox.Text = Value(hive, "Username", ClassicServer.IsEpoch(_game) ? "epoch" : "dayzhivemind");
            HivePasswordBox.Text = Value(hive, "Password", string.Empty);
        }

        private void ShowDerivedPorts()
        {
            int gamePort;
            if (!int.TryParse(GamePortBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out gamePort))
            {
                SteamPortText.Text = "Steam follows the game port.";
                RconPortText.Text = "BattlEye RCon follows the game port.";
                return;
            }

            SteamPortText.Text = "Steam UDP " + (gamePort + ClassicServer.SteamOffset(_game)).ToString(CultureInfo.InvariantCulture) + ".";
            RconPortText.Text = "BattlEye RCon UDP " + (gamePort + 3).ToString(CultureInfo.InvariantCulture) + ", on this machine.";
        }

        private void LoadRconStatus()
        {
            int port;
            string password;
            if (ClassicRcon.TryRead(_serverId, _game, out port, out password))
            {
                RconStatus.Text = "RCon listens on 127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + " after the server is running. The password stays in BattlEye\\BEServer.cfg.";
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
            await RunRcon(new[] { "lock" }, false);
        }

        private async void RconUnlock_Click(object sender, RoutedEventArgs e)
        {
            await RunRcon(new[] { "unlock" }, false);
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
