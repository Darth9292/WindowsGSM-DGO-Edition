using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.DayZClassic
{
    public sealed class ClassicMissionFile
    {
        public string RelativePath { get; set; }
        public string FullPath { get; set; }
        public string Kind { get; set; }
        public bool Exists { get; set; }
        public long Bytes { get; set; }
    }

    public static class ClassicMissionFiles
    {
        private static readonly HashSet<string> BackedUp = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string GameName(string serverId, bool epoch)
        {
            return epoch ? DAYZEPOCH.FullName : DAYZMOD.FullName;
        }

        public static string MissionName(string serverId, bool epoch)
        {
            string game = GameName(serverId, epoch);
            string config = ClassicServer.ConfigPath(serverId, game);
            string mission = ClassicServer.ReadValue(config, "template");
            if (string.IsNullOrWhiteSpace(mission))
            {
                var server = new ServerConfig(serverId);
                mission = server.ServerMap;
            }

            if (string.IsNullOrWhiteSpace(mission))
            {
                mission = epoch ? "DayZ_Epoch_11.Chernarus" : "dayz.chernarus";
            }

            return mission.Trim();
        }

        public static string MissionsDir(string serverId)
        {
            return Path.Combine(ServerPath.GetServersServerFiles(serverId), "MPMissions");
        }

        public static string MissionRoot(string serverId, bool epoch)
        {
            EnsureUnpacked(serverId, epoch);
            return Path.Combine(MissionsDir(serverId), MissionName(serverId, epoch));
        }

        public static string EnsureUnpacked(string serverId, bool epoch)
        {
            string name = MissionName(serverId, epoch);
            string folder = Path.Combine(MissionsDir(serverId), name);
            if (File.Exists(Path.Combine(folder, "mission.sqm")) || File.Exists(Path.Combine(folder, "description.ext")))
            {
                return folder;
            }

            string pbo = folder + ".pbo";
            if (!File.Exists(pbo))
            {
                return folder;
            }

            Directory.CreateDirectory(folder);
            ClassicPbo.ExtractAll(pbo, folder);
            return folder;
        }

        public static List<ClassicMissionFile> List(string serverId, bool epoch)
        {
            var files = new List<ClassicMissionFile>();
            string root = MissionRoot(serverId, epoch);
            if (!Directory.Exists(root))
            {
                return files;
            }

            foreach (string file in Directory.GetFiles(root, "*.*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length).TrimStart('\\');
                string ext = Path.GetExtension(file);
                if (!IsEditable(ext))
                {
                    continue;
                }

                Add(files, root, relative, KindOf(relative));
            }

            files.Sort(Compare);
            return files;
        }

        public static string Read(string serverId, bool epoch, string relativePath)
        {
            string path = Resolve(serverId, epoch, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("That mission file is not on disk.", path);
            }

            return File.ReadAllText(path);
        }

        public static string Save(string serverId, bool epoch, string relativePath, string text)
        {
            string error = Validate(relativePath, text);
            if (error != null)
            {
                return error;
            }

            string path = Resolve(serverId, epoch, relativePath);
            BackupOnce(serverId, epoch, relativePath, path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text ?? string.Empty, new UTF8Encoding(false));
            return null;
        }

        private static string Validate(string relativePath, string text)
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

        public static string Resolve(string serverId, bool epoch, string relativePath)
        {
            string root = Path.GetFullPath(MissionRoot(serverId, epoch));
            string relative = (relativePath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("That path is outside this mission.");
            }

            string full = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = root.TrimEnd('\\') + "\\";
            if (!full.Equals(root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("That path is outside this mission.");
            }

            return full;
        }

        private static void BackupOnce(string serverId, bool epoch, string relativePath, string path)
        {
            string mission = MissionName(serverId, epoch);
            string key = serverId + "|classic|" + mission + "|" + relativePath;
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

        private static void Add(List<ClassicMissionFile> files, string root, string relative, string kind)
        {
            string full = Path.Combine(root, relative);
            var item = new ClassicMissionFile();
            item.RelativePath = relative;
            item.FullPath = full;
            item.Kind = kind;
            item.Exists = File.Exists(full);
            item.Bytes = item.Exists ? new FileInfo(full).Length : 0;
            files.Add(item);
        }

        private static bool IsEditable(string ext)
        {
            return ext.Equals(".sqf", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".hpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ext", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".fsm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sqm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ini", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".c", StringComparison.OrdinalIgnoreCase);
        }

        private static string KindOf(string relative)
        {
            string name = relative.Replace('/', '\\');
            if (name.IndexOf("CfgServerTrader", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("server_traders", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "trader";
            }

            if (name.IndexOf("CfgLoot", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("loot", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("config.sqf", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "loot";
            }

            return "mission";
        }

        private static int Compare(ClassicMissionFile left, ClassicMissionFile right)
        {
            return string.Compare(left.RelativePath, right.RelativePath, StringComparison.OrdinalIgnoreCase);
        }
    }
}
