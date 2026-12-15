using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;

namespace WindowsGSM.Functions.NuclearOption
{
    /// <summary>
    /// Nuclear Option Mod Manager catalog (NOMNOM). Steam Workshop does not carry
    /// gameplay mods such as the VR mod or Revert To Stone Age, so those install from here.
    /// </summary>
    static class NommClient
    {
        public const string ManifestUrl = "https://kopterbuzz.github.io/NOMNOM/manifest/manifest.json";
        private const string BepInExUrl = "https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.6/BepInEx_win_x64_5.4.23.6.zip";
        private const string BepInExFile = "BepInEx_win_x64_5.4.23.6.zip";

        public static async Task<List<NommMod>> SearchAsync(string query, bool includeClientOnly)
        {
            JArray manifest = await LoadManifestAsync(false);
            string needle = (query ?? string.Empty).Trim();
            var found = new List<NommMod>();
            foreach (JToken token in manifest)
            {
                JObject item = token as JObject;
                if (item == null)
                {
                    continue;
                }

                NommMod mod = ReadMod(item);
                if (mod == null)
                {
                    continue;
                }

                if (!includeClientOnly && string.Equals(mod.Side, "Client", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (needle.Length > 0 && mod.SearchText.IndexOf(needle, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                found.Add(mod);
            }

            found.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            return found;
        }

        public static async Task InstallAsync(string serverId, NommMod mod, Action<string> log)
        {
            if (mod == null)
            {
                throw new InvalidOperationException("Select a mod first.");
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await InstallOneAsync(serverId, mod.Id, seen, log);
        }

        public static List<NommInstall> Installed(string serverId)
        {
            string path = RecordPath(serverId);
            if (!File.Exists(path))
            {
                return new List<NommInstall>();
            }

            try
            {
                return JsonConvert.DeserializeObject<List<NommInstall>>(File.ReadAllText(path)) ?? new List<NommInstall>();
            }
            catch
            {
                return new List<NommInstall>();
            }
        }

        public static void Remove(string serverId, string id)
        {
            List<NommInstall> rows = Installed(serverId);
            string root = ServerPath.GetServersServerFiles(serverId);
            NommInstall match = null;
            foreach (NommInstall row in rows)
            {
                if (string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    match = row;
                    break;
                }
            }

            if (match == null)
            {
                return;
            }

            if (match.Files != null)
            {
                foreach (string relative in match.Files)
                {
                    string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (File.Exists(full))
                    {
                        File.Delete(full);
                    }
                }
            }

            rows.Remove(match);
            SaveRecords(serverId, rows);
            bool gameplayLeft = false;
            foreach (NommInstall row in rows)
            {
                if (!string.Equals(row.Side, "Client", StringComparison.OrdinalIgnoreCase))
                {
                    gameplayLeft = true;
                    break;
                }
            }

            string plugins = Path.Combine(root, "BepInEx", "plugins");
            bool dlls = Directory.Exists(plugins) && Directory.EnumerateFiles(plugins, "*.dll", SearchOption.AllDirectories).Any();
            if (!gameplayLeft && !dlls)
            {
                NuclearOptionConfig.SetModded(serverId, false);
            }
        }

        private static async Task InstallOneAsync(string serverId, string id, HashSet<string> seen, Action<string> log)
        {
            if (!seen.Add(id))
            {
                return;
            }

            if (seen.Count > 12)
            {
                throw new InvalidOperationException("The dependency chain is too deep to install automatically.");
            }

            JArray manifest = await LoadManifestAsync(false);
            JObject item = null;
            foreach (JToken token in manifest)
            {
                if (string.Equals((string)token["id"], id, StringComparison.OrdinalIgnoreCase))
                {
                    item = token as JObject;
                    break;
                }
            }

            if (item == null)
            {
                throw new InvalidOperationException("The NOMM list has no mod named " + id + ".");
            }

            NommMod mod = ReadMod(item);
            JObject artifact = ChooseArtifact(item["artifacts"] as JArray);
            if (artifact == null || string.IsNullOrWhiteSpace((string)artifact["downloadUrl"]))
            {
                throw new InvalidOperationException(mod.Name + " has no downloadable file.");
            }

            JArray dependencies = artifact["dependencies"] as JArray;
            if (dependencies != null)
            {
                foreach (JToken dependency in dependencies)
                {
                    string dependencyId = (string)dependency["id"];
                    if (!string.IsNullOrWhiteSpace(dependencyId))
                    {
                        log("Installing " + dependencyId + " first, because " + mod.Name + " needs it.");
                        await InstallOneAsync(serverId, dependencyId, seen, log);
                    }
                }
            }

            await EnsureBepInExAsync(serverId, log);
            string url = (string)artifact["downloadUrl"];
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(mod.Name + " does not offer an https download.");
            }

            log("Downloading " + mod.Name + " " + (string)artifact["version"]);
            byte[] bytes = await DownloadAsync(url);
            string expected = (string)artifact["hash"];
            if (!string.IsNullOrWhiteSpace(expected))
            {
                string actual = "sha256:" + Sha256(bytes);
                if (!string.Equals(expected.Trim(), actual, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException(mod.Name + " failed its file check and was not installed.");
                }
            }

            string root = ServerPath.GetServersServerFiles(serverId);
            string fileName = (string)artifact["fileName"];
            if (string.IsNullOrWhiteSpace(fileName))
            {
                fileName = id + ".bin";
            }

            var written = new List<string>();
            if (fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                string relative = "BepInEx/plugins/" + Safe(id) + "/" + Path.GetFileName(fileName);
                WriteFile(root, relative, bytes);
                written.Add(relative);
            }
            else if (fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                written.AddRange(ExtractModZip(root, id, bytes));
            }
            else
            {
                string relative = "BepInEx/plugins/" + Safe(id) + "/" + Path.GetFileName(fileName);
                WriteFile(root, relative, bytes);
                written.Add(relative);
            }

            List<NommInstall> rows = Installed(serverId);
            rows.RemoveAll(row => string.Equals(row.Id, mod.Id, StringComparison.OrdinalIgnoreCase));
            rows.Add(new NommInstall
            {
                Id = mod.Id,
                Name = mod.Name,
                Version = (string)artifact["version"],
                Side = mod.Side,
                Files = written
            });
            SaveRecords(serverId, rows);

            if (!string.Equals(mod.Side, "Client", StringComparison.OrdinalIgnoreCase))
            {
                NuclearOptionConfig.SetModded(serverId, true);
                log(mod.Name + " is installed. Modded Server is on, so the server list shows this server as modded.");
            }
            else
            {
                log(mod.Name + " is a client mod. Players install it in their own game. The dedicated server was not marked modded for this file.");
            }
        }

        private static async Task EnsureBepInExAsync(string serverId, Action<string> log)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            if (File.Exists(Path.Combine(root, "winhttp.dll")) && Directory.Exists(Path.Combine(root, "BepInEx", "core")))
            {
                return;
            }

            log("Installing BepInEx 5, which Nuclear Option mods use to load.");
            byte[] zip = await DownloadAsync(BepInExUrl);
            string cache = Path.Combine(CacheFolder(), BepInExFile);
            Directory.CreateDirectory(CacheFolder());
            File.WriteAllBytes(cache, zip);
            ExtractZipOver(root, zip, string.Empty);
        }

        private static List<string> ExtractModZip(string root, string id, byte[] zipBytes)
        {
            var written = new List<string>();
            bool hasBepInEx = false;
            bool hasPlugins = false;
            using (var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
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

            string prefix = hasBepInEx ? string.Empty : (hasPlugins ? "BepInEx/" : "BepInEx/plugins/" + Safe(id) + "/");
            written.AddRange(ExtractZipOver(root, zipBytes, prefix));
            return written;
        }

        private static List<string> ExtractZipOver(string root, byte[] zipBytes, string prefix)
        {
            var written = new List<string>();
            string fullRoot = Path.GetFullPath(root);
            using (var archive = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read))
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

                    string destination = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (!destination.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    entry.ExtractToFile(destination, true);
                    written.Add(relative);
                }
            }

            return written;
        }

        private static void WriteFile(string root, string relative, byte[] bytes)
        {
            string destination = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(Path.GetFullPath(root), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The mod path is outside the server folder.");
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            File.WriteAllBytes(destination, bytes);
        }

        private static JObject ChooseArtifact(JArray artifacts)
        {
            if (artifacts == null || artifacts.Count == 0)
            {
                return null;
            }

            JObject bestRelease = null;
            JObject bestAny = null;
            foreach (JToken token in artifacts)
            {
                JObject artifact = token as JObject;
                if (artifact == null)
                {
                    continue;
                }

                if (bestAny == null || Newer((string)artifact["version"], (string)bestAny["version"]))
                {
                    bestAny = artifact;
                }

                if (string.Equals((string)artifact["category"], "release", StringComparison.OrdinalIgnoreCase)
                    && (bestRelease == null || Newer((string)artifact["version"], (string)bestRelease["version"])))
                {
                    bestRelease = artifact;
                }
            }

            return bestRelease ?? bestAny;
        }

        private static bool Newer(string candidate, string current)
        {
            Version left;
            Version right;
            if (Version.TryParse(candidate, out left) && Version.TryParse(current, out right))
            {
                return left > right;
            }

            return string.Compare(candidate, current, StringComparison.OrdinalIgnoreCase) > 0;
        }

        private static NommMod ReadMod(JObject item)
        {
            string id = (string)item["id"];
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            string side = (string)item["isClientOrServer"];
            if (string.IsNullOrWhiteSpace(side))
            {
                side = "Unlabeled";
            }

            var authors = new StringBuilder();
            JArray authorArray = item["authors"] as JArray;
            if (authorArray != null)
            {
                foreach (JToken author in authorArray)
                {
                    string name = author.Type == JTokenType.String ? author.ToString() : ((string)author["name"] ?? author.ToString());
                    if (authors.Length > 0)
                    {
                        authors.Append(", ");
                    }

                    authors.Append(name);
                }
            }

            return new NommMod
            {
                Id = id,
                Name = (string)item["displayName"] ?? id,
                Description = (string)item["description"] ?? string.Empty,
                Side = side,
                Authors = authors.ToString(),
                SearchText = id + " " + (string)item["displayName"] + " " + (string)item["description"] + " " + authors
            };
        }

        private static async Task<JArray> LoadManifestAsync(bool force)
        {
            string path = Path.Combine(CacheFolder(), "nomnom-manifest.json");
            Directory.CreateDirectory(CacheFolder());
            bool fresh = File.Exists(path) && (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalHours < 12;
            if (force || !fresh)
            {
                byte[] bytes = await DownloadAsync(ManifestUrl);
                File.WriteAllBytes(path, bytes);
            }

            JToken parsed = JToken.Parse(File.ReadAllText(path));
            JArray array = parsed as JArray;
            if (array == null)
            {
                throw new InvalidOperationException("The NOMM list was not a mod catalog.");
            }

            return array;
        }

        private static async Task<byte[]> DownloadAsync(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "WindowsGSM-DGO";
                return await client.DownloadDataTaskAsync(url);
            }
        }

        private static string Sha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(bytes);
                var text = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    text.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                }

                return text.ToString();
            }
        }

        private static string CacheFolder()
        {
            return ServerPath.Get(ServerPath.FolderName.Cache);
        }

        private static string RecordPath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, "nomm-installed.json");
        }

        private static void SaveRecords(string serverId, List<NommInstall> rows)
        {
            string path = RecordPath(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonConvert.SerializeObject(rows, Formatting.Indented), new UTF8Encoding(false));
        }

        private static string Safe(string id)
        {
            var text = new StringBuilder(id.Length);
            foreach (char character in id)
            {
                if (char.IsLetterOrDigit(character) || character == '-' || character == '_')
                {
                    text.Append(character);
                }
            }

            return text.Length == 0 ? "mod" : text.ToString();
        }
    }

    public sealed class NommMod
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public string Side { get; set; }
        public string Authors { get; set; }
        public string SearchText { get; set; }
    }

    public sealed class NommInstall
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Side { get; set; }
        public List<string> Files { get; set; }
    }
}
