using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZClassic
{
    public static class EpochMissionCopy
    {
        public static string Prepare(string serverId)
        {
            ClassicMissionFiles.EnsureUnpacked(serverId, true);
            string mission = ClassicMissionFiles.MissionRoot(serverId, true);
            if (!Directory.Exists(mission))
            {
                return "The Epoch mission folder is missing.";
            }

            string pbo = FindCodePbo(serverId);
            if (pbo == null)
            {
                return "dayz_code.pbo was not found, so the trader and loot configs cannot be copied.";
            }

            string dest = Path.Combine(mission, "dgo_override");
            Directory.CreateDirectory(dest);
            ExtractTree(serverId, pbo, dest, "Configs\\CfgLoot");
            ExtractTree(serverId, pbo, dest, "Configs\\CfgServerTrader");
            ExtractTree(serverId, pbo, dest, "Configs\\CfgServerTraderZSC");

            string traderScript = FindTraderScript(mission, pbo);
            if (traderScript != null)
            {
                byte[] data = ClassicPbo.ReadFile(pbo, traderScript);
                if (data != null)
                {
                    string traderDest = Path.Combine(dest, "server_traders", Path.GetFileName(traderScript));
                    Directory.CreateDirectory(Path.GetDirectoryName(traderDest));
                    ClassicMissionFiles.BackupExisting(serverId, true, traderDest);
                    File.WriteAllBytes(traderDest, data);
                }
            }

            if (!Ready(serverId))
            {
                return "The trader and loot configs were not copied completely, so description.ext was left unchanged.";
            }

            string extError = RetargetDescription(serverId, mission);
            if (extError != null)
            {
                return extError;
            }

            string initError = RetargetInit(serverId, mission, traderScript);
            if (initError != null)
            {
                return initError;
            }

            return null;
        }

        public static bool Ready(string serverId)
        {
            try
            {
                string mission = ClassicMissionFiles.MissionRoot(serverId, true);
                string loot = Path.Combine(mission, "dgo_override", "CfgLoot", "CfgLoot.hpp");
                string trader = Path.Combine(mission, "dgo_override", "CfgServerTrader", "cfgServerTrader.hpp");
                string zsc = Path.Combine(mission, "dgo_override", "CfgServerTraderZSC", "cfgServerTrader.hpp");
                return ClassicMissionFiles.IncludesReady(loot)
                    && ClassicMissionFiles.IncludesReady(trader)
                    && ClassicMissionFiles.IncludesReady(zsc);
            }
            catch (Exception)
            {
                return false;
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
                    ClassicMissionFiles.BackupExisting(serverId, true, target);
                    File.WriteAllBytes(target, data);
                }
            }
        }

        private static string FindCodePbo(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            string[] candidates = new string[]
            {
                Path.Combine(root, "@DayZ_Epoch", "addons", "dayz_code.pbo"),
                Path.Combine(root, "@DayZ_Epoch", "Addons", "dayz_code.pbo"),
                Path.Combine(root, "@DayZ_Epoch_Server", "addons", "dayz_code.pbo")
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    return path;
                }
            }

            try
            {
                foreach (string file in Directory.GetFiles(root, "dayz_code.pbo", SearchOption.AllDirectories))
                {
                    return file;
                }
            }
            catch (Exception)
            {
            }

            return null;
        }

        private static string FindTraderScript(string mission, string pbo)
        {
            string init = Path.Combine(mission, "init.sqf");
            if (File.Exists(init))
            {
                Match match = Regex.Match(File.ReadAllText(init), @"server_traders\\([^""]+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    return "system\\mission\\server_traders\\" + match.Groups[1].Value;
                }
            }

            foreach (string name in ClassicPbo.List(pbo))
            {
                if (name.IndexOf("server_traders\\chernarus11.sqf", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return name;
                }
            }

            return null;
        }

        private static string RetargetDescription(string serverId, string mission)
        {
            string path = Path.Combine(mission, "description.ext");
            if (!File.Exists(path))
            {
                return "description.ext is missing.";
            }

            string text = File.ReadAllText(path);
            string updated = text;
            updated = ReplaceInclude(updated, "CfgLoot\\CfgLoot.hpp", "dgo_override\\CfgLoot\\CfgLoot.hpp");
            updated = ReplaceInclude(updated, "CfgServerTrader\\CfgServerTrader.hpp", "dgo_override\\CfgServerTrader\\cfgServerTrader.hpp");
            updated = ReplaceInclude(updated, "CfgServerTraderZSC\\CfgServerTrader.hpp", "dgo_override\\CfgServerTraderZSC\\cfgServerTrader.hpp");
            if (!string.Equals(text, updated, StringComparison.Ordinal))
            {
                ClassicMissionFiles.Save(serverId, true, "description.ext", updated);
            }

            return null;
        }

        private static string RetargetInit(string serverId, string mission, string traderScript)
        {
            string path = Path.Combine(mission, "init.sqf");
            if (!File.Exists(path) || traderScript == null)
            {
                return null;
            }

            string text = File.ReadAllText(path);
            string file = Path.GetFileName(traderScript);
            string updated = Regex.Replace(
                text,
                @"\\z\\addons\\dayz_code\\system\\mission\\server_traders\\[^""]+",
                "dgo_override\\server_traders\\" + file,
                RegexOptions.IgnoreCase);
            if (!string.Equals(text, updated, StringComparison.Ordinal))
            {
                ClassicMissionFiles.Save(serverId, true, "init.sqf", updated);
            }

            return null;
        }

        private static string ReplaceInclude(string text, string oldTail, string localPath)
        {
            return Regex.Replace(
                text,
                @"#include\s+""[^""]*" + Regex.Escape(oldTail) + @"""",
                "#include \"" + localPath + "\"",
                RegexOptions.IgnoreCase);
        }

    }
}
