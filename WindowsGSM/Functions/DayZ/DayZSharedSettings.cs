using System;
using System.Collections.Generic;
using System.IO;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.Functions.DayZ
{
    /// <summary>
    /// Edit Config and DayZ Tools edit the same ports, mission, and mod list.
    /// A save on either screen writes both copies. The list name and the hostname stay separate.
    /// </summary>
    public static class DayZSharedSettings
    {
        public const string DefaultMission = "dayzOffline.chernarusplus";

        public static string ConfigPath(string serverId, string serverParam)
        {
            string name = DayZLaunchLine.Value(serverParam, "config") ?? "serverDZ.cfg";
            if (Path.IsPathRooted(name))
            {
                return name;
            }

            return Path.Combine(ServerPath.GetServersServerFiles(serverId), name);
        }

        public static bool IsMissionName(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            string name = value.Trim();
            return name != "." && name != ".." && System.Text.RegularExpressions.Regex.IsMatch(name, @"\A[A-Za-z0-9_.-]+\z");
        }

        public static string MissionFolder(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            string name = raw.Trim().Trim('"');
            name = name.TrimEnd('\\', '/');
            if (name.IndexOfAny(new[] { '\\', '/', ':' }) >= 0)
            {
                try
                {
                    name = Path.GetFileName(name);
                }
                catch (ArgumentException)
                {
                    return null;
                }
            }

            return IsMissionName(name) ? name : null;
        }

        /// <summary>
        /// The mission both screens should show. A Map box that is still the default Chernarus name
        /// gives way to a different mission already saved in serverDZ.cfg. Any other Map value is the one the user set.
        /// </summary>
        public static string ChooseShownMission(string map, string configMission)
        {
            string cfg = MissionFolder(configMission);
            string chosenMap = MissionFolder(map);
            if (cfg == null)
            {
                return chosenMap;
            }

            if (chosenMap == null || string.Equals(cfg, chosenMap, StringComparison.OrdinalIgnoreCase))
            {
                return cfg;
            }

            if (string.Equals(chosenMap, DefaultMission, StringComparison.OrdinalIgnoreCase))
            {
                return cfg;
            }

            return chosenMap;
        }

        public static string MirrorFromEditConfig(string serverId, string map, string maxPlayers, string queryPort, string serverParam, out bool modsChanged)
        {
            modsChanged = false;
            string path = ConfigPath(serverId, serverParam);
            string problem = null;
            try
            {
                DayZConfigFile.SyncRuntime(path, maxPlayers, queryPort, new WindowsGSM.Functions.ServerConfig(serverId).ServerPort);
            }
            catch (Exception ex)
            {
                problem = "Max players and the query port were saved in WindowsGSM. serverDZ.cfg could not be updated. " + ex.Message;
            }

            string cfgMission = null;
            try
            {
                cfgMission = DayZConfigFile.ReadMissionTemplate(path);
            }
            catch (Exception ex)
            {
                problem = AppendProblem(problem, ex.Message);
            }

            string typed = map == null ? string.Empty : map.Trim();
            if (typed.Length == 0)
            {
                if (!string.IsNullOrEmpty(cfgMission))
                {
                    ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerMap, cfgMission);
                    problem = AppendProblem(problem, "The Map box was empty, so the mission already in serverDZ.cfg was kept.");
                }
            }
            else
            {
                string mission = MissionFolder(typed);
                if (mission == null)
                {
                    problem = AppendProblem(problem, "Map has to be a mission folder name, such as dayzOffline.chernarusplus. The mission in serverDZ.cfg was left as it is.");
                }
                else
                {
                    try
                    {
                        DayZConfigFile.SetMissionTemplate(path, mission);
                        string updated = MatchLaunchMission(serverParam, mission);
                        if (!string.Equals(updated, serverParam ?? string.Empty, StringComparison.Ordinal))
                        {
                            ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerParam, updated);
                            serverParam = updated;
                        }
                    }
                    catch (Exception ex)
                    {
                        problem = AppendProblem(problem, "The mission could not be written into serverDZ.cfg. " + ex.Message);
                    }
                }
            }

            try
            {
                modsChanged = WriteModsFromParam(serverId, serverParam);
            }
            catch (Exception ex)
            {
                problem = AppendProblem(problem, "The mod list could not be saved. " + ex.Message);
            }

            return problem;
        }

        public static void MirrorMissionFromTools(string serverId, string mission, ref string serverParam)
        {
            string name = MissionFolder(mission);
            if (name == null)
            {
                return;
            }

            var config = new ServerConfig(serverId);
            if (!string.Equals(config.ServerMap, name, StringComparison.OrdinalIgnoreCase))
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerMap, name);
            }

            string updated = MatchLaunchMission(serverParam, name);
            if (!string.Equals(updated, serverParam ?? string.Empty, StringComparison.Ordinal))
            {
                ServerConfig.SetSetting(serverId, ServerConfig.SettingName.ServerParam, updated);
                serverParam = updated;
            }
        }

        public static string AlignForStart(ServerConfig config)
        {
            if (config == null)
            {
                return null;
            }

            string param = config.ServerParam ?? string.Empty;
            string path = ConfigPath(config.ServerID, param);
            string explicitRaw = DayZLaunchLine.Value(param, "mission");
            if (explicitRaw != null)
            {
                string explicitName = MissionFolder(explicitRaw);
                if (explicitName == null)
                {
                    return "The start parameters include a mission path the Map box cannot store. Remove that -mission entry to use the mission in serverDZ.cfg.";
                }

                bool changed = ApplyMission(config, path, explicitName);
                string updated = MatchLaunchMission(param, explicitName);
                if (!string.Equals(updated, param, StringComparison.Ordinal))
                {
                    ServerConfig.SetSetting(config.ServerID, ServerConfig.SettingName.ServerParam, updated);
                    config.ServerParam = updated;
                    changed = true;
                }

                return changed ? "Mission is " + explicitName + " in the Map box, serverDZ.cfg, and the start parameters." : null;
            }

            string cfg = null;
            try
            {
                cfg = DayZConfigFile.ReadMissionTemplate(path);
            }
            catch (Exception)
            {
                return null;
            }

            string shown = ChooseShownMission(config.ServerMap, cfg);
            if (string.IsNullOrEmpty(shown))
            {
                return null;
            }

            string beforeMap = config.ServerMap;
            if (!ApplyMission(config, path, shown))
            {
                return null;
            }

            if (string.IsNullOrEmpty(cfg) || !string.Equals(cfg, shown, StringComparison.OrdinalIgnoreCase))
            {
                return "serverDZ.cfg mission is now " + shown + ", matching the Map box.";
            }

            if (!string.Equals(beforeMap, shown, StringComparison.OrdinalIgnoreCase))
            {
                return "The Map box now shows " + shown + ", which is the mission in serverDZ.cfg.";
            }

            return null;
        }

        public static string AlignModsForStart(ServerConfig config)
        {
            if (config == null)
            {
                return null;
            }

            var store = new WorkshopModStore();
            List<string> client;
            List<string> server;
            if (!store.HasDayZModFiles(config.ServerID, out client, out server))
            {
                return null;
            }

            string param = config.ServerParam ?? string.Empty;
            if (SameList(DayZLaunchLine.List(param, "mod"), client) && SameList(DayZLaunchLine.List(param, "serverMod"), server))
            {
                return null;
            }

            string next = DayZLaunchLine.SetList(param, "mod", client);
            next = DayZLaunchLine.SetList(next, "serverMod", server);
            ServerConfig.SetSetting(config.ServerID, ServerConfig.SettingName.ServerParam, next);
            config.ServerParam = next;
            return "The start parameters now use the mod manager's mod list.";
        }

        private static bool ApplyMission(ServerConfig config, string path, string mission)
        {
            bool changed = false;
            if (!string.Equals(config.ServerMap, mission, StringComparison.OrdinalIgnoreCase))
            {
                ServerConfig.SetSetting(config.ServerID, ServerConfig.SettingName.ServerMap, mission);
                config.ServerMap = mission;
                changed = true;
            }

            string current = null;
            try
            {
                current = DayZConfigFile.ReadMissionTemplate(path);
                if (!string.Equals(current, mission, StringComparison.OrdinalIgnoreCase))
                {
                    DayZConfigFile.SetMissionTemplate(path, mission);
                    changed = true;
                }
            }
            catch (Exception)
            {
                // The start can still use the mission already in the file.
            }

            return changed;
        }

        private static string MatchLaunchMission(string serverParam, string mission)
        {
            string param = serverParam ?? string.Empty;
            if (DayZLaunchLine.Value(param, "mission") == null || string.IsNullOrEmpty(mission))
            {
                return param;
            }

            string current = MissionFolder(DayZLaunchLine.Value(param, "mission"));
            if (string.Equals(current, mission, StringComparison.OrdinalIgnoreCase)
                && string.Equals(DayZLaunchLine.Value(param, "mission"), mission, StringComparison.OrdinalIgnoreCase))
            {
                return param;
            }

            return DayZLaunchLine.SetValue(param, "mission", mission);
        }

        private static bool WriteModsFromParam(string serverId, string serverParam)
        {
            var store = new WorkshopModStore();
            List<string> clientFile;
            List<string> serverFile;
            bool exists = store.HasDayZModFiles(serverId, out clientFile, out serverFile);
            List<string> client = DayZLaunchLine.List(serverParam, "mod");
            List<string> server = DayZLaunchLine.List(serverParam, "serverMod");
            if (!exists && client.Count == 0 && server.Count == 0)
            {
                return false;
            }

            if (exists && SameList(client, clientFile) && SameList(server, serverFile))
            {
                return false;
            }

            store.ApplyLaunchLists(serverId, client, server);
            return true;
        }

        private static bool SameList(IList<string> left, IList<string> right)
        {
            if (left == null || right == null || left.Count != right.Count)
            {
                return false;
            }

            for (int i = 0; i < left.Count; i++)
            {
                if (!string.Equals(left[i], right[i], StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static string AppendProblem(string problem, string next)
        {
            if (string.IsNullOrEmpty(problem))
            {
                return next;
            }

            return problem + " " + next;
        }
    }
}
