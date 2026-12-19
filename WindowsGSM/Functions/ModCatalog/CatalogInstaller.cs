using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.ModCatalog
{
    static class CatalogInstaller
    {
        public static async Task InstallAsync(string serverId, string gameName, CatalogMod mod, Action<string> log)
        {
            CatalogGame game;
            if (!ModCatalog.TryGet(gameName, out game))
            {
                throw new InvalidOperationException("This game has no mod catalog.");
            }

            if (mod == null || string.IsNullOrWhiteSpace(mod.Id))
            {
                throw new InvalidOperationException("Select a mod first.");
            }

            if (string.IsNullOrWhiteSpace(mod.DownloadUrl) || string.IsNullOrWhiteSpace(mod.Name) || mod.Name == mod.Id)
            {
                CatalogMod looked = await CatalogClients.LookupAsync(game, mod.Id);
                if (looked != null)
                {
                    if (string.IsNullOrWhiteSpace(mod.Name) || mod.Name == mod.Id)
                    {
                        mod.Name = looked.Name;
                    }

                    mod.Version = looked.Version ?? mod.Version;
                    mod.Side = looked.Side ?? mod.Side;
                    mod.DownloadUrl = looked.DownloadUrl ?? mod.DownloadUrl;
                    mod.Author = looked.Author ?? mod.Author;
                }
            }

            var written = new List<string>();
            if (game.Kind == CatalogKind.VintageStory)
            {
                written.AddRange(await InstallVintageAsync(serverId, mod, log));
            }
            else if (game.Kind == CatalogKind.Thunderstore)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                written.AddRange(await InstallThunderstoreAsync(serverId, game, mod.Id, seen, log));
            }
            else if (game.Kind == CatalogKind.Nexus)
            {
                written.AddRange(await InstallNexusAsync(serverId, game, mod, log));
            }
            else
            {
                log(mod.Name + " is recorded. The server downloads it on the next start.");
            }

            Remember(serverId, game, mod, written);
            CatalogLoader.Apply(serverId, gameName);
            log(mod.Name + " is installed.");
        }

        public static async Task InstallZipAsync(string serverId, string gameName, string zipPath, Action<string> log)
        {
            CatalogGame game;
            if (!ModCatalog.TryGet(gameName, out game) || game.Kind != CatalogKind.Nexus)
            {
                throw new InvalidOperationException("Install zip is for 7 Days to Die.");
            }

            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath))
            {
                throw new InvalidOperationException("Choose a zip file first.");
            }

            string name = Path.GetFileNameWithoutExtension(zipPath);
            var mod = new CatalogMod { Id = "zip-" + Safe(name), Name = name, Side = "both" };
            List<string> written = ExtractSevenDays(serverId, File.ReadAllBytes(zipPath), mod.Id);
            Remember(serverId, game, mod, written);
            log(name + " is unpacked into Mods.");
            await Task.FromResult(0);
        }

        public static void Remove(string serverId, string gameName, string id)
        {
            List<CatalogInstall> rows = CatalogStore.Load(serverId);
            CatalogInstall match = CatalogStore.Find(rows, id);
            if (match == null)
            {
                return;
            }

            string root = ServerPath.GetServersServerFiles(serverId);
            if (match.Files != null)
            {
                foreach (string relative in match.Files)
                {
                    DeleteInside(root, relative);
                    DeleteInside(root, "data/Mods.disabled/" + relative);
                    DeleteInside(root, "BepInEx/plugins.disabled/" + relative);
                    DeleteInside(root, "Mods.disabled/" + relative);
                }
            }

            rows.Remove(match);
            CatalogStore.Save(serverId, rows);
            CatalogLoader.Apply(serverId, gameName);
        }

        public static void SetEnabled(string serverId, string gameName, string id, bool enabled)
        {
            List<CatalogInstall> rows = CatalogStore.Load(serverId);
            CatalogInstall match = CatalogStore.Find(rows, id);
            if (match == null)
            {
                return;
            }

            match.Enabled = enabled;
            CatalogStore.Save(serverId, rows);
            CatalogLoader.Apply(serverId, gameName);
        }

        private static async Task<List<string>> InstallVintageAsync(string serverId, CatalogMod mod, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(mod.DownloadUrl))
            {
                throw new InvalidOperationException(mod.Name + " has no download file.");
            }

            log("Downloading " + mod.Name);
            byte[] bytes = await CatalogHttp.GetBytesAsync(mod.DownloadUrl, null);
            string fileName = FileNameFromUrl(mod.DownloadUrl, mod.Id + ".zip");
            string relative = "data/Mods/" + Safe(fileName);
            string root = ServerPath.GetServersServerFiles(serverId);
            WriteFile(root, relative, bytes);
            var written = new List<string>();
            written.Add(relative);
            return written;
        }

        private static async Task<List<string>> InstallThunderstoreAsync(string serverId, CatalogGame game, string id, HashSet<string> seen, Action<string> log)
        {
            if (!seen.Add(id))
            {
                return new List<string>();
            }

            if (seen.Count > 16)
            {
                throw new InvalidOperationException("The dependency chain is too deep to install automatically.");
            }

            await EnsureBepInExAsync(serverId, game, log);
            CatalogMod mod = await CatalogClients.LookupAsync(game, id);
            JObject package = await CatalogHttp.GetJsonAsync("https://thunderstore.io/api/experimental/package/" + Uri.EscapeDataString(mod.Author) + "/" + Uri.EscapeDataString(mod.Name) + "/", null) as JObject;
            JObject latest = package == null ? null : package["latest"] as JObject;
            JArray dependencies = latest == null ? null : latest["dependencies"] as JArray;
            if (dependencies != null)
            {
                foreach (JToken dependency in dependencies)
                {
                    string depId = DependencyId((string)dependency);
                    if (string.IsNullOrWhiteSpace(depId))
                    {
                        continue;
                    }

                    if (string.Equals(depId, game.PackNamespace + "/" + game.PackName, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    log("Installing " + depId + " first, because " + mod.Name + " needs it.");
                    await InstallThunderstoreAsync(serverId, game, depId, seen, log);
                }
            }

            if (string.IsNullOrWhiteSpace(mod.DownloadUrl))
            {
                throw new InvalidOperationException(mod.Name + " has no download file.");
            }

            log("Downloading " + mod.Name + " " + (mod.Version ?? string.Empty));
            byte[] zip = await CatalogHttp.GetBytesAsync(mod.DownloadUrl, null);
            List<string> written = ExtractThunderstore(ServerPath.GetServersServerFiles(serverId), mod.Id, zip);
            Remember(serverId, game, mod, written);
            return written;
        }

        private static async Task EnsureBepInExAsync(string serverId, CatalogGame game, Action<string> log)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            if (File.Exists(Path.Combine(root, "winhttp.dll")) && Directory.Exists(Path.Combine(root, "BepInEx", "core")))
            {
                return;
            }

            log("Installing the BepInEx pack this game uses to load mods.");
            CatalogMod pack = await CatalogClients.LookupAsync(game, game.PackNamespace + "/" + game.PackName);
            if (string.IsNullOrWhiteSpace(pack.DownloadUrl))
            {
                throw new InvalidOperationException("The BepInEx pack has no download file.");
            }

            byte[] zip = await CatalogHttp.GetBytesAsync(pack.DownloadUrl, null);
            ExtractBepInExPack(root, zip);
        }

        private static async Task<List<string>> InstallNexusAsync(string serverId, CatalogGame game, CatalogMod mod, Action<string> log)
        {
            if (!ModApiKeys.Has(ModApiKeys.Nexus))
            {
                throw new InvalidOperationException("Paste your Nexus API key on the API keys tab, or use Install zip.");
            }

            var headers = new Dictionary<string, string>();
            headers["apikey"] = ModApiKeys.Read(ModApiKeys.Nexus);
            JObject filesRoot = await CatalogHttp.GetJsonAsync("https://api.nexusmods.com/v1/games/" + game.NexusGame + "/mods/" + Uri.EscapeDataString(mod.Id) + "/files.json", headers) as JObject;
            JArray files = filesRoot == null ? null : filesRoot["files"] as JArray;
            JObject chosen = ChooseNexusFile(files);
            if (chosen == null || chosen["file_id"] == null)
            {
                throw new InvalidOperationException(mod.Name + " has no downloadable file.");
            }

            string fileId = chosen["file_id"].ToString();
            JToken links;
            try
            {
                links = await CatalogHttp.GetJsonAsync("https://api.nexusmods.com/v1/games/" + game.NexusGame + "/mods/" + Uri.EscapeDataString(mod.Id) + "/files/" + fileId + "/download_link.json", headers);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Nexus did not give an automatic download. A Premium account can download from here. A free account can download the zip from the Nexus page and use Install zip. " + CatalogHttp.Redact(ex.Message));
            }

            string uri = null;
            JArray array = links as JArray;
            if (array != null && array.Count > 0)
            {
                uri = (string)array[0]["URI"] ?? (string)array[0]["uri"];
            }

            if (string.IsNullOrWhiteSpace(uri))
            {
                throw new InvalidOperationException("Nexus did not return a download link.");
            }

            log("Downloading " + mod.Name);
            byte[] bytes = await CatalogHttp.GetBytesAsync(uri, null);
            return ExtractSevenDays(serverId, bytes, mod.Id);
        }

        private static JObject ChooseNexusFile(JArray files)
        {
            if (files == null)
            {
                return null;
            }

            JObject main = null;
            JObject any = null;
            foreach (JToken token in files)
            {
                JObject file = token as JObject;
                if (file == null)
                {
                    continue;
                }

                any = file;
                string category = (string)file["category_name"] ?? string.Empty;
                if (string.Equals(category, "MAIN", StringComparison.OrdinalIgnoreCase) || (file["category_id"] != null && (int)file["category_id"] == 1))
                {
                    main = file;
                }
            }

            return main ?? any;
        }

        private static List<string> ExtractSevenDays(string serverId, byte[] bytes, string id)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            string mods = Path.Combine(root, "Mods");
            Directory.CreateDirectory(mods);
            var written = new List<string>();
            try
            {
                using (var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
                {
                    string prefix = ModInfoPrefix(archive);
                    foreach (ZipArchiveEntry entry in archive.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name))
                        {
                            continue;
                        }

                        string name = entry.FullName.Replace('\\', '/');
                        if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        string relativeName = prefix.Length > 0 ? name.Substring(prefix.Length) : name;
                        if (relativeName.Contains(".."))
                        {
                            continue;
                        }

                        string folder = prefix.Length > 0 ? prefix.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar) : Safe(id);
                        folder = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));
                        if (IsStockSevenDays(folder))
                        {
                            folder = Safe(id);
                        }

                        string relative = "Mods/" + folder + "/" + relativeName;
                        WriteEntry(root, relative, entry);
                        written.Add(relative);
                    }
                }
            }
            catch (InvalidDataException)
            {
                throw new InvalidOperationException("That file is not a zip. 7 Days to Die mods need a zip that contains ModInfo.xml.");
            }

            if (written.Count == 0)
            {
                throw new InvalidOperationException("The zip did not contain a 7 Days to Die mod.");
            }

            return written;
        }

        private static string ModInfoPrefix(ZipArchive archive)
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                if (name.EndsWith("ModInfo.xml", StringComparison.OrdinalIgnoreCase))
                {
                    int slash = name.LastIndexOf('/');
                    return slash >= 0 ? name.Substring(0, slash + 1) : string.Empty;
                }
            }

            return string.Empty;
        }

        private static bool IsStockSevenDays(string folder)
        {
            return string.Equals(folder, "0_TFP_Harmony", StringComparison.OrdinalIgnoreCase)
                || string.Equals(folder, "TFP_CommandExtensions", StringComparison.OrdinalIgnoreCase)
                || string.Equals(folder, "Xample_MarkersMod", StringComparison.OrdinalIgnoreCase);
        }

        private static void ExtractBepInExPack(string root, byte[] zip)
        {
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                string strip = PackPrefix(archive);
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    string name = entry.FullName.Replace('\\', '/');
                    if (strip.Length > 0)
                    {
                        if (!name.StartsWith(strip, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        name = name.Substring(strip.Length);
                    }

                    if (name.Length == 0 || name.Contains(".."))
                    {
                        continue;
                    }

                    WriteEntry(root, name, entry);
                }
            }
        }

        private static string PackPrefix(ZipArchive archive)
        {
            string prefix = null;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string name = entry.FullName.Replace('\\', '/');
                int slash = name.IndexOf('/');
                if (slash <= 0)
                {
                    return string.Empty;
                }

                string top = name.Substring(0, slash + 1);
                if (prefix == null)
                {
                    prefix = top;
                }
                else if (!string.Equals(prefix, top, StringComparison.OrdinalIgnoreCase))
                {
                    return string.Empty;
                }
            }

            return prefix ?? string.Empty;
        }

        private static List<string> ExtractThunderstore(string root, string id, byte[] zip)
        {
            var written = new List<string>();
            bool hasBepInEx = false;
            bool hasPlugins = false;
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if (name.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase))
                    {
                        hasBepInEx = true;
                    }

                    if (name.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase))
                    {
                        hasPlugins = true;
                    }
                }
            }

            string prefix = hasBepInEx ? string.Empty : (hasPlugins ? "BepInEx/" : "BepInEx/plugins/" + Safe(id.Replace('/', '-')) + "/");
            using (var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    string relative = (prefix + entry.FullName).Replace('\\', '/');
                    if (relative.Contains(".."))
                    {
                        continue;
                    }

                    WriteEntry(root, relative, entry);
                    written.Add(relative);
                }
            }

            return written;
        }

        private static void Remember(string serverId, CatalogGame game, CatalogMod mod, List<string> files)
        {
            List<CatalogInstall> rows = CatalogStore.Load(serverId);
            CatalogInstall existing = CatalogStore.Find(rows, mod.Id);
            if (existing != null)
            {
                rows.Remove(existing);
            }

            rows.Add(new CatalogInstall
            {
                Id = mod.Id,
                Name = string.IsNullOrWhiteSpace(mod.Name) ? mod.Id : mod.Name,
                Version = mod.Version,
                Side = string.IsNullOrWhiteSpace(mod.Side) ? "both" : mod.Side,
                Source = game.SourceName,
                Enabled = true,
                Files = files ?? new List<string>()
            });
            CatalogStore.Save(serverId, rows);
        }

        private static string DependencyId(string dependency)
        {
            if (string.IsNullOrWhiteSpace(dependency))
            {
                return null;
            }

            int last = dependency.LastIndexOf('-');
            if (last <= 0)
            {
                return dependency.Replace('-', '/');
            }

            string withoutVersion = dependency.Substring(0, last);
            int split = withoutVersion.IndexOf('-');
            if (split <= 0)
            {
                return withoutVersion;
            }

            return withoutVersion.Substring(0, split) + "/" + withoutVersion.Substring(split + 1);
        }

        private static string FileNameFromUrl(string url, string fallback)
        {
            try
            {
                string name = Path.GetFileName(new Uri(url).LocalPath);
                return string.IsNullOrWhiteSpace(name) ? fallback : name;
            }
            catch
            {
                return fallback;
            }
        }

        private static void WriteFile(string root, string relative, byte[] bytes)
        {
            string destination = FullInside(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.WriteAllBytes(destination, bytes);
        }

        private static void WriteEntry(string root, string relative, ZipArchiveEntry entry)
        {
            string destination = FullInside(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            entry.ExtractToFile(destination, true);
        }

        private static void DeleteInside(string root, string relative)
        {
            string full = FullInside(root, relative);
            if (File.Exists(full))
            {
                File.Delete(full);
            }
        }

        private static string FullInside(string root, string relative)
        {
            string fullRoot = Path.GetFullPath(root);
            string destination = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The mod path is outside the server folder.");
            }

            return destination;
        }

        private static string Safe(string id)
        {
            var text = new System.Text.StringBuilder();
            foreach (char character in id ?? string.Empty)
            {
                if (char.IsLetterOrDigit(character) || character == '-' || character == '_' || character == '.')
                {
                    text.Append(character);
                }
            }

            return text.Length == 0 ? "mod" : text.ToString();
        }
    }
}
