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
                keys = CopyKeys(dest, Path.Combine(serverRoot, "keys"), null);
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

        /// <summary>
        /// Copy every enabled mod's .bikey into the server keys folder. DayZ checks signatures from that folder at startup.
        /// </summary>
        public static string SyncKeys(string serverId)
        {
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return null;
            }

            string root = ServerPath.GetServersServerFiles(serverId);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return null;
            }

            var folders = new List<string>();
            var store = new WorkshopModStore();
            List<string> clientMods;
            List<string> serverMods;
            if (store.HasDayZModFiles(serverId, out clientMods, out serverMods))
            {
                AddModFolder(folders, clientMods);
                AddModFolder(folders, serverMods);
            }
            else
            {
                var config = new ServerConfig(serverId);
                AddModFolder(folders, WindowsGSM.Functions.DayZ.DayZLaunchLine.List(config.ServerParam, "mod"));
                AddModFolder(folders, WindowsGSM.Functions.DayZ.DayZLaunchLine.List(config.ServerParam, "serverMod"));
            }

            if (folders.Count == 0)
            {
                return null;
            }

            string keysDir = Path.Combine(root, "keys");
            var copied = new List<string>();
            var missing = new List<string>();
            List<InstalledWorkshopMod> mods = null;
            WorkshopGame game;
            if (WorkshopCatalog.TryGet(GameServer.DAYZ.FullName, out game))
            {
                try
                {
                    mods = store.Load(serverId, game);
                }
                catch (IOException)
                {
                    mods = null;
                }
                catch (UnauthorizedAccessException)
                {
                    mods = null;
                }
            }

            bool storeChanged = false;
            foreach (string folder in folders)
            {
                string modRoot = Path.Combine(root, folder);
                if (!Directory.Exists(modRoot))
                {
                    continue;
                }

                List<string> names = CopyKeys(modRoot, keysDir, copied);
                if (names.Count == 0 && HasBisign(modRoot))
                {
                    missing.Add(folder);
                }

                if (mods == null || names.Count == 0)
                {
                    continue;
                }

                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (!string.Equals(mod.FolderName, folder, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (!SameKeyList(mod.KeyFiles, names))
                    {
                        mod.KeyFiles = names;
                        storeChanged = true;
                    }
                }
            }

            if (storeChanged && mods != null)
            {
                try
                {
                    store.Save(serverId, mods, false);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            string message = null;
            if (copied.Count > 0)
            {
                message = "Copied " + string.Join(", ", copied) + " into the server keys folder.";
            }

            if (missing.Count > 0)
            {
                string warn = "No signature key for " + string.Join(", ", missing) + ". Players can be kicked until that mod's .bikey is in the server keys folder.";
                message = message == null ? warn : message + " " + warn;
            }

            return message;
        }

        private static void AddModFolder(List<string> folders, IEnumerable<string> names)
        {
            if (names == null)
            {
                return;
            }

            foreach (string name in names)
            {
                if (!WorkshopModStore.IsSingleSegment(name))
                {
                    continue;
                }

                bool found = false;
                foreach (string existing in folders)
                {
                    if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    folders.Add(name);
                }
            }
        }

        private static bool SameKeyList(IList<string> left, IList<string> right)
        {
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount)
            {
                return false;
            }

            if (right == null)
            {
                return true;
            }

            foreach (string name in right)
            {
                bool found = false;
                if (left != null)
                {
                    foreach (string other in left)
                    {
                        if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
                        {
                            found = true;
                            break;
                        }
                    }
                }

                if (!found)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool HasBisign(string modRoot)
        {
            try
            {
                foreach (string ignored in Directory.EnumerateFiles(modRoot, "*.bisign", SearchOption.AllDirectories))
                {
                    return true;
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return false;
        }

        private static List<string> KeyNamesInMod(string modRoot)
        {
            var names = new List<string>();
            foreach (string file in FindBikeys(modRoot))
            {
                AddKeyName(names, Path.GetFileName(file));
            }

            return names;
        }

        private static List<string> FindBikeys(string modRoot)
        {
            var files = new List<string>();
            if (string.IsNullOrWhiteSpace(modRoot) || !Directory.Exists(modRoot))
            {
                return files;
            }

            try
            {
                files.AddRange(Directory.EnumerateFiles(modRoot, "*.bikey", SearchOption.AllDirectories));
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return files;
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

        private static List<string> CopyKeys(string modRoot, string keysDir, List<string> changed)
        {
            var names = new List<string>();
            foreach (string file in FindBikeys(modRoot))
            {
                CopyKey(file, keysDir, names, changed);
            }

            return names;
        }

        private static void CopyKey(string file, string keysDir, List<string> names, List<string> changed)
        {
            Directory.CreateDirectory(keysDir);
            string name = Path.GetFileName(file);
            string dest = Path.Combine(keysDir, name);
            bool different = !File.Exists(dest) || !SameBytes(file, dest);
            if (different)
            {
                File.Copy(file, dest, true);
                File.SetAttributes(dest, FileAttributes.Normal);
                if (changed != null)
                {
                    AddKeyName(changed, name);
                }
            }

            AddKeyName(names, name);
        }

        private static bool SameBytes(string leftPath, string rightPath)
        {
            byte[] left = File.ReadAllBytes(leftPath);
            byte[] right = File.ReadAllBytes(rightPath);
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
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
