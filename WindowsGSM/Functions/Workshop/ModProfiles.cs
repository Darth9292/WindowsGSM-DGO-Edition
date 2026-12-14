using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class ModProfileEntry
    {
        public string WorkshopId { get; set; }
        public string Title { get; set; }
        public string FolderName { get; set; }
        public string Category { get; set; }
        public bool Active { get; set; }
    }

    public static class ModProfiles
    {
        public static List<string> Names(string serverId)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            AddNames(names, DirectoryFor(serverId));
            AddNames(names, LegacyDirectory(serverId));
            return names.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Save(string serverId, string name, IList<InstalledWorkshopMod> mods)
        {
            string safe = Safe(name);
            if (safe == null)
            {
                return "Give the profile a name.";
            }

            var entries = new List<ModProfileEntry>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                entries.Add(new ModProfileEntry
                {
                    WorkshopId = mod.WorkshopId,
                    Title = mod.Title,
                    FolderName = mod.FolderName,
                    Category = string.IsNullOrWhiteSpace(mod.Category) ? WorkshopModStore.ClientAndServer : mod.Category,
                    Active = mod.Active
                });
            }

            string dir = DirectoryFor(serverId);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, safe + ".json"), JsonConvert.SerializeObject(entries, Formatting.Indented));
            return null;
        }

        public static List<InstalledWorkshopMod> Apply(string serverId, string name, IList<InstalledWorkshopMod> mods, out string error)
        {
            error = null;
            string path = FileFor(serverId, name, out error);
            if (path == null)
            {
                return null;
            }

            List<ModProfileEntry> entries;
            try
            {
                entries = JsonConvert.DeserializeObject<List<ModProfileEntry>>(File.ReadAllText(path));
            }
            catch (Exception ex)
            {
                error = "Couldn't read that profile. " + ex.Message;
                return null;
            }

            if (entries == null || entries.Count == 0)
            {
                error = "That profile has no mods.";
                return null;
            }

            var ordered = new List<InstalledWorkshopMod>();
            var used = new HashSet<InstalledWorkshopMod>();
            foreach (ModProfileEntry entry in entries)
            {
                InstalledWorkshopMod match = Find(mods, entry, used);
                if (match == null)
                {
                    match = Restore(entry);
                    if (match == null)
                    {
                        continue;
                    }
                }

                match.Active = entry.Active;
                if (!string.IsNullOrWhiteSpace(entry.Category))
                {
                    match.Category = entry.Category;
                }

                if (!string.IsNullOrWhiteSpace(entry.Title))
                {
                    match.Title = entry.Title;
                }

                ordered.Add(match);
                used.Add(match);
            }

            foreach (InstalledWorkshopMod mod in mods)
            {
                if (!used.Contains(mod))
                {
                    ordered.Add(mod);
                }
            }

            return ordered;
        }

        public static string Delete(string serverId, string name)
        {
            string error;
            string path = FileFor(serverId, name, out error);
            if (path == null)
            {
                return error;
            }

            File.Delete(path);
            string legacy = Path.Combine(LegacyDirectory(serverId), Safe(name) + ".json");
            if (!string.Equals(legacy, path, StringComparison.OrdinalIgnoreCase) && File.Exists(legacy))
            {
                File.Delete(legacy);
            }

            return null;
        }

        public static string Safe(string name)
        {
            name = (name ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                return null;
            }

            foreach (char bad in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(bad, '_');
            }

            name = name.Trim().Trim('.');
            if (name.Length == 0)
            {
                return null;
            }

            return name.Length > 60 ? name.Substring(0, 60) : name;
        }

        private static InstalledWorkshopMod Find(IList<InstalledWorkshopMod> mods, ModProfileEntry entry, HashSet<InstalledWorkshopMod> used)
        {
            if (!string.IsNullOrWhiteSpace(entry.WorkshopId))
            {
                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (!used.Contains(mod) && string.Equals(mod.WorkshopId, entry.WorkshopId, StringComparison.Ordinal))
                    {
                        return mod;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(entry.FolderName))
            {
                foreach (InstalledWorkshopMod mod in mods)
                {
                    if (!used.Contains(mod) && string.Equals(mod.FolderName, entry.FolderName, StringComparison.OrdinalIgnoreCase))
                    {
                        return mod;
                    }
                }
            }

            return null;
        }

        private static InstalledWorkshopMod Restore(ModProfileEntry entry)
        {
            if (string.IsNullOrWhiteSpace(entry.WorkshopId) && string.IsNullOrWhiteSpace(entry.FolderName))
            {
                return null;
            }

            string folder = entry.FolderName;
            if (string.IsNullOrWhiteSpace(folder) && !string.IsNullOrWhiteSpace(entry.WorkshopId))
            {
                folder = "@" + entry.WorkshopId;
            }

            return new InstalledWorkshopMod
            {
                WorkshopId = entry.WorkshopId,
                Title = string.IsNullOrWhiteSpace(entry.Title) ? folder : entry.Title,
                FolderName = folder,
                Category = string.IsNullOrWhiteSpace(entry.Category) ? WorkshopModStore.ClientAndServer : entry.Category,
                Active = entry.Active,
                FilesPresent = false,
                KeyFiles = new List<string>()
            };
        }

        private static string FileFor(string serverId, string name, out string error)
        {
            error = null;
            string safe = Safe(name);
            if (safe == null)
            {
                error = "Give the profile a name.";
                return null;
            }

            string path = Path.Combine(DirectoryFor(serverId), safe + ".json");
            if (!File.Exists(path))
            {
                string legacy = Path.Combine(LegacyDirectory(serverId), safe + ".json");
                if (File.Exists(legacy))
                {
                    return legacy;
                }

                error = "There is no profile named " + safe + ".";
                return null;
            }

            return path;
        }

        private static void AddNames(HashSet<string> names, string dir)
        {
            if (!Directory.Exists(dir))
            {
                return;
            }

            foreach (string path in Directory.GetFiles(dir, "*.json"))
            {
                names.Add(Path.GetFileNameWithoutExtension(path));
            }
        }

        private static string DirectoryFor(string serverId)
        {
            return ServerPath.Get("modprofiles", serverId);
        }

        private static string LegacyDirectory(string serverId)
        {
            return Path.Combine(ServerPath.GetServersConfigs(serverId), "modprofiles");
        }
    }
}
