using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZClassic;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Official DayZ Mod 1.9.0 hive, mission, and a local MariaDB 10.4 the 2017 hive can sign in to.
    /// MySQL 8 dropped the old password plugin, so the hive cannot talk to it.
    /// </summary>
    static class DayZModSetup
    {
        private const int DatabasePort = 3316;
        private const string PackUrl = "https://raw.githubusercontent.com/DayZMod/DayZ/1.9.0/";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);
        private static Process _engine;

        private static readonly string[] SqlFiles = new string[]
        {
            "SQL/1.8.8/player_data.sql",
            "SQL/1.8.8/player_login.sql",
            "SQL/1.8.8/character_data.sql",
            "SQL/1.8.8/character_dead.sql",
            "SQL/1.8.8/object_classes.sql",
            "SQL/1.8.8/object_data.sql",
            "SQL/1.8.8/object_spawns.sql",
            "SQL/1.8.8/vehicle_groups.sql",
            "SQL/1.8.8/vehicle_hitpoints.sql",
            "SQL/1.8.8/vehicle_inventory.sql",
            "SQL/1.8.8/vehicle_locations.sql",
            "SQL/1.8.8/vehicle_spawns.sql",
            "SQL/1.8.8/vehicle_spawns_groups.sql",
            "SQL/1.8.8/event_scheduler.sql",
            "SQL/1.8.8/countVehicles.sql",
            "SQL/1.8.8/countVehiclesClass.sql",
            "SQL/1.8.8/countVehiclesGroup.sql",
            "SQL/1.8.8/generateUID.sql",
            "SQL/1.8.8/getNumSpawnable.sql",
            "SQL/1.8.8/randomizeVehicleHitpoints.sql",
            "SQL/1.8.8/randomizeVehicleInventory.sql",
            "SQL/1.8.8/rndspawn.sql",
            "SQL/1.8.8/pCleanupOOB.sql",
            "SQL/1.8.8/pCleanupBase.sql",
            "SQL/1.8.8/pCleanup.sql",
            "SQL/1.8.8/pSpawnVehicles.sql",
            "SQL/1.8.8/pMain.sql",
            "SQL/1.8.9/1.8.9_Updates.sql",
            "SQL/1.9/1.9_Updates.sql"
        };

        internal sealed class Result
        {
            public string Error;
            public string Notice;
        }

        public static async Task<Result> Prepare(string serverId, string root, int gamePort)
        {
            var result = new Result();
            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                await PrepareCore(serverId, root, gamePort, result);
            }
            catch (Exception ex)
            {
                result.Error = "DayZ Mod setup stopped: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }

            return result;
        }

        internal static async Task<string> RefreshInstalled(string serverId, string root)
        {
            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-190");
                Directory.CreateDirectory(cache);
                Progress(serverId, "Checking the official DayZ Mod 1.9.0 hive.");
                string pack = await DownloadPack(cache);
                if (!Fresh(LocalPack(cache, "Binaries/HiveEXT.dll"), 100000))
                {
                    return string.IsNullOrWhiteSpace(pack) ? "The DayZ hive could not be downloaded." : pack;
                }

                CopyHive(cache, root);
                if (!File.Exists(Path.Combine(root, "HiveExt.dll")))
                {
                    return "HiveExt.dll is missing beside arma2oaserver.exe, so a player loads the world and returns to the lobby.";
                }

                string serverAddon = await InstallServerPbo(cache, root);
                if (!ServerPboPresent(root))
                {
                    return string.IsNullOrWhiteSpace(serverAddon)
                        ? "dayz_server.pbo is missing from @hive\\addons, so players stay in the lobby."
                        : serverAddon;
                }

                var notes = new List<string>();
                CopyKeys(root, notes);
                return null;
            }
            catch (Exception ex)
            {
                return "DayZ Mod update stopped: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }
        }

        public static void PublishIni(string serverId, string root)
        {
            string source = Path.Combine(DAYZMOD.Profile(serverId), "HiveExt.ini");
            if (File.Exists(source))
            {
                string profile = DAYZMOD.Profile(serverId);
                string[] destinations = new string[]
                {
                    Path.Combine(profile, "dayzmod", "HiveExt.ini"),
                    Path.Combine(profile, "Users", "dayzmod", "HiveExt.ini")
                };
                foreach (string destination in destinations)
                {
                    try
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(destination));
                        File.Copy(source, destination, true);
                    }
                    catch
                    {
                    }
                }
            }

            if (!Directory.Exists(root))
            {
                return;
            }

            try
            {
                foreach (string file in Directory.GetFiles(root, "HiveExt.ini", SearchOption.AllDirectories))
                {
                    try
                    {
                        File.Delete(file);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        internal static string SharedPassword(string username, string current)
        {
            string safe = SafeName(username, "account");
            string dir = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-mariadb", "accounts");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, safe + ".txt");
            if (File.Exists(path))
            {
                string saved = File.ReadAllText(path).Trim();
                if (saved.Length > 0)
                {
                    return saved;
                }
            }

            string password = string.IsNullOrWhiteSpace(current) ? Dedicated.Token(20) : current.Trim();
            File.WriteAllText(path, password, new UTF8Encoding(false));
            return password;
        }

        private static async Task PrepareCore(string serverId, string root, int gamePort, Result result)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var notes = new List<string>();
            string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-190");
            Directory.CreateDirectory(cache);

            Progress(serverId, "Checking the official DayZ Mod 1.9.0 hive.");
            string pack = await DownloadPack(cache);
            if (!Fresh(LocalPack(cache, "Binaries/HiveEXT.dll"), 100000))
            {
                result.Error = string.IsNullOrWhiteSpace(pack) ? "The DayZ hive could not be downloaded. Characters will not save until GitHub can be reached." : pack;
                return;
            }

            if (pack != null)
            {
                notes.Add(pack);
            }

            string runtime = await Runtimes(serverId, cache);
            if (runtime != null)
            {
                notes.Add(runtime);
            }

            CopyHive(cache, root);
            if (!File.Exists(Path.Combine(root, "HiveExt.dll")))
            {
                result.Error = "HiveExt.dll is missing beside arma2oaserver.exe, so a player loads the world and returns to the lobby.";
                return;
            }

            notes.Add("HiveExt.dll is next to arma2oaserver.exe.");

            string serverAddon = await InstallServerPbo(cache, root);
            if (!ServerPboPresent(root))
            {
                result.Error = string.IsNullOrWhiteSpace(serverAddon)
                    ? "dayz_server.pbo is missing from @hive\\addons, so players stay in the lobby."
                    : serverAddon;
                return;
            }

            if (serverAddon != null)
            {
                notes.Add(serverAddon);
            }

            int placed = DayZClassicMissions.Hoist(root);
            if (placed > 0)
            {
                notes.Add("Put " + placed.ToString(CultureInfo.InvariantCulture) + " DayZ Mod mission(s) in MPMissions.");
            }

            int serverInstance = InstanceId(serverId);
            string mission = InstallMission(cache, root, serverInstance);
            if (string.IsNullOrWhiteSpace(mission) || !MissionPresent(root, mission))
            {
                result.Error = "The DayZ Mod Chernarus mission did not land in MPMissions.";
                return;
            }

            string active = PointTemplate(serverId, root, mission) ?? mission;
            if (string.IsNullOrWhiteSpace(active) || !MissionPresent(root, active))
            {
                result.Error = "Mission " + (active ?? mission) + " was not found in MPMissions.";
                return;
            }

            int instance = serverInstance;
            string config = MissionConfig(root, active);
            if (config != null)
            {
                instance = ReadInstance(config, serverInstance);
            }

            CopyKeys(root, notes);
            WriteBattlEye(serverId, Path.Combine(DAYZMOD.Profile(serverId), "BattlEye"), gamePort);
            if (!HasChernarus(root))
            {
                notes.Add("Chernarus was not found in Addons. The SteamCMD account needs to own Arma 2 so the map installs with the server.");
            }

            HiveLogin hive = EnsureHive(serverId, serverInstance);
            if (!hive.Local)
            {
                notes.Add("Using the database login in configs\\dayzmod-hive.txt.");
            }
            else
            {
                string database = await EnsureDatabase(serverId, cache, hive, instance);
                if (database != null && !database.StartsWith("Local database", StringComparison.Ordinal))
                {
                    result.Error = database;
                    return;
                }

                if (database != null)
                {
                    notes.Add(database);
                }
            }

            result.Notice = string.Join(" ", notes.ToArray());
        }

        private static async Task<string> DownloadPack(string cache)
        {
            var files = new List<string>();
            files.Add("Binaries/HiveEXT.dll");
            files.Add("Binaries/DatabaseMySql.dll");
            files.Add("Binaries/tbb.dll");
            files.Add("Binaries/tbbmalloc.dll");
            files.Add("Binaries/HiveExt.ini");
            files.Add("SQF/Missions/dayz_1337.chernarus/config_dist.sqf");
            files.Add("SQF/Missions/dayz_1337.chernarus/description.ext");
            files.Add("SQF/Missions/dayz_1337.chernarus/init.sqf");
            files.Add("SQF/Missions/dayz_1337.chernarus/mission.sqm");
            files.Add("SQF/Missions/dayz_1337.chernarus/rules.sqf");
            files.AddRange(SqlFiles);

            var failed = new List<string>();
            foreach (string relative in files)
            {
                string destination = LocalPack(cache, relative);
                int minimum = relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? 10000 : 40;
                if (relative.IndexOf("HiveEXT", StringComparison.OrdinalIgnoreCase) >= 0 || relative.IndexOf("DatabaseMySql", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    minimum = 100000;
                }

                if (Fresh(destination, minimum))
                {
                    continue;
                }

                try
                {
                    await Download(PackUrl + relative, destination);
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(relative) + " (" + Short(ex.Message) + ")");
                }
            }

            if (!Fresh(LocalPack(cache, "Binaries/HiveEXT.dll"), 100000))
            {
                return "The DayZ hive could not be downloaded. Characters will not save until GitHub can be reached.";
            }

            if (failed.Count > 0)
            {
                return "Some official DayZ Mod files did not download: " + string.Join(", ", failed.ToArray()) + ".";
            }

            return null;
        }

        private static readonly string[] ServerFiles = new string[]
        {
            "$PBOPREFIX$",
            "config.cpp",
            "compile/server_deleteObj.sqf",
            "compile/server_deleteObjDirect.sqf",
            "compile/server_onPlayerDisconnect.sqf",
            "compile/server_plantSpawner.sqf",
            "compile/server_playerDied.sqf",
            "compile/server_playerLogin.sqf",
            "compile/server_playerSetup.sqf",
            "compile/server_playerSync.sqf",
            "compile/server_publishObject.sqf",
            "compile/server_spawnCarePackages.sqf",
            "compile/server_spawnCrashSites.sqf",
            "compile/server_spawnInfectedCamps.sqf",
            "compile/server_toggle_debug.hpp",
            "compile/server_updateObject.sqf",
            "compile/server_verifySender.sqf",
            "compile/zombie_Wildgenerate.sqf",
            "compile/zombie_findOwner.sqf",
            "eventHandlers/server_sendKey.sqf",
            "eventHandlers/server_sendToClient.sqf",
            "init/server_functions.sqf",
            "init/server_setKey.sqf",
            "system/lit_fireplaces.sqf",
            "system/s_fps.sqf",
            "system/scheduler/sched_corpses.sqf",
            "system/scheduler/sched_init.sqf",
            "system/scheduler/sched_lootpiles.sqf",
            "system/scheduler/sched_safetyVehicle.sqf",
            "system/scheduler/sched_sync.sqf",
            "system/server_cleanup.sqf",
            "system/server_monitor.sqf",
            "system/server_vehicleSync.fsm",
            "system/zombie_wildagent.fsm"
        };

        /// <summary>
        /// Steam's DayZ Mod has the client addon only. The lobby stays on server_setKey.sqf until the 1.9.0 server addon is loaded from @hive.
        /// </summary>
        private static async Task<string> InstallServerPbo(string cache, string root)
        {
            string hiveName = DAYZMOD.ModFolder(root, "hive");
            string addons = Path.Combine(root, hiveName ?? "@hive", "addons");
            Directory.CreateDirectory(addons);
            string destination = Path.Combine(addons, "dayz_server.pbo");
            if (Fresh(destination, 20000))
            {
                return null;
            }

            string source = LocalPack(cache, "SQF/dayz_server");
            var failed = new List<string>();
            foreach (string relative in ServerFiles)
            {
                string file = LocalPack(source, relative);
                if (Fresh(file, 8))
                {
                    continue;
                }

                try
                {
                    await Download(ServerFileUrl(relative), file);
                }
                catch (Exception ex)
                {
                    failed.Add(Path.GetFileName(relative) + " (" + Short(ex.Message) + ")");
                }
            }

            if (!Fresh(LocalPack(source, "init/server_setKey.sqf"), 8) || !Fresh(LocalPack(source, "config.cpp"), 8))
            {
                string reason = failed.Count == 0 ? "GitHub did not return the files." : string.Join(", ", failed.ToArray());
                return "The DayZ server scripts did not download, so players stay in the lobby. " + reason;
            }

            try
            {
                PackPbo(source, destination, "z\\addons\\dayz_server");
            }
            catch (Exception ex)
            {
                return "The DayZ server addon could not be packed. " + Short(ex.Message);
            }

            return "DayZ server scripts are loaded from @hive\\addons\\dayz_server.pbo.";
        }

        private static string ServerFileUrl(string relative)
        {
            var parts = new List<string>();
            parts.Add("SQF");
            parts.Add("dayz_server");
            foreach (string piece in relative.Split('/', '\\'))
            {
                parts.Add(Uri.EscapeDataString(piece));
            }

            return PackUrl + string.Join("/", parts.ToArray());
        }

        private static void PackPbo(string sourceDir, string pboPath, string prefix)
        {
            var names = new List<string>();
            foreach (string relative in ServerFiles)
            {
                if (File.Exists(LocalPack(sourceDir, relative)))
                {
                    names.Add(relative.Replace('/', '\\'));
                }
            }

            names.Sort(StringComparer.OrdinalIgnoreCase);
            var payloads = new List<byte[]>();
            foreach (string name in names)
            {
                payloads.Add(File.ReadAllBytes(LocalPack(sourceDir, name)));
            }

            string temp = pboPath + ".part";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(output))
            {
                writer.Write((byte)0);
                writer.Write(0x56657273);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                WriteAscii(writer, "prefix");
                WriteAscii(writer, prefix);
                writer.Write((byte)0);
                for (int i = 0; i < names.Count; i++)
                {
                    WriteAscii(writer, names[i]);
                    writer.Write(0);
                    writer.Write(payloads[i].Length);
                    writer.Write(0);
                    writer.Write(0);
                    writer.Write(payloads[i].Length);
                }

                writer.Write((byte)0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                writer.Write(0);
                for (int i = 0; i < payloads.Count; i++)
                {
                    writer.Write(payloads[i]);
                }
            }

            if (File.Exists(pboPath))
            {
                File.Delete(pboPath);
            }

            File.Move(temp, pboPath);
        }

        private static void WriteAscii(BinaryWriter writer, string text)
        {
            writer.Write(Encoding.ASCII.GetBytes(text ?? string.Empty));
            writer.Write((byte)0);
        }

        private static void CopyHive(string cache, string root)
        {
            string hiveName = DAYZMOD.ModFolder(root, "hive");
            string hiveDir = Path.Combine(root, hiveName ?? "@hive");
            Directory.CreateDirectory(hiveDir);
            // callExtension loads HiveExt.dll from the folder that contains arma2oaserver.exe.
            string[] names = new string[] { "HiveEXT.dll", "DatabaseMySql.dll", "tbb.dll", "tbbmalloc.dll" };
            string[] destinations = new string[] { "HiveExt.dll", "DatabaseMySql.dll", "tbb.dll", "tbbmalloc.dll" };
            for (int i = 0; i < names.Length; i++)
            {
                CopyBinary(cache, root, names[i], destinations[i]);
                CopyBinary(cache, hiveDir, names[i], destinations[i]);
            }

            string shipped = LocalPack(cache, "Binaries/HiveExt.ini");
            string destination = Path.Combine(hiveDir, "HiveExt.ini");
            if (!File.Exists(destination) && File.Exists(shipped))
            {
                File.Copy(shipped, destination);
            }
        }

        private static void CopyBinary(string cache, string directory, string sourceName, string destName)
        {
            string source = LocalPack(cache, "Binaries/" + sourceName);
            if (!File.Exists(source))
            {
                return;
            }

            Directory.CreateDirectory(directory);
            string destination = Path.Combine(directory, destName);
            if (!File.Exists(destination) || new FileInfo(destination).Length != new FileInfo(source).Length)
            {
                File.Copy(source, destination, true);
            }

            Unblock(destination);
        }

        private static void Unblock(string path)
        {
            try
            {
                string zone = path + ":Zone.Identifier";
                if (File.Exists(zone))
                {
                    File.Delete(zone);
                }
            }
            catch
            {
            }
        }

        private static string InstallMission(string cache, string root, int instance)
        {
            string mission = "dayz_" + instance.ToString(CultureInfo.InvariantCulture) + ".chernarus";
            string source = LocalPack(cache, "SQF/Missions/dayz_1337.chernarus");
            if (!File.Exists(Path.Combine(source, "mission.sqm")))
            {
                return MissionPresent(root, mission) ? mission : null;
            }

            string destination = Path.Combine(root, "MPMissions", mission);
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.GetFiles(source))
            {
                string target = Path.Combine(destination, Path.GetFileName(file));
                if (!File.Exists(target))
                {
                    File.Copy(file, target);
                }
            }

            string config = Path.Combine(destination, "config.sqf");
            string dist = Path.Combine(destination, "config_dist.sqf");
            if (!File.Exists(config) && File.Exists(dist))
            {
                File.Copy(dist, config);
                string text = File.ReadAllText(config);
                string number = instance.ToString(CultureInfo.InvariantCulture);
                text = Regex.Replace(text, @"dayZ_instance\s*=\s*\d+\s*;", "dayZ_instance = " + number + ";", RegexOptions.IgnoreCase);
                text = Regex.Replace(text, "dayz_serverName\\s*=\\s*\"1337\"\\s*;", "dayz_serverName = \"" + number + "\";", RegexOptions.IgnoreCase);
                File.WriteAllText(config, text, new UTF8Encoding(false));
            }

            return mission;
        }

        private static string PointTemplate(string serverId, string root, string mission)
        {
            string config = Path.Combine(DAYZMOD.Profile(serverId), "server.cfg");
            if (!File.Exists(config) || !MissionPresent(root, mission))
            {
                return TemplateName(config);
            }

            string[] lines = File.ReadAllLines(config);
            bool changed = false;
            for (int i = 0; i < lines.Length; i++)
            {
                Match match = Regex.Match(lines[i], "template\\s*=\\s*\"([^\"]*)\"");
                if (!match.Success)
                {
                    continue;
                }

                string current = match.Groups[1].Value;
                bool stock = string.Equals(current, "dayz.chernarus", StringComparison.OrdinalIgnoreCase);
                if (stock || !MissionPresent(root, current))
                {
                    lines[i] = Regex.Replace(lines[i], "template\\s*=\\s*\"[^\"]*\"", "template = \"" + mission + "\"");
                    changed = true;
                }
            }

            if (changed)
            {
                File.WriteAllLines(config, lines, new UTF8Encoding(false));
            }

            return TemplateName(config) ?? mission;
        }

        private static string TemplateName(string config)
        {
            if (string.IsNullOrEmpty(config) || !File.Exists(config))
            {
                return null;
            }

            Match match = Regex.Match(File.ReadAllText(config), "template\\s*=\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static bool MissionPresent(string root, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            foreach (string dir in MissionDirectories(root))
            {
                if (File.Exists(Path.Combine(dir, name, "mission.sqm")))
                {
                    return true;
                }

                if (File.Exists(Path.Combine(dir, name + ".pbo")))
                {
                    return true;
                }
            }

            return false;
        }

        private static string MissionConfig(string root, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            foreach (string dir in MissionDirectories(root))
            {
                string config = Path.Combine(dir, name, "config.sqf");
                if (File.Exists(config))
                {
                    return config;
                }
            }

            return null;
        }

        private static IEnumerable<string> MissionDirectories(string root)
        {
            yield return Path.Combine(root, "MPMissions");
            string dayz = DAYZMOD.ModFolder(root, "dayz");
            if (dayz != null)
            {
                yield return Path.Combine(root, dayz, "MPMissions");
            }
        }

        private static int ReadInstance(string config, int fallback)
        {
            Match match = Regex.Match(File.ReadAllText(config), @"dayZ_instance\s*=\s*(\d+)\s*;", RegexOptions.IgnoreCase);
            int value;
            if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }

            return fallback;
        }

        private static void CopyKeys(string root, List<string> notes)
        {
            string keys = Path.Combine(root, "Keys");
            Directory.CreateDirectory(keys);
            int copied = 0;
            var folders = new List<string>();
            string dayz = DAYZMOD.ModFolder(root, "dayz");
            if (dayz != null)
            {
                folders.Add(Path.Combine(root, dayz));
            }

            string hive = DAYZMOD.ModFolder(root, "hive");
            if (hive != null)
            {
                folders.Add(Path.Combine(root, hive));
            }

            foreach (string folder in folders)
            {
                if (!Directory.Exists(folder))
                {
                    continue;
                }

                foreach (string file in Directory.GetFiles(folder, "*.bikey", SearchOption.AllDirectories))
                {
                    string destination = Path.Combine(keys, Path.GetFileName(file));
                    if (!File.Exists(destination))
                    {
                        File.Copy(file, destination);
                        copied++;
                    }
                }
            }

            if (copied == 0 && Directory.GetFiles(keys, "*.bikey").Length == 0)
            {
                notes.Add("No DayZ key was found to copy into Keys. Signature checks are on, so players need the key that ships with Arma II: DayZ Mod.");
            }
        }

        internal static void WriteBattlEye(string serverId, string directory, int gamePort)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "BEServer.cfg");
            string old = Path.Combine(ServerPath.GetServersServerFiles(serverId), "BattlEye", "BEServer.cfg");
            if (!File.Exists(path) && File.Exists(old))
            {
                File.Move(old, path);
            }

            string portLine = "RConPort " + ClassicServer.RconPort(gamePort).ToString(CultureInfo.InvariantCulture);
            string password = Dedicated.ReadSecret(ServerPath.GetServersConfigs(serverId, "dayzmod-admin.txt"));
            if (string.IsNullOrWhiteSpace(password))
            {
                password = "changeme";
            }

            password = password.Trim();
            if (!File.Exists(path))
            {
                var text = new StringBuilder();
                text.Append("RConPassword ").AppendLine(password);
                text.AppendLine(portLine);
                text.AppendLine("MaxPing 300");
                text.AppendLine("MaxAddBackpackCargoPerInterval 20 1");
                text.AppendLine("MaxAddMagazineCargoPerInterval 400 1");
                text.AppendLine("MaxAddWeaponCargoPerInterval 75 1");
                text.AppendLine("MaxCreateVehiclePerInterval 150 1");
                text.AppendLine("MaxDeleteVehiclePerInterval 100 1");
                text.AppendLine("MaxSetDamagePerInterval 3 1");
                text.AppendLine("MaxSetPosPerInterval 10 1");
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                DeleteFile(old);
                ClassicServer.FillRconPassword(serverId, DAYZMOD.FullName, gamePort);
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            bool foundPort = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("RConPort", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = portLine;
                    foundPort = true;
                }
                else if (trimmed.StartsWith("RConPassword", StringComparison.OrdinalIgnoreCase) && trimmed.IndexOf("ChangeMe", StringComparison.Ordinal) >= 0)
                {
                    lines[i] = "RConPassword " + password;
                }
            }

            if (!foundPort)
            {
                lines.Add(portLine);
            }

            File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
            DeleteFile(old);
            ClassicServer.FillRconPassword(serverId, DAYZMOD.FullName, gamePort);
        }

        private static bool ServerPboPresent(string root)
        {
            string hiveName = DAYZMOD.ModFolder(root, "hive");
            string addons = Path.Combine(root, hiveName ?? "@hive", "addons");
            return Fresh(Path.Combine(addons, "dayz_server.pbo"), 20000)
                || Fresh(Path.Combine(root, hiveName ?? "@hive", "Addons", "dayz_server.pbo"), 20000);
        }

        private static void DeleteFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return;
            }

            try
            {
                File.Delete(path);
            }
            catch
            {
            }
        }

        private static bool HasChernarus(string root)
        {
            string[] dirs = new string[]
            {
                Path.Combine(root, "Addons"),
                Path.Combine(root, "addons"),
                Path.Combine(root, "Expansion", "Addons"),
                Path.Combine(root, "expansion", "addons")
            };
            foreach (string dir in dirs)
            {
                if (File.Exists(Path.Combine(dir, "chernarus.pbo")))
                {
                    return true;
                }
            }

            return false;
        }

        private static HiveLogin EnsureHive(string serverId, int serverInstance)
        {
            string path = ServerPath.GetServersConfigs(serverId, "dayzmod-hive.txt");
            Dictionary<string, string> values = ReadKeys(path);
            string host = Value(values, "Host", "127.0.0.1").Trim();
            bool loopback = host.Length == 0 || host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "::1";
            var login = new HiveLogin();
            login.Local = Value(values, "Local", "1").Trim() != "0" && loopback;
            if (!login.Local)
            {
                login.Host = host.Length == 0 ? "127.0.0.1" : host;
                login.Port = ParsePort(Value(values, "Port", "3306"));
                login.Database = SafeName(Value(values, "Database", string.Empty), "dayzmod" + serverInstance.ToString(CultureInfo.InvariantCulture));
                login.Username = Value(values, "Username", "dayzhivemind").Trim();
                login.Password = Value(values, "Password", string.Empty);
                return login;
            }

            string fallback = "dayzmod" + serverInstance.ToString(CultureInfo.InvariantCulture);
            string database = Value(values, "Database", string.Empty).Trim();
            if (database.Length == 0 || database.Equals("dayzmod", StringComparison.OrdinalIgnoreCase))
            {
                database = fallback;
            }

            string user = Value(values, "Username", string.Empty).Trim();
            if (user.Length == 0 || user.Equals("dayzmod", StringComparison.OrdinalIgnoreCase))
            {
                user = "dayzhivemind";
            }

            string password = Value(values, "Password", string.Empty).Trim();
            login.Host = "127.0.0.1";
            login.Port = DatabasePort;
            login.Database = SafeName(database, fallback);
            login.Username = SafeName(user, "dayzhivemind");
            login.Password = SharedPassword(login.Username, password);
            WriteHive(path, login);
            return login;
        }

        private static void WriteHive(string path, HiveLogin login)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("# Local=1 starts a database on this PC, on 127.0.0.1 port 3316. Local=0 uses the host below.");
            text.AppendLine("Local=1");
            text.Append("Host=").AppendLine(login.Host);
            text.Append("Port=").AppendLine(login.Port.ToString(CultureInfo.InvariantCulture));
            text.Append("Database=").AppendLine(login.Database);
            text.Append("Username=").AppendLine(login.Username);
            text.Append("Password=").AppendLine(login.Password);
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        private static async Task<string> EnsureDatabase(string serverId, string cache, HiveLogin hive, int instance)
        {
            string home = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-mariadb");
            Directory.CreateDirectory(home);
            Progress(serverId, "Checking the local DayZ database.");
            string ready = await EnsureEngine(serverId, home);
            if (ready != null)
            {
                return ready;
            }

            string mysql = FindExe(Path.Combine(home, "pkg"), "mysql.exe");
            if (mysql == null)
            {
                return "The local database client was not found.";
            }

            MysqlReply grant = await RunMysql(mysql, null, GrantSql(hive), 30000);
            if (grant.Code != 0)
            {
                return "The local database login could not be created. " + Clean(grant.Error, hive.Password);
            }

            string marker = Path.Combine(home, "ready-" + hive.Database + ".txt");
            string stamp = instance.ToString(CultureInfo.InvariantCulture);
            bool loaded = SchemaReady(await RunMysql(mysql, null, SchemaSql(hive.Database), 15000));
            string imported = null;
            bool call = !loaded || !File.Exists(marker) || File.ReadAllText(marker).Trim() != stamp;
            if (!loaded)
            {
                Progress(serverId, "Loading the DayZ world database.");
                imported = await ImportSql(cache, mysql, hive);
                loaded = SchemaReady(await RunMysql(mysql, null, SchemaSql(hive.Database), 15000));
                if (!loaded)
                {
                    return imported ?? "The DayZ world database did not finish loading.";
                }
            }

            MysqlReply rows = await RunMysql(mysql, hive.Database, "SELECT COUNT(*) FROM vehicle_spawns;", 15000);
            string rowText = rows.Output == null ? string.Empty : rows.Output.Trim();
            bool spawnList = rows.Code == 0 && rowText.Length > 0 && rowText != "0";
            MysqlReply world = await RunMysql(mysql, hive.Database, EventSql(instance, call), call ? 180000 : 30000);
            if (world.Code != 0)
            {
                return "The world database is loaded, and the vehicle spawn reported: " + Clean(world.Error, hive.Password);
            }

            File.WriteAllText(marker, stamp, new UTF8Encoding(false));
            string note = "Local database " + hive.Database + " is listening on 127.0.0.1 port 3316. The login is configs\\dayzmod-hive.txt.";
            if (call && spawnList)
            {
                note += " Vehicles were spawned for instance " + stamp + ".";
            }
            else if (call)
            {
                note += " The vehicle list was empty, so nothing was spawned.";
            }

            if (imported != null)
            {
                note += " " + imported;
            }

            return note;
        }

        internal sealed class LocalDatabase
        {
            public string Database;
            public string Username;
            public string Password;
            public string[] SqlFiles;
            public string ReadyQuery;
            public string EventFile;
            public string Warning;
        }

        // Shared with the Epoch server. The login is granted on its own database and does not change the DayZ Mod user.
        internal static async Task<string> UseLocalDatabase(string serverId, LocalDatabase job)
        {
            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                return await UseLocalDatabaseCore(serverId, job);
            }
            catch (Exception ex)
            {
                return "The local database stopped: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }
        }

        private static async Task<string> UseLocalDatabaseCore(string serverId, LocalDatabase job)
        {
            if (job == null || string.IsNullOrWhiteSpace(job.Database) || job.SqlFiles == null)
            {
                return "The local database was not given a name.";
            }

            string home = Path.Combine(MainWindow.WGSM_PATH, "dayzmod-mariadb");
            Directory.CreateDirectory(home);
            Progress(serverId, "Checking the local DayZ database.");
            string ready = await EnsureEngine(serverId, home);
            if (ready != null)
            {
                return ready;
            }

            string mysql = FindExe(Path.Combine(home, "pkg"), "mysql.exe");
            if (mysql == null)
            {
                return "The local database client was not found.";
            }

            var login = new HiveLogin();
            login.Database = job.Database;
            login.Username = job.Username;
            login.Password = job.Password ?? string.Empty;
            MysqlReply grant = await RunMysql(mysql, null, GrantNamed(login), 30000);
            if (grant.Code != 0)
            {
                return "The local database login could not be created. " + Clean(grant.Error, login.Password);
            }

            bool loaded = QueryReady(await RunMysql(mysql, null, job.ReadyQuery, 15000));
            if (!loaded)
            {
                Progress(serverId, "Loading the DayZ Epoch world database.");
                string imported = await ImportFiles(mysql, login, job.SqlFiles);
                loaded = QueryReady(await RunMysql(mysql, null, job.ReadyQuery, 15000));
                if (!loaded)
                {
                    return imported ?? "The DayZ Epoch world database did not finish loading.";
                }

                job.Warning = imported;
            }

            if (!string.IsNullOrWhiteSpace(job.EventFile) && File.Exists(job.EventFile))
            {
                string eventQuery = "SELECT COUNT(*) FROM information_schema.events WHERE event_schema='" + job.Database + "' AND LOWER(event_name)='removedamagedvehicles';";
                MysqlReply events = await RunMysql(mysql, null, eventQuery, 15000);
                string count = events.Output == null ? string.Empty : events.Output.Trim();
                if (events.Code != 0 || count.Length == 0 || count == "0")
                {
                    string problem = await ImportFiles(mysql, login, new string[] { job.EventFile });
                    if (problem != null)
                    {
                        job.Warning = problem;
                    }
                }
            }

            File.WriteAllText(Path.Combine(home, "ready-" + job.Database + ".txt"), "ok", new UTF8Encoding(false));
            return null;
        }

        private static async Task<string> ImportFiles(string mysql, HiveLogin hive, string[] files)
        {
            string problem = null;
            foreach (string path in files)
            {
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    problem = problem ?? ("Missing " + path + ".");
                    continue;
                }

                string sql = "SET FOREIGN_KEY_CHECKS=0;\n" + File.ReadAllText(path).Replace(" USING HASH", string.Empty);
                MysqlReply reply = await RunMysql(mysql, hive.Database, sql, 180000);
                if (reply.Code != 0 && !Harmless(reply.Error))
                {
                    problem = problem ?? (Path.GetFileName(path) + ": " + Clean(reply.Error, hive.Password));
                }
            }

            return problem;
        }

        private static string GrantNamed(HiveLogin hive)
        {
            var text = new StringBuilder();
            text.Append("CREATE DATABASE IF NOT EXISTS `").Append(hive.Database).AppendLine("` CHARACTER SET utf8 COLLATE utf8_general_ci;");
            GrantUser(text, hive.Username, SqlString(hive.Password), hive.Database);
            text.AppendLine("FLUSH PRIVILEGES;");
            return text.ToString();
        }

        private static bool QueryReady(MysqlReply reply)
        {
            return reply != null && reply.Code == 0 && reply.Output.Trim().StartsWith("2", StringComparison.Ordinal);
        }

        private static async Task<string> EnsureEngine(string serverId, string home)
        {
            string package = await EnsurePackage(serverId, home);
            if (package != null)
            {
                return package;
            }

            string mysqld = FindExe(Path.Combine(home, "pkg"), "mysqld.exe");
            string mysql = FindExe(Path.Combine(home, "pkg"), "mysql.exe");
            if (mysqld == null || mysql == null)
            {
                return "The database download did not contain mysqld.exe.";
            }

            string basedir = Directory.GetParent(Path.GetDirectoryName(mysqld)).FullName;
            WriteServerIni(home, basedir);
            WriteRootSql(home);
            if (await Ping(mysql))
            {
                return null;
            }

            if (await PortOpen())
            {
                return "Port 3316 is already in use, and the local DayZ database could not sign in to it.";
            }

            string data = Path.Combine(home, "data");
            if (!Directory.Exists(Path.Combine(data, "mysql")))
            {
                Progress(serverId, "Creating the local DayZ database.");
                int code = await InstallData(mysqld, data, home);
                if (code != 0 || !Directory.Exists(Path.Combine(data, "mysql")))
                {
                    return "The local database could not be created. " + Tail(Path.Combine(home, "install.err"));
                }
            }

            if (!EngineRunning())
            {
                StartEngine(mysqld, basedir, home);
            }

            for (int i = 0; i < 40; i++)
            {
                if (await Ping(mysql))
                {
                    return null;
                }

                if (!EngineRunning() && !await PortOpen())
                {
                    break;
                }

                await Task.Delay(500);
            }

            return "The local database did not answer on 127.0.0.1 port 3316. " + Tail(Path.Combine(home, "mariadb.err"));
        }

        private static async Task<string> EnsurePackage(string serverId, string home)
        {
            if (FindExe(Path.Combine(home, "pkg"), "mysqld.exe") != null)
            {
                return null;
            }

            string zip = Path.Combine(home, "mariadb-10.4.34-winx64.zip");
            if (!Fresh(zip, 70000000))
            {
                Progress(serverId, "Downloading the local database, about 70 MB.");
                try
                {
                    await Download("https://archive.mariadb.org/mariadb-10.4.34/winx64-packages/mariadb-10.4.34-winx64.zip", zip);
                }
                catch
                {
                    try
                    {
                        await Download("https://archive.mariadb.org/mariadb-10.4.32/winx64-packages/mariadb-10.4.32-winx64.zip", zip);
                    }
                    catch (Exception ex)
                    {
                        return "The local database could not be downloaded. " + Short(ex.Message);
                    }
                }
            }

            string package = Path.Combine(home, "pkg");
            try
            {
                if (Directory.Exists(package))
                {
                    Directory.Delete(package, true);
                }

                Directory.CreateDirectory(package);
                ZipFile.ExtractToDirectory(zip, package);
            }
            catch (Exception ex)
            {
                return "The database download could not be unpacked. " + Short(ex.Message);
            }

            return FindExe(package, "mysqld.exe") == null ? "The database download did not contain mysqld.exe." : null;
        }

        private static void WriteServerIni(string home, string basedir)
        {
            var text = new StringBuilder();
            text.AppendLine("[mysqld]");
            text.Append("basedir=\"").Append(Forward(basedir)).AppendLine("\"");
            text.Append("datadir=\"").Append(Forward(Path.Combine(home, "data"))).AppendLine("\"");
            text.Append("port=").AppendLine(DatabasePort.ToString(CultureInfo.InvariantCulture));
            text.AppendLine("bind-address=127.0.0.1");
            text.AppendLine("skip-name-resolve");
            text.AppendLine("character-set-server=utf8");
            text.AppendLine("collation-server=utf8_general_ci");
            text.AppendLine("sql-mode=NO_ENGINE_SUBSTITUTION");
            text.AppendLine("event-scheduler=ON");
            text.AppendLine("max-connections=50");
            text.AppendLine("innodb-buffer-pool-size=128M");
            text.Append("log-error=\"").Append(Forward(Path.Combine(home, "mariadb.err"))).AppendLine("\"");
            File.WriteAllText(Path.Combine(home, "my.ini"), text.ToString(), new UTF8Encoding(false));
        }

        private static void WriteRootSql(string home)
        {
            var text = new StringBuilder();
            text.AppendLine("GRANT ALL PRIVILEGES ON *.* TO 'root'@'127.0.0.1' IDENTIFIED BY '' WITH GRANT OPTION;");
            text.AppendLine("FLUSH PRIVILEGES;");
            File.WriteAllText(Path.Combine(home, "root.sql"), text.ToString(), new UTF8Encoding(false));
        }

        private static void StartEngine(string mysqld, string basedir, string home)
        {
            var process = new Process();
            process.StartInfo = EngineInfo(mysqld, basedir, home);
            process.Start();
            Drain(process);
            _engine = process;
        }

        private static async Task<int> InstallData(string mysqld, string data, string home)
        {
            string installer = Path.Combine(Path.GetDirectoryName(mysqld), "mysql_install_db.exe");
            if (!File.Exists(installer))
            {
                return -1;
            }

            if (Directory.Exists(data))
            {
                try
                {
                    Directory.Delete(data, true);
                }
                catch
                {
                }
            }

            var info = new ProcessStartInfo();
            info.FileName = installer;
            info.Arguments = "--datadir=" + Dedicated.Quote(data)
                + " --port=" + DatabasePort.ToString(CultureInfo.InvariantCulture)
                + " --allow-remote-root-access";
            info.WorkingDirectory = Path.GetDirectoryName(mysqld);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (var process = new Process())
            {
                process.StartInfo = info;
                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    File.WriteAllText(Path.Combine(home, "install.err"), ex.Message, new UTF8Encoding(false));
                    return -1;
                }

                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                int code = await WaitExit(process, 120000);
                if (code < 0)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch
                    {
                    }
                }
                try
                {
                    string output = await outputTask;
                    string error = await errorTask;
                    var log = new StringBuilder();
                    if (!string.IsNullOrWhiteSpace(output))
                    {
                        log.AppendLine(output);
                    }

                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        log.AppendLine(error);
                    }

                    File.WriteAllText(Path.Combine(home, "install.err"), log.ToString(), new UTF8Encoding(false));
                }
                catch
                {
                }

                return code;
            }
        }

        private static ProcessStartInfo EngineInfo(string mysqld, string basedir, string home)
        {
            var args = new StringBuilder();
            args.Append("--defaults-file=").Append(Dedicated.Quote(Path.Combine(home, "my.ini")));
            args.Append(" --init-file=").Append(Dedicated.Quote(Path.Combine(home, "root.sql")));
            args.Append(" --console");
            var info = new ProcessStartInfo();
            info.FileName = mysqld;
            info.Arguments = args.ToString();
            info.WorkingDirectory = basedir;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            return info;
        }

        private static async Task<string> ImportSql(string cache, string mysql, HiveLogin hive)
        {
            string problem = null;
            foreach (string relative in SqlFiles)
            {
                string path = LocalPack(cache, relative);
                if (!File.Exists(path))
                {
                    problem = problem ?? ("Missing " + relative + ".");
                    continue;
                }

                // MariaDB rejects the old MyISAM "USING HASH" key and then loads the table empty.
                string sql = "SET FOREIGN_KEY_CHECKS=0;\n" + File.ReadAllText(path).Replace(" USING HASH", string.Empty);
                MysqlReply reply = await RunMysql(mysql, hive.Database, sql, 120000);
                if (reply.Code != 0 && !Harmless(reply.Error))
                {
                    problem = problem ?? (Path.GetFileName(relative) + ": " + Clean(reply.Error, hive.Password));
                }
            }

            return problem;
        }

        private static string GrantSql(HiveLogin hive)
        {
            string password = SqlString(hive.Password);
            string user = hive.Username;
            var text = new StringBuilder();
            text.Append("CREATE DATABASE IF NOT EXISTS `").Append(hive.Database).AppendLine("` CHARACTER SET utf8 COLLATE utf8_general_ci;");
            GrantUser(text, user, password, hive.Database);
            if (!string.Equals(user, "dayzhivemind", StringComparison.OrdinalIgnoreCase))
            {
                GrantUser(text, "dayzhivemind", SqlString(SharedPassword("dayzhivemind", string.Empty)), hive.Database);
            }

            text.AppendLine("FLUSH PRIVILEGES;");
            return text.ToString();
        }

        private static void GrantUser(StringBuilder text, string user, string password, string database)
        {
            string[] hosts = new string[] { "%", "127.0.0.1", "localhost" };
            foreach (string host in hosts)
            {
                text.Append("CREATE USER IF NOT EXISTS '").Append(user).Append("'@'").Append(host).Append("' IDENTIFIED BY '").Append(password).AppendLine("';");
                text.Append("ALTER USER '").Append(user).Append("'@'").Append(host).Append("' IDENTIFIED BY '").Append(password).AppendLine("';");
                text.Append("GRANT ALL PRIVILEGES ON `").Append(database).Append("`.* TO '").Append(user).Append("'@'").Append(host).AppendLine("';");
            }
        }

        private static string SchemaSql(string database)
        {
            return "SELECT (SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='" + database + "' AND LOWER(table_name)='character_data') + (SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema='" + database + "' AND LOWER(routine_name)='pmain');";
        }

        private static string EventSql(int instance, bool call)
        {
            string number = instance.ToString(CultureInfo.InvariantCulture);
            var text = new StringBuilder();
            text.AppendLine("SET GLOBAL event_scheduler = ON;");
            text.AppendLine("DROP EVENT IF EXISTS dayz_pmain;");
            text.Append("CREATE EVENT dayz_pmain ON SCHEDULE EVERY 3 HOUR DO CALL pMain(").Append(number).AppendLine(");");
            if (call)
            {
                text.Append("CALL pMain(").Append(number).AppendLine(");");
            }

            return text.ToString();
        }

        private static bool SchemaReady(MysqlReply reply)
        {
            return reply != null && reply.Code == 0 && reply.Output.Trim().StartsWith("2", StringComparison.Ordinal);
        }

        private static async Task<bool> Ping(string mysql)
        {
            MysqlReply reply = await RunMysql(mysql, null, "SELECT 1;", 8000);
            return reply.Code == 0;
        }

        private static async Task<MysqlReply> RunMysql(string exe, string database, string sql, int timeoutMs)
        {
            var reply = new MysqlReply();
            var args = new StringBuilder();
            args.Append("--protocol=TCP -h 127.0.0.1 -P ");
            args.Append(DatabasePort.ToString(CultureInfo.InvariantCulture));
            args.Append(" -u root --skip-password --default-character-set=utf8 --batch --silent --skip-column-names --force");
            if (!string.IsNullOrEmpty(database))
            {
                args.Append(" --database=").Append(database);
            }

            var info = new ProcessStartInfo();
            info.FileName = exe;
            info.Arguments = args.ToString();
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardInput = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.StandardOutputEncoding = Encoding.UTF8;
            info.StandardErrorEncoding = Encoding.UTF8;
            using (var process = new Process())
            {
                process.StartInfo = info;
                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    reply.Code = -1;
                    reply.Error = ex.Message;
                    return reply;
                }

                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                try
                {
                    await process.StandardInput.WriteAsync(sql);
                    process.StandardInput.Close();
                }
                catch (Exception ex)
                {
                    reply.Error = ex.Message;
                }

                bool exited = await Task.Run(() => process.WaitForExit(timeoutMs));
                if (!exited)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch
                    {
                    }

                    reply.Code = -1;
                    reply.Error = "timed out";
                }
                else
                {
                    try
                    {
                        process.WaitForExit();
                        reply.Code = process.ExitCode;
                    }
                    catch
                    {
                        reply.Code = -1;
                    }
                }

                try
                {
                    reply.Output = await outputTask;
                    string error = await errorTask;
                    if (!string.IsNullOrWhiteSpace(error))
                    {
                        reply.Error = string.IsNullOrWhiteSpace(reply.Error) ? error : reply.Error + " " + error;
                    }
                }
                catch
                {
                }
            }

            reply.Output = reply.Output ?? string.Empty;
            reply.Error = reply.Error ?? string.Empty;
            return reply;
        }

        internal static async Task<string> Runtimes(string serverId, string cache)
        {
            string marker = Path.Combine(cache, "vcredist.ok");
            if (File.Exists(marker))
            {
                return null;
            }

            Progress(serverId, "Checking the Visual C++ runtimes the hive needs.");
            string dir = Path.Combine(cache, "redist");
            Directory.CreateDirectory(dir);
            string first = Path.Combine(dir, "vcredist2010_x86.exe");
            string second = Path.Combine(dir, "vcredist2015_x86.exe");
            try
            {
                if (!Fresh(first, 1000000))
                {
                    await Download("https://download.microsoft.com/download/1/6/5/165255E7-1014-4D0A-B094-B6A430A6BFFC/vcredist_x86.exe", first);
                }

                if (!Fresh(second, 1000000))
                {
                    await Download("https://aka.ms/vs/17/release/vc_redist.x86.exe", second);
                }
            }
            catch (Exception ex)
            {
                return "The Visual C++ runtime could not be downloaded. " + Short(ex.Message);
            }

            string one = await RunInstaller(first, "/q /norestart");
            string two = await RunInstaller(second, "/install /quiet /norestart");
            if (one == null && two == null)
            {
                File.WriteAllText(marker, "ok", new UTF8Encoding(false));
                return null;
            }

            return "The Visual C++ runtime the hive needs did not install. " + (one ?? two);
        }

        private static async Task<string> RunInstaller(string exe, string arguments)
        {
            if (!File.Exists(exe))
            {
                return Path.GetFileName(exe) + " is missing";
            }

            var info = new ProcessStartInfo();
            info.FileName = exe;
            info.Arguments = arguments;
            info.UseShellExecute = true;
            info.WindowStyle = ProcessWindowStyle.Hidden;
            try
            {
                using (Process process = Process.Start(info))
                {
                    if (process == null)
                    {
                        return Path.GetFileName(exe) + " did not start";
                    }

                    int code = await WaitExit(process, 180000);
                    if (code == 0 || code == 1638 || code == 3010 || code == 5100)
                    {
                        return null;
                    }

                    if (code < 0)
                    {
                        return Path.GetFileName(exe) + " is still running";
                    }

                    return Path.GetFileName(exe) + " exited with code " + code.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex)
            {
                return Path.GetFileName(exe) + " " + Short(ex.Message);
            }
        }

        private static async Task Download(string url, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + ".part";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WindowsGSM-DGO";
            request.Timeout = 300000;
            request.ReadWriteTimeout = 300000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                using (Stream input = response.GetResponseStream())
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (response.StatusCode != HttpStatusCode.OK || input == null)
                    {
                        throw new InvalidOperationException("Download returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                    }

                    await input.CopyToAsync(output);
                }
            }
            catch
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                throw;
            }

            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(temp, destination);
        }

        private static async Task<int> WaitExit(Process process, int timeoutMs)
        {
            bool exited = await Task.Run(() => process.WaitForExit(timeoutMs));
            if (!exited)
            {
                return -1;
            }

            return process.ExitCode;
        }

        private static void Drain(Process process)
        {
            process.OutputDataReceived += delegate { };
            process.ErrorDataReceived += delegate { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }

        private static bool EngineRunning()
        {
            if (_engine == null)
            {
                return false;
            }

            try
            {
                return !_engine.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<bool> PortOpen()
        {
            try
            {
                using (var tcp = new System.Net.Sockets.TcpClient())
                {
                    Task connect = tcp.ConnectAsync("127.0.0.1", DatabasePort);
                    Task finished = await Task.WhenAny(connect, Task.Delay(400));
                    if (finished != connect)
                    {
                        connect.ContinueWith(task =>
                        {
                            Exception ignored = task.Exception;
                        }, TaskContinuationOptions.OnlyOnFaulted);
                        return false;
                    }

                    await connect;
                    return tcp.Connected;
                }
            }
            catch
            {
                return false;
            }
        }

        private static string FindExe(string root, string name)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            string[] files = Directory.GetFiles(root, name, SearchOption.AllDirectories);
            return files.Length == 0 ? null : files[0];
        }

        private static string LocalPack(string cache, string relative)
        {
            return Path.Combine(cache, relative.Replace('/', Path.DirectorySeparatorChar));
        }

        private static bool Fresh(string path, int minimum)
        {
            return File.Exists(path) && new FileInfo(path).Length >= minimum;
        }

        private static int InstanceId(string serverId)
        {
            int id;
            if (int.TryParse(serverId, NumberStyles.Integer, CultureInfo.InvariantCulture, out id) && id > 0)
            {
                return id;
            }

            return 1;
        }

        private static int ParsePort(string text)
        {
            int port;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535)
            {
                return port;
            }

            return 3306;
        }

        private static string SafeName(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok)
                {
                    return fallback;
                }
            }

            return value;
        }

        private static string SqlString(string value)
        {
            return (value ?? string.Empty).Replace("\\", "\\\\").Replace("'", "''");
        }

        private static Dictionary<string, string> ReadKeys(string path)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path))
            {
                return values;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }

            return values;
        }

        private static string Value(Dictionary<string, string> values, string key, string fallback)
        {
            string found;
            if (values != null && values.TryGetValue(key, out found) && found != null)
            {
                return found;
            }

            return fallback;
        }

        private static string Forward(string path)
        {
            return (path ?? string.Empty).Replace('\\', '/');
        }

        private static bool Harmless(string error)
        {
            if (string.IsNullOrWhiteSpace(error))
            {
                return true;
            }

            return error.IndexOf("ERROR 1050", StringComparison.Ordinal) >= 0
                || error.IndexOf("ERROR 1060", StringComparison.Ordinal) >= 0
                || error.IndexOf("ERROR 1061", StringComparison.Ordinal) >= 0
                || error.IndexOf("already exists", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string Clean(string error, string password)
        {
            string text = Short(error);
            if (!string.IsNullOrEmpty(password))
            {
                text = text.Replace(password, "****");
            }

            return text;
        }

        private static string Short(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            text = text.Trim().Replace("\r", " ").Replace("\n", " ");
            if (text.Length > 280)
            {
                text = text.Substring(0, 280);
            }

            return text;
        }

        private static string Tail(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return string.Empty;
                }

                string text = File.ReadAllText(path);
                if (text.Length > 400)
                {
                    text = text.Substring(text.Length - 400);
                }

                return Short(text);
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void Progress(string serverId, string text)
        {
            try
            {
                var window = Application.Current == null ? null : Application.Current.MainWindow as MainWindow;
                if (window == null)
                {
                    return;
                }

                if (window.Dispatcher.CheckAccess())
                {
                    window.Log(serverId, text);
                    return;
                }

                window.Dispatcher.BeginInvoke(new Action(() => window.Log(serverId, text)));
            }
            catch
            {
            }
        }

        private sealed class HiveLogin
        {
            public bool Local;
            public string Host;
            public int Port;
            public string Database;
            public string Username;
            public string Password;
        }

        private sealed class MysqlReply
        {
            public int Code;
            public string Output;
            public string Error;
        }
    }
}
