using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM
{
    public partial class DayZToolsWindow
    {
        private List<DayZMissionFile> _missionFiles = new List<DayZMissionFile>();
        private List<DayZTypesDocument> _typeDocuments = new List<DayZTypesDocument>();
        private List<DayZTypeRow> _typeRows = new List<DayZTypeRow>();
        private List<DayZEventRow> _eventRows = new List<DayZEventRow>();
        private List<DayZKeyRow> _economyRows = new List<DayZKeyRow>();
        private List<DayZKeyRow> _globalRows = new List<DayZKeyRow>();
        private List<DayZCoreRow> _coreRows = new List<DayZCoreRow>();
        private List<DayZSpawnableRow> _spawnableRows = new List<DayZSpawnableRow>();
        private List<DayZPresetRow> _presetRows = new List<DayZPresetRow>();
        private List<DayZGameplayRow> _gameplayRows = new List<DayZGameplayRow>();
        private string _loadedMissionRoot;

        private void LoadEconomyUi()
        {
            ReloadMissionFiles();
            ReloadTypes();
            ReloadEvents();
            ReloadEconomy();
            ReloadSpawnables();
            ReloadGameplay();
            RememberMission();
        }

        private void RememberMission()
        {
            try
            {
                _loadedMissionRoot = DayZMissionFiles.MissionRoot(_serverId);
            }
            catch (Exception)
            {
                _loadedMissionRoot = null;
            }
        }

        private bool MissionStillLoaded()
        {
            try
            {
                string current = DayZMissionFiles.MissionRoot(_serverId);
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

        private void ReloadMissionFiles_Click(object sender, RoutedEventArgs e)
        {
            ReloadMissionFiles();
        }

        private void ReloadMissionFiles()
        {
            try
            {
                MissionPathText.Text = DayZMissionFiles.MissionRoot(_serverId);
                _missionFiles = DayZMissionFiles.List(_serverId);
                MissionFileGrid.ItemsSource = _missionFiles;
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
            }
        }

        private void OpenMissionFile_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedMissionFile();
        }

        private void MissionFileGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OpenSelectedMissionFile();
        }

        private void OpenSelectedMissionFile()
        {
            DayZMissionFile file = MissionFileGrid.SelectedItem as DayZMissionFile;
            if (file == null)
            {
                StatusText.Text = "Select a mission file first.";
                return;
            }

            if (!file.Exists)
            {
                StatusText.Text = file.RelativePath + " is not on disk yet.";
                return;
            }

            var editor = new DayZRawEditorWindow(_serverId, file.RelativePath, () => DayZMissionFiles.ResolveMissionPath(_serverId, file.RelativePath)) { Owner = this };
            editor.ShowDialog();
            LoadEconomyUi();
        }

        private void ReloadTypes_Click(object sender, RoutedEventArgs e)
        {
            ReloadTypes();
        }

        private void ReloadTypes()
        {
            try
            {
                _typeDocuments = DayZTypesFile.LoadAll(_serverId);
                _typeRows = new List<DayZTypeRow>();
                foreach (DayZTypesDocument document in _typeDocuments)
                {
                    _typeRows.AddRange(document.Rows);
                }

                FilterTypes();
                StatusText.Text = _typeRows.Count.ToString() + " types loaded from the current mission.";
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load types. " + ex.Message;
            }
        }

        private void TypesSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterTypes();
        }

        private void FilterTypes()
        {
            string needle = TypesSearchBox == null ? string.Empty : (TypesSearchBox.Text ?? string.Empty).Trim();
            if (needle.Length == 0)
            {
                TypesGrid.ItemsSource = _typeRows;
                return;
            }

            var shown = new List<DayZTypeRow>();
            foreach (DayZTypeRow row in _typeRows)
            {
                if (Contains(row.Name, needle) || Contains(row.Category, needle) || Contains(row.Usage, needle) || Contains(row.Value, needle) || Contains(row.File, needle))
                {
                    shown.Add(row);
                }
            }

            TypesGrid.ItemsSource = shown;
        }

        private void ApplyTypes_Click(object sender, RoutedEventArgs e)
        {
            int changed = 0;
            foreach (DayZTypeRow row in _typeRows)
            {
                if (!row.Selected)
                {
                    continue;
                }

                if (!string.IsNullOrWhiteSpace(TypesNominalBox.Text))
                {
                    row.Nominal = TypesNominalBox.Text.Trim();
                }

                if (!string.IsNullOrWhiteSpace(TypesMinBox.Text))
                {
                    row.Min = TypesMinBox.Text.Trim();
                }

                if (!string.IsNullOrWhiteSpace(TypesLifetimeBox.Text))
                {
                    row.Lifetime = TypesLifetimeBox.Text.Trim();
                }

                changed++;
            }

            FilterTypes();
            StatusText.Text = changed == 0 ? "Check one or more types first." : "Updated " + changed.ToString() + " checked types. Save types to write the files.";
        }

        private void SaveTypes_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            TypesGrid.CommitEdit(DataGridEditingUnit.Row, true);
            foreach (DayZTypesDocument document in _typeDocuments)
            {
                string error = DayZTypesFile.Save(_serverId, document);
                if (error != null)
                {
                    StatusText.Text = error;
                    return;
                }
            }

            StatusText.Text = "Types saved. Restart the server so DayZ loads them.";
            ReloadTypes();
        }

        private void ReloadEvents_Click(object sender, RoutedEventArgs e)
        {
            ReloadEvents();
        }

        private void ReloadEvents()
        {
            try
            {
                string path = DayZMissionFiles.ResolveMissionPath(_serverId, "db\\events.xml");
                _eventRows = DayZEventsFile.LoadEvents(path);
                EventsGrid.ItemsSource = _eventRows;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load events. " + ex.Message;
            }
        }

        private void SaveEvents_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            EventsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = DayZEventsFile.SaveEvents(_serverId, "db\\events.xml", _eventRows);
            StatusText.Text = error ?? "Events saved. Restart the server so DayZ loads them.";
        }

        private void ReloadEconomy_Click(object sender, RoutedEventArgs e)
        {
            ReloadEconomy();
        }

        private void ReloadEconomy()
        {
            try
            {
                _economyRows = DayZEventsFile.LoadEconomy(DayZMissionFiles.ResolveMissionPath(_serverId, "db\\economy.xml"));
                _globalRows = DayZEventsFile.LoadGlobals(DayZMissionFiles.ResolveMissionPath(_serverId, "db\\globals.xml"));
                _coreRows = DayZEventsFile.LoadCore(DayZMissionFiles.ResolveMissionPath(_serverId, "cfgeconomycore.xml"));
                EconomyGrid.ItemsSource = _economyRows;
                GlobalsGrid.ItemsSource = _globalRows;
                CoreGrid.ItemsSource = _coreRows;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load economy files. " + ex.Message;
            }
        }

        private void SaveEconomy_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            EconomyGrid.CommitEdit(DataGridEditingUnit.Row, true);
            GlobalsGrid.CommitEdit(DataGridEditingUnit.Row, true);
            CoreGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = DayZEventsFile.SaveEconomy(_serverId, "db\\economy.xml", _economyRows);
            if (error == null)
            {
                error = DayZEventsFile.SaveGlobals(_serverId, "db\\globals.xml", _globalRows);
            }

            if (error == null)
            {
                error = DayZEventsFile.SaveCore(_serverId, "cfgeconomycore.xml", _coreRows);
            }

            StatusText.Text = error ?? "Economy files saved. Restart the server so DayZ loads them.";
        }

        private void RegisterTypes_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            string error = DayZEventsFile.RegisterTypesFile(_serverId, TypesFolderBox.Text, TypesFileBox.Text);
            if (error != null)
            {
                StatusText.Text = error;
                return;
            }

            StatusText.Text = "Registered the extra types file in cfgeconomycore.xml. Restart the server after you add types.";
            LoadEconomyUi();
        }

        private void ReloadSpawnables_Click(object sender, RoutedEventArgs e)
        {
            ReloadSpawnables();
        }

        private void ReloadSpawnables()
        {
            try
            {
                _spawnableRows = DayZSpawnableFile.LoadSpawnables(DayZMissionFiles.ResolveMissionPath(_serverId, "cfgspawnabletypes.xml"));
                _presetRows = DayZSpawnableFile.LoadPresets(DayZMissionFiles.ResolveMissionPath(_serverId, "cfgrandompresets.xml"));
                SpawnableGrid.ItemsSource = _spawnableRows;
                PresetGrid.ItemsSource = _presetRows;
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load spawnable types. " + ex.Message;
            }
        }

        private void SaveSpawnables_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            SpawnableGrid.CommitEdit(DataGridEditingUnit.Row, true);
            PresetGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = DayZSpawnableFile.SaveSpawnables(_serverId, "cfgspawnabletypes.xml", _spawnableRows);
            if (error == null)
            {
                error = DayZSpawnableFile.SavePresets(_serverId, "cfgrandompresets.xml", _presetRows);
            }

            StatusText.Text = error ?? "Spawnable types saved. Restart the server so DayZ loads them.";
        }

        private void ReloadGameplay_Click(object sender, RoutedEventArgs e)
        {
            ReloadGameplay();
        }

        private void ReloadGameplay()
        {
            try
            {
                string path = DayZMissionFiles.ResolveMissionPath(_serverId, "cfggameplay.json");
                _gameplayRows = File.Exists(path) ? DayZGameplayFile.Load(path) : new List<DayZGameplayRow>();
                FilterGameplay();
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load cfggameplay.json. " + ex.Message;
            }
        }

        private void GameplaySearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterGameplay();
        }

        private void FilterGameplay()
        {
            string needle = GameplaySearchBox == null ? string.Empty : (GameplaySearchBox.Text ?? string.Empty).Trim();
            if (needle.Length == 0)
            {
                GameplayGrid.ItemsSource = _gameplayRows;
                return;
            }

            var shown = new List<DayZGameplayRow>();
            foreach (DayZGameplayRow row in _gameplayRows)
            {
                if (Contains(row.Path, needle) || Contains(row.Value, needle))
                {
                    shown.Add(row);
                }
            }

            GameplayGrid.ItemsSource = shown;
        }

        private void SaveGameplay_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            GameplayGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = DayZGameplayFile.Save(_serverId, "cfggameplay.json", _gameplayRows);
            StatusText.Text = error ?? "cfggameplay.json saved. Restart the server so DayZ loads it.";
        }

        private static bool Contains(string value, string needle)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
