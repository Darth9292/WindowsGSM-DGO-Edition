using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZMissionFile
    {
        public string RelativePath { get; set; }
        public string FullPath { get; set; }
        public string Kind { get; set; }
        public bool Exists { get; set; }
        public long Bytes { get; set; }
    }

    public static class DayZMissionFiles
    {
        private static readonly HashSet<string> BackedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] StockFiles = new string[]
        {
            "db\\types.xml",
            "db\\events.xml",
            "db\\globals.xml",
            "db\\economy.xml",
            "db\\messages.xml",
            "cfgeconomycore.xml",
            "cfgspawnabletypes.xml",
            "cfgrandompresets.xml",
            "cfglimitsdefinition.xml",
            "cfglimitsdefinitionuser.xml",
            "cfgeventspawns.xml",
            "cfgeventgroups.xml",
            "cfggameplay.json",
            "cfgignorelist.xml"
        };

        public static string MissionName(string serverId)
        {
            var config = new ServerConfig(serverId);
            DayZConfigDocument document = DayZConfigFile.Load(serverId);
            string name = DayZSharedSettings.ChooseShownMission(config.ServerMap, document.MissionTemplate);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = DayZSharedSettings.DefaultMission;
            }

            return name;
        }

        public static string MissionRoot(string serverId)
        {
            return Path.Combine(ServerPath.GetServersServerFiles(serverId), "mpmissions", MissionName(serverId));
        }

        public static List<DayZMissionFile> List(string serverId)
        {
            var files = new List<DayZMissionFile>();
            string root = MissionRoot(serverId);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string relative in StockFiles)
            {
                Add(files, seen, root, relative, KindOf(relative));
            }

            foreach (DayZMissionFile extra in ExtraEconomyFiles(root))
            {
                Add(files, seen, root, extra.RelativePath, extra.Kind);
            }

            Add(files, seen, root, "init.c", "mission");
            Add(files, seen, root, "cfgplayerspawnpoints.xml", "spawn");
            Add(files, seen, root, "cfgEffectArea.json", "effect");
            if (Directory.Exists(root))
            {
                foreach (string file in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file);
                    if (!IsListed(ext))
                    {
                        continue;
                    }

                    string relative = file.Substring(root.Length).TrimStart('\\');
                    Add(files, seen, root, relative, KindOf(relative));
                }
            }

            return files;
        }

        public static bool IsListed(string ext)
        {
            return ext.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".c", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase);
        }

        public static string Read(string serverId, string relativePath)
        {
            string path = ResolveMissionPath(serverId, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("That mission file is not on disk.", path);
            }

            return File.ReadAllText(path);
        }

        public static string Save(string serverId, string relativePath, string text)
        {
            string path = ResolveMissionPath(serverId, relativePath);
            string error = Validate(relativePath, text);
            if (error != null)
            {
                return error;
            }

            BackupOnce(serverId, relativePath, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
            return null;
        }

        public static string Validate(string relativePath, string text)
        {
            string name = relativePath ?? string.Empty;
            try
            {
                if (name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
                {
                    XDocument.Parse(text ?? string.Empty, LoadOptions.PreserveWhitespace);
                }
                else if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        return "The file was left unchanged because it is not valid JSON. The file is empty.";
                    }

                    JToken.Parse(text);
                }
            }
            catch (Exception ex)
            {
                return "The file was left unchanged because it is not valid " + (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "JSON" : "XML") + ". " + ex.Message;
            }

            return null;
        }

        public static string ResolveMissionPath(string serverId, string relativePath)
        {
            string root = Path.GetFullPath(MissionRoot(serverId));
            return ResolveUnder(root, relativePath);
        }

        public static string ResolveServerPath(string serverId, string relativePath)
        {
            string relative = (relativePath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            string root;
            if (relative.StartsWith("configs\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "configs", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServersConfigs(serverId));
                relative = relative.Length > 8 ? relative.Substring(8) : string.Empty;
            }
            else if (relative.StartsWith("profiles\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "profiles", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "profiles"));
                relative = relative.Length > 9 ? relative.Substring(9) : string.Empty;
            }
            else if (relative.StartsWith("epoch-config\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "epoch-config", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "epoch-config"));
                relative = relative.Length > 13 ? relative.Substring(13) : string.Empty;
            }
            else if (relative.StartsWith("dayzmod-config\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "dayzmod-config", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "dayzmod-config"));
                relative = relative.Length > 15 ? relative.Substring(15) : string.Empty;
            }
            else
            {
                root = Path.GetFullPath(ServerPath.GetServersServerFiles(serverId));
                if (relative.StartsWith("serverfiles\\", StringComparison.OrdinalIgnoreCase))
                {
                    relative = relative.Substring(12);
                }
            }

            return ResolveUnder(root, relative);
        }

        public static bool IsAllowedServerFile(string serverId, string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            string files = Path.GetFullPath(ServerPath.GetServersServerFiles(serverId));
            string configs = Path.GetFullPath(ServerPath.GetServersConfigs(serverId));
            string profiles = Path.GetFullPath(ServerPath.GetServers(serverId, "profiles"));
            string epoch = Path.GetFullPath(ServerPath.GetServers(serverId, "epoch-config"));
            string dayzmod = Path.GetFullPath(ServerPath.GetServers(serverId, "dayzmod-config"));
            return StartsWithRoot(full, files) || StartsWithRoot(full, configs) || StartsWithRoot(full, profiles) || StartsWithRoot(full, epoch) || StartsWithRoot(full, dayzmod);
        }

        private static string ResolveUnder(string root, string relativePath)
        {
            string relative = (relativePath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!StartsWithRoot(full, root))
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            return full;
        }

        private static bool StartsWithRoot(string full, string root)
        {
            string prefix = root.TrimEnd('\\') + "\\";
            return full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static void BackupOnce(string serverId, string relativePath, string path)
        {
            string mission = MissionName(serverId);
            string key = serverId + "|" + mission + "|" + relativePath;
            if (BackedUp.Contains(key) || !File.Exists(path))
            {
                BackedUp.Add(key);
                return;
            }

            string backupRoot = ServerPath.GetServersCache(serverId, "mission-backup");
            string backup = Path.Combine(backupRoot, mission, relativePath.Replace('/', '\\'));
            Directory.CreateDirectory(Path.GetDirectoryName(backup));
            File.Copy(path, backup, true);
            BackedUp.Add(key);
        }

        private static void Add(List<DayZMissionFile> files, HashSet<string> seen, string root, string relative, string kind)
        {
            string normalized = relative.Replace('/', '\\');
            if (!seen.Add(normalized))
            {
                return;
            }

            string full = Path.Combine(root, normalized);
            var item = new DayZMissionFile();
            item.RelativePath = normalized;
            item.FullPath = full;
            item.Kind = kind;
            item.Exists = File.Exists(full);
            item.Bytes = item.Exists ? new FileInfo(full).Length : 0;
            files.Add(item);
        }

        private static string KindOf(string relative)
        {
            string name = Path.GetFileName(relative) ?? string.Empty;
            if (name.EndsWith("spawnabletypes.xml", StringComparison.OrdinalIgnoreCase))
            {
                return "spawnable";
            }

            if (name.Equals("types.xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_types.xml", StringComparison.OrdinalIgnoreCase))
            {
                return "types";
            }

            if (name.Equals("events.xml", StringComparison.OrdinalIgnoreCase))
            {
                return "events";
            }

            if (name.Equals("cfggameplay.json", StringComparison.OrdinalIgnoreCase))
            {
                return "gameplay";
            }

            if (name.Equals("cfgspawnabletypes.xml", StringComparison.OrdinalIgnoreCase) || name.Equals("cfgrandompresets.xml", StringComparison.OrdinalIgnoreCase))
            {
                return "spawnable";
            }

            return "economy";
        }

        private static List<DayZMissionFile> ExtraEconomyFiles(string root)
        {
            var extras = new List<DayZMissionFile>();
            string core = Path.Combine(root, "cfgeconomycore.xml");
            if (!File.Exists(core))
            {
                return extras;
            }

            try
            {
                XDocument document = XDocument.Load(core);
                foreach (XElement ce in document.Descendants("ce"))
                {
                    XAttribute folder = ce.Attribute("folder");
                    if (folder == null || string.IsNullOrWhiteSpace(folder.Value))
                    {
                        continue;
                    }

                    foreach (XElement file in ce.Elements("file"))
                    {
                        XAttribute name = file.Attribute("name");
                        if (name == null || string.IsNullOrWhiteSpace(name.Value))
                        {
                            continue;
                        }

                        string folderName = folder.Value.Trim();
                        string fileName = name.Value.Trim();
                        if (folderName.IndexOf("..", StringComparison.Ordinal) >= 0 || fileName.IndexOf("..", StringComparison.Ordinal) >= 0)
                        {
                            continue;
                        }

                        var item = new DayZMissionFile();
                        item.RelativePath = Path.Combine(folderName, fileName);
                        string kind = KindOf(item.RelativePath);
                        XAttribute type = file.Attribute("type");
                        if (kind == "economy" && type != null && !string.IsNullOrWhiteSpace(type.Value))
                        {
                            kind = type.Value;
                        }

                        item.Kind = kind;
                        extras.Add(item);
                    }
                }
            }
            catch (Exception)
            {
            }

            return extras;
        }
    }
}
