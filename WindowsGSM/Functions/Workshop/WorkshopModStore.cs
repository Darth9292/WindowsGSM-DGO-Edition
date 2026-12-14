using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class InstalledWorkshopMod
    {
        public string WorkshopId { get; set; }
        public string WorkshopAppId { get; set; }
        public string Title { get; set; }
        public string PreviewUrl { get; set; }
        public string FolderName { get; set; }
        public string Category { get; set; }
        public bool Active { get; set; }
        public long TimeUpdated { get; set; }
        public List<string> KeyFiles { get; set; } = new List<string>();

        [JsonIgnore]
        public bool FilesPresent { get; set; } = true;
    }

    public sealed class WorkshopModStore
    {
        public const string ClientAndServer = "Client + Server";
        public const string ServerOnly = "Server Only";
        public const string ClientModsFile = "DayZActivatedMods.cfg";
        public const string ServerModsFile = "DayZServerMods.cfg";
        private const string StoreFileName = "WorkshopMods.json";

        public List<InstalledWorkshopMod> Load(string serverId, WorkshopGame game)
        {
            List<InstalledWorkshopMod> saved = ReadStore(serverId);
            foreach (InstalledWorkshopMod mod in saved)
            {
                if (mod.KeyFiles == null)
                {
                    mod.KeyFiles = new List<string>();
                }

                if (string.IsNullOrWhiteSpace(mod.Category))
                {
                    mod.Category = ClientAndServer;
                }
            }

            string serverRoot = ServerPath.GetServersServerFiles(serverId);
            if (game.UsesDayZLayout)
            {
                return MergeDayZ(serverId, serverRoot, saved);
            }

            return MergeDownloaded(serverRoot, saved);
        }

        public void Save(string serverId, IList<InstalledWorkshopMod> mods, bool writeDayZConfigs)
        {
            string configDir = Path.GetDirectoryName(StorePath(serverId));
            Directory.CreateDirectory(configDir);
            File.WriteAllText(StorePath(serverId), JsonConvert.SerializeObject(mods, Formatting.Indented));

            if (!writeDayZConfigs)
            {
                return;
            }

            var client = new List<string>();
            var server = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (!mod.Active || !mod.FilesPresent || !IsSingleSegment(mod.FolderName))
                {
                    continue;
                }

                if (mod.Category == ServerOnly)
                {
                    AddUnique(server, mod.FolderName);
                }
                else
                {
                    AddUnique(client, mod.FolderName);
                }
            }

            File.WriteAllText(Path.Combine(configDir, ClientModsFile), string.Join("\n", client));
            File.WriteAllText(Path.Combine(configDir, ServerModsFile), string.Join("\n", server));
            string param = new ServerConfig(serverId).ServerParam ?? string.Empty;
            string next = DayZLaunchLine.SetList(param, "mod", client);
            next = DayZLaunchLine.SetList(next, "serverMod", server);
            if (!string.Equals(next, param, StringComparison.Ordinal))
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerParam, next);
                RefreshEditConfig(serverId);
            }
        }

        public bool HasDayZModFiles(string serverId, out List<string> clientMods, out List<string> serverMods)
        {
            string dir = Path.GetDirectoryName(StorePath(serverId));
            string clientPath = Path.Combine(dir, ClientModsFile);
            string serverPath = Path.Combine(dir, ServerModsFile);
            clientMods = ReadCfg(clientPath);
            serverMods = ReadCfg(serverPath);
            return File.Exists(clientPath) || File.Exists(serverPath);
        }

        public void ApplyLaunchLists(string serverId, IList<string> clientMods, IList<string> serverMods)
        {
            string configDir = Path.GetDirectoryName(StorePath(serverId));
            Directory.CreateDirectory(configDir);
            File.WriteAllText(Path.Combine(configDir, ClientModsFile), JoinLines(clientMods));
            File.WriteAllText(Path.Combine(configDir, ServerModsFile), JoinLines(serverMods));
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(GameServer.DAYZ.FullName, out game))
            {
                return;
            }

            Save(serverId, OrderLikeLaunch(Load(serverId, game), clientMods, serverMods), false);
        }

        private static void RefreshEditConfig(string serverId)
        {
            System.Windows.Application app = System.Windows.Application.Current;
            if (app == null)
            {
                return;
            }

            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                System.Windows.Application current = System.Windows.Application.Current;
                if (current == null)
                {
                    return;
                }

                foreach (System.Windows.Window window in current.Windows)
                {
                    MainWindow main = window as MainWindow;
                    if (main != null)
                    {
                        main.ApplyEndpointFromConfig(serverId);
                    }
                }
            }));
        }

        private static string JoinLines(IList<string> lines)
        {
            if (lines == null || lines.Count == 0)
            {
                return string.Empty;
            }

            return string.Join("\n", lines);
        }

        private static List<InstalledWorkshopMod> OrderLikeLaunch(List<InstalledWorkshopMod> mods, IList<string> clientMods, IList<string> serverMods)
        {
            var ordered = new List<InstalledWorkshopMod>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Take(ordered, used, mods, clientMods);
            Take(ordered, used, mods, serverMods);
            if (mods != null)
            {
                foreach (InstalledWorkshopMod mod in mods)
                {
                    string folder = mod.FolderName ?? string.Empty;
                    if (used.Add(folder))
                    {
                        ordered.Add(mod);
                    }
                }
            }

            return ordered;
        }

        private static void Take(List<InstalledWorkshopMod> ordered, HashSet<string> used, List<InstalledWorkshopMod> mods, IList<string> names)
        {
            if (names == null || mods == null)
            {
                return;
            }

            foreach (string name in names)
            {
                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (string.Equals(mod.FolderName, name, StringComparison.OrdinalIgnoreCase) && used.Add(mod.FolderName))
                    {
                        ordered.Add(mod);
                        break;
                    }
                }
            }
        }

        public static bool IsInside(string parent, string child)
        {
            string root = Path.GetFullPath(parent);
            string full = Path.GetFullPath(child);
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                root += Path.DirectorySeparatorChar;
            }

            if (!full.EndsWith(Path.DirectorySeparatorChar.ToString()))
            {
                full += Path.DirectorySeparatorChar;
            }

            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSingleSegment(string folderName)
        {
            if (string.IsNullOrWhiteSpace(folderName))
            {
                return false;
            }

            if (folderName == "." || folderName == "..")
            {
                return false;
            }

            return folderName.IndexOfAny(new[] { '/', '\\', ':' }) < 0;
        }

        private static List<InstalledWorkshopMod> MergeDayZ(string serverId, string serverRoot, List<InstalledWorkshopMod> saved)
        {
            var clientLines = ReadCfg(Path.Combine(Path.GetDirectoryName(StorePath(serverId)), ClientModsFile));
            var serverLines = ReadCfg(Path.Combine(Path.GetDirectoryName(StorePath(serverId)), ServerModsFile));
            var disk = new List<InstalledWorkshopMod>();
            if (Directory.Exists(serverRoot))
            {
                foreach (string dir in Directory.GetDirectories(serverRoot, "@*"))
                {
                    if (!File.Exists(Path.Combine(dir, "meta.cpp")))
                    {
                        continue;
                    }

                    string folder = Path.GetFileName(dir);
                    string publishedId;
                    string display;
                    string shortName;
                    DayZModFiles.ReadNames(dir, out shortName, out display, out publishedId);
                    disk.Add(new InstalledWorkshopMod
                    {
                        WorkshopId = publishedId,
                        Title = string.IsNullOrWhiteSpace(display) ? folder : display,
                        FolderName = folder,
                        FilesPresent = true,
                        KeyFiles = new List<string>()
                    });
                }
            }

            var merged = new List<InstalledWorkshopMod>();
            var usedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledWorkshopMod stored in saved)
            {
                InstalledWorkshopMod found = FindDisk(disk, stored);
                if (found == null)
                {
                    stored.FilesPresent = false;
                    merged.Add(stored);
                    continue;
                }

                stored.FolderName = found.FolderName;
                stored.FilesPresent = true;
                if (string.IsNullOrWhiteSpace(stored.Title))
                {
                    stored.Title = found.Title;
                }

                if (string.IsNullOrWhiteSpace(stored.WorkshopId))
                {
                    stored.WorkshopId = found.WorkshopId;
                }

                ApplyCfg(stored, clientLines, serverLines);
                merged.Add(stored);
                usedFolders.Add(found.FolderName);
            }

            foreach (InstalledWorkshopMod found in disk.OrderBy(mod => mod.FolderName, StringComparer.OrdinalIgnoreCase))
            {
                if (usedFolders.Contains(found.FolderName))
                {
                    continue;
                }

                ApplyCfg(found, clientLines, serverLines);
                found.Category = found.Category ?? ClientAndServer;
                merged.Add(found);
            }

            return merged;
        }

        private static void ApplyCfg(InstalledWorkshopMod mod, List<string> clientLines, List<string> serverLines)
        {
            bool server = ContainsFolder(serverLines, mod.FolderName);
            bool client = ContainsFolder(clientLines, mod.FolderName);
            if (server && !client)
            {
                mod.Category = ServerOnly;
                mod.Active = true;
            }
            else if (client)
            {
                mod.Category = ClientAndServer;
                mod.Active = true;
            }
            else
            {
                mod.Active = false;
                if (string.IsNullOrWhiteSpace(mod.Category))
                {
                    mod.Category = ClientAndServer;
                }
            }
        }

        private static List<InstalledWorkshopMod> MergeDownloaded(string serverRoot, List<InstalledWorkshopMod> saved)
        {
            string workshopRoot = Path.Combine(serverRoot, "workshop");
            var merged = new List<InstalledWorkshopMod>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (InstalledWorkshopMod stored in saved)
            {
                string folder = stored.FolderName;
                if (string.IsNullOrWhiteSpace(folder) && !string.IsNullOrWhiteSpace(stored.WorkshopId))
                {
                    folder = Path.Combine("workshop", stored.WorkshopId);
                    stored.FolderName = folder;
                }

                stored.FilesPresent = !string.IsNullOrWhiteSpace(folder)
                    && Directory.Exists(Path.Combine(serverRoot, folder))
                    && IsInside(serverRoot, Path.Combine(serverRoot, folder));
                if (string.IsNullOrWhiteSpace(stored.Title))
                {
                    stored.Title = string.IsNullOrWhiteSpace(stored.WorkshopId) ? folder : "Workshop item " + stored.WorkshopId;
                }

                merged.Add(stored);
                if (!string.IsNullOrWhiteSpace(stored.WorkshopId))
                {
                    seen.Add(stored.WorkshopId);
                }
            }

            if (Directory.Exists(workshopRoot))
            {
                foreach (string dir in Directory.GetDirectories(workshopRoot))
                {
                    string id = Path.GetFileName(dir);
                    if (seen.Contains(id))
                    {
                        continue;
                    }

                    merged.Add(new InstalledWorkshopMod
                    {
                        WorkshopId = id,
                        Title = "Workshop item " + id,
                        FolderName = Path.Combine("workshop", id),
                        Category = ClientAndServer,
                        Active = true,
                        FilesPresent = true,
                        KeyFiles = new List<string>()
                    });
                }
            }

            return merged;
        }

        private static InstalledWorkshopMod FindDisk(List<InstalledWorkshopMod> disk, InstalledWorkshopMod stored)
        {
            if (!string.IsNullOrWhiteSpace(stored.WorkshopId))
            {
                InstalledWorkshopMod byId = disk.FirstOrDefault(mod => mod.WorkshopId == stored.WorkshopId);
                if (byId != null)
                {
                    return byId;
                }
            }

            if (!string.IsNullOrWhiteSpace(stored.FolderName))
            {
                return disk.FirstOrDefault(mod => string.Equals(mod.FolderName, stored.FolderName, StringComparison.OrdinalIgnoreCase));
            }

            return null;
        }

        private static bool ContainsFolder(List<string> lines, string folder)
        {
            return lines.Any(line => string.Equals(line, folder, StringComparison.OrdinalIgnoreCase));
        }

        private static void AddUnique(List<string> lines, string folder)
        {
            if (!ContainsFolder(lines, folder))
            {
                lines.Add(folder);
            }
        }

        private static List<string> ReadCfg(string path)
        {
            var lines = new List<string>();
            if (!File.Exists(path))
            {
                return lines;
            }

            foreach (string line in File.ReadLines(path))
            {
                string name = line.Trim();
                if (name.Length > 0)
                {
                    lines.Add(name);
                }
            }

            return lines;
        }

        private List<InstalledWorkshopMod> ReadStore(string serverId)
        {
            string path = StorePath(serverId);
            if (!File.Exists(path))
            {
                return new List<InstalledWorkshopMod>();
            }

            try
            {
                var mods = JsonConvert.DeserializeObject<List<InstalledWorkshopMod>>(File.ReadAllText(path));
                return mods ?? new List<InstalledWorkshopMod>();
            }
            catch
            {
                return new List<InstalledWorkshopMod>();
            }
        }

        private static string StorePath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, StoreFileName);
        }
    }

    static class DayZModFiles
    {
        public static string FindModRoot(string workshopDir)
        {
            if (File.Exists(Path.Combine(workshopDir, "meta.cpp")))
            {
                return workshopDir;
            }

            foreach (string dir in Directory.GetDirectories(workshopDir))
            {
                if (File.Exists(Path.Combine(dir, "meta.cpp")))
                {
                    return dir;
                }

                foreach (string child in Directory.GetDirectories(dir))
                {
                    if (File.Exists(Path.Combine(child, "meta.cpp")))
                    {
                        return child;
                    }
                }
            }

            return workshopDir;
        }

        public static void ReadNames(string modRoot, out string shortName, out string displayName, out string publishedId)
        {
            shortName = null;
            displayName = null;
            publishedId = null;
            string meta = ReadIfExists(Path.Combine(modRoot, "meta.cpp"));
            string mod = ReadIfExists(Path.Combine(modRoot, "mod.cpp"));
            if (meta != null)
            {
                shortName = Match(meta, "name");
                publishedId = Digits(Match(meta, "publishedid"));
            }

            if (mod != null)
            {
                displayName = Match(mod, "name");
            }

            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = shortName;
            }
        }

        private static string Digits(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            string digits = new string(value.Where(char.IsDigit).ToArray());
            return digits.Length == 0 || digits == "0" ? null : digits;
        }

        private static string Match(string text, string key)
        {
            var quoted = System.Text.RegularExpressions.Regex.Match(
                text,
                "(?im)^\\s*" + System.Text.RegularExpressions.Regex.Escape(key) + "\\s*=\\s*\"([^\"]*)\"");
            if (quoted.Success)
            {
                return quoted.Groups[1].Value.Trim();
            }

            var plain = System.Text.RegularExpressions.Regex.Match(
                text,
                "(?im)^\\s*" + System.Text.RegularExpressions.Regex.Escape(key) + "\\s*=\\s*([^;\\r\\n]+)");
            if (plain.Success)
            {
                return plain.Groups[1].Value.Trim().Trim('"');
            }

            return null;
        }

        private static string ReadIfExists(string path)
        {
            try
            {
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            catch
            {
                return null;
            }
        }
    }
}
