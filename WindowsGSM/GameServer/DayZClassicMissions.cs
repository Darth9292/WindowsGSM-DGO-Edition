using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZClassic;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Epoch missions belong in the server's MPMissions folder, next to arma2oaserver.exe.
    /// The 1.0.7.1 pack and a mod download sometimes leave them in the cache or inside the mod folder.
    /// A missing mission is downloaded from the Epoch team's GitHub, which uses the folder names the server config asks for.
    /// </summary>
    static class DayZClassicMissions
    {
        private const string MissionListUrl = "https://api.github.com/repos/EpochModTeam/DayZ-Epoch/contents/Server%20Files/MPMissions";
        private const string TreeUrl = "https://api.github.com/repos/EpochModTeam/DayZ-Epoch/git/trees/";
        private const string StockMission = "DayZ_Epoch_11.Chernarus";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static readonly Dictionary<string, string> EpochMaps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "DayZEpochPanthera", "DayZ_Epoch_16.Panthera2" },
            { "lingor", "DayZ_Epoch_7.Lingor" },
            { "Namalsk", "DayZ_Epoch_15.namalsk" },
            { "Taviana", "DayZ_Epoch_13.Tavi" },
            { "smd_sahrani_a2_1.5.0", "DayZ_Epoch_22.smd_sahrani_A2" }
        };

        internal static int CopyFromUnpack(string unpack, string serverRoot)
        {
            if (string.IsNullOrWhiteSpace(unpack) || !Directory.Exists(unpack))
            {
                return 0;
            }

            string destination = MissionsDir(serverRoot);
            Directory.CreateDirectory(destination);
            int placed = 0;
            try
            {
                foreach (string bag in Directory.GetDirectories(unpack, "MPMissions", SearchOption.AllDirectories))
                {
                    if (!Same(bag, destination))
                    {
                        placed += CopyBag(bag, destination);
                    }
                }
            }
            catch (Exception)
            {
            }

            placed += CopyLoose(unpack, destination);
            PromoteAll(destination);
            return placed;
        }

        internal static int Hoist(string serverRoot)
        {
            if (string.IsNullOrWhiteSpace(serverRoot) || !Directory.Exists(serverRoot))
            {
                return 0;
            }

            string destination = MissionsDir(serverRoot);
            Directory.CreateDirectory(destination);
            int placed = 0;
            foreach (string dir in Directory.GetDirectories(serverRoot))
            {
                string name = Path.GetFileName(dir);
                if (name.Equals("MPMissions", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Same(dir, destination))
                    {
                        placed += CopyBag(dir, destination);
                    }

                    continue;
                }

                if (!name.StartsWith("@", StringComparison.Ordinal))
                {
                    continue;
                }

                string nested = Path.Combine(dir, "MPMissions");
                if (Directory.Exists(nested))
                {
                    placed += CopyBag(nested, destination);
                }

                try
                {
                    foreach (string child in Directory.GetDirectories(dir))
                    {
                        if (Path.GetFileName(child).Equals("MPMissions", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (PlaceFolder(child, destination))
                        {
                            placed++;
                        }
                    }
                }
                catch (Exception)
                {
                }
            }

            PromoteAll(destination);
            return placed;
        }

        internal static async Task<string> Ensure(string serverId, string serverRoot, string mission)
        {
            if (!SafeName(mission))
            {
                return "Mission " + (mission ?? string.Empty) + " is not a usable folder name.";
            }

            Promote(Path.Combine(MissionsDir(serverRoot), mission));
            if (Present(serverRoot, mission))
            {
                return null;
            }

            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                Promote(Path.Combine(MissionsDir(serverRoot), mission));
                if (Present(serverRoot, mission))
                {
                    return null;
                }

                Progress(serverId, "Downloading " + mission + " into MPMissions.");
                string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzepoch-1071", "missions", mission);
                await DownloadMission(serverId, cache, mission);
                CopyMissing(cache, Path.Combine(MissionsDir(serverRoot), mission));
                Promote(Path.Combine(MissionsDir(serverRoot), mission));
            }
            catch (Exception ex)
            {
                return "Mission " + mission + " was not in MPMissions, and the Epoch GitHub copy did not download: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }

            if (Present(serverRoot, mission))
            {
                return "Mission " + mission + " is in MPMissions.";
            }

            return "Mission " + mission + " did not land in MPMissions.";
        }

        internal static async Task<string> InstallSelected(string serverId, string serverRoot, IList<string> folders, bool epoch)
        {
            var notes = new List<string>();
            int placed = Hoist(serverRoot);
            if (placed > 0)
            {
                notes.Add("Put " + placed.ToString(CultureInfo.InvariantCulture) + " mission(s) in MPMissions.");
            }

            if (!epoch)
            {
                SelectDayZModMap(serverId, serverRoot, folders, notes);
                return Join(notes);
            }

            var ready = new List<string>();
            var downloaded = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (folders != null)
            {
                foreach (string folder in folders)
                {
                    string key = string.IsNullOrWhiteSpace(folder) ? string.Empty : folder.Trim().TrimStart('@');
                    string mission;
                    if (!EpochMaps.TryGetValue(key, out mission) || !seen.Add(mission))
                    {
                        continue;
                    }

                    string note = await Ensure(serverId, serverRoot, mission);
                    if (Present(serverRoot, mission))
                    {
                        ready.Add(mission);
                        if (!string.IsNullOrWhiteSpace(note))
                        {
                            downloaded.Add(note);
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(note))
                    {
                        notes.Add(note);
                    }
                }
            }

            if (ready.Count == 1 && SelectMission(serverId, serverRoot, ready[0]))
            {
                notes.Add("The mission is " + ready[0] + ".");
            }
            else if (ready.Count > 1)
            {
                notes.Add("Missions in MPMissions: " + string.Join(", ", ready.ToArray()) + ". Chernarus stays selected until one mission is chosen in Settings.");
            }
            else
            {
                notes.AddRange(downloaded);
            }

            return Join(notes);
        }

        internal static bool KnownMap(string folder)
        {
            return !string.IsNullOrWhiteSpace(folder) && EpochMaps.ContainsKey(folder.Trim().TrimStart('@'));
        }

        internal static string ReadTemplate(string config)
        {
            if (string.IsNullOrWhiteSpace(config) || !File.Exists(config))
            {
                return null;
            }

            foreach (string raw in File.ReadAllLines(config))
            {
                string line = raw.Trim();
                int mark = line.IndexOf("template", StringComparison.OrdinalIgnoreCase);
                if (mark < 0)
                {
                    continue;
                }

                int open = line.IndexOf('"', mark);
                int close = open < 0 ? -1 : line.IndexOf('"', open + 1);
                if (open >= 0 && close > open)
                {
                    return line.Substring(open + 1, close - open - 1);
                }
            }

            return null;
        }

        internal static bool Present(string serverRoot, string mission)
        {
            if (!SafeName(mission))
            {
                return false;
            }

            string root = MissionsDir(serverRoot);
            if (File.Exists(Path.Combine(root, mission, "mission.sqm")))
            {
                return true;
            }

            return File.Exists(Path.Combine(root, mission + ".pbo"));
        }

        private static bool SelectMission(string serverId, string serverRoot, string mission)
        {
            return SelectMission(serverId, serverRoot, mission, true);
        }

        private static bool SelectMission(string serverId, string serverRoot, string mission, bool epoch)
        {
            string config = ClassicServer.ConfigPath(serverId, epoch ? DAYZEPOCH.FullName : DAYZMOD.FullName);
            string current = ReadTemplate(config);
            bool stock = string.IsNullOrWhiteSpace(current)
                || current.Equals(epoch ? StockMission : "dayz.chernarus", StringComparison.OrdinalIgnoreCase)
                || (!epoch && current.IndexOf("chernarus", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!stock && Present(serverRoot, current))
            {
                return false;
            }

            ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerMap, mission);
            if (!File.Exists(config))
            {
                return false;
            }

            ClassicServer.SetText(config, "template", mission, true);
            return true;
        }

        private static void SelectDayZModMap(string serverId, string serverRoot, IList<string> folders, List<string> notes)
        {
            if (folders == null || folders.Count == 0)
            {
                return;
            }

            var ready = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders)
            {
                foreach (string mission in PackMissions(serverRoot, folder))
                {
                    if (seen.Add(mission) && Present(serverRoot, mission))
                    {
                        ready.Add(mission);
                    }
                }
            }

            if (ready.Count == 1 && SelectMission(serverId, serverRoot, ready[0], false))
            {
                notes.Add("The mission is " + ready[0] + ".");
            }
            else if (ready.Count > 1)
            {
                notes.Add("Missions in MPMissions: " + string.Join(", ", ready.ToArray()) + ". Chernarus stays selected until one mission is chosen in Settings.");
            }
        }

        private static List<string> PackMissions(string serverRoot, string folder)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(folder))
            {
                return names;
            }

            string pack = Path.Combine(serverRoot, folder.Trim());
            if (!Directory.Exists(pack))
            {
                return names;
            }

            try
            {
                foreach (string bag in Directory.GetDirectories(pack, "MPMissions", SearchOption.AllDirectories))
                {
                    AddPackMissions(bag, names);
                }

                AddPackMissions(pack, names);
            }
            catch (Exception)
            {
            }

            return names;
        }

        private static void AddPackMissions(string dir, List<string> names)
        {
            if (!Directory.Exists(dir))
            {
                return;
            }

            foreach (string entry in Directory.GetFileSystemEntries(dir))
            {
                string name = Path.GetFileName(entry);
                bool pbo = name.EndsWith(".pbo", StringComparison.OrdinalIgnoreCase);
                if (pbo)
                {
                    name = name.Substring(0, name.Length - 4);
                }
                else if (!File.Exists(Path.Combine(entry, "mission.sqm")))
                {
                    continue;
                }

                if (name.IndexOf("chernarus", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                if (SafeName(name) && !names.Contains(name))
                {
                    names.Add(name);
                }
            }
        }

        private static async Task DownloadMission(string serverId, string cache, string mission)
        {
            string marker = cache + ".complete";
            if (File.Exists(marker) && File.Exists(Path.Combine(cache, "mission.sqm")))
            {
                return;
            }

            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string listing = await ReadText(MissionListUrl);
            List<GitItem> items = JsonConvert.DeserializeObject<List<GitItem>>(listing);
            string sha = null;
            if (items != null)
            {
                foreach (GitItem item in items)
                {
                    if (item != null && item.type == "dir" && string.Equals(item.name, mission, StringComparison.Ordinal))
                    {
                        sha = item.sha;
                        break;
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(sha))
            {
                throw new InvalidOperationException("the Epoch GitHub has no mission named " + mission);
            }

            string treeBody = await ReadText(TreeUrl + sha + "?recursive=1");
            GitTree tree = JsonConvert.DeserializeObject<GitTree>(treeBody);
            if (tree == null || tree.tree == null)
            {
                throw new InvalidOperationException("the mission file list was empty");
            }

            if (tree.truncated)
            {
                throw new InvalidOperationException("the mission file list was cut off");
            }

            int total = 0;
            foreach (GitBlob blob in tree.tree)
            {
                if (blob != null && blob.type == "blob")
                {
                    total++;
                }
            }

            int done = 0;
            foreach (GitBlob blob in tree.tree)
            {
                if (blob == null || blob.type != "blob" || string.IsNullOrWhiteSpace(blob.path))
                {
                    continue;
                }

                string destination = LocalPath(cache, blob.path);
                if (destination == null)
                {
                    throw new InvalidOperationException("a mission path was rejected");
                }

                done++;
                if (blob.size > 0 && File.Exists(destination) && new FileInfo(destination).Length == blob.size)
                {
                    continue;
                }

                if (done == 1 || done % 40 == 0 || done == total)
                {
                    Progress(serverId, "Downloading " + mission + ", " + done.ToString(CultureInfo.InvariantCulture) + " of " + total.ToString(CultureInfo.InvariantCulture) + ".");
                }

                await Download(RawUrl(mission, blob.path), destination);
                if (blob.size > 0 && (!File.Exists(destination) || new FileInfo(destination).Length != blob.size))
                {
                    throw new InvalidOperationException(blob.path + " downloaded at the wrong size");
                }
            }

            if (!File.Exists(Path.Combine(cache, "mission.sqm")))
            {
                throw new InvalidOperationException("mission.sqm was not in the downloaded mission");
            }

            File.WriteAllText(marker, DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture), new UTF8Encoding(false));
        }

        private static int CopyLoose(string unpack, string destination)
        {
            int placed = 0;
            try
            {
                foreach (string file in Directory.GetFiles(unpack, "mission.sqm", SearchOption.AllDirectories))
                {
                    if (IsUnder(file, destination))
                    {
                        continue;
                    }

                    if (PlaceFolder(Path.GetDirectoryName(file), destination))
                    {
                        placed++;
                    }
                }
            }
            catch (Exception)
            {
            }

            try
            {
                foreach (string file in Directory.GetFiles(unpack, "*.pbo", SearchOption.AllDirectories))
                {
                    if (IsUnder(file, destination))
                    {
                        continue;
                    }

                    string parent = Path.GetFileName(Path.GetDirectoryName(file));
                    if (parent.Equals("addons", StringComparison.OrdinalIgnoreCase) || parent.Equals("MPMissions", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string name = Path.GetFileName(file);
                    string stem = name.Substring(0, name.Length - 4);
                    if (stem.IndexOf('.') < 0)
                    {
                        continue;
                    }

                    string target = Path.Combine(destination, name);
                    if (!File.Exists(target))
                    {
                        Directory.CreateDirectory(destination);
                        File.Copy(file, target);
                        placed++;
                        CopySign(file, destination);
                    }
                }
            }
            catch (Exception)
            {
            }

            return placed;
        }

        private static int CopyBag(string source, string destination)
        {
            int placed = 0;
            try
            {
                foreach (string file in Directory.GetFiles(source))
                {
                    string name = Path.GetFileName(file);
                    if (!name.EndsWith(".pbo", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".bisign", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (name.IndexOf("dayz_server", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("dayz_code", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    string target = Path.Combine(destination, name);
                    if (File.Exists(target))
                    {
                        continue;
                    }

                    Directory.CreateDirectory(destination);
                    File.Copy(file, target);
                    if (name.EndsWith(".pbo", StringComparison.OrdinalIgnoreCase))
                    {
                        placed++;
                    }
                }

                foreach (string dir in Directory.GetDirectories(source))
                {
                    if (PlaceFolder(dir, destination))
                    {
                        placed++;
                    }
                }
            }
            catch (Exception)
            {
            }

            return placed;
        }

        private static bool PlaceFolder(string source, string destinationRoot)
        {
            string missionDir = FolderWithMission(source);
            if (missionDir == null)
            {
                return false;
            }

            string name = Path.GetFileName(missionDir);
            if (!SafeName(name) || Exists(destinationRoot, name))
            {
                return false;
            }

            CopyMissing(missionDir, Path.Combine(destinationRoot, name));
            return Exists(destinationRoot, name);
        }

        private static string FolderWithMission(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
            {
                return null;
            }

            if (File.Exists(Path.Combine(dir, "mission.sqm")))
            {
                return dir;
            }

            try
            {
                foreach (string child in Directory.GetDirectories(dir))
                {
                    if (File.Exists(Path.Combine(child, "mission.sqm")))
                    {
                        return child;
                    }
                }
            }
            catch (Exception)
            {
            }

            return null;
        }

        private static void PromoteAll(string destination)
        {
            if (!Directory.Exists(destination))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(destination))
            {
                Promote(dir);
            }
        }

        private static void Promote(string missionDir)
        {
            if (!Directory.Exists(missionDir) || File.Exists(Path.Combine(missionDir, "mission.sqm")))
            {
                return;
            }

            try
            {
                foreach (string child in Directory.GetDirectories(missionDir))
                {
                    if (File.Exists(Path.Combine(child, "mission.sqm")))
                    {
                        CopyMissing(child, missionDir);
                        return;
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static void CopyMissing(string source, string destination)
        {
            if (!Directory.Exists(source))
            {
                return;
            }

            string root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
            {
                string relative = dir.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                string target = LocalPath(destination, relative);
                if (target != null)
                {
                    Directory.CreateDirectory(target);
                }
            }

            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name.Equals(".complete", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                string target = LocalPath(destination, relative);
                if (target == null || File.Exists(target) || IsUnder(target, root))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
            }
        }

        private static void CopySign(string pbo, string destination)
        {
            string dir = Path.GetDirectoryName(pbo);
            string name = Path.GetFileName(pbo);
            try
            {
                foreach (string file in Directory.GetFiles(dir, name + "*"))
                {
                    if (!file.EndsWith(".bisign", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string target = Path.Combine(destination, Path.GetFileName(file));
                    if (!File.Exists(target))
                    {
                        File.Copy(file, target);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool Exists(string missionsRoot, string name)
        {
            return File.Exists(Path.Combine(missionsRoot, name, "mission.sqm")) || File.Exists(Path.Combine(missionsRoot, name + ".pbo"));
        }

        private static string MissionsDir(string serverRoot)
        {
            return Path.Combine(serverRoot, "MPMissions");
        }

        private static bool SafeName(string name)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return false;
            }

            foreach (char c in name)
            {
                if (!char.IsLetterOrDigit(c) && c != '_' && c != '.' && c != '-')
                {
                    return false;
                }
            }

            return true;
        }

        private static string LocalPath(string root, string relative)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative))
            {
                return null;
            }

            relative = relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal))
            {
                return null;
            }

            string basePath = Path.GetFullPath(root);
            string full = Path.GetFullPath(Path.Combine(basePath, relative));
            if (!IsUnder(full, basePath) && !Same(full, basePath))
            {
                return null;
            }

            return full;
        }

        private static string RawUrl(string mission, string relative)
        {
            var builder = new StringBuilder();
            builder.Append("https://raw.githubusercontent.com/EpochModTeam/DayZ-Epoch/master/Server%20Files/MPMissions/");
            builder.Append(Uri.EscapeDataString(mission));
            foreach (string part in relative.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
            {
                builder.Append('/').Append(Uri.EscapeDataString(part));
            }

            return builder.ToString();
        }

        private static async Task<string> ReadText(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WindowsGSM-DGO";
            request.Accept = "application/vnd.github+json";
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            using (var response = (HttpWebResponse)await request.GetResponseAsync())
            using (Stream input = response.GetResponseStream())
            using (var reader = new StreamReader(input))
            {
                if (response.StatusCode != HttpStatusCode.OK || input == null)
                {
                    throw new InvalidOperationException("GitHub returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                }

                return await reader.ReadToEndAsync();
            }
        }

        private static async Task Download(string url, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + ".part";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WindowsGSM-DGO";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 120000;
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                using (Stream input = response.GetResponseStream())
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (response.StatusCode != HttpStatusCode.OK || input == null)
                    {
                        throw new InvalidOperationException("Download returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                    }

                    await input.CopyToAsync(output);
                }
            }
            catch
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                throw;
            }

            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(temp, destination);
        }

        private static bool Same(string left, string right)
        {
            return Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar).Equals(Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsUnder(string path, string root)
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
            string basePath = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
            return full.StartsWith(basePath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static string Join(List<string> notes)
        {
            return string.Join(" ", notes.ToArray()).Trim();
        }

        private static void Progress(string serverId, string text)
        {
            try
            {
                var window = Application.Current == null ? null : Application.Current.MainWindow as MainWindow;
                if (window == null)
                {
                    return;
                }

                if (window.Dispatcher.CheckAccess())
                {
                    window.Log(serverId, text);
                    return;
                }

                window.Dispatcher.BeginInvoke(new Action(() => window.Log(serverId, text)));
            }
            catch (Exception)
            {
            }
        }

        private static string Short(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "unknown error";
            }

            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length > 180)
            {
                text = text.Substring(0, 180);
            }

            return text;
        }

        private sealed class GitItem
        {
            public string name;
            public string type;
            public string sha;
        }

        private sealed class GitTree
        {
            public bool truncated;
            public List<GitBlob> tree;
        }

        private sealed class GitBlob
        {
            public string path;
            public string type;
            public long size;
        }
    }
}
