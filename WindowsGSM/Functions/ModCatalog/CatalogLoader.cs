using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.ModCatalog
{
    public static class CatalogLoader
    {
        public static string Apply(string serverId, string gameName)
        {
            CatalogGame game;
            if (!ModCatalog.TryGet(gameName, out game))
            {
                return null;
            }

            List<CatalogInstall> installed = CatalogStore.Load(serverId);
            List<CatalogInstall> enabled = CatalogStore.Enabled(serverId);
            if (enabled.Count == 0 && installed.Count == 0)
            {
                return null;
            }

            if (game.Kind == CatalogKind.VintageStory)
            {
                StageFiles(serverId, installed, "data/Mods.disabled/");
                Directory.CreateDirectory(ServerPath.GetServersServerFiles(serverId, "data", "Mods"));
                return enabled.Count.ToString() + " Vintage Story mod" + (enabled.Count == 1 ? string.Empty : "s") + " ready in data\\Mods.";
            }

            if (game.Kind == CatalogKind.Thunderstore)
            {
                StageFiles(serverId, installed, "BepInEx/plugins.disabled/");
                return enabled.Count.ToString() + " Thunderstore mod" + (enabled.Count == 1 ? string.Empty : "s") + " ready in BepInEx\\plugins.";
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                StageFiles(serverId, installed, "Mods.disabled/");
                return enabled.Count.ToString() + " 7 Days to Die mod" + (enabled.Count == 1 ? string.Empty : "s") + " ready in Mods.";
            }

            if (game.Kind == CatalogKind.Reforger)
            {
                WriteReforger(serverId, enabled);
                return enabled.Count.ToString() + " Reforger mod" + (enabled.Count == 1 ? string.Empty : "s") + " written to Configs\\server.json.";
            }

            if (string.Equals(game.NameId, "mordhau", StringComparison.OrdinalIgnoreCase))
            {
                WriteMordhau(serverId, enabled);
                return enabled.Count.ToString() + " Mordhau mod" + (enabled.Count == 1 ? string.Empty : "s") + " written to Game.ini.";
            }

            if (string.Equals(game.NameId, "eco", StringComparison.OrdinalIgnoreCase))
            {
                WriteEco(serverId, enabled);
                return enabled.Count.ToString() + " Eco mod" + (enabled.Count == 1 ? string.Empty : "s") + " written to ModKit.eco.";
            }

            if (string.Equals(game.NameId, "abiotic-factor", StringComparison.OrdinalIgnoreCase))
            {
                return enabled.Count.ToString() + " Abiotic Factor mod" + (enabled.Count == 1 ? string.Empty : "s") + " will load on this start.";
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                return enabled.Count.ToString() + " ARK mod" + (enabled.Count == 1 ? string.Empty : "s") + " will load on this start.";
            }

            return null;
        }

        public static string LaunchArgs(string serverId, string gameName, string existingParam)
        {
            CatalogGame game;
            if (!ModCatalog.TryGet(gameName, out game))
            {
                return string.Empty;
            }

            List<CatalogInstall> enabled = CatalogStore.Enabled(serverId);
            if (enabled.Count == 0)
            {
                return string.Empty;
            }

            string param = existingParam ?? string.Empty;
            var args = new StringBuilder();
            if (string.Equals(game.NameId, "abiotic-factor", StringComparison.OrdinalIgnoreCase))
            {
                args.Append(" -Mods=");
                args.Append(MergeFlagIds(param, "-Mods=", enabled, ";"));

                string token = ModApiKeys.Read(ModApiKeys.AbioticToken);
                if (!string.IsNullOrWhiteSpace(token) && param.IndexOf("-ModioToken=", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    args.Append(" -ModioToken=");
                    args.Append(token);
                }
            }
            else if (game.Kind == CatalogKind.CurseForge)
            {
                args.Append(" -mods=");
                args.Append(MergeFlagIds(param, "-mods=", enabled, ","));
            }

            return args.ToString();
        }

        public static string WithoutManagedLaunchFlags(string serverId, string gameName, string existingParam)
        {
            CatalogGame game;
            if (!ModCatalog.TryGet(gameName, out game) || CatalogStore.Enabled(serverId).Count == 0)
            {
                return existingParam ?? string.Empty;
            }

            string param = existingParam ?? string.Empty;
            if (string.Equals(game.NameId, "abiotic-factor", StringComparison.OrdinalIgnoreCase))
            {
                return RemoveFlag(param, "-Mods=");
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                return RemoveFlag(param, "-mods=");
            }

            return param;
        }

        public static void ClearEcoAccessTokens()
        {
            string servers = Path.Combine(MainWindow.WGSM_PATH, ServerPath.FolderName.Servers);
            if (!Directory.Exists(servers))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(servers))
            {
                string path = Path.Combine(dir, ServerPath.FolderName.Serverfiles, "Configs", "ModKit.eco");
                if (!File.Exists(path))
                {
                    continue;
                }

                try
                {
                    JObject config = JObject.Parse(File.ReadAllText(path));
                    if (config["ModIoAccessToken"] == null)
                    {
                        continue;
                    }

                    config.Remove("ModIoAccessToken");
                    File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
                }
                catch
                {
                }
            }
        }

        private static void WriteReforger(string serverId, List<CatalogInstall> enabled)
        {
            string path = ServerPath.GetServersServerFiles(serverId, "Configs", "server.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JObject config;
            if (File.Exists(path))
            {
                try
                {
                    config = JObject.Parse(File.ReadAllText(path));
                }
                catch (Exception)
                {
                    throw new InvalidOperationException("Configs\\server.json could not be read. The file was left unchanged.");
                }
            }
            else
            {
                config = new JObject();
            }

            JObject game = config["game"] as JObject ?? new JObject();
            JArray current = game["mods"] as JArray ?? new JArray();
            var managed = ManagedIds(serverId);
            var kept = new JArray();
            foreach (JToken token in current)
            {
                string id = token.Type == JTokenType.String ? token.ToString() : (string)token["modId"];
                if (string.IsNullOrWhiteSpace(id) || managed.Contains(id.ToUpperInvariant()))
                {
                    continue;
                }

                kept.Add(token);
            }

            foreach (CatalogInstall row in enabled)
            {
                kept.Add(new JObject
                {
                    ["modId"] = row.Id,
                    ["name"] = row.Name ?? row.Id
                });
            }

            game["mods"] = kept;
            config["game"] = game;
            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        private static void WriteMordhau(string serverId, List<CatalogInstall> enabled)
        {
            string path = ServerPath.GetServersServerFiles(serverId, @"Mordhau\Saved\Config\WindowsServer\Game.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string text = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            var managed = ManagedIds(serverId);
            var lines = new List<string>();
            bool inSession = false;
            bool wroteSection = false;
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw;
                string trimmed = line.Trim();
                if (trimmed.StartsWith("[", StringComparison.Ordinal) && trimmed.EndsWith("]", StringComparison.Ordinal))
                {
                    if (inSession)
                    {
                        AppendMordhauMods(lines, enabled);
                    }

                    inSession = string.Equals(trimmed, "[/Script/Mordhau.MordhauGameSession]", StringComparison.OrdinalIgnoreCase);
                    if (inSession)
                    {
                        wroteSection = true;
                    }

                    lines.Add(line);
                    continue;
                }

                if (inSession && trimmed.StartsWith("Mods=", StringComparison.OrdinalIgnoreCase))
                {
                    string id = trimmed.Substring(5).Trim();
                    if (managed.Contains(id))
                    {
                        continue;
                    }
                }

                lines.Add(line);
            }

            if (inSession)
            {
                AppendMordhauMods(lines, enabled);
            }

            if (!wroteSection)
            {
                if (lines.Count > 0 && lines[lines.Count - 1].Length > 0)
                {
                    lines.Add(string.Empty);
                }

                lines.Add("[/Script/Mordhau.MordhauGameSession]");
                AppendMordhauMods(lines, enabled);
            }

            File.WriteAllText(path, string.Join(Environment.NewLine, lines.ToArray()) + Environment.NewLine, new UTF8Encoding(false));
        }

        private static void AppendMordhauMods(List<string> lines, List<CatalogInstall> enabled)
        {
            foreach (CatalogInstall row in enabled)
            {
                lines.Add("Mods=" + row.Id);
            }
        }

        private static void WriteEco(string serverId, List<CatalogInstall> enabled)
        {
            string path = ServerPath.GetServersServerFiles(serverId, "Configs", "ModKit.eco");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JObject config = ReadEco(path);
            var managed = ManagedIds(serverId);
            var kept = new JArray();
            JArray current = config["SubscribedMods"] as JArray;
            if (current != null)
            {
                foreach (JToken token in current)
                {
                    string id = token.ToString();
                    if (!managed.Contains(id))
                    {
                        kept.Add(token);
                    }
                }
            }

            foreach (CatalogInstall row in enabled)
            {
                int id;
                if (int.TryParse(row.Id, out id))
                {
                    kept.Add(id);
                }
            }

            config["SubscribedMods"] = kept;
            string accessToken = ModApiKeys.Read(ModApiKeys.EcoToken);
            if (!string.IsNullOrWhiteSpace(accessToken))
            {
                config["ModIoAccessToken"] = accessToken;
            }

            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        private static JObject ReadEco(string path)
        {
            if (File.Exists(path))
            {
                try
                {
                    return JObject.Parse(File.ReadAllText(path));
                }
                catch (Exception)
                {
                    throw new InvalidOperationException("Configs\\ModKit.eco could not be read. The file was left unchanged.");
                }
            }

            string template = path + ".template";
            if (File.Exists(template))
            {
                try
                {
                    return JObject.Parse(File.ReadAllText(template));
                }
                catch (Exception)
                {
                }
            }

            return new JObject
            {
                ["WhitelistEnabled"] = false,
                ["Whitelist"] = new JArray(),
                ["SubscribedMods"] = new JArray(),
                ["MaxNumberOfDownloadRequests"] = 10
            };
        }

        private static void StageFiles(string serverId, List<CatalogInstall> rows, string disabledPrefix)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            foreach (CatalogInstall row in rows)
            {
                if (row.Files == null)
                {
                    continue;
                }

                foreach (string relative in row.Files)
                {
                    if (string.IsNullOrWhiteSpace(relative) || relative.Contains(".."))
                    {
                        continue;
                    }

                    string live = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                    string parked = Path.GetFullPath(Path.Combine(root, (disabledPrefix + relative).Replace('/', Path.DirectorySeparatorChar)));
                    string fullRoot = Path.GetFullPath(root);
                    if (!live.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase) || !parked.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (row.Enabled)
                    {
                        MoveFile(parked, live);
                    }
                    else
                    {
                        MoveFile(live, parked);
                    }
                }
            }
        }

        private static void MoveFile(string from, string to)
        {
            if (!File.Exists(from))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(to));
            if (File.Exists(to))
            {
                File.Delete(to);
            }

            File.Move(from, to);
        }

        private static HashSet<string> ManagedIds(string serverId)
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CatalogInstall row in CatalogStore.Load(serverId))
            {
                if (!string.IsNullOrWhiteSpace(row.Id))
                {
                    ids.Add(row.Id);
                }
            }

            return ids;
        }

        private static string MergeFlagIds(string param, string flag, List<CatalogInstall> enabled, string separator)
        {
            var ids = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string existing = ReadFlag(param, flag);
            if (!string.IsNullOrWhiteSpace(existing))
            {
                foreach (string part in existing.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string id = part.Trim();
                    if (id.Length > 0 && seen.Add(id))
                    {
                        ids.Add(id);
                    }
                }
            }

            foreach (CatalogInstall row in enabled)
            {
                if (!string.IsNullOrWhiteSpace(row.Id) && seen.Add(row.Id))
                {
                    ids.Add(row.Id);
                }
            }

            return string.Join(separator, ids.ToArray());
        }

        private static string ReadFlag(string param, string flag)
        {
            int at = IndexOfFlag(param, flag);
            if (at < 0)
            {
                return string.Empty;
            }

            int start = at + flag.Length;
            int end = start;
            while (end < param.Length && !char.IsWhiteSpace(param[end]))
            {
                end++;
            }

            return param.Substring(start, end - start).Trim().Trim('"');
        }

        private static string RemoveFlag(string param, string flag)
        {
            if (string.IsNullOrWhiteSpace(param))
            {
                return string.Empty;
            }

            int at = IndexOfFlag(param, flag);
            if (at < 0)
            {
                return param.Trim();
            }

            int end = at + flag.Length;
            while (end < param.Length && !char.IsWhiteSpace(param[end]))
            {
                end++;
            }

            string left = param.Substring(0, at).TrimEnd();
            string right = param.Substring(end).TrimStart();
            if (left.Length == 0)
            {
                return right;
            }

            if (right.Length == 0)
            {
                return left;
            }

            return left + " " + right;
        }

        private static int IndexOfFlag(string param, string flag)
        {
            if (string.IsNullOrEmpty(param) || string.IsNullOrEmpty(flag))
            {
                return -1;
            }

            int at = 0;
            while (at < param.Length)
            {
                int found = param.IndexOf(flag, at, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    return -1;
                }

                if (found == 0 || char.IsWhiteSpace(param[found - 1]))
                {
                    return found;
                }

                at = found + flag.Length;
            }

            return -1;
        }
    }
}
