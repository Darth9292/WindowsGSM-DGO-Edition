using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Newtonsoft.Json;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// DayZ Launcher packs for the vanilla Arma 2 DayZ Mod server.
    /// The list is https://app.dayzlauncher.com/api and the files are on its CDN.
    /// </summary>
    static class DayZClassicMods
    {
        private const string CatalogUrl = "https://app.dayzlauncher.com/api";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static readonly HashSet<string> Maps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DayZLingor", "lingor", "DayzOrigins1795", "DayzOrigins179", "OriginsMod", "DayzOverwatch",
            "DayZ_Sahrani", "smd_sahrani_a2_1.5.0", "Taviana", "Namalsk", "DayZEpochPanthera", "jade", "mana"
        };

        internal sealed class Loaded
        {
            public string Notice;
            public readonly List<string> Folders = new List<string>();
        }

        internal sealed class LauncherPack
        {
            public string Name;
            public string Version;
            public string Folder;
            public long Bytes;
            public bool HasKey;
            public bool Map;
            public string Line;
        }

        internal static string ListPath(string serverId, bool epoch)
        {
            return ServerPath.GetServersConfigs(serverId, epoch ? "epoch-mods.txt" : "dayzmod-mods.txt");
        }

        internal static void EnsureList(string serverId)
        {
            EnsureFile(ListPath(serverId, false));
        }

        internal static bool AllowUnsigned(string path)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                if (raw.Trim().Equals("# allow-unsigned=1", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        internal static void WriteSelection(string path, IList<string> enabled, bool allowUnsigned)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("# Checked packs from DayZ Mod Tools or DayZ Epoch Tools.");
            text.AppendLine("# A shared name includes the version. Epoch map missions are copied into MPMissions.");
            if (allowUnsigned)
            {
                text.AppendLine("# allow-unsigned=1");
            }

            if (enabled != null)
            {
                foreach (string line in enabled)
                {
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        text.AppendLine(line.Trim());
                    }
                }
            }

            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        internal static async Task<List<LauncherPack>> CatalogAsync()
        {
            var rows = new List<LauncherPack>();
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Catalog catalog = await LoadCatalog();
            if (catalog == null || catalog.mods == null)
            {
                return rows;
            }

            foreach (CatalogMod mod in catalog.mods)
            {
                if (mod == null || string.IsNullOrWhiteSpace(mod.name) || string.IsNullOrWhiteSpace(mod.folder))
                {
                    continue;
                }

                if (string.Equals(mod.name, "DayZ", StringComparison.OrdinalIgnoreCase) || string.Equals(mod.name, "DayZ Epoch", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                long bytes = 0;
                bool key = false;
                if (mod.files != null)
                {
                    foreach (CatalogFile file in mod.files)
                    {
                        if (file == null)
                        {
                            continue;
                        }

                        if (file.size > 0)
                        {
                            bytes += file.size;
                        }

                        if (!string.IsNullOrWhiteSpace(file.file) && file.file.EndsWith(".bikey", StringComparison.OrdinalIgnoreCase))
                        {
                            key = true;
                        }
                    }
                }

                rows.Add(new LauncherPack
                {
                    Name = mod.name,
                    Version = mod.version ?? string.Empty,
                    Folder = mod.folder,
                    Bytes = bytes,
                    HasKey = key,
                    Map = Maps.Contains(mod.folder),
                    Line = mod.name + " " + (mod.version ?? string.Empty)
                });
            }

            return rows;
        }

        internal static async Task<Loaded> Apply(string serverId, string root)
        {
            return await Apply(serverId, root, ListPath(serverId, false));
        }

        internal static async Task<Loaded> Apply(string serverId, string root, string listPath)
        {
            var loaded = new Loaded();
            EnsureFile(listPath);
            List<string> wanted = ReadList(listPath);
            if (wanted.Count == 0)
            {
                return loaded;
            }

            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                await ApplyCore(serverId, root, wanted, loaded, AllowUnsigned(listPath), listPath.EndsWith("epoch-mods.txt", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                loaded.Notice = "Launcher mods stopped: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }

            return loaded;
        }

        private static async Task ApplyCore(string serverId, string root, List<string> wanted, Loaded loaded, bool allowUnsigned, bool epoch)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            Catalog catalog = await LoadCatalog();
            if (catalog == null || catalog.mods == null || catalog.mods.Count == 0)
            {
                loaded.Notice = "The DayZ Launcher mod list could not be reached. The saved mod list was left as it is.";
                return;
            }

            var notes = new List<string>();
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string request in wanted)
            {
                CatalogMod mod = Match(catalog.mods, request);
                if (mod == null)
                {
                    notes.Add(request + " is not on the DayZ Launcher list.");
                    continue;
                }

                if (string.Equals(mod.name, "DayZ", StringComparison.OrdinalIgnoreCase))
                {
                    notes.Add("The Steam copy of DayZ Mod is already loaded.");
                    continue;
                }

                if (string.Equals(mod.name, "DayZ Epoch", StringComparison.OrdinalIgnoreCase))
                {
                    notes.Add("DayZ Epoch has its own server in the game list.");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(mod.folder) || !Regex.IsMatch(mod.folder, @"^[A-Za-z0-9_]+$"))
                {
                    notes.Add(mod.name + " has no usable folder name.");
                    continue;
                }

                string folder = "@" + mod.folder;
                if (!seen.Add(folder))
                {
                    continue;
                }

                Progress(serverId, "Checking " + mod.name + " " + mod.version + ".");
                int failed = await DownloadMod(serverId, root, mod);
                if (failed > 0)
                {
                    notes.Add(mod.name + " stopped after " + failed.ToString(CultureInfo.InvariantCulture) + " files failed to download.");
                    continue;
                }

                string modRoot = Path.Combine(root, folder);
                int keys = CopyKeys(root, modRoot);
                if (keys == 0 && !allowUnsigned)
                {
                    notes.Add(mod.name + " was downloaded, and it was left out of the mod line because the pack has no signature key.");
                    continue;
                }

                loaded.Folders.Add(folder);
                names.Add(mod.name + " " + mod.version);
                if (keys == 0)
                {
                    notes.Add(mod.name + " has no signature key, so signature checks are off for players to join with it.");
                }
            }

            string missionNote = await DayZClassicMissions.InstallSelected(serverId, root, loaded.Folders, epoch);
            if (!string.IsNullOrWhiteSpace(missionNote))
            {
                notes.Add(missionNote);
            }

            var sentence = new StringBuilder();
            if (names.Count > 0)
            {
                sentence.Append("Launcher mods on this server: ").Append(string.Join(", ", names)).Append('.');
            }

            if (notes.Count > 0)
            {
                if (sentence.Length > 0)
                {
                    sentence.Append(' ');
                }

                sentence.Append(string.Join(" ", notes));
            }

            if (sentence.Length > 0)
            {
                sentence.Append(" Names come from the mod list in configs.");
            }

            loaded.Notice = sentence.ToString().Trim();
        }

        private static async Task<int> DownloadMod(string serverId, string root, CatalogMod mod)
        {
            int failed = 0;
            int total = mod.files == null ? 0 : mod.files.Count;
            for (int i = 0; i < total; i++)
            {
                CatalogFile file = mod.files[i];
                if (file == null || string.IsNullOrWhiteSpace(file.url) || string.IsNullOrWhiteSpace(file.file))
                {
                    failed++;
                    continue;
                }

                if (file.url.IndexOf("://cdn.dayzlauncher.com/", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    failed++;
                    continue;
                }

                string destination = Destination(root, mod.folder, file.file);
                if (destination == null)
                {
                    failed++;
                    continue;
                }

                if (SameFile(destination, file))
                {
                    continue;
                }

                Progress(serverId, "Downloading " + mod.name + ", " + (i + 1).ToString(CultureInfo.InvariantCulture) + " of " + total.ToString(CultureInfo.InvariantCulture) + ".");
                bool saved = false;
                try
                {
                    await Download(file.url, destination);
                    saved = SameFile(destination, file);
                    if (!saved)
                    {
                        string https = file.url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? "https://" + file.url.Substring(7) : null;
                        if (https != null)
                        {
                            await Download(https, destination);
                            saved = SameFile(destination, file);
                        }
                    }
                }
                catch
                {
                    saved = false;
                }

                if (!saved)
                {
                    failed++;
                }
            }

            return failed;
        }

        private static async Task<Catalog> LoadCatalog()
        {
            string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-launcher", "api.json");
            try
            {
                string body = await ReadText(CatalogUrl);
                if (!string.IsNullOrWhiteSpace(body) && body.IndexOf("\"mods\"", StringComparison.Ordinal) >= 0)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(cache));
                    File.WriteAllText(cache, body, new UTF8Encoding(false));
                    return JsonConvert.DeserializeObject<Catalog>(body);
                }
            }
            catch
            {
            }

            try
            {
                if (File.Exists(cache))
                {
                    return JsonConvert.DeserializeObject<Catalog>(File.ReadAllText(cache));
                }
            }
            catch
            {
            }

            return null;
        }

        private static void EnsureFile(string path)
        {
            if (File.Exists(path))
            {
                return;
            }

            WriteSelection(path, null, false);
        }

        internal static List<string> ReadEnabled(string path)
        {
            return ReadList(path);
        }

        private static List<string> ReadList(string path)
        {
            var lines = new List<string>();
            if (!File.Exists(path))
            {
                return lines;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#')
                {
                    continue;
                }

                if (line.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                lines.Add(line);
            }

            return lines;
        }

        private static CatalogMod Match(List<CatalogMod> mods, string text)
        {
            CatalogMod exact = null;
            CatalogMod best = null;
            foreach (CatalogMod mod in mods)
            {
                if (mod == null || string.IsNullOrWhiteSpace(mod.name))
                {
                    continue;
                }

                if (string.Equals(text, mod.name + " " + mod.version, StringComparison.OrdinalIgnoreCase))
                {
                    exact = mod;
                    break;
                }

                if (!string.Equals(text, mod.name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (best == null || CompareVersion(mod.version, best.version) > 0)
                {
                    best = mod;
                }
            }

            return exact ?? best;
        }

        private static int CompareVersion(string left, string right)
        {
            string[] a = (left ?? string.Empty).Split('.');
            string[] b = (right ?? string.Empty).Split('.');
            int count = a.Length > b.Length ? a.Length : b.Length;
            for (int i = 0; i < count; i++)
            {
                int av = 0;
                int bv = 0;
                if (i < a.Length)
                {
                    int.TryParse(a[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out av);
                }

                if (i < b.Length)
                {
                    int.TryParse(b[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out bv);
                }

                if (av != bv)
                {
                    return av.CompareTo(bv);
                }
            }

            return 0;
        }

        private static string Destination(string root, string folder, string relative)
        {
            relative = relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
            if (Path.IsPathRooted(relative) || relative.IndexOf(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) >= 0 || relative.StartsWith("..", StringComparison.Ordinal))
            {
                return null;
            }

            string modRoot = Path.GetFullPath(Path.Combine(root, "@" + folder));
            string full = Path.GetFullPath(Path.Combine(modRoot, relative));
            string prefix = modRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return full;
        }

        private static bool SameFile(string path, CatalogFile file)
        {
            if (!File.Exists(path))
            {
                return false;
            }

            var info = new FileInfo(path);
            if (file.size > 0 && info.Length != file.size)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(file.md5))
            {
                return info.Length > 0 || file.size == 0;
            }

            return string.Equals(Hash(path), file.md5.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string Hash(string path)
        {
            using (var md5 = MD5.Create())
            using (var stream = File.OpenRead(path))
            {
                byte[] hash = md5.ComputeHash(stream);
                var text = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    text.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                }

                return text.ToString();
            }
        }

        private static int CopyKeys(string root, string modRoot)
        {
            if (!Directory.Exists(modRoot))
            {
                return 0;
            }

            string keys = Path.Combine(root, "Keys");
            Directory.CreateDirectory(keys);
            int copied = 0;
            foreach (string file in Directory.GetFiles(modRoot, "*.bikey", SearchOption.AllDirectories))
            {
                File.Copy(file, Path.Combine(keys, Path.GetFileName(file)), true);
                copied++;
            }

            return copied;
        }

        private static async Task<string> ReadText(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WindowsGSM-DGO";
            request.Timeout = 60000;
            request.ReadWriteTimeout = 60000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (var response = (HttpWebResponse)await request.GetResponseAsync())
            using (Stream input = response.GetResponseStream())
            using (var reader = new StreamReader(input))
            {
                if (response.StatusCode != HttpStatusCode.OK || input == null)
                {
                    throw new InvalidOperationException("Mod list returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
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
            request.Timeout = 300000;
            request.ReadWriteTimeout = 300000;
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
            catch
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

        private sealed class Catalog
        {
            public List<CatalogMod> mods;
        }

        private sealed class CatalogMod
        {
            public string name;
            public string folder;
            public string version;
            public List<CatalogFile> files;
        }

        private sealed class CatalogFile
        {
            public string file;
            public string md5;
            public long size;
            public string url;
        }
    }
}
