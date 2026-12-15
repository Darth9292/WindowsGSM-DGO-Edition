using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using WindowsGSM.Functions.NuclearOption;

namespace WindowsGSM
{
    public partial class ModManagerWindow
    {
        private readonly ObservableCollection<NommRow> _nommRows = new ObservableCollection<NommRow>();
        private bool _nommGridReady;

        private async Task RefreshNommIfVisibleAsync()
        {
            if (NommTab.Visibility != Visibility.Visible)
            {
                return;
            }

            if (!_nommGridReady)
            {
                NommGrid.ItemsSource = _nommRows;
                _nommGridReady = true;
            }

            ReloadNommInstalled();
            await NommSearchAsync();
        }

        private async void NommSearch_Click(object sender, RoutedEventArgs e)
        {
            await NommSearchAsync();
        }

        private async Task NommSearchAsync()
        {
            if (NommTab.Visibility != Visibility.Visible)
            {
                return;
            }

            try
            {
                SetBusy(true, "Loading the NOMM list...", false);
                bool includeClient = NommClientBox.IsChecked == true;
                var found = await NommClient.SearchAsync(NommSearchBox.Text, includeClient);
                _nommRows.Clear();
                foreach (NommMod mod in found)
                {
                    _nommRows.Add(new NommRow
                    {
                        Id = mod.Id,
                        Name = mod.Name,
                        Side = mod.Side,
                        Authors = mod.Authors,
                        Description = mod.Description,
                        Mod = mod
                    });
                }

                SetStatus(_nommRows.Count + " mods on the NOMM list" + (includeClient ? ", including client-only." : ". Client-only mods are hidden."));
            }
            catch (Exception ex)
            {
                SetStatus("Could not load the NOMM list. " + ex.Message);
            }
            finally
            {
                SetBusy(false, StatusText.Text, false);
            }
        }

        private async void NommInstall_Click(object sender, RoutedEventArgs e)
        {
            NommRow[] picked = _nommRows.Where(row => row.IsChecked).ToArray();
            if (picked.Length == 0)
            {
                SetStatus("Check the NOMM mods to install.");
                return;
            }

            if (!_serverStopped)
            {
                MessageBoxResult answer = MessageBox.Show(this, "The server is running. Install anyway? Restart it before the mods load.", "NOMM", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (answer != MessageBoxResult.Yes)
                {
                    return;
                }
            }

            SetBusy(true, "Installing from the NOMM list...", false);
            try
            {
                foreach (NommRow row in picked)
                {
                    await NommClient.InstallAsync(_serverId, row.Mod, AppendLog);
                    row.IsChecked = false;
                }

                ReloadNommInstalled();
                SetStatus("NOMM install finished. Restart the server so the mods load.");
            }
            catch (Exception ex)
            {
                AppendLog(ex.Message);
                SetStatus(ex.Message);
            }
            finally
            {
                SetBusy(false, StatusText.Text, false);
            }
        }

        private void NommRemove_Click(object sender, RoutedEventArgs e)
        {
            NommInstall selected = NommInstalledGrid.SelectedItem as NommInstall;
            if (selected == null)
            {
                SetStatus("Select an installed NOMM mod to remove.");
                return;
            }

            NommClient.Remove(_serverId, selected.Id);
            ReloadNommInstalled();
            AppendLog("Removed " + selected.Name + ". Restart the server so it unloads.");
            SetStatus("Removed " + selected.Name + ".");
        }

        private void AddRotation_Click(object sender, RoutedEventArgs e)
        {
            SearchRow[] picked = _searchRows.Where(row => row.IsSelected && !string.IsNullOrWhiteSpace(row.WorkshopId)).ToArray();
            if (picked.Length == 0)
            {
                SetStatus("Check the workshop missions to add. A plane skin id will not load as a mission.");
                return;
            }

            foreach (SearchRow row in picked)
            {
                NuclearOptionConfig.AddWorkshopMission(_serverId, row.WorkshopId);
                AppendLog("Added workshop " + row.WorkshopId + " (" + row.Title + ") to the mission rotation. Skip this if the item is a skin.");
            }

            SetStatus("Added " + picked.Length + " workshop id" + (picked.Length == 1 ? "" : "s") + " to the mission rotation. Only do this for missions. Skins stay as player downloads.");
        }

        private void ReloadNommInstalled()
        {
            NommInstalledGrid.ItemsSource = NommClient.Installed(_serverId);
        }
    }

    public sealed class NommRow : INotifyPropertyChanged
    {
        private bool _isChecked;

        public string Id { get; set; }
        public string Name { get; set; }
        public string Side { get; set; }
        public string Authors { get; set; }
        public string Description { get; set; }
        public NommMod Mod { get; set; }

        public bool IsChecked
        {
            get { return _isChecked; }
            set
            {
                if (_isChecked == value)
                {
                    return;
                }

                _isChecked = value;
                var handler = PropertyChanged;
                if (handler != null)
                {
                    handler(this, new PropertyChangedEventArgs("IsChecked"));
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }
}
