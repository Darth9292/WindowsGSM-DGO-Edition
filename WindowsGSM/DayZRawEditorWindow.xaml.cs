using System;
using System.IO;
using System.Windows;
using MahApps.Metro.Controls;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM
{
    public partial class DayZRawEditorWindow : MetroWindow
    {
        private readonly Func<string> _read;
        private readonly Func<string, string> _save;
        private readonly Func<string> _currentPath;
        private readonly string _openedPath;

        public DayZRawEditorWindow(string serverId, string relativePath)
            : this(serverId, relativePath, () => DayZMissionFiles.ResolveMissionPath(serverId, relativePath))
        {
        }

        public DayZRawEditorWindow(string serverId, string relativePath, Func<string> currentPath)
            : this(relativePath, DayZMissionFiles.ResolveMissionPath(serverId, relativePath), text => DayZMissionFiles.Save(serverId, relativePath, text), () => DayZMissionFiles.Read(serverId, relativePath), currentPath)
        {
        }

        public DayZRawEditorWindow(string relativePath, string fullPath, Func<string, string> save)
            : this(relativePath, fullPath, save, () => File.ReadAllText(fullPath), () => fullPath)
        {
        }

        public DayZRawEditorWindow(string relativePath, string fullPath, Func<string, string> save, Func<string> read)
            : this(relativePath, fullPath, save, read, () => fullPath)
        {
        }

        public DayZRawEditorWindow(string relativePath, string fullPath, Func<string, string> save, Func<string> read, Func<string> currentPath)
        {
            _save = save;
            _read = read;
            _currentPath = currentPath ?? (() => fullPath);
            _openedPath = fullPath;
            InitializeComponent();
            Title = "Mission file - " + relativePath;
            PathText.Text = fullPath;
            Reload();
        }

        private void Reload_Click(object sender, RoutedEventArgs e)
        {
            Reload();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string current = _currentPath();
                if (string.IsNullOrWhiteSpace(current)
                    || !string.Equals(Path.GetFullPath(current), Path.GetFullPath(_openedPath), StringComparison.OrdinalIgnoreCase))
                {
                    StatusText.Text = "The mission changed. Reload these files before saving.";
                    return;
                }
            }
            catch (Exception ex)
            {
                StatusText.Text = ex.Message;
                return;
            }

            string error = _save(EditorBox.Text);
            if (error != null)
            {
                StatusText.Text = error;
                return;
            }

            StatusText.Text = "Saved. Restart the server so the new files load. The previous copy is in cache\\mission-backup.";
        }

        private void Find_Click(object sender, RoutedEventArgs e)
        {
            string needle = FindBox.Text ?? string.Empty;
            if (needle.Length == 0)
            {
                return;
            }

            int start = EditorBox.SelectionStart + EditorBox.SelectionLength;
            if (start < 0 || start > EditorBox.Text.Length)
            {
                start = 0;
            }

            int found = EditorBox.Text.IndexOf(needle, start, StringComparison.OrdinalIgnoreCase);
            if (found < 0 && start > 0)
            {
                found = EditorBox.Text.IndexOf(needle, 0, StringComparison.OrdinalIgnoreCase);
            }

            if (found < 0)
            {
                StatusText.Text = "No match.";
                return;
            }

            EditorBox.Focus();
            EditorBox.Select(found, needle.Length);
            StatusText.Text = "Found at character " + found.ToString() + ".";
        }

        private void Reload()
        {
            try
            {
                EditorBox.Text = _read();
                StatusText.Text = "Loaded. Restart the server after a save.";
            }
            catch (Exception ex)
            {
                EditorBox.Text = string.Empty;
                StatusText.Text = ex.Message;
            }
        }
    }
}
