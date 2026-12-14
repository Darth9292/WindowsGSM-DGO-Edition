using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsGSM.Installer;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class WorkshopInstallResult
    {
        public bool Ok { get; set; }
        public bool Cancelled { get; set; }
        public string Error { get; set; }
        public InstalledWorkshopMod Mod { get; set; }
    }

    public sealed class WorkshopInstaller
    {
        private static WorkshopInstaller _active;
        private Process _process;

        public static bool SendToRunning(string text)
        {
            WorkshopInstaller active = _active;
            if (active == null || !active.IsRunning || string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            active.SendInput(text.Trim());
            return true;
        }

        public bool CancelRequested { get; private set; }

        public bool IsRunning
        {
            get { return _process != null && !_process.HasExited; }
        }

        public void SendInput(string text)
        {
            try
            {
                Process process = _process;
                if (process == null || process.HasExited)
                {
                    return;
                }

                process.StandardInput.WriteLine(text ?? string.Empty);
            }
            catch
            {
                // SteamCMD already exited.
            }
        }

        public void ResetCancel()
        {
            CancelRequested = false;
        }

        public void Cancel()
        {
            CancelRequested = true;
            try
            {
                if (_process != null && !_process.HasExited)
                {
                    _process.Kill();
                }
            }
            catch
            {
                // Already gone.
            }
        }

        public async Task<WorkshopInstallResult> InstallAsync(
            WorkshopGame game,
            string serverId,
            string workshopId,
            string knownTitle,
            string previousFolder,
            IReadOnlyList<string> previousKeys,
            IReadOnlyList<string> keysUsedByOthers,
            Action<string> log)
        {
            if (CancelRequested)
            {
                return new WorkshopInstallResult { Cancelled = true, Error = "Cancelled." };
            }

            if (game == null || !Regex.IsMatch(workshopId ?? string.Empty, @"^\d+$"))
            {
                return Fail("Workshop id is not a number.");
            }

            bool anonymous = game.LoginAnonymous;
            var account = ReadAccount();
            bool haveAccount = !string.IsNullOrWhiteSpace(account.Item1) && !string.IsNullOrWhiteSpace(account.Item2);
            if (haveAccount)
            {
                anonymous = false;
            }

            if (!anonymous && !haveAccount)
            {
                return Fail("This workshop needs a Steam account. Open Tools and choose Steam Login, then try again.");
            }

            if (log != null)
            {
                log(anonymous ? "Logging into SteamCMD as anonymous." : "Logging into SteamCMD with the saved account.");
            }

            var output = new StringBuilder();
            var steam = new SteamCMD();
            try
            {
                _process = await steam.StartWorkshopDownload(game.WorkshopAppId, workshopId, anonymous, line =>
                {
                    lock (output)
                    {
                        output.AppendLine(line);
                    }

                    if (log != null)
                    {
                        log(line);
                    }
                });
            }
            catch (Exception ex)
            {
                return Fail("Couldn't start SteamCMD. " + ex.Message);
            }

            if (_process == null)
            {
                return Fail(string.IsNullOrWhiteSpace(steam.Error) ? "Couldn't start SteamCMD." : steam.Error);
            }

            _active = this;
            try
            {
                await Task.Run(() => _process.WaitForExit());
            }
            finally
            {
                if (ReferenceEquals(_active, this))
                {
                    _active = null;
                }
            }
            if (CancelRequested)
            {
                return new WorkshopInstallResult { Cancelled = true, Error = "Cancelled." };
            }

            string text;
            lock (output)
            {
                text = output.ToString();
            }

            if (text.IndexOf("Success. Downloaded item", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return Fail("SteamCMD did not download the workshop item. If it asked for a Steam Guard code, open Tools → Steam Login, send the code, and install again.");
            }

            string source = ParseDownloadPath(text);
            if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
            {
                source = SteamCMD.WorkshopContentDirectory(game.WorkshopAppId, workshopId);
            }

            if (!Directory.Exists(source))
            {
                return Fail("SteamCMD reported success, but the downloaded files were not found.");
            }

            if (CancelRequested)
            {
                return new WorkshopInstallResult { Cancelled = true, Error = "Cancelled." };
            }

            try
            {
                InstalledWorkshopMod mod = await Task.Run(() => CopyIntoServer(
                    game,
                    serverId,
                    workshopId,
                    knownTitle,
                    source,
                    previousFolder,
                    previousKeys,
                    keysUsedByOthers,
                    log));
                return new WorkshopInstallResult { Ok = true, Mod = mod };
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
        }

        public string Uninstall(WorkshopGame game, string serverId, InstalledWorkshopMod mod, IReadOnlyList<string> keysUsedByOthers)
        {
            if (mod == null || string.IsNullOrWhiteSpace(mod.FolderName))
            {
                return "That mod has no folder to remove.";
            }

            string serverRoot = ServerPath.GetServersServerFiles(serverId);
            string dest = Path.Combine(serverRoot, mod.FolderName);
            if (!WorkshopModStore.IsInside(serverRoot, dest))
            {
                return "Refusing to delete a folder outside the server directory.";
            }

            try
            {
                var keyNames = new List<string>();
                if (mod.KeyFiles != null)
                {
                    foreach (string name in mod.KeyFiles)
                    {
                        AddKeyName(keyNames, name);
                    }
                }

                if (Directory.Exists(dest))
                {
                    foreach (string name in KeyNamesInMod(dest))
                    {
                        AddKeyName(keyNames, name);
                    }
                }

                if (game.UsesDayZLayout)
                {
                    RemoveKeys(Path.Combine(serverRoot, "keys"), keyNames, keysUsedByOthers);
                }

                DeleteDirectory(dest);
            }
            catch (Exception ex)
            {
                return "Couldn't remove the mod files. Stop the server and try again. " + ex.Message;
            }

            return null;
        }

        private static InstalledWorkshopMod CopyIntoServer(
            WorkshopGame game,
            string serverId,
            string workshopId,
            string knownTitle,
            string source,
            string previousFolder,
            IReadOnlyList<string> previousKeys,
            IReadOnlyList<string> keysUsedByOthers,
            Action<string> log)
        {
            string serverRoot = ServerPath.GetServersServerFiles(serverId);
            Directory.CreateDirectory(serverRoot);

            string folder;
            string title = knownTitle;
            if (game.UsesDayZLayout)
            {
                string modRoot = DayZModFiles.FindModRoot(source);
                string shortName;
                string display;
                string publishedId;
                DayZModFiles.ReadNames(modRoot, out shortName, out display, out publishedId);
                if (!string.IsNullOrWhiteSpace(display))
                {
                    title = display;
                }

                folder = ChooseDayZFolder(serverRoot, workshopId, shortName, previousFolder);
                source = modRoot;
            }
            else
            {
                folder = Path.Combine("workshop", workshopId);
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                title = "Workshop item " + workshopId;
            }

            string dest = Path.Combine(serverRoot, folder);
            if (!WorkshopModStore.IsInside(serverRoot, dest))
            {
                throw new InvalidOperationException("The mod folder would sit outside the server directory.");
            }

            if (log != null)
            {
                log("Copying " + title + " into the server.");
            }

            string staging = Path.Combine(serverRoot, ".wgsm-staging-" + workshopId);
            try
            {
                DeleteDirectory(staging);
                CopyDirectory(source, staging);
                DeleteDirectory(dest);
                Directory.Move(staging, dest);
            }
            finally
            {
                DeleteDirectory(staging);
            }

            var keys = new List<string>();
            if (game.UsesDayZLayout)
            {
                RemoveKeys(Path.Combine(serverRoot, "keys"), previousKeys, keysUsedByOthers);
                keys = CopyKeys(dest, Path.Combine(serverRoot, "keys"));
                if (keys.Count == 0 && log != null)
                {
                    log("No .bikey file was found. Clients may not be able to join until a key is in the server keys folder.");
                }

                if (!string.IsNullOrWhiteSpace(previousFolder)
                    && !string.Equals(previousFolder, folder, StringComparison.OrdinalIgnoreCase)
                    && WorkshopModStore.IsSingleSegment(previousFolder))
                {
                    string previous = Path.Combine(serverRoot, previousFolder);
                    if (WorkshopModStore.IsInside(serverRoot, previous))
                    {
                        DeleteDirectory(previous);
                    }
                }
            }

            return new InstalledWorkshopMod
            {
                WorkshopId = workshopId,
                WorkshopAppId = game.WorkshopAppId,
                Title = title,
                FolderName = folder,
                Category = WorkshopModStore.ClientAndServer,
                Active = true,
                TimeUpdated = 0,
                KeyFiles = keys,
                FilesPresent = true
            };
        }

        private static string ChooseDayZFolder(string serverRoot, string workshopId, string shortName, string previousFolder)
        {
            if (WorkshopModStore.IsSingleSegment(previousFolder) && previousFolder.StartsWith("@"))
            {
                return previousFolder;
            }

            if (Directory.Exists(serverRoot))
            {
                foreach (string dir in Directory.GetDirectories(serverRoot, "@*"))
                {
                    string ignoredShort;
                    string ignoredDisplay;
                    string publishedId;
                    DayZModFiles.ReadNames(dir, out ignoredShort, out ignoredDisplay, out publishedId);
                    if (publishedId == workshopId)
                    {
                        return Path.GetFileName(dir);
                    }
                }
            }

            string folder = FolderFromLabel(shortName, workshopId);
            string dest = Path.Combine(serverRoot, folder);
            if (Directory.Exists(dest))
            {
                string ignoredShort;
                string ignoredDisplay;
                string publishedId;
                DayZModFiles.ReadNames(dest, out ignoredShort, out ignoredDisplay, out publishedId);
                if (!string.IsNullOrWhiteSpace(publishedId) && publishedId != workshopId)
                {
                    return "@" + workshopId;
                }
            }

            return folder;
        }

        private static string FolderFromLabel(string label, string workshopId)
        {
            if (string.IsNullOrWhiteSpace(label))
            {
                return "@" + workshopId;
            }

            string cleaned = label.Trim();
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                cleaned = cleaned.Replace(c.ToString(), string.Empty);
            }

            cleaned = cleaned.Replace(" ", string.Empty).Trim('.', ' ');
            if (cleaned.Length == 0)
            {
                return "@" + workshopId;
            }

            if (!cleaned.StartsWith("@"))
            {
                cleaned = "@" + cleaned;
            }

            if (cleaned.Length > 80)
            {
                cleaned = cleaned.Substring(0, 80);
            }

            return cleaned;
        }

        private static List<string> KeyNamesInMod(string modRoot)
        {
            var names = new List<string>();
            bool foundDir = false;
            foreach (string folder in new[] { "keys", "Keys", "key", "Key" })
            {
                string dir = Path.Combine(modRoot, folder);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foundDir = true;
                foreach (string file in Directory.GetFiles(dir, "*.bikey"))
                {
                    AddKeyName(names, Path.GetFileName(file));
                }
            }

            if (!foundDir)
            {
                foreach (string file in Directory.GetFiles(modRoot, "*.bikey"))
                {
                    AddKeyName(names, Path.GetFileName(file));
                }
            }

            return names;
        }

        private static void AddKeyName(List<string> names, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                return;
            }

            foreach (string existing in names)
            {
                if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            names.Add(name);
        }

        private static List<string> CopyKeys(string modRoot, string keysDir)
        {
            var names = new List<string>();
            bool foundDir = false;
            foreach (string name in new[] { "keys", "Keys", "key", "Key" })
            {
                string dir = Path.Combine(modRoot, name);
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foundDir = true;
                foreach (string file in Directory.GetFiles(dir, "*.bikey"))
                {
                    CopyKey(file, keysDir, names);
                }
            }

            if (!foundDir)
            {
                foreach (string file in Directory.GetFiles(modRoot, "*.bikey"))
                {
                    CopyKey(file, keysDir, names);
                }
            }

            return names;
        }

        private static void CopyKey(string file, string keysDir, List<string> names)
        {
            Directory.CreateDirectory(keysDir);
            string name = Path.GetFileName(file);
            string dest = Path.Combine(keysDir, name);
            File.Copy(file, dest, true);
            File.SetAttributes(dest, FileAttributes.Normal);
            if (!names.Exists(existing => string.Equals(existing, name, StringComparison.OrdinalIgnoreCase)))
            {
                names.Add(name);
            }
        }

        private static void RemoveKeys(string keysDir, IReadOnlyList<string> previous, IReadOnlyList<string> stillUsed)
        {
            if (previous == null || !Directory.Exists(keysDir))
            {
                return;
            }

            foreach (string name in previous)
            {
                if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '/', '\\' }) >= 0)
                {
                    continue;
                }

                bool used = false;
                if (stillUsed != null)
                {
                    foreach (string other in stillUsed)
                    {
                        if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
                        {
                            used = true;
                            break;
                        }
                    }
                }

                if (used)
                {
                    continue;
                }

                string path = Path.Combine(keysDir, name);
                if (!File.Exists(path))
                {
                    continue;
                }

                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                string target = Path.Combine(dest, Path.GetFileName(file));
                File.Copy(file, target, true);
                File.SetAttributes(target, FileAttributes.Normal);
            }

            foreach (string dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
            }
        }

        private static void DeleteDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, true);
        }

        private static string ParseDownloadPath(string output)
        {
            Match match = Regex.Match(output, "Success\\.\\s+Downloaded item\\s+\\d+\\s+to\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
            if (!match.Success)
            {
                return null;
            }

            string path = match.Groups[1].Value;
            if (!Path.IsPathRooted(path))
            {
                path = Path.Combine(ServerPath.GetBin("steamcmd"), path);
            }

            return path;
        }

        private static Tuple<string, string> ReadAccount()
        {
            string path = ServerPath.GetBin("steamcmd", "userData.txt");
            if (!File.Exists(path))
            {
                return Tuple.Create<string, string>(null, null);
            }

            string user = null;
            string pass = null;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//"))
                {
                    continue;
                }

                int split = line.IndexOf('=');
                if (split <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, split).Trim();
                string value = line.Substring(split + 1).Trim().Trim('"');
                if (key == "steamUser")
                {
                    user = value;
                }
                else if (key == "steamPass")
                {
                    pass = value;
                }
            }

            return Tuple.Create(user, pass);
        }

        private static WorkshopInstallResult Fail(string error)
        {
            return new WorkshopInstallResult { Ok = false, Error = error };
        }
    }
}
