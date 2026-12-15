using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MahApps.Metro.Controls;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM
{
    public partial class ModManagerWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly WorkshopGame _game;
        private readonly bool _serverStopped;
        private bool _backupToggleReady;
        private readonly SteamWorkshopClient _client = new SteamWorkshopClient();
        private readonly WorkshopModStore _store = new WorkshopModStore();
        private readonly WorkshopInstaller _installer = new WorkshopInstaller();
        private readonly SteamWorkshopAccount _account = new SteamWorkshopAccount();
        private bool _accountWaitingForCode;
        private readonly ObservableCollection<SearchRow> _searchRows = new ObservableCollection<SearchRow>();
        private readonly ObservableCollection<InstalledModRow> _installed = new ObservableCollection<InstalledModRow>();
        private string _query = string.Empty;
        private int _page = 1;
        private bool _busy;
        private bool _collectionPreview;
        private List<string> _collectionIds = new List<string>();
        private Point _dragStart;
        private InstalledModRow _dragRow;
        private INotifyPropertyChanged _watchedDetail;
        private bool _suppressSave;

        public string ServerId { get { return _serverId; } }

        public ModManagerWindow(string serverId, string serverName, string gameName, bool serverStopped)
        {
            _serverId = serverId;
            _serverStopped = serverStopped;
            if (!WorkshopCatalog.TryGet(gameName, out _game))
            {
                throw new InvalidOperationException("This game has no Steam Workshop app id.");
            }

            InitializeComponent();
            Title = "Mod Manager - " + serverName;
            HeaderText.Text = serverName;
            SubText.Text = gameName + "   ·   Workshop " + _game.WorkshopAppId;
            HintText.Text = _game.UsesDayZLayout
                ? "Select a mod to read it, then install the ones you check. Enabled mods load on the next server start. Client + Server mods use -mod, and Server Only mods use -serverMod. Drag installed mods so frameworks stay above the mods that need them. Preview a collection before installing it. My mods lists items published by the SteamCMD account, including unlisted ones. Add key saves a .bikey when the mod does not include one. Workshop downloads use the account saved in Tools, Steam Login. That account needs to own the game."
                : "Select a mod to read it, then install the ones you check. Preview a collection before installing it, and save the list as a profile. My mods lists items published by the SteamCMD account, including unlisted ones. Launch options for this game are not changed from here.";
            if (!_serverStopped)
            {
                HintText.Text += " The server is running, so restart it before a mod change takes effect.";
            }

            if (!_game.UsesDayZLayout)
            {
                LoadCfgButton.Visibility = Visibility.Collapsed;
                AddKeyButton.Visibility = Visibility.Collapsed;
                FilterClient.Visibility = Visibility.Collapsed;
                FilterServer.Visibility = Visibility.Collapsed;
                foreach (var column in InstalledGrid.Columns)
                {
                    if ((column.Header as string) == "Loading category")
                    {
                        column.Visibility = Visibility.Collapsed;
                    }
                }
            }

            if (_game.WorkshopAppId == Functions.NuclearOption.NuclearOptionConfig.WorkshopAppId)
            {
                AddRotationButton.Visibility = Visibility.Visible;
                NommTab.Visibility = Visibility.Visible;
                HintText.Text = "Steam Workshop here is mostly plane skins and missions. Install a mission, then use Add checked to rotation only when the item is a mission. A skin id will not load as a mission. Gameplay mods such as Revert To Stone Age, and the client VR mod, are on the NOMM tab.";
                if (!_serverStopped)
                {
                    HintText.Text += " The server is running, so restart it before a mod change takes effect.";
                }
            }

            BackupBeforeModsBox.IsChecked = ServerToolsOptions.Load(_serverId).BackupBeforeModUpdate;
            _backupToggleReady = true;
            SearchGrid.ItemsSource = _searchRows;
            LoadProfileNames();
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            try
            {
                await ReloadInstalledAsync();
                await RunSearchAsync();
                await RefreshNommIfVisibleAsync();
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            if (_installer.IsRunning)
            {
                MessageBoxResult answer = MessageBox.Show(this, "A workshop download is still running. Stop it and close?", "Mod Manager", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                {
                    e.Cancel = true;
                    return;
                }

                _installer.Cancel();
            }

            base.OnClosing(e);
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            _query = SearchBox.Text.Trim();
            _page = 1;
            await RunSearchAsync();
        }

        private void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Search_Click(sender, e);
            }
        }

        private async void MyMods_Click(object sender, RoutedEventArgs e)
        {
            string code = null;
            if (_accountWaitingForCode)
            {
                code = GuardCodeBox.Text.Trim();
                GuardCodeBox.Clear();
            }

            await LoadOwnModsAsync(code);
        }

        private async Task LoadOwnModsAsync(string guardCode)
        {
            if (_busy)
            {
                return;
            }

            SetBusy(true, "Signing in to the saved Steam account.", false);
            try
            {
                string appId = _game.WorkshopAppId;
                var dispatcher = Dispatcher;
                WorkshopOwnModsResult result = await Task.Run(() => _account.Load(appId, guardCode, message =>
                {
                    dispatcher.BeginInvoke(new Action(() => SetStatus(message)));
                }));
                if (!IsLoaded)
                {
                    return;
                }

                if (result.NeedsGuardCode)
                {
                    _accountWaitingForCode = true;
                    SetBusy(false, result.GuardHint, true);
                    return;
                }

                _accountWaitingForCode = false;
                if (result.Items != null && result.Items.Count > 0)
                {
                    _collectionPreview = false;
                    ShowWorkshop(result.Items, "Your mods", false);
                }

                if (!string.IsNullOrWhiteSpace(result.Error) && (result.Items == null || result.Items.Count == 0))
                {
                    SetBusy(false, result.Error, false);
                    return;
                }

                int count = result.Items == null ? 0 : result.Items.Count;
                SetBusy(false, count + (count == 1 ? " mod" : " mods") + " from the saved Steam account. Check the ones you want and choose Install checked.", false);
            }
            catch (Exception ex)
            {
                _accountWaitingForCode = false;
                SetBusy(false, ex.Message, false);
            }
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            _page++;
            await RunSearchAsync();
        }

        private async void Previous_Click(object sender, RoutedEventArgs e)
        {
            if (_page <= 1)
            {
                return;
            }

            _page--;
            await RunSearchAsync();
        }

        private async Task RunSearchAsync()
        {
            if (_busy)
            {
                return;
            }

            SetBusy(true, string.IsNullOrWhiteSpace(_query) ? "Loading popular workshop mods..." : "Searching the Steam Workshop...", false);
            try
            {
                string appId = _game.WorkshopAppId;
                string query = _query;
                int page = _page;
                WorkshopQueryResult result = await Task.Run(() => _client.Search(appId, query, page));
                if (!IsLoaded)
                {
                    return;
                }

                _collectionPreview = false;
                ShowWorkshop(result.Items, result.LookedUpById ? "Workshop id" : "Page " + _page, false);
                if (!string.IsNullOrWhiteSpace(result.Error) && result.Items.Count == 0)
                {
                    SetBusy(false, result.Error, false);
                    if (result.LookedUpById == false && _page > 1)
                    {
                        _page--;
                        PageText.Text = "Page " + _page;
                    }

                    return;
                }

                SetBusy(false, result.Items.Count + (result.Items.Count == 1 ? " mod" : " mods"), false);
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }
        }

        private void SearchGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex != 0)
            {
                return;
            }

            ShowSearchDetail(SearchGrid.SelectedItem as SearchRow);
        }

        private async void SearchGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_busy || IsInteractive(e.OriginalSource as DependencyObject))
            {
                return;
            }

            var row = SearchGrid.SelectedItem as SearchRow;
            if (row == null || row.Installed)
            {
                return;
            }

            await InstallRows(new List<SearchRow> { row }, false);
        }

        private void CheckAllSearch_Click(object sender, RoutedEventArgs e)
        {
            foreach (SearchRow row in _searchRows)
            {
                row.IsSelected = true;
            }
        }

        private void UncheckSearch_Click(object sender, RoutedEventArgs e)
        {
            foreach (SearchRow row in _searchRows)
            {
                row.IsSelected = false;
            }
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            List<SearchRow> picked = _searchRows.Where(row => row.IsSelected).ToList();
            if (picked.Count == 0)
            {
                SetStatus("Check at least one workshop mod.");
                return;
            }

            await InstallRows(picked, _collectionPreview);
        }

        private async Task InstallRows(List<SearchRow> picked, bool collection)
        {
            if (!ConfirmServerRunning("install"))
            {
                return;
            }

            LogBox.Clear();
            ShowLog(true);
            _installer.ResetCancel();
            SetBusy(true, "Installing...", true);
            if (collection && !await BackupIfStopped("installing a collection"))
            {
                SetBusy(false, "Backup failed. Nothing was changed.", false);
                return;
            }

            int installed = 0;
            try
            {
                foreach (SearchRow row in picked)
                {
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (IsInstalled(row.WorkshopId))
                    {
                        AppendLog("Already installed: " + row.Title);
                        row.IsSelected = false;
                        row.Installed = true;
                        continue;
                    }

                    SetStatus("Installing " + row.Title);
                    WorkshopInstallResult result = await InstallOne(row.WorkshopId, row.Title, row.TimeUpdated, null);
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (result.Cancelled)
                    {
                        SetBusy(false, "Cancelled.", false);
                        return;
                    }

                    if (!result.Ok)
                    {
                        SetBusy(false, result.Error, false);
                        return;
                    }

                    row.IsSelected = false;
                    row.Installed = true;
                    installed++;
                }

                if (collection)
                {
                    MoveIdsFirst(_collectionIds);
                    _collectionPreview = false;
                }

                if (installed > 0)
                {
                    InstalledTab.IsSelected = true;
                }

                SetBusy(false, installed == 0 ? "Nothing new was installed." : "Installed " + installed + (installed == 1 ? " mod." : " mods.") + " Restart the server to load them.", false);
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            List<InstalledModRow> picked = CheckedInstalled().Where(row => !string.IsNullOrWhiteSpace(row.Model.WorkshopId)).ToList();
            if (picked.Count == 0)
            {
                SetStatus("Check installed mods that have a workshop ID.");
                return;
            }

            await UpdateRows(picked);
        }

        private async void UpdateAll_Click(object sender, RoutedEventArgs e)
        {
            List<InstalledModRow> picked = _installed.Where(row => row.UpdateAvailable && !string.IsNullOrWhiteSpace(row.Model.WorkshopId)).ToList();
            if (picked.Count == 0)
            {
                SetStatus("Every installed mod is already current.");
                return;
            }

            await UpdateRows(picked);
        }

        private async Task UpdateRows(List<InstalledModRow> picked)
        {
            if (!ConfirmServerRunning("update"))
            {
                return;
            }

            LogBox.Clear();
            ShowLog(true);
            _installer.ResetCancel();
            SetBusy(true, "Updating...", true);
            if (!await BackupIfStopped("updating mods"))
            {
                SetBusy(false, "Backup failed. Nothing was changed.", false);
                return;
            }

            int updated = 0;
            try
            {
                foreach (InstalledModRow row in picked)
                {
                    if (!IsLoaded)
                    {
                        return;
                    }

                    SetStatus("Updating " + row.Title);
                    WorkshopInstallResult result = await InstallOne(row.Model.WorkshopId, row.Title, 0, row);
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (result.Cancelled)
                    {
                        SetBusy(false, "Cancelled.", false);
                        return;
                    }

                    if (!result.Ok)
                    {
                        SetBusy(false, result.Error, false);
                        return;
                    }

                    row.IsSelected = false;
                    row.UpdateAvailable = false;
                    updated++;
                }

                SetBusy(false, "Updated " + updated + (updated == 1 ? " mod." : " mods."), false);
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }
        }

        private async void Uninstall_Click(object sender, RoutedEventArgs e)
        {
            List<InstalledModRow> picked = CheckedInstalled().ToList();
            if (picked.Count == 0)
            {
                SetStatus("Check the mods you want to remove.");
                return;
            }

            MessageBoxResult answer = MessageBox.Show(this, "Remove " + picked.Count + (picked.Count == 1 ? " mod" : " mods") + " from this server? This deletes the mod files.", "Mod Manager", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            if (!ConfirmServerRunning("uninstall"))
            {
                return;
            }

            SetBusy(true, "Removing mods...", false);
            if (!await BackupIfStopped("removing mods"))
            {
                SetBusy(false, "Backup failed. Nothing was changed.", false);
                return;
            }

            try
            {
                foreach (InstalledModRow row in picked)
                {
                    string error = _installer.Uninstall(_game, _serverId, row.Model, KeyNamesExcept(row));
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        SetBusy(false, error, false);
                        return;
                    }

                    _installed.Remove(row);
                }

                SaveInstalled();
                ApplyInstalledFilter();
                SetBusy(false, "Removed " + picked.Count + (picked.Count == 1 ? " mod." : " mods."), false);
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }

            await Task.CompletedTask;
        }

        private async void Collection_Click(object sender, RoutedEventArgs e)
        {
            List<string> ids = _client.ParseIds(CollectionBox.Text);
            if (ids.Count == 0)
            {
                SetStatus("Paste a workshop collection URL, or workshop ids separated by spaces or commas.");
                return;
            }

            SetBusy(true, "Loading that collection...", false);
            try
            {
                if (ids.Count == 1)
                {
                    string only = ids[0];
                    Tuple<List<string>, string> boxed = await Task.Run(() =>
                    {
                        string collectionError;
                        List<string> children = _client.GetCollectionItemIds(only, out collectionError);
                        return Tuple.Create(children, collectionError);
                    });
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (!string.IsNullOrWhiteSpace(boxed.Item2))
                    {
                        SetBusy(false, boxed.Item2, false);
                        return;
                    }

                    if (boxed.Item1.Count > 0)
                    {
                        ids = boxed.Item1;
                    }
                }

                List<string> orderedIds = ids;
                Tuple<List<WorkshopItem>, string> details = await Task.Run(() =>
                {
                    string detailError;
                    List<WorkshopItem> items = _client.GetDetails(orderedIds, out detailError);
                    return Tuple.Create(OrderDetails(orderedIds, items), detailError);
                });
                if (!IsLoaded)
                {
                    return;
                }

                if (details.Item1.Count == 0)
                {
                    SetBusy(false, string.IsNullOrWhiteSpace(details.Item2) ? "Steam didn't return those workshop mods." : details.Item2, false);
                    return;
                }

                _collectionIds = orderedIds;
                _collectionPreview = true;
                _page = 1;
                ShowWorkshop(details.Item1, "Collection", true);
                SetBusy(false, "Collection has " + details.Item1.Count + (details.Item1.Count == 1 ? " mod" : " mods") + ", in load order. Install checked to download them.", false);
            }
            catch (Exception ex)
            {
                SetBusy(false, ex.Message, false);
            }
        }

        private void MoveIdsFirst(IList<string> ids)
        {
            var front = new List<InstalledModRow>();
            foreach (string id in ids)
            {
                foreach (InstalledModRow candidate in _installed)
                {
                    if (candidate.Model.WorkshopId == id && !front.Contains(candidate))
                    {
                        front.Add(candidate);
                        break;
                    }
                }
            }

            foreach (InstalledModRow row in front)
            {
                _installed.Remove(row);
            }

            for (int i = 0; i < front.Count; i++)
            {
                _installed.Insert(i, front[i]);
            }

            SaveInstalled();
            ApplyInstalledFilter();
        }

        private async Task<bool> BackupIfStopped(string why)
        {
            var main = Owner as MainWindow;
            if (main == null)
            {
                return true;
            }

            if (main.GetServerStatus(_serverId) != MainWindow.ServerStatus.Stopped)
            {
                AppendLog("Server is running, so the automatic backup was skipped.");
                return true;
            }

            if (!ServerToolsOptions.Load(_serverId).BackupBeforeModUpdate)
            {
                AppendLog("Backup before mod changes is off, so this step was skipped.");
                return true;
            }

            AppendLog("Backing up before " + why + ".");
            SetStatus("Backing up...");
            bool ok = await main.BackupServerForTools(_serverId, " | Before " + why);
            if (!ok)
            {
                AppendLog("Backup failed. Nothing was changed.");
                return false;
            }

            AppendLog("Backup finished.");
            return true;
        }

        private void BackupBeforeModsBox_Changed(object sender, RoutedEventArgs e)
        {
            if (!_backupToggleReady)
            {
                return;
            }

            ServerToolsOptions options = ServerToolsOptions.Load(_serverId);
            options.BackupBeforeModUpdate = BackupBeforeModsBox.IsChecked == true;
            options.Save(_serverId);
            SetStatus(options.BackupBeforeModUpdate
                ? "A stopped server is backed up before a mod update, uninstall, or collection install."
                : "Mod changes will not make a backup. Turn this back on when you want the zip again.");
        }

        private void LoadProfileNames()
        {
            string selected = ProfileNameBox.Text;
            ProfileCombo.ItemsSource = ModProfiles.Names(_serverId);
            ProfileNameBox.Text = selected;
        }

        private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ProfileCombo.SelectedItem != null)
            {
                ProfileNameBox.Text = ProfileCombo.SelectedItem.ToString();
            }
        }

        private void SaveProfile_Click(object sender, RoutedEventArgs e)
        {
            string error = ModProfiles.Save(_serverId, ProfileNameBox.Text, _installed.Select(row => row.Model).ToList());
            if (error != null)
            {
                SetStatus(error);
                return;
            }

            LoadProfileNames();
            SetStatus("Saved profile " + ModProfiles.Safe(ProfileNameBox.Text) + ".");
        }

        private void ApplyProfile_Click(object sender, RoutedEventArgs e)
        {
            if (!ConfirmServerRunning("apply this profile"))
            {
                return;
            }

            string error;
            List<InstalledWorkshopMod> ordered = ModProfiles.Apply(_serverId, ProfileNameBox.Text, _installed.Select(row => row.Model).ToList(), out error);
            if (ordered == null)
            {
                SetStatus(error);
                return;
            }

            var rows = _installed.ToList();
            _installed.Clear();
            int missing = 0;
            foreach (InstalledWorkshopMod mod in ordered)
            {
                InstalledModRow row = null;
                foreach (InstalledModRow candidate in rows)
                {
                    if (candidate.Model == mod)
                    {
                        row = candidate;
                        break;
                    }
                }

                if (row == null)
                {
                    row = Track(mod);
                }
                else
                {
                    row.RefreshLabels();
                }

                if (!mod.FilesPresent)
                {
                    missing++;
                }

                _installed.Add(row);
            }

            SaveInstalled();
            ApplyInstalledFilter();
            string applied = "Applied profile " + ModProfiles.Safe(ProfileNameBox.Text) + ".";
            if (missing > 0)
            {
                applied += " " + missing + (missing == 1 ? " mod is" : " mods are") + " not on disk. Check them and choose Update checked to download them again.";
            }
            else
            {
                applied += " Restart the server to load it.";
            }

            SetStatus(applied);
        }

        private void AddKey_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || !_game.UsesDayZLayout)
            {
                return;
            }

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "DayZ key (*.bikey)|*.bikey",
                Multiselect = true,
                Title = "Choose a .bikey file"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            AcceptKeys(dialog.FileNames);
        }

        private void AcceptKeys(IList<string> paths)
        {
            if (paths == null || paths.Count == 0 || !_game.UsesDayZLayout)
            {
                return;
            }

            var placed = new List<string>();
            var waiting = new List<string>();
            var errors = new List<string>();
            foreach (string path in paths)
            {
                ManualKeyAdd added = ManualKeys.Add(path, _serverId);
                if (!string.IsNullOrEmpty(added.Error))
                {
                    errors.Add(added.Error);
                    continue;
                }

                if (added.Placed)
                {
                    placed.Add(added.Name);
                }
                else
                {
                    waiting.Add(added.Name);
                }
            }

            var parts = new List<string>();
            if (placed.Count > 0)
            {
                string sentence = "Saved " + JoinNames(placed) + " into the server keys folder.";
                if (!_serverStopped)
                {
                    sentence += " Restart the server so DayZ loads it.";
                }

                parts.Add(sentence);
            }

            if (waiting.Count > 0)
            {
                parts.Add("Saved " + JoinNames(waiting) + ". It will be copied into the keys folder the next time the server starts.");
            }

            if (errors.Count > 0)
            {
                parts.Add(string.Join(" ", errors));
            }

            if (parts.Count == 0)
            {
                return;
            }

            SetStatus(string.Join(" ", parts));
        }

        private static string JoinNames(List<string> names)
        {
            if (names.Count == 1)
            {
                return names[0];
            }

            if (names.Count == 2)
            {
                return names[0] + " and " + names[1];
            }

            return string.Join(", ", names.GetRange(0, names.Count - 1)) + ", and " + names[names.Count - 1];
        }

        private static bool IsBikeyDrop(DragEventArgs e)
        {
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return false;
            }

            var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (paths == null)
            {
                return false;
            }

            foreach (string path in paths)
            {
                if (!string.IsNullOrEmpty(path) && path.EndsWith(".bikey", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private async void LoadCfg_Click(object sender, RoutedEventArgs e)
        {
            if (!_game.UsesDayZLayout)
            {
                return;
            }

            if (!ConfirmServerRunning("load mods from the launch line"))
            {
                return;
            }

            SetBusy(true, "Reading the launch line...", false);
            try
            {
                List<InstalledWorkshopMod> current = _installed.Select(row => row.Model).ToList();
                string serverId = _serverId;
                string appId = _game.WorkshopAppId;
                MainWindow main = Owner as MainWindow;
                string shown = main == null ? null : main.ShownLaunchLine(serverId);
                LaunchLineImport import = await Task.Run(() => _store.ImportLaunchLine(serverId, appId, current, shown));
                if (!IsLoaded)
                {
                    return;
                }

                if (import.Error != null)
                {
                    SetBusy(false, import.Error, false);
                    return;
                }

                var rows = _installed.ToList();
                _suppressSave = true;
                _installed.Clear();
                foreach (InstalledWorkshopMod mod in import.Mods)
                {
                    InstalledModRow row = null;
                    foreach (InstalledModRow candidate in rows)
                    {
                        if (candidate.Model == mod)
                        {
                            row = candidate;
                            break;
                        }
                    }

                    if (row == null)
                    {
                        row = Track(mod);
                    }
                    else
                    {
                        row.RefreshLabels();
                    }

                    _installed.Add(row);
                }

                _suppressSave = false;
                SaveInstalled();
                ApplyInstalledFilter();
                string status = "Loaded " + import.Listed + (import.Listed == 1 ? " mod" : " mods") + " from the launch line.";
                if (import.Missing > 0)
                {
                    status += " " + import.Missing + (import.Missing == 1 ? " is" : " are") + " not on disk. Check them and choose Update checked to download them again.";
                }
                else
                {
                    status += " Restart the server to load them.";
                }

                if (import.NoWorkshopId > 0)
                {
                    status += " " + import.NoWorkshopId + (import.NoWorkshopId == 1 ? " has" : " have") + " no workshop id, so Update checked cannot download " + (import.NoWorkshopId == 1 ? "it." : "them.");
                }

                SetBusy(false, status, false);
                await RefreshSteamStatusAsync();
            }
            catch (Exception ex)
            {
                _suppressSave = false;
                SetBusy(false, ex.Message, false);
            }
        }

        private void DeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            string name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? (ProfileCombo.SelectedItem == null ? string.Empty : ProfileCombo.SelectedItem.ToString()) : ProfileNameBox.Text;
            MessageBoxResult answer = MessageBox.Show(this, "Delete the profile \"" + name + "\"? The installed mods stay.", "Mod Manager", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }

            string error = ModProfiles.Delete(_serverId, name);
            if (error != null)
            {
                SetStatus(error);
                return;
            }

            ProfileNameBox.Clear();
            LoadProfileNames();
            SetStatus("Deleted the profile.");
        }

        public async Task ReloadFromDisk()
        {
            await ReloadInstalledAsync();
            LoadProfileNames();
        }

        private async Task<WorkshopInstallResult> InstallOne(string workshopId, string title, long knownUpdated, InstalledModRow existing)
        {
            WorkshopInstallResult result = await _installer.InstallAsync(
                _game,
                _serverId,
                workshopId,
                title,
                existing == null ? null : existing.Model.FolderName,
                existing == null ? null : existing.Model.KeyFiles,
                KeyNamesExcept(existing),
                AppendLog);
            if (!result.Ok || result.Mod == null || !IsLoaded)
            {
                return result;
            }

            await StampUpdated(result.Mod, knownUpdated);
            if (existing == null)
            {
                result.Mod.Active = true;
                result.Mod.Category = WorkshopModStore.ClientAndServer;
                _installed.Add(Track(result.Mod));
            }
            else
            {
                result.Mod.Active = existing.Model.Active;
                result.Mod.Category = string.IsNullOrWhiteSpace(existing.Model.Category) ? WorkshopModStore.ClientAndServer : existing.Model.Category;
                existing.Replace(result.Mod);
            }

            SaveInstalled();
            ApplyInstalledFilter();
            return result;
        }

        private async Task StampUpdated(InstalledWorkshopMod mod, long knownUpdated)
        {
            if (knownUpdated > 0)
            {
                mod.TimeUpdated = knownUpdated;
                return;
            }

            if (string.IsNullOrWhiteSpace(mod.WorkshopId))
            {
                return;
            }

            List<WorkshopItem> details = await Task.Run(() =>
            {
                string ignored;
                return _client.GetDetails(new List<string> { mod.WorkshopId }, out ignored);
            });
            if (details.Count == 0)
            {
                return;
            }

            mod.TimeUpdated = details[0].TimeUpdated;
            if (!string.IsNullOrWhiteSpace(details[0].Title))
            {
                mod.Title = details[0].Title;
            }

            if (!string.IsNullOrWhiteSpace(details[0].PreviewUrl))
            {
                mod.PreviewUrl = details[0].PreviewUrl;
            }
        }

        public void ReloadAfterSharedSave()
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                await ReloadInstalledAsync();
            }));
        }

        private async void RefreshInstalled_Click(object sender, RoutedEventArgs e)
        {
            await ReloadInstalledAsync();
        }

        private async Task ReloadInstalledAsync()
        {
            if (_busy)
            {
                return;
            }

            SetBusy(true, "Reading installed mods...", false);
            try
            {
                List<InstalledWorkshopMod> mods = await Task.Run(() => _store.Load(_serverId, _game));
                if (!IsLoaded)
                {
                    return;
                }

                _suppressSave = true;
                _installed.Clear();
                foreach (InstalledWorkshopMod mod in mods)
                {
                    _installed.Add(Track(mod));
                }

                _suppressSave = false;
                ApplyInstalledFilter();
                SetBusy(false, _installed.Count + " installed.", false);
                await RefreshSteamStatusAsync();
            }
            catch (Exception ex)
            {
                _suppressSave = false;
                SetBusy(false, ex.Message, false);
            }
        }

        private async Task RefreshSteamStatusAsync()
        {
            List<string> ids = _installed
                .Select(row => row.Model.WorkshopId)
                .Where(id => !string.IsNullOrWhiteSpace(id))
                .Distinct()
                .ToList();
            if (ids.Count == 0 || _busy)
            {
                return;
            }

            try
            {
                List<WorkshopItem> details = await Task.Run(() =>
                {
                    string ignored;
                    return _client.GetDetails(ids, out ignored);
                });
                if (!IsLoaded || details.Count == 0)
                {
                    return;
                }

                bool changed = false;
                foreach (InstalledModRow row in _installed)
                {
                    WorkshopItem item = details.FirstOrDefault(detail => detail.Id == row.Model.WorkshopId);
                    if (item == null)
                    {
                        continue;
                    }

                    if (row.ApplySteam(item.Title, item.TimeUpdated, item.PreviewUrl))
                    {
                        changed = true;
                    }

                    RequestThumbnail(item.PreviewUrl, row);
                }

                if (changed)
                {
                    SaveInstalled();
                }

                ApplyInstalledFilter();
            }
            catch
            {
                // The installed list is still usable without live Steam dates.
            }
        }

        private void Filter_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded)
            {
                return;
            }

            ApplyInstalledFilter();
        }

        private void InstalledSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded)
            {
                return;
            }

            ApplyInstalledFilter();
        }

        private void ApplyInstalledFilter()
        {
            string text = InstalledSearchBox.Text.Trim();
            IEnumerable<InstalledModRow> rows = _installed;
            if (FilterClient.IsChecked == true)
            {
                rows = rows.Where(row => row.Category == WorkshopModStore.ClientAndServer);
            }
            else if (FilterServer.IsChecked == true)
            {
                rows = rows.Where(row => row.Category == WorkshopModStore.ServerOnly);
            }
            else if (FilterUpdates.IsChecked == true)
            {
                rows = rows.Where(row => row.UpdateAvailable);
            }

            if (text.Length > 0)
            {
                rows = rows.Where(row =>
                    row.Title.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || (row.FolderName ?? string.Empty).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0
                    || (row.WorkshopId ?? string.Empty).IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
            }

            var visible = rows.ToList();
            object selected = InstalledGrid.SelectedItem;
            InstalledGrid.ItemsSource = visible;
            if (selected != null && visible.Contains(selected))
            {
                InstalledGrid.SelectedItem = selected;
            }

            InstalledTab.Header = "Installed (" + _installed.Count + ")";
            Renumber();
        }

        private void Renumber()
        {
            for (int i = 0; i < _installed.Count; i++)
            {
                _installed[i].SetOrder(i + 1);
            }
        }

        private void CheckAllInstalled_Click(object sender, RoutedEventArgs e)
        {
            foreach (InstalledModRow row in VisibleInstalled())
            {
                row.IsSelected = true;
            }
        }

        private void UncheckInstalled_Click(object sender, RoutedEventArgs e)
        {
            foreach (InstalledModRow row in VisibleInstalled())
            {
                row.IsSelected = false;
            }
        }

        private void MoveUp_Click(object sender, RoutedEventArgs e)
        {
            MoveInstalled(-1);
        }

        private void MoveDown_Click(object sender, RoutedEventArgs e)
        {
            MoveInstalled(1);
        }

        private void MoveInstalled(int direction)
        {
            var row = InstalledGrid.SelectedItem as InstalledModRow;
            if (row == null)
            {
                SetStatus("Highlight a mod to change its load order.");
                return;
            }

            List<InstalledModRow> visible = VisibleInstalled().ToList();
            int visibleIndex = visible.IndexOf(row);
            int target = visibleIndex + direction;
            if (visibleIndex < 0 || target < 0 || target >= visible.Count)
            {
                return;
            }

            int from = _installed.IndexOf(row);
            int to = _installed.IndexOf(visible[target]);
            if (from < 0 || to < 0)
            {
                return;
            }

            _installed.Move(from, to);
            SaveInstalled();
            ApplyInstalledFilter();
            InstalledGrid.SelectedItem = row;
            InstalledGrid.ScrollIntoView(row);
        }

        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            var row = InstalledGrid.SelectedItem as InstalledModRow;
            if (row == null)
            {
                SetStatus("Highlight a mod to open its folder.");
                return;
            }

            string root = Functions.ServerPath.GetServersServerFiles(_serverId);
            string path = Path.Combine(root, row.Model.FolderName ?? string.Empty);
            if (!WorkshopModStore.IsInside(root, path) || !Directory.Exists(path))
            {
                SetStatus("Those files are not on disk. Update the mod to download them again.");
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }

        private void ViewSearchOnSteam_Click(object sender, RoutedEventArgs e)
        {
            var row = SearchGrid.SelectedItem as SearchRow;
            OpenWorkshopPage(row == null ? null : row.WorkshopId);
        }

        private void ViewInstalledOnSteam_Click(object sender, RoutedEventArgs e)
        {
            var row = InstalledGrid.SelectedItem as InstalledModRow;
            OpenWorkshopPage(row == null ? null : row.WorkshopId);
        }

        private void OpenWorkshopPage(string workshopId)
        {
            if (string.IsNullOrWhiteSpace(workshopId))
            {
                SetStatus("Highlight a mod that has a workshop ID.");
                return;
            }

            Process.Start("https://steamcommunity.com/sharedfiles/filedetails/?id=" + workshopId);
        }

        private async void SendCode_Click(object sender, RoutedEventArgs e)
        {
            if (_accountWaitingForCode)
            {
                string code = GuardCodeBox.Text.Trim();
                GuardCodeBox.Clear();
                if (code.Length == 0)
                {
                    SetStatus("Type the Steam Guard code first.");
                    return;
                }

                await LoadOwnModsAsync(code);
                return;
            }

            if (!_installer.IsRunning)
            {
                SetStatus("SteamCMD is not waiting for a code.");
                return;
            }

            _installer.SendInput(GuardCodeBox.Text.Trim());
            GuardCodeBox.Clear();
            AppendLog("Sent input to SteamCMD.");
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            if (_installer.IsRunning)
            {
                _installer.Cancel();
                AppendLog("Cancelling SteamCMD.");
            }
        }

        private void OnRowChanged(string propertyName)
        {
            if (_suppressSave)
            {
                return;
            }

            try
            {
                SaveInstalled();
                if (propertyName == "Category")
                {
                    Dispatcher.BeginInvoke(new Action(ApplyInstalledFilter));
                }
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
            }
        }

        private void SaveInstalled()
        {
            _store.Save(_serverId, _installed.Select(row => row.Model).ToList(), _game.UsesDayZLayout);
        }

        private bool IsInstalled(string workshopId)
        {
            return _installed.Any(row => row.Model.WorkshopId == workshopId);
        }

        private List<InstalledModRow> CheckedInstalled()
        {
            return VisibleInstalled().Where(row => row.IsSelected).ToList();
        }

        private IEnumerable<InstalledModRow> VisibleInstalled()
        {
            return InstalledGrid.ItemsSource as IEnumerable<InstalledModRow> ?? Enumerable.Empty<InstalledModRow>();
        }

        private List<string> KeyNamesExcept(InstalledModRow skip)
        {
            var names = new List<string>();
            foreach (InstalledModRow row in _installed)
            {
                if (row == skip || row.Model.KeyFiles == null)
                {
                    continue;
                }

                names.AddRange(row.Model.KeyFiles);
            }

            return names;
        }

        private bool ConfirmServerRunning(string action)
        {
            var main = Owner as MainWindow;
            bool stopped = main == null ? _serverStopped : main.GetServerStatus(_serverId) == MainWindow.ServerStatus.Stopped;
            if (stopped)
            {
                return true;
            }

            MessageBoxResult answer = MessageBox.Show(
                this,
                "The server is running. Files may be locked, and it will not load the change until you restart it. Continue to " + action + "?",
                "Mod Manager",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            return answer == MessageBoxResult.Yes;
        }

        private void SetBusy(bool busy, string status, bool steam)
        {
            _busy = busy;
            BusyBar.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            BusyBar.IsIndeterminate = busy;
            SearchButton.IsEnabled = !busy;
            MyModsButton.IsEnabled = !busy;
            InstallButton.IsEnabled = !busy;
            UpdateButton.IsEnabled = !busy;
            UpdateAllButton.IsEnabled = !busy;
            UninstallButton.IsEnabled = !busy;
            RefreshInstalledButton.IsEnabled = !busy;
            CollectionButton.IsEnabled = !busy;
            ProfileSaveButton.IsEnabled = !busy;
            ProfileApplyButton.IsEnabled = !busy;
            ProfileDeleteButton.IsEnabled = !busy;
            LoadCfgButton.IsEnabled = !busy;
            AddKeyButton.IsEnabled = !busy;
            AddRotationButton.IsEnabled = !busy;
            NommSearchButton.IsEnabled = !busy;
            NommInstallButton.IsEnabled = !busy;
            NommRemoveButton.IsEnabled = !busy;
            NextButton.IsEnabled = !busy && IsPagedList();
            PreviousButton.IsEnabled = !busy && _page > 1 && IsPagedList();
            SendCodeButton.IsEnabled = steam;
            CancelButton.IsEnabled = steam;
            if (steam)
            {
                ShowLog(true);
            }

            SetStatus(status);
            RefreshDetail();
        }

        private bool IsPagedList()
        {
            return PageText.Text.StartsWith("Page");
        }

        private void ShowLog(bool show)
        {
            InstallTools.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            LogToggleButton.Content = show ? "Hide log" : "Show log";
        }

        private void LogToggle_Click(object sender, RoutedEventArgs e)
        {
            ShowLog(InstallTools.Visibility != Visibility.Visible);
        }

        private void SetStatus(string status)
        {
            if (!IsLoaded)
            {
                return;
            }

            StatusText.Text = status ?? string.Empty;
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!IsLoaded)
                {
                    return;
                }

                ShowLog(true);
                LogBox.AppendText(line + Environment.NewLine);
                if (LogBox.LineCount > 400)
                {
                    int cut = LogBox.GetCharacterIndexFromLineIndex(LogBox.LineCount - 300);
                    LogBox.Select(0, Math.Max(0, cut));
                    LogBox.SelectedText = string.Empty;
                }

                LogBox.ScrollToEnd();
            }));
        }

        private static string FormatUnix(long unix)
        {
            if (unix <= 0)
            {
                return string.Empty;
            }

            try
            {
                return DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
            }
            catch
            {
                return string.Empty;
            }
        }

        private void ShowWorkshop(IList<WorkshopItem> items, string pageLabel, bool checkAll)
        {
            _searchRows.Clear();
            if (items != null)
            {
                foreach (WorkshopItem item in items)
                {
                    var row = new SearchRow
                    {
                        Title = item.Title,
                        WorkshopId = item.Id,
                        Subscriptions = item.Subscriptions > 0 ? item.Subscriptions.ToString("N0") : string.Empty,
                        Updated = FormatUnix(item.TimeUpdated),
                        TimeUpdated = item.TimeUpdated,
                        Size = FormatSize(item.FileSize),
                        Summary = item.Summary,
                        Installed = IsInstalled(item.Id),
                        IsSelected = checkAll && !IsInstalled(item.Id)
                    };
                    _searchRows.Add(row);
                    RequestThumbnail(item.PreviewUrl, row);
                }
            }

            PageText.Text = pageLabel;
            if (_searchRows.Count > 0)
            {
                SearchGrid.SelectedIndex = 0;
            }
            else if (Tabs.SelectedIndex == 0)
            {
                ShowSearchDetail(null);
            }
        }

        private static List<WorkshopItem> OrderDetails(IList<string> ids, IList<WorkshopItem> items)
        {
            var ordered = new List<WorkshopItem>();
            if (ids == null || items == null)
            {
                return ordered;
            }

            foreach (string id in ids)
            {
                foreach (WorkshopItem item in items)
                {
                    if (item.Id == id)
                    {
                        ordered.Add(item);
                        break;
                    }
                }
            }

            return ordered;
        }

        private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded || e.Source != Tabs)
            {
                return;
            }

            RefreshDetail();
        }

        private void InstalledGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Tabs.SelectedIndex != 1)
            {
                return;
            }

            ShowInstalledDetail(InstalledGrid.SelectedItem as InstalledModRow);
        }

        private void InstalledGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (_busy || IsInteractive(e.OriginalSource as DependencyObject))
            {
                return;
            }

            var row = InstalledGrid.SelectedItem as InstalledModRow;
            if (row == null)
            {
                return;
            }

            row.Active = !row.Active;
        }

        private void InstalledGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStart = e.GetPosition(null);
            _dragRow = RowFrom(e.OriginalSource as DependencyObject);
        }

        private void InstalledGrid_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (_busy || e.LeftButton != MouseButtonState.Pressed || _dragRow == null)
            {
                return;
            }

            if (IsInteractive(e.OriginalSource as DependencyObject))
            {
                return;
            }

            Point pos = e.GetPosition(null);
            if (Math.Abs(pos.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(pos.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            InstalledModRow dragged = _dragRow;
            try
            {
                DragDrop.DoDragDrop(InstalledGrid, dragged, DragDropEffects.Move);
            }
            catch
            {
            }

            _dragRow = null;
        }

        private void InstalledGrid_DragOver(object sender, DragEventArgs e)
        {
            if (_game.UsesDayZLayout && IsBikeyDrop(e))
            {
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
                return;
            }

            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }

        private void InstalledGrid_Drop(object sender, DragEventArgs e)
        {
            if (_game.UsesDayZLayout && IsBikeyDrop(e))
            {
                e.Handled = true;
                if (!_busy)
                {
                    AcceptKeys(e.Data.GetData(DataFormats.FileDrop) as string[]);
                }

                return;
            }

            InstalledModRow target = RowFrom(e.OriginalSource as DependencyObject);
            InstalledModRow source = e.Data.GetData(typeof(InstalledModRow)) as InstalledModRow ?? _dragRow;
            if (source == null || target == null || source == target)
            {
                return;
            }

            int from = _installed.IndexOf(source);
            int to = _installed.IndexOf(target);
            if (from < 0 || to < 0)
            {
                return;
            }

            _installed.Move(from, to);
            SaveInstalled();
            ApplyInstalledFilter();
            InstalledGrid.SelectedItem = source;
            InstalledGrid.ScrollIntoView(source);
        }

        private async void DetailAction_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0)
            {
                var row = SearchGrid.SelectedItem as SearchRow;
                if (row != null && !row.Installed)
                {
                    await InstallRows(new List<SearchRow> { row }, false);
                }

                return;
            }

            var installed = InstalledGrid.SelectedItem as InstalledModRow;
            if (installed != null && installed.UpdateAvailable)
            {
                await UpdateRows(new List<InstalledModRow> { installed });
            }
        }

        private void DetailSteam_Click(object sender, RoutedEventArgs e)
        {
            if (Tabs.SelectedIndex == 0)
            {
                var row = SearchGrid.SelectedItem as SearchRow;
                OpenWorkshopPage(row == null ? null : row.WorkshopId);
                return;
            }

            var installed = InstalledGrid.SelectedItem as InstalledModRow;
            OpenWorkshopPage(installed == null ? null : installed.WorkshopId);
        }

        private void RefreshDetail()
        {
            if (!IsLoaded)
            {
                return;
            }

            if (Tabs.SelectedIndex == 0)
            {
                ShowSearchDetail(SearchGrid.SelectedItem as SearchRow);
            }
            else
            {
                ShowInstalledDetail(InstalledGrid.SelectedItem as InstalledModRow);
            }
        }

        private void ShowSearchDetail(SearchRow row)
        {
            WatchDetail(row);
            if (row == null)
            {
                ClearDetail("Select a mod", "The description, size, and preview show up here.");
                return;
            }

            DetailTitle.Text = row.Title;
            DetailMeta.Text = JoinMeta(row.Subscriptions + (string.IsNullOrWhiteSpace(row.Subscriptions) ? string.Empty : " subscriptions"), row.Size, row.Updated, row.InstalledLabel);
            DetailSummary.Text = string.IsNullOrWhiteSpace(row.Summary) ? "Steam didn't include a description." : row.Summary;
            DetailImage.Source = row.Thumbnail;
            DetailSteam.Visibility = Visibility.Visible;
            DetailAction.Visibility = Visibility.Visible;
            DetailAction.Content = row.Installed ? "Already installed" : "Install this mod";
            DetailAction.IsEnabled = !row.Installed && !_busy;
        }

        private void ShowInstalledDetail(InstalledModRow row)
        {
            WatchDetail(row);
            if (row == null)
            {
                ClearDetail("Select a mod", "Drag a row to change the load order. Double-click a row to enable or disable it.");
                return;
            }

            DetailTitle.Text = row.Title;
            DetailMeta.Text = JoinMeta("#" + row.Order, row.FolderName, row.WorkshopId, row.UpdatedLabel);
            DetailSummary.Text = row.StatusLabel + (string.IsNullOrWhiteSpace(row.Model.Category) ? string.Empty : Environment.NewLine + row.Model.Category);
            DetailImage.Source = row.Thumbnail;
            DetailSteam.Visibility = string.IsNullOrWhiteSpace(row.WorkshopId) ? Visibility.Collapsed : Visibility.Visible;
            DetailAction.Visibility = row.UpdateAvailable ? Visibility.Visible : Visibility.Collapsed;
            DetailAction.Content = "Update this mod";
            DetailAction.IsEnabled = !_busy;
        }

        private void ClearDetail(string title, string summary)
        {
            DetailTitle.Text = title;
            DetailMeta.Text = string.Empty;
            DetailSummary.Text = summary;
            DetailImage.Source = null;
            DetailSteam.Visibility = Visibility.Collapsed;
            DetailAction.Visibility = Visibility.Collapsed;
        }

        private void WatchDetail(INotifyPropertyChanged row)
        {
            if (_watchedDetail != null)
            {
                _watchedDetail.PropertyChanged -= DetailChanged;
            }

            _watchedDetail = row;
            if (_watchedDetail != null)
            {
                _watchedDetail.PropertyChanged += DetailChanged;
            }
        }

        private void DetailChanged(object sender, PropertyChangedEventArgs e)
        {
            if (!IsLoaded || sender != _watchedDetail)
            {
                return;
            }

            if (e.PropertyName == null || e.PropertyName == "Thumbnail" || e.PropertyName == "Installed" || e.PropertyName == "InstalledLabel" || e.PropertyName == "StatusLabel" || e.PropertyName == "StatusKind" || e.PropertyName == "UpdateAvailable" || e.PropertyName == "Order")
            {
                RefreshDetail();
            }
        }

        private static string JoinMeta(params string[] parts)
        {
            var kept = new List<string>();
            foreach (string part in parts)
            {
                if (!string.IsNullOrWhiteSpace(part))
                {
                    kept.Add(part.Trim());
                }
            }

            return string.Join("   ·   ", kept.ToArray());
        }

        private static InstalledModRow RowFrom(DependencyObject source)
        {
            while (source != null && !(source is DataGridRow))
            {
                source = VisualTreeHelper.GetParent(source);
            }

            var gridRow = source as DataGridRow;
            return gridRow == null ? null : gridRow.Item as InstalledModRow;
        }

        private static bool IsInteractive(DependencyObject source)
        {
            while (source != null)
            {
                if (source is CheckBox || source is ComboBox || source is Button || source is TextBox || source is DataGridColumnHeader)
                {
                    return true;
                }

                source = VisualTreeHelper.GetParent(source);
            }

            return false;
        }

        private InstalledModRow Track(InstalledWorkshopMod mod)
        {
            var row = new InstalledModRow(mod) { Changed = OnRowChanged };
            RequestThumbnail(mod.PreviewUrl, row);
            return row;
        }

        private static void RequestThumbnail(string url, SearchRow row)
        {
            WorkshopThumbnails.Request(url, image => row.Thumbnail = image);
        }

        private static void RequestThumbnail(string url, InstalledModRow row)
        {
            WorkshopThumbnails.Request(url, image => row.Thumbnail = image);
        }

        private static string FormatSize(long bytes)
        {
            if (bytes <= 0)
            {
                return string.Empty;
            }

            if (bytes < 1024)
            {
                return bytes + " B";
            }

            if (bytes < 1024 * 1024)
            {
                return (bytes / 1024.0).ToString("0.#") + " KB";
            }

            if (bytes < 1024L * 1024 * 1024)
            {
                return (bytes / 1024.0 / 1024.0).ToString("0.#") + " MB";
            }

            return (bytes / 1024.0 / 1024.0 / 1024.0).ToString("0.##") + " GB";
        }
    }

    public class SearchRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _installed;

        public event PropertyChangedEventHandler PropertyChanged;

        public bool IsSelected
        {
            get { return _isSelected; }
            set { Set(ref _isSelected, value); }
        }

        private ImageSource _thumbnail;

        public string Title { get; set; }
        public string WorkshopId { get; set; }
        public string Subscriptions { get; set; }
        public string Updated { get; set; }
        public long TimeUpdated { get; set; }
        public string Size { get; set; }
        public string Summary { get; set; }

        public bool Installed
        {
            get { return _installed; }
            set
            {
                if (Set(ref _installed, value))
                {
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(InstalledLabel)));
                }
            }
        }

        public string InstalledLabel { get { return _installed ? "Installed" : string.Empty; } }

        public ImageSource Thumbnail
        {
            get { return _thumbnail; }
            set
            {
                _thumbnail = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumbnail)));
            }
        }

        private bool Set(ref bool field, bool value)
        {
            if (field == value)
            {
                return false;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
            return true;
        }
    }

    public class InstalledModRow : INotifyPropertyChanged
    {
        private bool _isSelected;
        private bool _updateAvailable;

        public InstalledModRow(InstalledWorkshopMod model)
        {
            Model = model;
        }

        public event PropertyChangedEventHandler PropertyChanged;
        public Action<string> Changed;
        public InstalledWorkshopMod Model { get; private set; }
        public string[] Categories { get; } = new[] { WorkshopModStore.ClientAndServer, WorkshopModStore.ServerOnly };

        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (_isSelected == value)
                {
                    return;
                }

                _isSelected = value;
                Notify(nameof(IsSelected));
            }
        }

        private ImageSource _thumbnail;

        public string Title { get { return string.IsNullOrWhiteSpace(Model.Title) ? Model.FolderName : Model.Title; } }

        public ImageSource Thumbnail
        {
            get { return _thumbnail; }
            set
            {
                _thumbnail = value;
                Notify(nameof(Thumbnail));
            }
        }
        public string FolderName { get { return Model.FolderName; } }
        public string WorkshopId { get { return Model.WorkshopId; } }

        public string Category
        {
            get { return Model.Category; }
            set
            {
                if (Model.Category == value)
                {
                    return;
                }

                Model.Category = value;
                Notify(nameof(Category));
                Changed?.Invoke(nameof(Category));
            }
        }

        public bool Active
        {
            get { return Model.Active; }
            set
            {
                if (Model.Active == value)
                {
                    return;
                }

                Model.Active = value;
                Notify(nameof(Active));
                Changed?.Invoke(nameof(Active));
            }
        }

        public bool UpdateAvailable
        {
            get { return _updateAvailable; }
            set
            {
                if (_updateAvailable == value)
                {
                    return;
                }

                _updateAvailable = value;
                Notify(nameof(UpdateAvailable));
                Notify(nameof(StatusLabel));
                Notify(nameof(StatusKind));
            }
        }

        public string StatusKind
        {
            get
            {
                if (!Model.FilesPresent)
                {
                    return "Missing";
                }

                return _updateAvailable ? "Update" : "Installed";
            }
        }

        public int Order { get; private set; }

        public void SetOrder(int order)
        {
            if (Order == order)
            {
                return;
            }

            Order = order;
            Notify(nameof(Order));
        }

        public string UpdatedLabel
        {
            get
            {
                if (Model.TimeUpdated <= 0)
                {
                    return string.Empty;
                }

                try
                {
                    return DateTimeOffset.FromUnixTimeSeconds(Model.TimeUpdated).LocalDateTime.ToString("yyyy-MM-dd HH:mm");
                }
                catch
                {
                    return string.Empty;
                }
            }
        }

        public string StatusLabel
        {
            get
            {
                if (!Model.FilesPresent)
                {
                    return "Missing files";
                }

                return _updateAvailable ? "Update available" : "Installed";
            }
        }

        public void Replace(InstalledWorkshopMod mod)
        {
            bool selected = _isSelected;
            Model = mod;
            _isSelected = selected;
            _updateAvailable = false;
            Notify(null);
        }

        public void RefreshLabels()
        {
            Notify(null);
        }

        public bool ApplySteam(string title, long steamUpdated, string previewUrl)
        {
            bool changed = false;
            if (!string.IsNullOrWhiteSpace(title) && Model.Title != title)
            {
                Model.Title = title;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(previewUrl) && Model.PreviewUrl != previewUrl)
            {
                Model.PreviewUrl = previewUrl;
                changed = true;
            }

            if (Model.TimeUpdated <= 0 && steamUpdated > 0)
            {
                Model.TimeUpdated = steamUpdated;
                changed = true;
                _updateAvailable = false;
            }
            else
            {
                _updateAvailable = steamUpdated > Model.TimeUpdated && Model.TimeUpdated > 0;
            }

            Notify(null);
            return changed;
        }

        private void Notify(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
