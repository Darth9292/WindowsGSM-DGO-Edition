using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using MahApps.Metro.Controls;
using Microsoft.Win32;
using WindowsGSM.Functions.ModCatalog;

namespace WindowsGSM
{
    public partial class CatalogModWindow : MetroWindow
    {
        private readonly string _serverId;
        private readonly string _gameName;
        private readonly CatalogGame _game;
        private readonly bool _serverStopped;
        private readonly ObservableCollection<SearchRow> _searchRows = new ObservableCollection<SearchRow>();
        private readonly ObservableCollection<InstalledRow> _installed = new ObservableCollection<InstalledRow>();
        private int _page = 1;
        private bool _busy;

        public string ServerId { get { return _serverId; } }

        public CatalogModWindow(string serverId, string serverName, string gameName, bool serverStopped)
        {
            _serverId = serverId;
            _gameName = gameName;
            _serverStopped = serverStopped;
            if (!ModCatalog.TryGet(gameName, out _game))
            {
                throw new InvalidOperationException("This game has no mod catalog.");
            }

            InitializeComponent();
            Title = "Mod Manager - " + serverName;
            HeaderText.Text = serverName;
            SubText.Text = gameName + "   ·   " + _game.SourceName;
            HintText.Text = _game.Hint;
            if (_game.NeedsSearchKey && !ModApiKeys.HasSearchKey(_game))
            {
                HintText.Text += " " + ModApiKeys.SearchKeyHint(_game);
            }

            if (!_serverStopped)
            {
                HintText.Text += " The server is running, so restart it before a mod change takes effect.";
            }

            if (_game.Kind == CatalogKind.VintageStory)
            {
                IncludeClientBox.Visibility = Visibility.Visible;
            }

            if (_game.Kind == CatalogKind.Nexus)
            {
                InstallZipButton.Visibility = Visibility.Visible;
            }

            SearchGrid.ItemsSource = _searchRows;
            InstalledGrid.ItemsSource = _installed;
            RefreshKeyState();
            Loaded += OnLoaded;
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            Loaded -= OnLoaded;
            ReloadInstalled();
            if (!_game.NeedsSearchKey || ModApiKeys.HasSearchKey(_game))
            {
                await RunSearchAsync();
            }
            else
            {
                SetStatus(ModApiKeys.SearchKeyHint(_game));
            }
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            _page = 1;
            await RunSearchAsync();
        }

        private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _page = 1;
                await RunSearchAsync();
            }
        }

        private async void Previous_Click(object sender, RoutedEventArgs e)
        {
            if (_page > 1)
            {
                _page--;
                await RunSearchAsync();
            }
        }

        private async void Next_Click(object sender, RoutedEventArgs e)
        {
            _page++;
            await RunSearchAsync();
        }

        private async void AddId_Click(object sender, RoutedEventArgs e)
        {
            string id = CatalogClients.NormalizeId(_game, IdBox.Text);
            if (string.IsNullOrWhiteSpace(id))
            {
                SetStatus("Paste a mod id first.");
                return;
            }

            await InstallModsAsync(new List<CatalogMod> { new CatalogMod { Id = id, Name = id } });
        }

        private async void Install_Click(object sender, RoutedEventArgs e)
        {
            var chosen = new List<CatalogMod>();
            foreach (SearchRow row in _searchRows)
            {
                if (row.IsSelected)
                {
                    chosen.Add(row.Mod);
                }
            }

            if (chosen.Count == 0 && SearchGrid.SelectedItem is SearchRow selected)
            {
                chosen.Add(selected.Mod);
            }

            if (chosen.Count == 0)
            {
                SetStatus("Check a mod first.");
                return;
            }

            await InstallModsAsync(chosen);
        }

        private async void SearchGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            SearchRow row = SearchGrid.SelectedItem as SearchRow;
            if (row == null)
            {
                return;
            }

            await InstallModsAsync(new List<CatalogMod> { row.Mod });
        }

        private async void InstallZip_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog();
            dialog.Filter = "Zip files|*.zip";
            dialog.Title = "Choose a 7 Days to Die mod zip";
            if (dialog.ShowDialog(this) != true)
            {
                return;
            }

            await RunBusyAsync(async () =>
            {
                await CatalogInstaller.InstallZipAsync(_serverId, _gameName, dialog.FileName, SetStatus);
                ReloadInstalled();
            });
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

        private void CheckAllInstalled_Click(object sender, RoutedEventArgs e)
        {
            foreach (InstalledRow row in _installed)
            {
                row.IsSelected = true;
            }
        }

        private void UncheckInstalled_Click(object sender, RoutedEventArgs e)
        {
            foreach (InstalledRow row in _installed)
            {
                row.IsSelected = false;
            }
        }

        private void Enable_Click(object sender, RoutedEventArgs e)
        {
            SetCheckedEnabled(true);
        }

        private void Disable_Click(object sender, RoutedEventArgs e)
        {
            SetCheckedEnabled(false);
        }

        private void Uninstall_Click(object sender, RoutedEventArgs e)
        {
            var ids = CheckedInstalled();
            if (ids.Count == 0)
            {
                SetStatus("Check an installed mod first.");
                return;
            }

            foreach (string id in ids)
            {
                CatalogInstaller.Remove(_serverId, _gameName, id);
            }

            ReloadInstalled();
            SetStatus("Removed " + ids.Count.ToString() + " mod" + (ids.Count == 1 ? string.Empty : "s") + ".");
        }

        private void RefreshInstalled_Click(object sender, RoutedEventArgs e)
        {
            ReloadInstalled();
        }

        private void InstalledGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            InstalledRow row = InstalledGrid.SelectedItem as InstalledRow;
            if (row == null)
            {
                return;
            }

            CatalogInstaller.SetEnabled(_serverId, _gameName, row.Id, !row.Enabled);
            ReloadInstalled();
        }

        private void SaveKeys_Click(object sender, RoutedEventArgs e)
        {
            SaveIfTyped(ModApiKeys.ModIo, ModIoKeyBox.Password);
            SaveIfTyped(ModApiKeys.CurseForge, CurseKeyBox.Password);
            SaveIfTyped(ModApiKeys.Nexus, NexusKeyBox.Password);
            SaveIfTyped(ModApiKeys.AbioticToken, AbioticTokenBox.Password);
            SaveIfTyped(ModApiKeys.EcoToken, EcoTokenBox.Password);
            ModIoKeyBox.Password = string.Empty;
            CurseKeyBox.Password = string.Empty;
            NexusKeyBox.Password = string.Empty;
            AbioticTokenBox.Password = string.Empty;
            EcoTokenBox.Password = string.Empty;
            RefreshKeyState();
            SetStatus("Keys saved on this computer.");
        }

        private void ClearKeys_Click(object sender, RoutedEventArgs e)
        {
            ModApiKeys.Write(ModApiKeys.ModIo, string.Empty);
            ModApiKeys.Write(ModApiKeys.CurseForge, string.Empty);
            ModApiKeys.Write(ModApiKeys.Nexus, string.Empty);
            ModApiKeys.Write(ModApiKeys.AbioticToken, string.Empty);
            ModApiKeys.Write(ModApiKeys.EcoToken, string.Empty);
            CatalogLoader.ClearEcoAccessTokens();
            RefreshKeyState();
            SetStatus("Saved keys were removed.");
        }

        private async Task RunSearchAsync()
        {
            if (_game.NeedsSearchKey && !ModApiKeys.HasSearchKey(_game))
            {
                SetStatus(ModApiKeys.SearchKeyHint(_game));
                Tabs.SelectedIndex = 2;
                return;
            }

            await RunBusyAsync(async () =>
            {
                CatalogSearchResult result = await CatalogClients.SearchAsync(_game, SearchBox.Text, IncludeClientBox.IsChecked == true, _page);
                _searchRows.Clear();
                foreach (CatalogMod mod in result.Mods)
                {
                    _searchRows.Add(new SearchRow(mod));
                }

                _page = result.Page;
                PageText.Text = "Page " + _page.ToString();
                PreviousButton.IsEnabled = _page > 1;
                NextButton.IsEnabled = result.HasMore;
                string note = result.Mods.Count.ToString() + " mod" + (result.Mods.Count == 1 ? string.Empty : "s");
                if (!string.IsNullOrWhiteSpace(result.Note))
                {
                    note += ". " + result.Note;
                }

                SetStatus(note);
            });
        }

        private async Task InstallModsAsync(List<CatalogMod> mods)
        {
            await RunBusyAsync(async () =>
            {
                foreach (CatalogMod mod in mods)
                {
                    await CatalogInstaller.InstallAsync(_serverId, _gameName, mod, SetStatus);
                }

                ReloadInstalled();
            });
        }

        private async Task RunBusyAsync(Func<Task> work)
        {
            if (_busy)
            {
                return;
            }

            _busy = true;
            BusyBar.Visibility = Visibility.Visible;
            try
            {
                await work();
            }
            catch (Exception ex)
            {
                SetStatus(CatalogHttpSafe(ex.Message));
            }
            finally
            {
                _busy = false;
                BusyBar.Visibility = Visibility.Collapsed;
            }
        }

        private void ReloadInstalled()
        {
            _installed.Clear();
            foreach (CatalogInstall row in CatalogStore.Load(_serverId))
            {
                _installed.Add(new InstalledRow(row));
            }
        }

        private void SetCheckedEnabled(bool enabled)
        {
            var ids = CheckedInstalled();
            if (ids.Count == 0)
            {
                SetStatus("Check an installed mod first.");
                return;
            }

            foreach (string id in ids)
            {
                CatalogInstaller.SetEnabled(_serverId, _gameName, id, enabled);
            }

            ReloadInstalled();
        }

        private List<string> CheckedInstalled()
        {
            var ids = new List<string>();
            foreach (InstalledRow row in _installed)
            {
                if (row.IsSelected)
                {
                    ids.Add(row.Id);
                }
            }

            return ids;
        }

        private void RefreshKeyState()
        {
            ModIoKeyState.Text = ModApiKeys.Has(ModApiKeys.ModIo) ? "A mod.io key is saved." : "No mod.io key is saved.";
            CurseKeyState.Text = ModApiKeys.Has(ModApiKeys.CurseForge) ? "A CurseForge key is saved." : "No CurseForge key is saved.";
            NexusKeyState.Text = ModApiKeys.Has(ModApiKeys.Nexus) ? "A Nexus key is saved." : "No Nexus key is saved.";
            AbioticTokenState.Text = ModApiKeys.Has(ModApiKeys.AbioticToken) ? "An Abiotic Factor token is saved." : "No Abiotic Factor token is saved.";
            EcoTokenState.Text = ModApiKeys.Has(ModApiKeys.EcoToken) ? "An Eco token is saved." : "No Eco token is saved.";
        }

        private static void SaveIfTyped(string name, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                ModApiKeys.Write(name, value);
            }
        }

        private void SetStatus(string text)
        {
            StatusText.Text = text ?? string.Empty;
        }

        private static string CatalogHttpSafe(string text)
        {
            return WindowsGSM.Functions.ModCatalog.CatalogHttp.Redact(text ?? string.Empty);
        }

        private sealed class SearchRow : INotifyPropertyChanged
        {
            private bool _selected;

            public SearchRow(CatalogMod mod)
            {
                Mod = mod;
            }

            public CatalogMod Mod { get; }
            public string Name { get { return Mod.Name; } }
            public string Id { get { return Mod.Id; } }
            public string Author { get { return Mod.Author; } }
            public string Side { get { return Mod.Side; } }
            public string Version { get { return Mod.Version; } }

            public bool IsSelected
            {
                get { return _selected; }
                set
                {
                    _selected = value;
                    PropertyChangedEventHandler handler = PropertyChanged;
                    if (handler != null)
                    {
                        handler(this, new PropertyChangedEventArgs("IsSelected"));
                    }
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private sealed class InstalledRow : INotifyPropertyChanged
        {
            private bool _selected;

            public InstalledRow(CatalogInstall install)
            {
                Id = install.Id;
                Name = install.Name;
                Version = install.Version;
                Enabled = install.Enabled;
            }

            public string Id { get; }
            public string Name { get; }
            public string Version { get; }
            public bool Enabled { get; }
            public string EnabledLabel { get { return Enabled ? "Yes" : "No"; } }

            public bool IsSelected
            {
                get { return _selected; }
                set
                {
                    _selected = value;
                    PropertyChangedEventHandler handler = PropertyChanged;
                    if (handler != null)
                    {
                        handler(this, new PropertyChangedEventArgs("IsSelected"));
                    }
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }
    }
}
