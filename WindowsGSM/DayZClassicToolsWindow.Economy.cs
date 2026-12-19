using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowsGSM.Functions.DayZClassic;

namespace WindowsGSM
{
    public partial class DayZClassicToolsWindow
    {
        private List<ClassicMissionFile> _classicFiles = new List<ClassicMissionFile>();
        private List<EpochPriceRow> _epochPrices = new List<EpochPriceRow>();
        private List<EpochTraderRow> _epochTraders = new List<EpochTraderRow>();
        private List<EpochLootRow> _epochLoot = new List<EpochLootRow>();
        private List<DayZModSettingRow> _modSettings = new List<DayZModSettingRow>();
        private string _loadedMissionRoot;

        private void LoadClassicEconomy()
        {
            if (_epoch)
            {
                DayZModSettingGrid.Visibility = Visibility.Collapsed;
                EpochLootGrid.Visibility = Visibility.Visible;
            }
            else
            {
                EpochTraderTab.Visibility = Visibility.Collapsed;
                EpochLootGrid.Visibility = Visibility.Visible;
                DayZModSettingGrid.Visibility = Visibility.Visible;
            }

            ReloadClassicFiles();
            ReloadEpoch();
            ReloadClassicLoot();
            RememberClassicMission();
        }

        private void RememberClassicMission()
        {
            try
            {
                _loadedMissionRoot = ClassicMissionFiles.MissionRoot(_serverId, _epoch);
            }
            catch (Exception)
            {
                _loadedMissionRoot = null;
            }
        }

        private bool ClassicMissionStillLoaded()
        {
            try
            {
                string current = ClassicMissionFiles.MissionRoot(_serverId, _epoch);
                if (!string.IsNullOrEmpty(_loadedMissionRoot)
                    && string.Equals(Path.GetFullPath(current), Path.GetFullPath(_loadedMissionRoot), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch (Exception)
            {
            }

            StatusText.Text = "The mission changed. Reload these files before saving.";
            return false;
        }

        private void ReloadClassicFiles_Click(object sender, RoutedEventArgs e)
        {
            ReloadClassicFiles();
        }

        private void ReloadClassicFiles()
        {
            try
            {
                ClassicMissionPathText.Text = ClassicMissionFiles.MissionRoot(_serverId, _epoch);
                _classicFiles = ClassicMissionFiles.List(_serverId, _epoch);
                ClassicFileGrid.ItemsSource = _classicFiles;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void PrepareClassicFiles_Click(object sender, RoutedEventArgs e)
        {
            string error = _epoch ? EpochMissionCopy.Prepare(_serverId) : DayZModLootFiles.Prepare(_serverId);
            if (error != null)
            {
                StatusText.Text = error;
                return;
            }

            StatusText.Text = _epoch
                ? "Copied Epoch trader and loot configs into the mission from the current pack. The previous copies are in cache\\mission-backup. The signed PBO was left unchanged. Restart the server after edits."
                : "Copied DayZ Mod loot scripts and loot tables into the mission from the current pack. The previous copies are in cache\\mission-backup. Restart the server after edits.";
            LoadClassicEconomy();
        }

        private void OpenClassicFile_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedClassicFile();
        }

        private void ClassicFileGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OpenSelectedClassicFile();
        }

        private void OpenSelectedClassicFile()
        {
            ClassicMissionFile file = ClassicFileGrid.SelectedItem as ClassicMissionFile;
            if (file == null)
            {
                StatusText.Text = "Select a mission file first.";
                return;
            }

            var editor = new DayZRawEditorWindow(file.RelativePath, file.FullPath, text => ClassicMissionFiles.Save(_serverId, _epoch, file.RelativePath, text), () => ClassicMissionFiles.Read(_serverId, _epoch, file.RelativePath), () => ClassicMissionFiles.Resolve(_serverId, _epoch, file.RelativePath)) { Owner = this };
            editor.ShowDialog();
            LoadClassicEconomy();
        }

        private void ReloadEpoch_Click(object sender, RoutedEventArgs e)
        {
            ReloadEpoch();
        }

        private void ReloadEpoch()
        {
            if (!_epoch)
            {
                return;
            }

            try
            {
                if (!EpochMissionCopy.Ready(_serverId))
                {
                    _epochPrices = new List<EpochPriceRow>();
                    _epochTraders = new List<EpochTraderRow>();
                    EpochTraderGrid.ItemsSource = _epochTraders;
                    FilterEpochPrices();
                    StatusText.Text = "Copy pack files first so the trader list is in the mission.";
                    return;
                }

                _epochPrices = EpochTraderFile.LoadPrices(_serverId);
                _epochTraders = EpochTraderFile.LoadTraders(_serverId);
                EpochTraderGrid.ItemsSource = _epochTraders;
                FilterEpochPrices();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load Epoch traders. " + ex.Message;
            }
        }

        private void EpochTraderGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            string path = ClassicMissionFiles.Resolve(_serverId, true, "dgo_override\\server_traders\\chernarus11.sqf");
            if (!File.Exists(path))
            {
                string folder = Path.Combine(ClassicMissionFiles.MissionRoot(_serverId, true), "dgo_override", "server_traders");
                if (Directory.Exists(folder))
                {
                    string[] files = Directory.GetFiles(folder, "*.sqf");
                    if (files.Length > 0)
                    {
                        path = files[0];
                    }
                }
            }

            if (!File.Exists(path))
            {
                StatusText.Text = "Copy pack files first so the trader list is in the mission.";
                return;
            }

            string relative = path.Substring(ClassicMissionFiles.MissionRoot(_serverId, true).Length).TrimStart('\\');
            var editor = new DayZRawEditorWindow(relative, path, text => ClassicMissionFiles.Save(_serverId, true, relative, text), () => ClassicMissionFiles.Read(_serverId, true, relative), () => ClassicMissionFiles.Resolve(_serverId, true, relative)) { Owner = this };
            editor.ShowDialog();
            ReloadEpoch();
        }

        private void EpochPriceSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterEpochPrices();
        }

        private void FilterEpochPrices()
        {
            string needle = EpochPriceSearchBox == null ? string.Empty : (EpochPriceSearchBox.Text ?? string.Empty).Trim();
            if (needle.Length == 0)
            {
                EpochPriceGrid.ItemsSource = _epochPrices;
                return;
            }

            var shown = new List<EpochPriceRow>();
            foreach (EpochPriceRow row in _epochPrices)
            {
                if (ContainsClassic(row.Item, needle) || ContainsClassic(row.Category, needle) || ContainsClassic(row.BuyItem, needle))
                {
                    shown.Add(row);
                }
            }

            EpochPriceGrid.ItemsSource = shown;
        }

        private void SaveEpochPrices_Click(object sender, RoutedEventArgs e)
        {
            if (!ClassicMissionStillLoaded())
            {
                return;
            }

            EpochPriceGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = EpochTraderFile.SavePrices(_serverId, _epochPrices);
            StatusText.Text = error ?? "Trader prices saved. Restart the server so Epoch loads them.";
        }

        private void ReloadClassicLoot_Click(object sender, RoutedEventArgs e)
        {
            ReloadClassicLoot();
        }

        private void ReloadClassicLoot()
        {
            try
            {
                if (_epoch)
                {
                    if (!EpochMissionCopy.Ready(_serverId))
                    {
                        _epochLoot = new List<EpochLootRow>();
                        FilterEpochLoot();
                        StatusText.Text = "Copy pack files first so the loot tables are in the mission.";
                        return;
                    }

                    _epochLoot = EpochTraderFile.LoadLoot(_serverId);
                    FilterEpochLoot();
                }
                else
                {
                    _modSettings = DayZModLootFiles.LoadSettings(_serverId);
                    DayZModSettingGrid.ItemsSource = _modSettings;
                    if (!DayZModLootFiles.Ready(_serverId))
                    {
                        _epochLoot = new List<EpochLootRow>();
                        FilterEpochLoot();
                        StatusText.Text = "Copy pack files first so the loot tables are in the mission.";
                        return;
                    }

                    _epochLoot = EpochTraderFile.LoadLoot(_serverId, false);
                    FilterEpochLoot();
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load loot files. " + ex.Message;
            }
        }

        private void ClassicLootSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterEpochLoot();
        }

        private void FilterEpochLoot()
        {
            string needle = ClassicLootSearchBox == null ? string.Empty : (ClassicLootSearchBox.Text ?? string.Empty).Trim();
            if (needle.Length == 0)
            {
                EpochLootGrid.ItemsSource = _epochLoot;
                return;
            }

            var shown = new List<EpochLootRow>();
            foreach (EpochLootRow row in _epochLoot)
            {
                if (ContainsClassic(row.Item, needle) || ContainsClassic(row.Group, needle) || ContainsClassic(row.File, needle))
                {
                    shown.Add(row);
                }
            }

            EpochLootGrid.ItemsSource = shown;
        }

        private void SaveClassicLoot_Click(object sender, RoutedEventArgs e)
        {
            if (!ClassicMissionStillLoaded())
            {
                return;
            }

            if (_epoch)
            {
                EpochLootGrid.CommitEdit(DataGridEditingUnit.Row, true);
                string error = EpochTraderFile.SaveLoot(_serverId, _epochLoot);
                StatusText.Text = error ?? "Loot saved. Restart the server so Epoch loads it.";
                return;
            }

            DayZModSettingGrid.CommitEdit(DataGridEditingUnit.Row, true);
            EpochLootGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string modError = DayZModLootFiles.SaveSettings(_serverId, _modSettings);
            if (modError != null)
            {
                StatusText.Text = modError;
                return;
            }

            string lootError = DayZModLootFiles.Ready(_serverId) ? EpochTraderFile.SaveLoot(_serverId, _epochLoot, false) : null;
            StatusText.Text = lootError ?? "DayZ Mod loot settings and loot tables saved. Restart the server so it loads them.";
        }

        private static bool ContainsClassic(string value, string needle)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
