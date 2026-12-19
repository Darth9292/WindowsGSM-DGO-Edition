using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.Workshop
{
    /// <summary>
    /// Puts enabled workshop items where each dedicated server looks for them.
    /// DayZ and Arma 3 already load from the launch line. Zomboid and Bellwright
    /// already write their own start files. This covers the other catalog games.
    /// </summary>
    public static class WorkshopLoader
    {
        private const string Marker = ".wgsm-workshop";

        public static string Apply(string serverId, string gameName)
        {
            WorkshopGame game;
            if (string.IsNullOrWhiteSpace(serverId) || !WorkshopCatalog.TryGet(gameName, out game))
            {
                return null;
            }

            if (game.UsesDayZLayout
                || gameName == GameServer.NUCLEAROPTION.FullName
                || gameName == GameServer.RUST.FullName)
            {
                return null;
            }

            try
            {
                List<InstalledWorkshopMod> mods = new WorkshopModStore().Load(serverId, game);
                if (mods == null || mods.Count == 0)
                {
                    return null;
                }

                string root = ServerPath.GetServersServerFiles(serverId);
                if (gameName == GameServer.ARKSE.FullName)
                {
                    return ApplyArk(serverId, root, mods);
                }

                if (gameName == GameServer.UNT.FullName)
                {
                    return ApplyUnturned(root, mods);
                }

                if (gameName == GameServer.CE.FullName)
                {
                    return ApplyConan(root, mods);
                }

                if (gameName == GameServer.SE.FullName)
                {
                    return ApplySpaceEngineers(root, mods);
                }

                if (gameName == GameServer.SQ.FullName)
                {
                    return ApplyFolderMods(root, Path.Combine("SquadGame", "Plugins", "Mods"), mods, "Squad");
                }

                if (gameName == GameServer.PS.FullName)
                {
                    return ApplyFolderMods(root, Path.Combine("PostScriptum", "Plugins", "Mods"), mods, "Squad 44");
                }

                if (gameName == GameServer.GMOD.FullName)
                {
                    return ApplyGmod(root, mods);
                }

                if (gameName == GameServer.CS2.FullName)
                {
                    return ApplyCs2(mods);
                }

                if (gameName == GameServer.KF2.FullName)
                {
                    return ApplySubscribed(root, mods, new[]
                    {
                        Path.Combine("KFGame", "Config", "PCServer-KFEngine.ini"),
                        Path.Combine("KFGame", "Config", "KFEngine.ini")
                    }, "OnlineSubsystemSteamworks.KFWorkshopSteamworks", "OnlineSubsystemSteamworks.SteamWorkshopDownload");
                }

                if (gameName == GameServer.RS2.FullName)
                {
                    return ApplySubscribed(root, mods, new[]
                    {
                        Path.Combine("ROGame", "Config", "ROEngine.ini"),
                        Path.Combine("ROGame", "Config", "PCServer-ROEngine.ini")
                    }, "OnlineSubsystemSteamworks.TWWorkshopSteamworks", "OnlineSubsystemSteamworks.TWWorkshopSteamworks");
                }

                if (gameName == GameServer.BT.FullName)
                {
                    return ApplyBarotrauma(root, mods);
                }

                if (gameName == GameServer.SW.FullName)
                {
                    return ApplyStormworks(root, mods);
                }

                if (gameName == GameServer.AVORION.FullName)
                {
                    return ApplyAvorion(serverId, root, mods);
                }

                if (gameName == GameServer.EGS.FullName)
                {
                    return ApplyEmpyrion(root, mods);
                }

                if (gameName == GameServer.PALWORLD.FullName)
                {
                    return ApplyPalworld(root, mods);
                }

                if (gameName == GameServer.PROJECTZOMBOID.FullName)
                {
                    return ApplyZomboid(serverId, root, game, mods);
                }

                string sourceGame = SourceGameFolder(gameName);
                if (!string.IsNullOrEmpty(sourceGame))
                {
                    return ApplySource(root, sourceGame, mods);
                }

                return null;
            }
            catch (Exception ex)
            {
                return "Workshop mods could not be lined up before start. " + ex.Message;
            }
        }

        public static string LaunchArgs(string serverId, string gameName)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(gameName, out game))
            {
                return string.Empty;
            }

            List<InstalledWorkshopMod> active = Active(new WorkshopModStore().Load(serverId, game));
            if (gameName == GameServer.ARKSE.FullName)
            {
                string root = ServerPath.GetServersServerFiles(serverId);
                foreach (InstalledWorkshopMod mod in active)
                {
                    if (!ArkWorkshop.Ready(root, mod.WorkshopId))
                    {
                        return "-automanagedmods";
                    }
                }

                return string.Empty;
            }

            if (gameName == GameServer.CS2.FullName && active.Count > 0)
            {
                return "+host_workshop_map " + active[0].WorkshopId;
            }

            if (gameName == GameServer.PALWORLD.FullName && active.Count > 0)
            {
                string workshop = Path.Combine(ServerPath.GetServersServerFiles(serverId), "Mods", "Workshop");
                return "-workshopdir=\"" + workshop + "\"";
            }

            return string.Empty;
        }

        public static string StripEmptyGmodCollection(string param)
        {
            if (string.IsNullOrWhiteSpace(param))
            {
                return param ?? string.Empty;
            }

            return Regex.Replace(param, @"\+host_workshop_collection(?!\s+\d)", string.Empty, RegexOptions.IgnoreCase).Trim();
        }

        private static string ApplyArk(string serverId, string root, List<InstalledWorkshopMod> mods)
        {
            var ids = new List<string>();
            var problems = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                if (!mod.Active)
                {
                    ArkWorkshop.Remove(root, mod.WorkshopId);
                    continue;
                }

                string source = ModFolder(root, mod);
                string error;
                if (!ArkWorkshop.Stage(root, mod.WorkshopId, source, out error))
                {
                    problems.Add(error);
                }

                ids.Add(mod.WorkshopId);
            }

            WriteIniValue(FindArkSettings(root), "ServerSettings", "ActiveMods", string.Join(",", ids.ToArray()));
            string note = ids.Count == 0
                ? "No ARK workshop mods are enabled."
                : "ARK workshop mods on the next start: " + string.Join(", ", ids.ToArray()) + ".";
            if (problems.Count > 0)
            {
                note += " " + string.Join(" ", problems.ToArray()) + " The server will try to download those mods itself.";
            }

            return note;
        }

        private static string ApplyUnturned(string root, List<InstalledWorkshopMod> mods)
        {
            string dir = Path.Combine(root, "Servers", "Default");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "WorkshopDownloadConfig.json");
            JObject json;
            if (File.Exists(path))
            {
                try
                {
                    json = JObject.Parse(File.ReadAllText(path));
                }
                catch (JsonException)
                {
                    json = new JObject();
                }
            }
            else
            {
                json = new JObject();
            }

            var ids = new JArray();
            foreach (InstalledWorkshopMod mod in Active(mods))
            {
                ids.Add(long.Parse(mod.WorkshopId));
            }

            json["File_IDs"] = ids;
            if (json["Ignore_Children_File_IDs"] == null)
            {
                json["Ignore_Children_File_IDs"] = new JArray();
            }

            File.WriteAllText(path, json.ToString(Formatting.Indented));
            return ids.Count == 0
                ? "Unturned workshop list is empty."
                : "Unturned will download " + ids.Count + " workshop item(s) on start.";
        }

        private static string ApplyConan(string root, List<InstalledWorkshopMod> mods)
        {
            string modsDir = Path.Combine(root, "ConanSandbox", "Mods");
            Directory.CreateDirectory(modsDir);
            var lines = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string staged = Path.Combine(modsDir, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(staged);
                    continue;
                }

                string source = ModFolder(root, mod);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                RemoveMarked(staged);
                Directory.CreateDirectory(staged);
                foreach (string pak in Directory.GetFiles(source, "*.pak", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileName(pak);
                    File.Copy(pak, Path.Combine(staged, name), true);
                    lines.Add("*" + mod.WorkshopId + "/" + name);
                }

                File.WriteAllText(Path.Combine(staged, Marker), mod.WorkshopId);
            }

            File.WriteAllLines(Path.Combine(modsDir, "modlist.txt"), lines.ToArray());
            return lines.Count == 0
                ? "No Conan workshop paks are enabled."
                : "Conan will load " + lines.Count + " workshop pak(s).";
        }

        private static string ApplySpaceEngineers(string root, List<InstalledWorkshopMod> mods)
        {
            string config = FindFile(root, "Sandbox_config.sbc");
            if (config == null)
            {
                return "Space Engineers has not written Sandbox_config.sbc yet. Start the server once, then start it again so the workshop list can be written.";
            }

            var items = new StringBuilder();
            items.AppendLine("<Mods>");
            int count = 0;
            foreach (InstalledWorkshopMod mod in Active(mods))
            {
                string title = Xml(string.IsNullOrWhiteSpace(mod.Title) ? mod.WorkshopId : mod.Title);
                items.AppendLine("  <ModItem FriendlyName=\"" + title + "\">");
                items.AppendLine("    <Name>" + mod.WorkshopId + ".sbm</Name>");
                items.AppendLine("    <PublishedFileId>" + mod.WorkshopId + "</PublishedFileId>");
                items.AppendLine("    <PublishedServiceName>Steam</PublishedServiceName>");
                items.AppendLine("  </ModItem>");
                count++;
            }

            items.Append("</Mods>");
            string text = File.ReadAllText(config);
            if (Regex.IsMatch(text, @"<Mods\s*/>"))
            {
                text = Regex.Replace(text, @"<Mods\s*/>", items.ToString());
            }
            else if (Regex.IsMatch(text, @"<Mods>[\s\S]*?</Mods>"))
            {
                text = Regex.Replace(text, @"<Mods>[\s\S]*?</Mods>", items.ToString());
            }
            else
            {
                text = text.Replace("</MyObjectBuilder_WorldConfiguration>", items + Environment.NewLine + "</MyObjectBuilder_WorldConfiguration>");
            }

            File.WriteAllText(config, text);
            return count == 0
                ? "Space Engineers workshop list is empty."
                : "Space Engineers will load " + count + " workshop mod(s).";
        }

        private static string ApplyFolderMods(string root, string relative, List<InstalledWorkshopMod> mods, string label)
        {
            string destRoot = Path.Combine(root, relative);
            Directory.CreateDirectory(destRoot);
            int count = 0;
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string dest = Path.Combine(destRoot, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(dest);
                    continue;
                }

                string source = ModFolder(root, mod);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                StageCopy(source, dest, mod.WorkshopId);
                count++;
            }

            return count == 0
                ? "No " + label + " workshop mods are enabled."
                : label + " will load " + count + " workshop mod(s).";
        }

        private static string ApplyGmod(string root, List<InstalledWorkshopMod> mods)
        {
            string cfgDir = Path.Combine(root, "garrysmod", "cfg");
            Directory.CreateDirectory(cfgDir);
            var text = new StringBuilder();
            text.AppendLine("\"my_workshop_addons\"");
            text.AppendLine("{");
            int index = 1;
            var lua = new StringBuilder();
            string addons = Path.Combine(root, "garrysmod", "addons");
            Directory.CreateDirectory(addons);
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string staged = Path.Combine(addons, "wgsm_" + mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(staged);
                    continue;
                }

                text.AppendLine("\t\"" + index + "\"");
                text.AppendLine("\t{");
                text.AppendLine("\t\t\"wsid\"\t\"" + mod.WorkshopId + "\"");
                text.AppendLine("\t}");
                index++;
                lua.AppendLine("resource.AddWorkshop(\"" + mod.WorkshopId + "\")");
                string source = ModFolder(root, mod);
                if (Directory.Exists(source))
                {
                    StageCopy(source, staged, mod.WorkshopId);
                    foreach (string gma in Directory.GetFiles(source, "*.gma", SearchOption.AllDirectories))
                    {
                        File.Copy(gma, Path.Combine(addons, "wgsm_" + mod.WorkshopId + "_" + Path.GetFileName(gma)), true);
                    }
                }
            }

            text.AppendLine("}");
            File.WriteAllText(Path.Combine(cfgDir, "srcds_workshop_ids.txt"), text.ToString());
            string luaDir = Path.Combine(root, "garrysmod", "lua", "autorun", "server");
            Directory.CreateDirectory(luaDir);
            File.WriteAllText(Path.Combine(luaDir, "wgsm_workshop.lua"), lua.ToString());
            int count = index - 1;
            return count == 0
                ? "Garry's Mod workshop list is empty."
                : "Garry's Mod will mount " + count + " workshop addon(s).";
        }

        private static string ApplySource(string root, string gameFolder, List<InstalledWorkshopMod> mods)
        {
            string addons = Path.Combine(root, gameFolder, "addons", "workshop");
            string maps = Path.Combine(root, gameFolder, "maps");
            Directory.CreateDirectory(addons);
            Directory.CreateDirectory(maps);
            int files = 0;
            var mapNames = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string staged = Path.Combine(addons, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(staged);
                    RemoveMarkedMaps(maps, mod.WorkshopId);
                    continue;
                }

                string source = ModFolder(root, mod);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                StageCopy(source, staged, mod.WorkshopId);
                foreach (string file in Directory.GetFiles(source, "*.*", SearchOption.AllDirectories))
                {
                    string ext = Path.GetExtension(file);
                    if (ext.Equals(".vpk", StringComparison.OrdinalIgnoreCase))
                    {
                        string dest = Path.Combine(addons, mod.WorkshopId + "_" + Path.GetFileName(file));
                        File.Copy(file, dest, true);
                        File.WriteAllText(dest + Marker, mod.WorkshopId);
                        files++;
                    }
                    else if (ext.Equals(".bsp", StringComparison.OrdinalIgnoreCase))
                    {
                        string dest = Path.Combine(maps, Path.GetFileName(file));
                        File.Copy(file, dest, true);
                        File.WriteAllText(dest + Marker, mod.WorkshopId);
                        mapNames.Add(Path.GetFileNameWithoutExtension(file));
                        files++;
                    }
                }
            }

            string note = files == 0
                ? "No Source workshop files are enabled."
                : "Copied " + files + " workshop file(s) into the server.";
            if (mapNames.Count > 0)
            {
                note += " Map names: " + string.Join(", ", mapNames.ToArray()) + ".";
            }

            return note;
        }

        private static string ApplyCs2(List<InstalledWorkshopMod> mods)
        {
            List<InstalledWorkshopMod> active = Active(mods);
            if (active.Count == 0)
            {
                return "No Counter-Strike 2 workshop map is enabled.";
            }

            string note = "Counter-Strike 2 will host workshop map " + active[0].WorkshopId + ".";
            if (active.Count > 1)
            {
                note += " The other enabled items stay installed. The first enabled item is the one the server starts on.";
            }

            return note;
        }

        private static string ApplySubscribed(string root, List<InstalledWorkshopMod> mods, string[] candidates, string section, string downloadManager)
        {
            string path = null;
            foreach (string candidate in candidates)
            {
                string full = Path.Combine(root, candidate);
                if (File.Exists(full))
                {
                    path = full;
                    break;
                }
            }

            if (path == null)
            {
                path = Path.Combine(root, candidates[0]);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
            }

            var ids = new List<string>();
            foreach (InstalledWorkshopMod mod in Active(mods))
            {
                ids.Add(mod.WorkshopId);
            }

            WriteSubscribed(path, section, ids, downloadManager);
            return ids.Count == 0
                ? "Workshop subscription list is empty."
                : "The server will download " + ids.Count + " workshop item(s) on start.";
        }

        private static string ApplyBarotrauma(string root, List<InstalledWorkshopMod> mods)
        {
            string local = Path.Combine(root, "LocalMods");
            Directory.CreateDirectory(local);
            var packages = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string dest = Path.Combine(local, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(dest);
                    continue;
                }

                string source = ModFolder(root, mod);
                string content = FindFileList(source);
                if (content == null)
                {
                    continue;
                }

                StageCopy(content, dest, mod.WorkshopId);
                packages.Add("LocalMods/" + mod.WorkshopId + "/filelist.xml");
            }

            string config = Path.Combine(root, "config_player.xml");
            if (!File.Exists(config))
            {
                return packages.Count == 0
                    ? "No Barotrauma workshop mods are enabled."
                    : "Barotrauma mods are copied. Start the server once so it writes config_player.xml, then start it again.";
            }

            WriteBarotraumaPackages(config, packages);
            return packages.Count == 0
                ? "Barotrauma workshop list is empty."
                : "Barotrauma will load " + packages.Count + " workshop mod(s).";
        }

        private static string ApplyStormworks(string root, List<InstalledWorkshopMod> mods)
        {
            string modsDir = Path.Combine(root, "wgsm-workshop", "mods");
            string missionsDir = Path.Combine(root, "wgsm-workshop", "missions");
            Directory.CreateDirectory(modsDir);
            Directory.CreateDirectory(missionsDir);
            var modPaths = new List<string>();
            var missionPaths = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string modDest = Path.Combine(modsDir, mod.WorkshopId);
                string missionDest = Path.Combine(missionsDir, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(modDest);
                    RemoveMarked(missionDest);
                    continue;
                }

                string source = ModFolder(root, mod);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                bool mission = Directory.GetFiles(source, "*.xml", SearchOption.AllDirectories).Length > 0
                    && Directory.GetFiles(source, "playlist*", SearchOption.AllDirectories).Length > 0;
                if (!mission)
                {
                    foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                    {
                        if (Path.GetFileName(file).IndexOf("playlist", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            mission = true;
                            break;
                        }
                    }
                }

                if (mission)
                {
                    StageCopy(source, missionDest, mod.WorkshopId);
                    missionPaths.Add("wgsm-workshop/missions/" + mod.WorkshopId);
                }
                else
                {
                    StageCopy(source, modDest, mod.WorkshopId);
                    modPaths.Add("wgsm-workshop/mods/" + mod.WorkshopId);
                }
            }

            string config = Path.Combine(root, "AppData", "Roaming", "Stormworks", "server_config.xml");
            if (!File.Exists(config))
            {
                config = FindFile(root, "server_config.xml");
            }

            if (config == null)
            {
                return "Stormworks has not written server_config.xml yet. Start the server once, then start it again.";
            }

            WriteStormworksPaths(config, "mods", modPaths);
            if (missionPaths.Count > 0)
            {
                WriteStormworksPaths(config, "playlists", missionPaths);
            }

            return "Stormworks workshop paths written: " + (modPaths.Count + missionPaths.Count) + ".";
        }

        private static string ApplyAvorion(string serverId, string root, List<InstalledWorkshopMod> mods)
        {
            var config = new ServerConfig(serverId);
            string galaxy = string.IsNullOrWhiteSpace(config.ServerMap) ? "avorion_galaxy" : config.ServerMap.Trim();
            string folder = Path.Combine(root, "galaxies", galaxy);
            Directory.CreateDirectory(folder);
            var text = new StringBuilder();
            text.AppendLine("modLocation = \"\"");
            text.AppendLine("forceEnabling = false");
            text.AppendLine("mods =");
            text.AppendLine("{");
            List<InstalledWorkshopMod> active = Active(mods);
            for (int i = 0; i < active.Count; i++)
            {
                string comma = i == active.Count - 1 ? string.Empty : ",";
                text.AppendLine("    {workshopid = \"" + active[i].WorkshopId + "\"}" + comma);
            }

            text.AppendLine("}");
            text.AppendLine("allowed =");
            text.AppendLine("{");
            text.AppendLine("}");
            File.WriteAllText(Path.Combine(folder, "modconfig.lua"), text.ToString());
            return active.Count == 0
                ? "Avorion workshop list is empty."
                : "Avorion will download " + active.Count + " workshop mod(s) on start.";
        }

        private static string ApplyEmpyrion(string root, List<InstalledWorkshopMod> mods)
        {
            string scenarios = Path.Combine(root, "Content", "Scenarios");
            Directory.CreateDirectory(scenarios);
            string chosen = null;
            int copied = 0;
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string dest = Path.Combine(scenarios, "ws_" + mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(dest);
                    continue;
                }

                string source = ModFolder(root, mod);
                if (!Directory.Exists(source) || !LooksLikeScenario(source))
                {
                    continue;
                }

                StageCopy(source, dest, mod.WorkshopId);
                copied++;
                if (chosen == null)
                {
                    chosen = "ws_" + mod.WorkshopId;
                }
            }

            if (chosen == null)
            {
                return copied == 0 ? "No Empyrion workshop scenario is enabled." : null;
            }

            string yaml = Path.Combine(root, "dedicated.yaml");
            if (!File.Exists(yaml))
            {
                return "Empyrion scenario files are copied. dedicated.yaml is missing, so CustomScenario was not written.";
            }

            string text = File.ReadAllText(yaml);
            Match current = Regex.Match(text, @"CustomScenario:\s*(.+)");
            string existing = current.Success ? current.Groups[1].Value.Trim().Trim('"', '\'') : string.Empty;
            bool fresh = string.IsNullOrWhiteSpace(existing)
                || existing.StartsWith("Default", StringComparison.OrdinalIgnoreCase)
                || existing.StartsWith("ws_", StringComparison.OrdinalIgnoreCase);
            if (!fresh)
            {
                return "Empyrion scenario files are copied. This save already uses " + existing + ", so CustomScenario was left unchanged.";
            }

            if (current.Success)
            {
                text = Regex.Replace(text, @"CustomScenario:\s*.+", "CustomScenario: " + chosen);
            }
            else
            {
                text = text.TrimEnd() + Environment.NewLine + "  CustomScenario: " + chosen + Environment.NewLine;
            }

            File.WriteAllText(yaml, text);
            return "Empyrion will use scenario " + chosen + " for a new save.";
        }

        private static string ApplyPalworld(string root, List<InstalledWorkshopMod> mods)
        {
            string workshop = Path.Combine(root, "Mods", "Workshop");
            Directory.CreateDirectory(workshop);
            var packages = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == null || !IsDigits(mod.WorkshopId))
                {
                    continue;
                }

                string dest = Path.Combine(workshop, mod.WorkshopId);
                if (!mod.Active)
                {
                    RemoveMarked(dest);
                    continue;
                }

                string source = ModFolder(root, mod);
                string infoRoot = FindInfoJson(source);
                if (infoRoot == null)
                {
                    continue;
                }

                StageCopy(infoRoot, dest, mod.WorkshopId);
                string packageName = ReadPackageName(Path.Combine(dest, "Info.json"));
                if (!string.IsNullOrWhiteSpace(packageName))
                {
                    packages.Add(packageName);
                }
            }

            string ini = Path.Combine(root, "Mods", "PalModSettings.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(ini));
            var text = new StringBuilder();
            text.AppendLine("[PalModSettings]");
            text.AppendLine("bGlobalEnableMod=true");
            text.AppendLine("WorkshopRootDir=" + workshop);
            foreach (string packageName in packages)
            {
                text.AppendLine("ActiveModList=" + packageName);
            }

            File.WriteAllText(ini, text.ToString());
            return packages.Count == 0
                ? "No Palworld workshop mods with Info.json are enabled."
                : "Palworld will load " + packages.Count + " workshop mod(s).";
        }

        private static string ApplyZomboid(string serverId, string root, WorkshopGame game, List<InstalledWorkshopMod> mods)
        {
            string cache = Path.Combine(root, "steamapps", "workshop", "content", game.WorkshopAppId);
            string home = Path.Combine(ServerPath.GetServers(serverId), "steamapps", "workshop", "content", game.WorkshopAppId);
            int count = 0;
            foreach (InstalledWorkshopMod mod in Active(mods))
            {
                string source = ModFolder(root, mod);
                if (!Directory.Exists(source))
                {
                    continue;
                }

                StageCopy(source, Path.Combine(cache, mod.WorkshopId), mod.WorkshopId);
                StageCopy(source, Path.Combine(home, mod.WorkshopId), mod.WorkshopId);
                count++;
            }

            return count == 0 ? null : "Copied " + count + " Project Zomboid workshop item(s) where the server looks for them.";
        }

        private static List<InstalledWorkshopMod> Active(List<InstalledWorkshopMod> mods)
        {
            var active = new List<InstalledWorkshopMod>();
            if (mods == null)
            {
                return active;
            }

            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod != null && mod.Active && IsDigits(mod.WorkshopId))
                {
                    active.Add(mod);
                }
            }

            return active;
        }

        private static string ModFolder(string root, InstalledWorkshopMod mod)
        {
            if (!string.IsNullOrWhiteSpace(mod.FolderName))
            {
                string named = Path.Combine(root, mod.FolderName);
                if (Directory.Exists(named))
                {
                    return named;
                }
            }

            return Path.Combine(root, "workshop", mod.WorkshopId);
        }

        private static string SourceGameFolder(string gameName)
        {
            if (gameName == GameServer.L4D2.FullName) return "left4dead2";
            if (gameName == GameServer.TF2.FullName) return "tf";
            if (gameName == GameServer.CSGO.FullName) return "csgo";
            if (gameName == GameServer.INS.FullName) return "insurgency";
            if (gameName == GameServer.NMRIH.FullName) return "nmrih";
            if (gameName == GameServer.ZPS.FullName) return "zps";
            return null;
        }

        private static void StageCopy(string source, string dest, string workshopId)
        {
            string staging = dest + ".staging";
            DeleteDirectory(staging);
            CopyDirectory(source, staging);
            DeleteDirectory(dest);
            Directory.Move(staging, dest);
            File.WriteAllText(Path.Combine(dest, Marker), workshopId ?? string.Empty);
        }

        private static void RemoveMarked(string path)
        {
            if (Directory.Exists(path) && File.Exists(Path.Combine(path, Marker)))
            {
                DeleteDirectory(path);
            }
        }

        private static void RemoveMarkedMaps(string maps, string workshopId)
        {
            if (!Directory.Exists(maps))
            {
                return;
            }

            foreach (string marker in Directory.GetFiles(maps, "*" + Marker))
            {
                string id = File.ReadAllText(marker).Trim();
                if (!string.Equals(id, workshopId, StringComparison.Ordinal))
                {
                    continue;
                }

                string file = marker.Substring(0, marker.Length - Marker.Length);
                if (File.Exists(file))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }

                File.Delete(marker);
            }
        }

        private static string FindArkSettings(string root)
        {
            string[] paths =
            {
                Path.Combine(root, "ShooterGame", "Saved", "Config", "WindowsServer", "GameUserSettings.ini"),
                Path.Combine(root, "ShooterGame", "Saved", "Config", "WindowsNoEditor", "GameUserSettings.ini")
            };
            foreach (string path in paths)
            {
                if (File.Exists(path))
                {
                    return path;
                }
            }

            string created = paths[0];
            Directory.CreateDirectory(Path.GetDirectoryName(created));
            File.WriteAllText(created, "[ServerSettings]" + Environment.NewLine);
            return created;
        }

        private static void WriteIniValue(string path, string section, string key, string value)
        {
            var lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : new List<string>();
            int sectionAt = -1;
            int keyAt = -1;
            string current = string.Empty;
            for (int i = 0; i < lines.Count; i++)
            {
                string trim = lines[i].Trim();
                if (trim.StartsWith("[") && trim.EndsWith("]"))
                {
                    current = trim.Substring(1, trim.Length - 2);
                    if (string.Equals(current, section, StringComparison.OrdinalIgnoreCase))
                    {
                        sectionAt = i;
                    }

                    continue;
                }

                if (string.Equals(current, section, StringComparison.OrdinalIgnoreCase)
                    && trim.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))
                {
                    keyAt = i;
                    break;
                }
            }

            string line = key + "=" + value;
            if (keyAt >= 0)
            {
                lines[keyAt] = line;
            }
            else if (sectionAt >= 0)
            {
                lines.Insert(sectionAt + 1, line);
            }
            else
            {
                lines.Add("[" + section + "]");
                lines.Add(line);
            }

            File.WriteAllLines(path, lines.ToArray());
        }

        private static void WriteSubscribed(string path, string section, List<string> ids, string downloadManager)
        {
            var kept = new List<string>();
            string current = string.Empty;
            bool inSection = false;
            bool wroteSection = false;
            string[] lines = File.Exists(path) ? File.ReadAllLines(path) : new string[0];
            foreach (string raw in lines)
            {
                string trim = raw.Trim();
                if (trim.StartsWith("[") && trim.EndsWith("]"))
                {
                    if (inSection)
                    {
                        AppendSubscriptions(kept, ids);
                        wroteSection = true;
                    }

                    current = trim.Substring(1, trim.Length - 2);
                    inSection = string.Equals(current, section, StringComparison.OrdinalIgnoreCase);
                    kept.Add(raw);
                    continue;
                }

                if (inSection && trim.StartsWith("ServerSubscribedWorkshopItems=", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                kept.Add(raw);
            }

            if (inSection)
            {
                AppendSubscriptions(kept, ids);
                wroteSection = true;
            }

            if (!wroteSection)
            {
                kept.Add("[" + section + "]");
                AppendSubscriptions(kept, ids);
            }

            EnsureDownloadManager(kept, downloadManager);
            File.WriteAllLines(path, kept.ToArray());
        }

        private static void AppendSubscriptions(List<string> lines, List<string> ids)
        {
            foreach (string id in ids)
            {
                lines.Add("ServerSubscribedWorkshopItems=" + id);
            }
        }

        private static void EnsureDownloadManager(List<string> lines, string downloadManager)
        {
            string want = "DownloadManagers=" + downloadManager;
            int sectionAt = -1;
            bool found = false;
            string current = string.Empty;
            for (int i = 0; i < lines.Count; i++)
            {
                string trim = lines[i].Trim();
                if (trim.StartsWith("[") && trim.EndsWith("]"))
                {
                    current = trim.Substring(1, trim.Length - 2);
                    if (string.Equals(current, "IpDrv.TcpNetDriver", StringComparison.OrdinalIgnoreCase))
                    {
                        sectionAt = i;
                    }

                    continue;
                }

                if (string.Equals(current, "IpDrv.TcpNetDriver", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(trim, want, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                }
            }

            if (found)
            {
                return;
            }

            if (sectionAt >= 0)
            {
                lines.Insert(sectionAt + 1, want);
            }
            else
            {
                lines.Add("[IpDrv.TcpNetDriver]");
                lines.Add(want);
            }
        }

        private static void WriteBarotraumaPackages(string path, List<string> packages)
        {
            string text = File.ReadAllText(path);
            var block = new StringBuilder();
            block.AppendLine("<regularpackages>");
            foreach (string package in packages)
            {
                block.AppendLine("    <package path=\"" + package + "\" />");
            }

            block.Append("  </regularpackages>");
            if (Regex.IsMatch(text, @"<regularpackages\s*/>"))
            {
                text = Regex.Replace(text, @"<regularpackages\s*/>", block.ToString());
            }
            else if (Regex.IsMatch(text, @"<regularpackages>[\s\S]*?</regularpackages>"))
            {
                text = Regex.Replace(text, @"<regularpackages>[\s\S]*?</regularpackages>", block.ToString());
            }
            else
            {
                text = text.Replace("</contentpackages>", "  " + block + Environment.NewLine + "</contentpackages>");
            }

            File.WriteAllText(path, text);
        }

        private static void WriteStormworksPaths(string path, string section, List<string> paths)
        {
            string text = File.ReadAllText(path);
            var block = new StringBuilder();
            block.AppendLine("<" + section + ">");
            Match existing = Regex.Match(text, "<" + section + ">([\\s\\S]*?)</" + section + ">");
            if (existing.Success)
            {
                foreach (Match match in Regex.Matches(existing.Groups[1].Value, "path=\"([^\"]+)\""))
                {
                    string value = match.Groups[1].Value.Replace('\\', '/');
                    if (value.StartsWith("wgsm-workshop/", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    block.AppendLine("    <path path=\"" + value + "\"/>");
                }
            }

            foreach (string item in paths)
            {
                block.AppendLine("    <path path=\"" + item + "\"/>");
            }

            block.Append("</" + section + ">");
            if (existing.Success)
            {
                text = text.Substring(0, existing.Index) + block + text.Substring(existing.Index + existing.Length);
            }
            else
            {
                text = text.Replace("</server_data>", block + Environment.NewLine + "</server_data>");
            }

            File.WriteAllText(path, text);
        }

        private static string FindFileList(string source)
        {
            if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
            {
                return null;
            }

            if (File.Exists(Path.Combine(source, "filelist.xml")))
            {
                return source;
            }

            foreach (string file in Directory.GetFiles(source, "filelist.xml", SearchOption.AllDirectories))
            {
                return Path.GetDirectoryName(file);
            }

            return null;
        }

        private static string FindInfoJson(string source)
        {
            if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
            {
                return null;
            }

            if (File.Exists(Path.Combine(source, "Info.json")))
            {
                return source;
            }

            foreach (string file in Directory.GetFiles(source, "Info.json", SearchOption.AllDirectories))
            {
                return Path.GetDirectoryName(file);
            }

            return null;
        }

        private static string ReadPackageName(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                JObject json = JObject.Parse(File.ReadAllText(path));
                JToken name = json["PackageName"];
                return name == null ? null : name.ToString();
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static bool LooksLikeScenario(string source)
        {
            return File.Exists(Path.Combine(source, "gameoptions.yaml"))
                || Directory.Exists(Path.Combine(source, "Playfields"))
                || File.Exists(Path.Combine(source, "Sectors.yaml"));
        }

        private static string FindFile(string root, string name)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            try
            {
                foreach (string file in Directory.GetFiles(root, name, SearchOption.AllDirectories))
                {
                    return file;
                }
            }
            catch (IOException)
            {
            }

            return null;
        }

        private static bool IsDigits(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            for (int i = 0; i < value.Length; i++)
            {
                if (value[i] < '0' || value[i] > '9')
                {
                    return false;
                }
            }

            return true;
        }

        private static string Xml(string value)
        {
            return (value ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("\"", "&quot;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                string target = Path.Combine(dest, Path.GetFileName(file));
                File.Copy(file, target, true);
                File.SetAttributes(target, FileAttributes.Normal);
            }

            foreach (string dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
            }
        }

        private static void DeleteDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, true);
        }
    }
}
