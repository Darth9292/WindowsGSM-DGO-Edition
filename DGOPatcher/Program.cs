using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace DGOPatcher
{
    internal static class Program
    {
        private const string LatestApi = "https://api.github.com/repos/Darth9292/WindowsGSM-DGO-Edition/releases/latest";
        private const string AssetName = "WindowsGSM-DGO.zip";

        private static readonly string[] PatchFiles =
        {
            "WindowsGSM.exe",
            "WindowsGSM.exe.config",
            "DGOPatcher.exe",
            "WindowsGSM.Mcp.exe"
        };

        [STAThread]
        private static int Main(string[] args)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Dictionary<string, string> map = ParseArgs(args);
            try
            {
                if (map.ContainsKey("apply"))
                {
                    return ApplyFromArgs(map);
                }

                return Interactive();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "DGO Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }
        }

        private static int Interactive()
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Filter = "WindowsGSM|WindowsGSM.exe";
                dialog.Title = "Select the WindowsGSM.exe you already have installed";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog() != DialogResult.OK)
                {
                    return 1;
                }

                string targetExe = dialog.FileName;
                string targetDir = Path.GetDirectoryName(targetExe);
                DialogResult confirm = MessageBox.Show(
                    "This installs WindowsGSM DGO Edition into:\n\n" + targetDir + "\n\nServers, backups, plugins, and SteamCMD stay where they are. The original program is kept as WindowsGSM.exe.stock the first time.",
                    "DGO Patcher",
                    MessageBoxButtons.OKCancel,
                    MessageBoxIcon.Information);
                if (confirm != DialogResult.OK)
                {
                    return 1;
                }

                if (!WaitUntilClosed(targetExe))
                {
                    return 1;
                }

                string tag;
                string url;
                if (!TryGetLatest(out tag, out url))
                {
                    MessageBox.Show("Could not find WindowsGSM-DGO.zip on the latest GitHub release.", "DGO Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }

                string local = FileVersionInfo.GetVersionInfo(targetExe).FileVersion;
                if (!IsNewer(tag, local))
                {
                    DialogResult again = MessageBox.Show(
                        "This folder is already " + local + ".\n\nThe latest DGO release is " + tag + ".\n\nInstall it again anyway?",
                        "DGO Patcher",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);
                    if (again != DialogResult.Yes)
                    {
                        return 0;
                    }
                }

                string zipPath = Path.Combine(Path.GetTempPath(), "WindowsGSM-DGO", Sanitize(tag), AssetName);
                Directory.CreateDirectory(Path.GetDirectoryName(zipPath));
                using (var form = new Form())
                {
                    form.Text = "DGO Patcher";
                    form.FormBorderStyle = FormBorderStyle.FixedDialog;
                    form.StartPosition = FormStartPosition.CenterScreen;
                    form.MaximizeBox = false;
                    form.MinimizeBox = false;
                    form.ClientSize = new System.Drawing.Size(420, 80);
                    var label = new Label
                    {
                        Left = 16,
                        Top = 24,
                        Width = 388,
                        Height = 32,
                        Text = "Downloading " + tag + "..."
                    };
                    form.Controls.Add(label);
                    form.Show();
                    Application.DoEvents();
                    if (!AllowedDownload(url))
                    {
                        throw new InvalidOperationException("The release download address is not a GitHub HTTPS file.");
                    }

                    using (var client = new WebClient())
                    {
                        client.Headers[HttpRequestHeader.UserAgent] = "WindowsGSM-DGO";
                        client.DownloadFile(url, zipPath);
                    }

                    form.Close();
                }

                ApplyZip(zipPath, targetDir);
                Log(targetDir, "Installed " + tag);
                DialogResult start = MessageBox.Show(
                    "WindowsGSM DGO Edition " + tag + " is installed.\n\nSaved servers were left in place.\n\nStart WindowsGSM now?",
                    "DGO Patcher",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (start == DialogResult.Yes)
                {
                    Process.Start(Path.Combine(targetDir, "WindowsGSM.exe"));
                }

                return 0;
            }
        }

        private static int ApplyFromArgs(Dictionary<string, string> map)
        {
            string zipPath;
            string target;
            if (!map.TryGetValue("zip", out zipPath) || !map.TryGetValue("target", out target))
            {
                MessageBox.Show("The updater was started without a zip and a target folder.", "DGO Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            if (!File.Exists(zipPath))
            {
                MessageBox.Show("Update file was not found:\n" + zipPath, "DGO Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 1;
            }

            string pidText;
            int pid;
            if (map.TryGetValue("wait-pid", out pidText) && int.TryParse(pidText, out pid))
            {
                try
                {
                    using (Process process = Process.GetProcessById(pid))
                    {
                        if (!process.WaitForExit(120000))
                        {
                            MessageBox.Show("WindowsGSM did not close, so the update was not applied.", "DGO Patcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
                            return 1;
                        }
                    }
                }
                catch (ArgumentException)
                {
                }
            }

            ApplyZip(zipPath, target);
            Log(target, "Applied " + zipPath);
            if (map.ContainsKey("restart"))
            {
                Process.Start(Path.Combine(target, "WindowsGSM.exe"));
            }

            return 0;
        }

        private static void ApplyZip(string zipPath, string targetDir)
        {
            Directory.CreateDirectory(targetDir);
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                foreach (string fileName in PatchFiles)
                {
                    ZipArchiveEntry entry = FindEntry(zip, fileName);
                    if (entry == null)
                    {
                        throw new FileNotFoundException("Release zip is missing " + fileName + ".");
                    }

                    string destination = Path.Combine(targetDir, fileName);
                    string temporary = destination + ".dgo-new";
                    entry.ExtractToFile(temporary, true);
                    try
                    {
                        KeepStockCopy(destination);
                        ReplaceFile(temporary, destination);
                    }
                    finally
                    {
                        if (File.Exists(temporary))
                        {
                            File.Delete(temporary);
                        }
                    }
                }
            }
        }

        private static void KeepStockCopy(string destination)
        {
            string stock = destination + ".stock";
            if (!File.Exists(stock) && File.Exists(destination))
            {
                File.Copy(destination, stock);
            }
        }

        private static void ReplaceFile(string temporary, string destination)
        {
            for (int attempt = 0; attempt < 30; attempt++)
            {
                try
                {
                    if (File.Exists(destination))
                    {
                        File.Replace(temporary, destination, destination + ".previous", true);
                    }
                    else
                    {
                        File.Move(temporary, destination);
                    }

                    return;
                }
                catch (IOException)
                {
                    System.Threading.Thread.Sleep(500);
                }
            }

            throw new IOException("Could not replace " + destination + ". Close WindowsGSM and run the patcher again.");
        }

        private static bool WaitUntilClosed(string targetExe)
        {
            while (IsRunning(targetExe))
            {
                DialogResult result = MessageBox.Show(
                    "WindowsGSM is still open. Close it, then click Retry.",
                    "DGO Patcher",
                    MessageBoxButtons.RetryCancel,
                    MessageBoxIcon.Warning);
                if (result != DialogResult.Retry)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsRunning(string targetExe)
        {
            foreach (Process process in Process.GetProcessesByName("WindowsGSM"))
            {
                try
                {
                    if (string.Equals(process.MainModule.FileName, targetExe, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                catch
                {
                }
            }

            try
            {
                using (File.Open(targetExe, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                {
                    return false;
                }
            }
            catch (IOException)
            {
                return true;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        private static bool TryGetLatest(out string tag, out string url)
        {
            tag = null;
            url = null;
            var request = (HttpWebRequest)WebRequest.Create(LatestApi);
            request.Method = "GET";
            request.UserAgent = "WindowsGSM-DGO";
            request.Accept = "application/vnd.github+json";
            using (WebResponse response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                var serializer = new JavaScriptSerializer();
                var root = serializer.Deserialize<Dictionary<string, object>>(reader.ReadToEnd());
                tag = root["tag_name"] as string;
                var assets = root["assets"] as ArrayList;
                if (assets == null)
                {
                    return false;
                }

                foreach (object item in assets)
                {
                    var asset = item as Dictionary<string, object>;
                    if (asset == null)
                    {
                        continue;
                    }

                    if (string.Equals(asset["name"] as string, AssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        url = asset["browser_download_url"] as string;
                        break;
                    }
                }
            }

            return !string.IsNullOrWhiteSpace(tag) && AllowedDownload(url);
        }

        private static bool AllowedDownload(string url)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string host = uri.Host ?? string.Empty;
            return host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        }

        private static ZipArchiveEntry FindEntry(ZipArchive zip, string fileName)
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = (entry.FullName ?? string.Empty).Replace('\\', '/');
                if (name.Contains("..") || name.IndexOf('/') >= 0)
                {
                    continue;
                }

                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return null;
        }

        private static bool IsNewer(string remoteTag, string localVersion)
        {
            int[] remote = Parts(remoteTag);
            int[] local = Parts(localVersion);
            if (remote == null || local == null)
            {
                return !string.Equals(remoteTag ?? string.Empty, localVersion ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            int count = Math.Max(remote.Length, local.Length);
            for (int i = 0; i < count; i++)
            {
                int remotePart = i < remote.Length ? remote[i] : 0;
                int localPart = i < local.Length ? local[i] : 0;
                if (remotePart != localPart)
                {
                    return remotePart > localPart;
                }
            }

            return false;
        }

        private static int[] Parts(string version)
        {
            string text = (version ?? string.Empty).Trim();
            if (text.Length > 0 && (text[0] == 'v' || text[0] == 'V'))
            {
                text = text.Substring(1);
            }

            if (text.Length == 0)
            {
                return null;
            }

            string[] bits = text.Split('.');
            var parts = new int[bits.Length];
            for (int i = 0; i < bits.Length; i++)
            {
                int cut = 0;
                while (cut < bits[i].Length && char.IsDigit(bits[i][cut]))
                {
                    cut++;
                }

                int value;
                if (cut == 0 || !int.TryParse(bits[i].Substring(0, cut), out value))
                {
                    return null;
                }

                parts[i] = value;
            }

            return parts;
        }

        private static Dictionary<string, string> ParseArgs(string[] args)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--"))
                {
                    continue;
                }

                string key = args[i].Substring(2);
                string value = "true";
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--"))
                {
                    value = args[++i];
                }

                map[key] = value;
            }

            return map;
        }

        private static void Log(string targetDir, string message)
        {
            try
            {
                string directory = Path.Combine(targetDir, "logs");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "DGOPatcher.log"), DateTime.Now.ToString("s") + " " + message + Environment.NewLine);
            }
            catch
            {
            }
        }

        private static string Sanitize(string tag)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                tag = tag.Replace(c, '-');
            }

            return string.IsNullOrWhiteSpace(tag) ? "release" : tag;
        }
    }
}
