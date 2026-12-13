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
using System.Windows.Input;
using MahApps.Metro.Controls;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM
{
    public partial class ModManagerWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly WorkshopGame _game;
        private readonly bool _serverStopped;
        private readonly SteamWorkshopClient _client = new SteamWorkshopClient();
        private readonly WorkshopModStore _store = new WorkshopModStore();
        private readonly WorkshopInstaller _installer = new WorkshopInstaller();
        private readonly ObservableCollection<SearchRow> _searchRows = new ObservableCollection<SearchRow>();
        private readonly ObservableCollection<InstalledModRow> _installed = new ObservableCollection<InstalledModRow>();
        private string _query = string.Empty;
        private int _page = 1;
        private bool _busy;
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
                ? "Search the Steam Workshop, check the mods you want, and install them. Enabled mods load on the next server start. Client + Server mods use -mod, and Server Only mods use -serverMod. Load order is top to bottom, so put frameworks first. Paste a collection to install it in that order, and save the list as a profile. DayZ downloads use the Steam account from Install Game Server, Set Account."
                : "Search the Steam Workshop and install mods into this server's workshop folder. You can paste a collection or save the list as a profile. Launch options for this game are not changed from here.";
            if (!_serverStopped)
            {
                HintText.Text += " The server is running, so restart it before a mod change takes effect.";
            }

            if (!_game.UsesDayZLayout)
            {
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

                _searchRows.Clear();
                foreach (WorkshopItem item in result.Items)
                {
                    _searchRows.Add(new SearchRow
                    {
                        Title = item.Title,
                        WorkshopId = item.Id,
                        Subscriptions = item.Subscriptions > 0 ? item.Subscriptions.ToString("N0") : string.Empty,
                        Updated = FormatUnix(item.TimeUpdated),
                        TimeUpdated = item.TimeUpdated,
                        Size = FormatSize(item.FileSize),
                        Summary = item.Summary,
                        Installed = IsInstalled(item.Id)
                    });
                }

                PageText.Text = result.LookedUpById ? "Workshop id" : "Page " + _page;
                PreviousButton.IsEnabled = !result.LookedUpById && _page > 1;
                NextButton.IsEnabled = !result.LookedUpById;
                SearchSummary.Text = string.Empty;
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
            var row = SearchGrid.SelectedItem as SearchRow;
            SearchSummary.Text = row == null ? string.Empty : row.Summary;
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

            if (!ConfirmServerRunning("install"))
            {
                return;
            }

            LogBox.Clear();
            _installer.ResetCancel();
            SetBusy(true, "Installing...", true);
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

            if (!ConfirmServerRunning("update"))
            {
                return;
            }

            LogBox.Clear();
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

            if (!ConfirmServerRunning("install"))
            {
                return;
            }

            if (ids.Count == 1)
            {
                string only = ids[0];
                SetStatus("Checking that collection...");
                Tuple<List<string>, string> boxed = await Task.Run(() =>
                {
                    string collectionError;
                    List<string> children = _client.GetCollectionItemIds(only, out collectionError);
                    return Tuple.Create(children, collectionError);
                });
                if (!string.IsNullOrWhiteSpace(boxed.Item2))
                {
                    SetStatus(boxed.Item2);
                    return;
                }

                if (boxed.Item1.Count > 0)
                {
                    ids = boxed.Item1;
                }
            }

            LogBox.Clear();
            _installer.ResetCancel();
            SetBusy(true, "Installing collection...", true);
            if (!await BackupIfStopped("installing a collection"))
            {
                SetBusy(false, "Backup failed. Nothing was changed.", false);
                return;
            }

            int installed = 0;
            try
            {
                foreach (string id in ids)
                {
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (IsInstalled(id))
                    {
                        AppendLog("Already installed: " + id);
                        continue;
                    }

                    SetStatus("Installing " + id);
                    WorkshopInstallResult result = await InstallOne(id, "Workshop item " + id, 0, null);
                    if (!IsLoaded)
                    {
                        return;
                    }

                    if (result.Cancelled)
                    {
                        MoveIdsFirst(ids);
                        SetBusy(false, "Cancelled.", false);
                        return;
                    }

                    if (!result.Ok)
                    {
                        MoveIdsFirst(ids);
                        SetBusy(false, result.Error, false);
                        return;
                    }

                    installed++;
                }

                MoveIdsFirst(ids);
                InstalledTab.IsSelected = true;
                SetBusy(false, "Collection ready. Installed " + installed + " new mod" + (installed == 1 ? "" : "s") + ". Restart the server to load them.", false);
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

                if (row != null)
                {
                    row.RefreshLabels();
                    _installed.Add(row);
                }
            }

            SaveInstalled();
            ApplyInstalledFilter();
            SetStatus("Applied profile " + ModProfiles.Safe(ProfileNameBox.Text) + ". Restart the server to load it.");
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
                _installed.Add(new InstalledModRow(result.Mod) { Changed = OnRowChanged });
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
                    _installed.Add(new InstalledModRow(mod) { Changed = OnRowChanged });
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

                    if (row.ApplySteam(item.Title, item.TimeUpdated))
                    {
                        changed = true;
                    }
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

        private void SendCode_Click(object sender, RoutedEventArgs e)
        {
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
            InstallButton.IsEnabled = !busy;
            UpdateButton.IsEnabled = !busy;
            UninstallButton.IsEnabled = !busy;
            RefreshInstalledButton.IsEnabled = !busy;
            CollectionButton.IsEnabled = !busy;
            ProfileSaveButton.IsEnabled = !busy;
            ProfileApplyButton.IsEnabled = !busy;
            ProfileDeleteButton.IsEnabled = !busy;
            NextButton.IsEnabled = !busy && PageText.Text != "Workshop id";
            PreviousButton.IsEnabled = !busy && _page > 1 && PageText.Text != "Workshop id";
            SendCodeButton.IsEnabled = steam;
            CancelButton.IsEnabled = steam;
            SetStatus(status);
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

        public string Title { get { return string.IsNullOrWhiteSpace(Model.Title) ? Model.FolderName : Model.Title; } }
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
            }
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

        public bool ApplySteam(string title, long steamUpdated)
        {
            bool changed = false;
            if (!string.IsNullOrWhiteSpace(title) && Model.Title != title)
            {
                Model.Title = title;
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
