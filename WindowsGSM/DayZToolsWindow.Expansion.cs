using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM
{
    public partial class DayZToolsWindow
    {
        private List<DayZMarketRow> _marketRows = new List<DayZMarketRow>();
        private List<DayZTraderRow> _expansionTraders = new List<DayZTraderRow>();
        private List<DayZZoneRow> _zoneRows = new List<DayZZoneRow>();
        private List<DayZExpansionFile> _expansionFiles = new List<DayZExpansionFile>();

        private void ReloadExpansion_Click(object sender, RoutedEventArgs e)
        {
            ReloadExpansion();
        }

        private void ReloadExpansion()
        {
            try
            {
                _marketRows = DayZExpansionFiles.LoadMarket(_serverId);
                _expansionTraders = DayZExpansionFiles.LoadTraders(_serverId);
                _zoneRows = DayZExpansionFiles.LoadZones(_serverId);
                _expansionFiles = DayZExpansionFiles.List(_serverId);
                ExpansionTraderGrid.ItemsSource = _expansionTraders;
                ZoneGrid.ItemsSource = _zoneRows;
                ExpansionFileGrid.ItemsSource = _expansionFiles;
                FilterMarket();
                if (_marketRows.Count == 0 && _zoneRows.Count == 0)
                {
                    StatusText.Text = "No Expansion Market files were found for this server.";
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = "Could not load Expansion files. " + ex.Message;
            }
        }

        private void ExpansionSearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            FilterMarket();
        }

        private void FilterMarket()
        {
            string needle = ExpansionSearchBox == null ? string.Empty : (ExpansionSearchBox.Text ?? string.Empty).Trim();
            if (needle.Length == 0)
            {
                MarketGrid.ItemsSource = _marketRows;
                return;
            }

            var shown = new List<DayZMarketRow>();
            foreach (DayZMarketRow row in _marketRows)
            {
                if (Contains(row.ClassName, needle) || Contains(row.File, needle))
                {
                    shown.Add(row);
                }
            }

            MarketGrid.ItemsSource = shown;
        }

        private void SaveExpansion_Click(object sender, RoutedEventArgs e)
        {
            if (!MissionStillLoaded())
            {
                return;
            }

            MarketGrid.CommitEdit(DataGridEditingUnit.Row, true);
            ExpansionTraderGrid.CommitEdit(DataGridEditingUnit.Row, true);
            ZoneGrid.CommitEdit(DataGridEditingUnit.Row, true);
            string error = DayZExpansionFiles.SaveMarket(_serverId, _marketRows);
            if (error == null)
            {
                error = DayZExpansionFiles.SaveTraders(_serverId, _expansionTraders);
            }

            if (error == null)
            {
                error = DayZExpansionFiles.SaveZones(_serverId, _zoneRows);
            }

            StatusText.Text = error ?? "Expansion files saved. Restart the server so DayZ loads them.";
        }

        private void OpenExpansionFile_Click(object sender, RoutedEventArgs e)
        {
            OpenSelectedExpansionFile();
        }

        private void ExpansionFileGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            OpenSelectedExpansionFile();
        }

        private void OpenSelectedExpansionFile()
        {
            DayZExpansionFile file = ExpansionFileGrid.SelectedItem as DayZExpansionFile;
            if (file == null || !file.Exists)
            {
                StatusText.Text = "Select an Expansion file that is on disk.";
                return;
            }

            var editor = new DayZRawEditorWindow(file.RelativePath, file.FullPath, text => DayZExpansionFiles.SaveRaw(_serverId, file, text), () => System.IO.File.ReadAllText(file.FullPath), () => file.FullPath) { Owner = this };
            editor.ShowDialog();
            ReloadExpansion();
        }
    }
}
