using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.DayZClassic
{
    public sealed class DayZModSettingRow
    {
        public string Name { get; set; }
        public string Value { get; set; }
    }

    public static class DayZModLootFiles
    {
        private static readonly string[] SpawnScripts = new string[]
        {
            "compile\\server_spawnCrashSites.sqf",
            "compile\\server_spawnCarePackages.sqf",
            "compile\\server_spawnInfectedCamps.sqf",
            "system\\scheduler\\sched_lootpiles.sqf"
        };

        public static string Prepare(string serverId)
        {
            ClassicMissionFiles.EnsureUnpacked(serverId, false);
            string mission = ClassicMissionFiles.MissionRoot(serverId, false);
            if (!Directory.Exists(mission))
            {
                return "The DayZ Mod mission folder is missing.";
            }

            string dest = Path.Combine(mission, "dgo_loot");
            Directory.CreateDirectory(dest);
            string serverPbo = FindPbo(serverId, "dayz_server.pbo");
            string codePbo = FindPbo(serverId, "dayz_code.pbo");
            if (serverPbo != null)
            {
                foreach (string script in SpawnScripts)
                {
                    CopyIfMissing(serverPbo, FindPboName(serverPbo, script), Path.Combine(dest, Path.GetFileName(script)));
                }

                CopyIfMissing(serverPbo, FindPboName(serverPbo, "system\\server_monitor.sqf"), Path.Combine(dest, "server_monitor.sqf"));
                CopyIfMissing(serverPbo, FindPboName(serverPbo, "system\\scheduler\\sched_init.sqf"), Path.Combine(dest, "sched_init.sqf"));
                PatchMonitor(Path.Combine(dest, "server_monitor.sqf"));
                PatchScheduler(Path.Combine(dest, "sched_init.sqf"));
            }

            if (codePbo != null)
            {
                string lootDest = Path.Combine(dest, "loot");
                Directory.CreateDirectory(lootDest);
                foreach (string name in ClassicPbo.List(codePbo))
                {
                    string normalized = name.Replace('/', '\\');
                    string relative = null;
                    if (normalized.StartsWith("loot\\", StringComparison.OrdinalIgnoreCase))
                    {
                        relative = normalized.Substring(5);
                    }
                    else
                    {
                        int at = normalized.IndexOf("\\loot\\", StringComparison.OrdinalIgnoreCase);
                        if (at >= 0)
                        {
                            relative = normalized.Substring(at + 6);
                        }
                    }

                    if (string.IsNullOrEmpty(relative))
                    {
                        continue;
                    }

                    CopyIfMissing(codePbo, name, Path.Combine(lootDest, relative));
                }

                RetargetLootPaths(lootDest);
            }

            PatchInit(serverId, mission);
            PatchMonitorPbo(serverId, serverPbo);
            return null;
        }

        public static List<DayZModSettingRow> LoadSettings(string serverId)
        {
            var rows = new List<DayZModSettingRow>();
            string path = ClassicMissionFiles.Resolve(serverId, false, "config.sqf");
            if (!File.Exists(path))
            {
                path = ClassicMissionFiles.Resolve(serverId, false, "config_dist.sqf");
            }

            if (!File.Exists(path))
            {
                return rows;
            }

            foreach (string line in File.ReadAllLines(path))
            {
                Match match = Regex.Match(line, @"^\s*([A-Za-z0-9_]+)\s*=\s*(.+?);");
                if (!match.Success)
                {
                    continue;
                }

                var row = new DayZModSettingRow();
                row.Name = match.Groups[1].Value;
                row.Value = match.Groups[2].Value.Trim();
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveSettings(string serverId, List<DayZModSettingRow> rows)
        {
            string relative = File.Exists(ClassicMissionFiles.Resolve(serverId, false, "config.sqf")) ? "config.sqf" : "config_dist.sqf";
            string path = ClassicMissionFiles.Resolve(serverId, false, relative);
            if (!File.Exists(path))
            {
                return "config.sqf is missing.";
            }

            string text = File.ReadAllText(path);
            foreach (DayZModSettingRow row in rows)
            {
                string pattern = @"(" + Regex.Escape(row.Name) + @"\s*=\s*)(.+?)(;)";
                text = Regex.Replace(text, pattern, "$1" + row.Value + "$3");
            }

            return ClassicMissionFiles.Save(serverId, false, relative, text);
        }

        private static string FindPboName(string pbo, string tail)
        {
            foreach (string name in ClassicPbo.List(pbo))
            {
                if (name.Replace('/', '\\').EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                {
                    return name;
                }
            }

            return tail;
        }

        private static void CopyIfMissing(string pbo, string name, string dest)
        {
            if (File.Exists(dest) || string.IsNullOrEmpty(name))
            {
                return;
            }

            byte[] data = ClassicPbo.ReadFile(pbo, name);
            if (data == null)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            File.WriteAllBytes(dest, data);
        }

        private static void PatchMonitor(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string text = File.ReadAllText(path);
            text = text.Replace("\\z\\addons\\dayz_server\\compile\\server_spawnInfectedCamps.sqf", "dgo_loot\\server_spawnInfectedCamps.sqf");
            text = text.Replace("\\z\\addons\\dayz_server\\compile\\server_spawnCarePackages.sqf", "dgo_loot\\server_spawnCarePackages.sqf");
            text = text.Replace("\\z\\addons\\dayz_server\\compile\\server_spawnCrashSites.sqf", "dgo_loot\\server_spawnCrashSites.sqf");
            text = text.Replace("\\z\\addons\\dayz_server\\system\\scheduler\\sched_init.sqf", "dgo_loot\\sched_init.sqf");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static void PatchScheduler(string path)
        {
            if (!File.Exists(path))
            {
                return;
            }

            string text = File.ReadAllText(path);
            text = text.Replace("(_base+\"sched_lootpiles.sqf\")", "\"dgo_loot\\sched_lootpiles.sqf\"");
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        private static void PatchInit(string serverId, string mission)
        {
            string path = Path.Combine(mission, "init.sqf");
            if (!File.Exists(path))
            {
                return;
            }

            string text = File.ReadAllText(path);
            if (text.IndexOf("dgo_loot", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }

            string lootHook = "call compile preprocessFileLineNumbers \"\\z\\addons\\dayz_code\\init\\compiles.sqf\";" + Environment.NewLine
                + "if (fileExists \"dgo_loot\\loot\\compile.sqf\") then { call compile preprocessFileLineNumbers \"dgo_loot\\loot\\compile.sqf\"; };";
            string updated = text.Replace("call compile preprocessFileLineNumbers \"\\z\\addons\\dayz_code\\init\\compiles.sqf\";", lootHook);
            updated = updated.Replace(
                "execVM \"\\z\\addons\\dayz_server\\system\\server_monitor.sqf\";",
                "if (fileExists \"dgo_loot\\server_monitor.sqf\") then { execVM \"dgo_loot\\server_monitor.sqf\"; } else { execVM \"\\z\\addons\\dayz_server\\system\\server_monitor.sqf\"; };");
            ClassicMissionFiles.Save(serverId, false, "init.sqf", updated);
        }

        private static void PatchMonitorPbo(string serverId, string serverPbo)
        {
            // The packed hive addon still starts its own monitor. The mission copy runs only when init.sqf finds it.
            // Leaving dayz_server.pbo unchanged keeps the packed addon as WindowsGSM installed it.
        }

        private static void RetargetLootPaths(string lootDest)
        {
            if (!Directory.Exists(lootDest))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(lootDest, "*.*", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                string updated = text.Replace("\\z\\addons\\dayz_code\\loot\\", "dgo_loot\\loot\\");
                if (!string.Equals(text, updated, StringComparison.Ordinal))
                {
                    File.WriteAllText(file, updated, new UTF8Encoding(false));
                }
            }
        }

        private static string FindPbo(string serverId, string fileName)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            string[] preferred = fileName == "dayz_server.pbo"
                ? new string[] { Path.Combine(root, "@hive", "addons", "dayz_server.pbo"), Path.Combine(root, "@Hive", "addons", "dayz_server.pbo") }
                : new string[] { Path.Combine(root, "@DayZ", "Addons", "dayz_code.pbo"), Path.Combine(root, "@DayZ", "addons", "dayz_code.pbo") };
            foreach (string path in preferred)
            {
                if (File.Exists(path))
                {
                    return path;
                }
            }

            try
            {
                foreach (string file in Directory.GetFiles(root, fileName, SearchOption.AllDirectories))
                {
                    return file;
                }
            }
            catch (Exception)
            {
            }

            string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-190", "SQF", fileName == "dayz_server.pbo" ? "dayz_server" : "dayz_code");
            if (Directory.Exists(cache) && fileName == "dayz_server.pbo")
            {
                return null;
            }

            return null;
        }
    }
}
