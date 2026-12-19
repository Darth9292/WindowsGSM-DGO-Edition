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

        private static readonly string[] BuildingScripts = new string[]
        {
            "compile\\player_spawnCheck.sqf",
            "compile\\building_spawnLoot.sqf",
            "compile\\building_spawnZombies.sqf",
            "compile\\zombie_generate.sqf"
        };

        private const string MissionLootConfig = "(if (isClass (missionConfigFile >> \"CfgLoot\")) then { missionConfigFile } else { configFile }) >> \"CfgLoot\"";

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
            if (serverPbo == null)
            {
                return "dayz_server.pbo was not found, so the loot scripts cannot be copied.";
            }

            if (codePbo == null)
            {
                return "dayz_code.pbo was not found, so the loot tables cannot be copied.";
            }

            if (serverPbo != null)
            {
                foreach (string script in SpawnScripts)
                {
                    CopyFromPack(serverId, serverPbo, FindPboName(serverPbo, script), Path.Combine(dest, Path.GetFileName(script)));
                }

                CopyFromPack(serverId, serverPbo, FindPboName(serverPbo, "system\\server_monitor.sqf"), Path.Combine(dest, "server_monitor.sqf"));
                CopyFromPack(serverId, serverPbo, FindPboName(serverPbo, "system\\scheduler\\sched_init.sqf"), Path.Combine(dest, "sched_init.sqf"));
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

                    string lootTarget;
                    if (!ClassicPbo.TrySafeDest(lootDest, relative, out lootTarget))
                    {
                        continue;
                    }

                    CopyFromPack(serverId, codePbo, name, lootTarget);
                }

                ExtractTree(serverId, codePbo, dest, "Configs\\CfgLoot");
                foreach (string script in BuildingScripts)
                {
                    CopyFromPack(serverId, codePbo, FindPboName(codePbo, script), Path.Combine(dest, "compile", Path.GetFileName(script)));
                }

                RetargetLootPaths(lootDest);
                RetargetLootConfig(dest);
            }

            if (!Ready(serverId))
            {
                return "The loot scripts and loot tables were not copied completely, so description.ext was left unchanged.";
            }

            string descriptionError = PatchDescription(serverId, mission);
            if (descriptionError != null)
            {
                return descriptionError;
            }

            PatchInit(serverId, mission);
            PatchMonitorPbo(serverId, serverPbo);
            return null;
        }

        public static bool Ready(string serverId)
        {
            try
            {
                string mission = ClassicMissionFiles.MissionRoot(serverId, false);
                return ClassicMissionFiles.IncludesReady(Path.Combine(mission, "dgo_loot", "CfgLoot", "CfgLoot.hpp"))
                    && File.Exists(Path.Combine(mission, "dgo_loot", "loot", "compile.sqf"));
            }
            catch (Exception)
            {
                return false;
            }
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

        private static void CopyFromPack(string serverId, string pbo, string name, string dest)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            byte[] data = ClassicPbo.ReadFile(pbo, name);
            if (data == null)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(dest));
            ClassicMissionFiles.BackupExisting(serverId, false, dest);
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
            string updated = text;
            string compiles = "call compile preprocessFileLineNumbers \"\\z\\addons\\dayz_code\\init\\compiles.sqf\";";
            string lootHook = compiles + Environment.NewLine
                + "if (fileExists \"dgo_loot\\loot\\compile.sqf\") then { call compile preprocessFileLineNumbers \"dgo_loot\\loot\\compile.sqf\"; };";
            if (updated.IndexOf("dgo_loot\\loot\\compile.sqf", StringComparison.OrdinalIgnoreCase) < 0)
            {
                updated = updated.Replace(compiles, lootHook);
            }

            if (updated.IndexOf("dgo_loot\\compile\\building_spawnLoot.sqf", StringComparison.OrdinalIgnoreCase) < 0)
            {
                updated = updated + Environment.NewLine
                    + "if (fileExists \"dgo_loot\\compile\\building_spawnLoot.sqf\") then {" + Environment.NewLine
                    + "	player_spawnCheck = compile preprocessFileLineNumbers \"dgo_loot\\compile\\player_spawnCheck.sqf\";" + Environment.NewLine
                    + "	building_spawnLoot = compile preprocessFileLineNumbers \"dgo_loot\\compile\\building_spawnLoot.sqf\";" + Environment.NewLine
                    + "	building_spawnZombies = compile preprocessFileLineNumbers \"dgo_loot\\compile\\building_spawnZombies.sqf\";" + Environment.NewLine
                    + "	zombie_generate = compile preprocessFileLineNumbers \"dgo_loot\\compile\\zombie_generate.sqf\";" + Environment.NewLine
                    + "};" + Environment.NewLine;
            }

            updated = updated.Replace(
                "execVM \"\\z\\addons\\dayz_server\\system\\server_monitor.sqf\";",
                "if (fileExists \"dgo_loot\\server_monitor.sqf\") then { execVM \"dgo_loot\\server_monitor.sqf\"; } else { execVM \"\\z\\addons\\dayz_server\\system\\server_monitor.sqf\"; };");
            if (!string.Equals(text, updated, StringComparison.Ordinal))
            {
                ClassicMissionFiles.Save(serverId, false, "init.sqf", updated);
            }
        }

        private static string PatchDescription(string serverId, string mission)
        {
            string path = Path.Combine(mission, "description.ext");
            if (!File.Exists(path))
            {
                return "description.ext is missing.";
            }

            string text = File.ReadAllText(path);
            if (text.IndexOf("dgo_loot\\CfgLoot\\CfgLoot.hpp", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return null;
            }

            string updated = text.TrimEnd() + Environment.NewLine + "#include \"dgo_loot\\CfgLoot\\CfgLoot.hpp\"" + Environment.NewLine;
            ClassicMissionFiles.Save(serverId, false, "description.ext", updated);
            return null;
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

        private static void RetargetLootConfig(string dest)
        {
            if (!Directory.Exists(dest))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(dest, "*.sqf", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                if (text.IndexOf(MissionLootConfig, StringComparison.Ordinal) >= 0)
                {
                    continue;
                }

                string updated = text.Replace("configFile >> \"CfgLoot\"", MissionLootConfig);
                updated = updated.Replace("configfile >> \"CfgLoot\"", MissionLootConfig);
                if (!string.Equals(text, updated, StringComparison.Ordinal))
                {
                    File.WriteAllText(file, updated, new UTF8Encoding(false));
                }
            }
        }

        private static void ExtractTree(string serverId, string pbo, string dest, string prefix)
        {
            string folder = Path.Combine(dest, Path.GetFileName(prefix));
            Directory.CreateDirectory(folder);
            foreach (string name in ClassicPbo.List(pbo))
            {
                string normalized = name.Replace('/', '\\');
                int at = normalized.IndexOf(prefix, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    continue;
                }

                string relative = normalized.Substring(at + prefix.Length).TrimStart('\\');
                if (relative.Length == 0)
                {
                    continue;
                }

                string target;
                if (!ClassicPbo.TrySafeDest(folder, relative, out target))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target));
                byte[] data = ClassicPbo.ReadFile(pbo, name);
                if (data != null)
                {
                    ClassicMissionFiles.BackupExisting(serverId, false, target);
                    File.WriteAllBytes(target, data);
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
