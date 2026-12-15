using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Enshrouded dedicated server (Steam app 2278520). Anonymous install.
    /// A new json file is the stock Default preset. Later starts only change the name, slots, and query port.
    /// </summary>
    class ENSHROUDED
    {
        private readonly ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "Enshrouded Dedicated Server";
        public string StartPath = "enshrouded_server.exe";
        public bool AllowsEmbedConsole = false;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = true;

        public string Port = "15636";
        public string QueryPort = "15637";
        public string Defaultmap = "Dedicated";
        public string Maxplayers = "16";
        public string Additional = string.Empty;
        public string AppId = "2278520";

        public ENSHROUDED(ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public void CreateServerCFG()
        {
            EnsureConfig(true);
        }

        public async Task<Process> Start()
        {
            string exe = ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            if (!File.Exists(exe))
            {
                Error = StartPath + " not found (" + exe + ")";
                return null;
            }

            EnsureConfig(false);
            int port = Dedicated.Number(_serverData.ServerPort, 15636);
            int query = Dedicated.Number(_serverData.ServerQueryPort, 15637);
            Notice = "Game UDP " + port + " and query UDP " + query + " are written into enshrouded_server.json. Open both. Group passwords are in configs\\enshrouded-passwords.txt. World rules stay on the Default preset until you edit that file.";
            try
            {
                return Dedicated.Launch(_serverData.ServerID, exe, string.Empty, ServerPath.GetServersServerFiles(_serverData.ServerID), false, false);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                return null;
            }
        }

        public Task Stop(Process process)
        {
            return Dedicated.Stop(process, false, 8000);
        }

        public async Task<Process> Install()
        {
            var steam = new Installer.SteamCMD();
            Process process = await steam.Install(_serverData.ServerID, string.Empty, AppId, true, loginAnonymous);
            Error = steam.Error;
            return process;
        }

        public async Task<Process> Update(bool validate = false, string custom = null)
        {
            return await Dedicated.Update(_serverData, AppId, loginAnonymous, validate, custom, value => Error = value);
        }

        public bool IsInstallValid()
        {
            return Dedicated.Installed(_serverData.ServerID, StartPath);
        }

        public bool IsImportValid(string path)
        {
            Error = "Invalid Path! Fail to find " + StartPath;
            return File.Exists(Path.Combine(path, StartPath));
        }

        public string GetLocalBuild()
        {
            return Dedicated.LocalBuild(_serverData.ServerID, AppId);
        }

        public Task<string> GetRemoteBuild()
        {
            return Dedicated.RemoteBuild(AppId);
        }

        private void EnsureConfig(bool creating)
        {
            string path = ServerPath.GetServersServerFiles(_serverData.ServerID, "enshrouded_server.json");
            JObject config;
            bool fresh = creating || !File.Exists(path);
            if (!fresh)
            {
                config = JObject.Parse(File.ReadAllText(path));
            }
            else
            {
                config = Stock();
                string admin = Dedicated.Token(8);
                string friend = Dedicated.Token(8);
                string guest = Dedicated.Token(8);
                string visitor = Dedicated.Token(8);
                JArray groups = config["userGroups"] as JArray;
                groups[0]["password"] = "Admin" + admin;
                groups[1]["password"] = "Friend" + friend;
                groups[2]["password"] = "Guest" + guest;
                groups[3]["password"] = "Visitor" + visitor;
                Dedicated.WriteSecret(
                    ServerPath.GetServersConfigs(_serverData.ServerID, "enshrouded-passwords.txt"),
                    "Admin" + admin + Environment.NewLine + "Friend" + friend + Environment.NewLine + "Guest" + guest + Environment.NewLine + "Visitor" + visitor);
            }

            int slots = Dedicated.Number(_serverData.ServerMaxPlayer, 16);
            if (slots > 16)
            {
                slots = 16;
            }

            config["name"] = string.IsNullOrWhiteSpace(_serverData.ServerName) ? "Enshrouded Server" : _serverData.ServerName;
            config["gamePort"] = Dedicated.Number(_serverData.ServerPort, 15636);
            config["queryPort"] = Dedicated.Number(_serverData.ServerQueryPort, 15637);
            config["slotCount"] = slots;
            if (!string.IsNullOrWhiteSpace(_serverData.ServerIP) && _serverData.ServerIP != "0.0.0.0")
            {
                config["ip"] = _serverData.ServerIP;
            }
            else if (config["ip"] == null || string.IsNullOrWhiteSpace(config["ip"].ToString()))
            {
                config["ip"] = "0.0.0.0";
            }

            File.WriteAllText(path, config.ToString(Formatting.Indented), new UTF8Encoding(false));
        }

        private static JObject Stock()
        {
            return new JObject
            {
                ["name"] = "Enshrouded Server",
                ["saveDirectory"] = "./savegame",
                ["logDirectory"] = "./logs",
                ["ip"] = "0.0.0.0",
                ["gamePort"] = 15636,
                ["queryPort"] = 15637,
                ["slotCount"] = 16,
                ["tags"] = new JArray(),
                ["voiceChatMode"] = "Proximity",
                ["enableVoiceChat"] = false,
                ["enableTextChat"] = false,
                ["gameSettingsPreset"] = "Default",
                ["gameSettings"] = new JObject
                {
                    ["playerHealthFactor"] = 1,
                    ["playerManaFactor"] = 1,
                    ["playerStaminaFactor"] = 1,
                    ["playerBodyHeatFactor"] = 1,
                    ["playerDivingTimeFactor"] = 1,
                    ["enableDurability"] = true,
                    ["enableStarvingDebuff"] = false,
                    ["foodBuffDurationFactor"] = 1,
                    ["fromHungerToStarving"] = 600000000000L,
                    ["shroudTimeFactor"] = 1,
                    ["tombstoneMode"] = "AddBackpackMaterials",
                    ["enableGliderTurbulences"] = true,
                    ["weatherFrequency"] = "Normal",
                    ["fishingDifficulty"] = "Normal",
                    ["miningDamageFactor"] = 1,
                    ["plantGrowthSpeedFactor"] = 1,
                    ["resourceDropStackAmountFactor"] = 1,
                    ["factoryProductionSpeedFactor"] = 1,
                    ["perkUpgradeRecyclingFactor"] = 0.5,
                    ["perkCostFactor"] = 1,
                    ["experienceCombatFactor"] = 1,
                    ["experienceMiningFactor"] = 1,
                    ["experienceExplorationQuestsFactor"] = 1,
                    ["randomSpawnerAmount"] = "Normal",
                    ["aggroPoolAmount"] = "Normal",
                    ["enemyDamageFactor"] = 1,
                    ["enemyHealthFactor"] = 1,
                    ["enemyStaminaFactor"] = 1,
                    ["enemyPerceptionRangeFactor"] = 1,
                    ["bossDamageFactor"] = 1,
                    ["bossHealthFactor"] = 1,
                    ["threatBonus"] = 1,
                    ["pacifyAllEnemies"] = false,
                    ["tamingStartleRepercussion"] = "LoseSomeProgress",
                    ["dayTimeDuration"] = 1800000000000L,
                    ["nightTimeDuration"] = 720000000000L,
                    ["curseModifier"] = "Normal"
                },
                ["userGroups"] = new JArray(
                    Group("Admin", true, true, true, true, true),
                    Group("Friend", false, true, true, true, false),
                    Group("Guest", false, false, true, false, false),
                    Group("Visitor", false, false, false, false, false)),
                ["bans"] = new JArray()
            };
        }

        private static JObject Group(string name, bool kick, bool inventories, bool world, bool editBase, bool extendBase)
        {
            return new JObject
            {
                ["name"] = name,
                ["password"] = string.Empty,
                ["canKickBan"] = kick,
                ["canAccessInventories"] = inventories,
                ["canEditWorld"] = world,
                ["canEditBase"] = editBase,
                ["canExtendBase"] = extendBase,
                ["reservedSlots"] = 0
            };
        }
    }
}
