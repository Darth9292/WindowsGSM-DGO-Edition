using System.Collections.Generic;

namespace WindowsGSM.Functions.DayZ
{
    public enum DayZValueKind
    {
        Text,
        Number,
        Bool01,
        BoolTF,
        Choice,
        Motd,
        Mission,
        LaunchText,
        LaunchBool,
        GamePort,
        QueryPort
    }

    public sealed class DayZSetting
    {
        public string Key;
        public string Group;
        public string Label;
        public string Description;
        public string DefaultValue;
        public DayZValueKind Kind;
        public bool InStockExample;
        public string[] Choices;

        public static IReadOnlyList<DayZSetting> All { get; } = Build();

        private static List<DayZSetting> Build()
        {
            var list = new List<DayZSetting>();

            void Add(string group, string key, string label, string description, string defaultValue, DayZValueKind kind, bool inStock, params string[] choices)
            {
                list.Add(new DayZSetting
                {
                    Group = group,
                    Key = key,
                    Label = label,
                    Description = description,
                    DefaultValue = defaultValue,
                    Kind = kind,
                    InStockExample = inStock,
                    Choices = choices
                });
            }

            const string ports = "Ports";
            Add(ports, "gamePort", "Game port (-port)", "The port players connect to. It is a launch parameter, not a line in serverDZ.cfg, which is why the stock example never shows it. WindowsGSM also stores this as the server port. It must be different from the Steam query port. Restart to apply.", "2302", DayZValueKind.GamePort, false);
            Add(ports, "steamQueryPort", "Steam query port", "The port Steam uses for the server browser and for this app's player count. It has to be different from the game port. Stock examples often leave it out, and a server with the wrong value runs but never appears in the browser. This is the same port as Edit Config. Saving either one writes both.", "27016", DayZValueKind.QueryPort, false);
            Add(ports, "clientPort", "Client port", "Best left empty. Several servers on one machine do not need it: players already connect to each server's own game port. Filling this in forces every player onto that one port. The sample value 2304 is also the next server's game port, so copying it makes the servers collide. Set a number only when players must use a port other than the game port, and pick one no other server on this machine already uses.", "", DayZValueKind.Number, false);

            const string launch = "Launch line";
            Add(launch, "config", "Config file (-config)", "Which file the server reads. Without -config the server ignores serverDZ.cfg and starts on engine defaults. Saving adds this to the launch line.", "serverDZ.cfg", DayZValueKind.LaunchText, false);
            Add(launch, "profiles", "Log folder (-profiles)", "Where .RPT crash logs, the console log, and BattlEye files go. Point it at a folder such as profiles so the Last crash tab can find them.", "profiles", DayZValueKind.LaunchText, false);
            Add(launch, "limitFPS", "FPS cap (-limitFPS)", "Caps how many frames the server simulates. Without a cap DayZ will burn a core. 100 is the usual choice. The server tick rate follows this number, so do not set it far below 100.", "100", DayZValueKind.LaunchText, false);
            Add(launch, "cpuCount", "CPU count (-cpuCount)", "How many cores this process may use. Useful when several servers share the machine. Empty means all cores.", "", DayZValueKind.LaunchText, false);
            Add(launch, "BEpath", "BattlEye folder (-BEpath)", "Separate BattlEye folder when several servers would otherwise overwrite one config. Empty uses the default next to the server.", "", DayZValueKind.LaunchText, false);
            Add(launch, "storage", "Persistence folder (-storage)", "Moves the save folder. Empty keeps persistence beside the server. Use this when saves live on another disk.", "", DayZValueKind.LaunchText, false);
            Add(launch, "doLogs", "Write logs (-doLogs)", "Turns logging on. logAverageFps, logMemory, and logPlayers do nothing without this.", "1", DayZValueKind.LaunchBool, false);
            Add(launch, "adminLog", "Admin log (-adminLog)", "Writes connections, deaths, and hits. The adminLog settings below do nothing without this.", "1", DayZValueKind.LaunchBool, false);
            Add(launch, "netLog", "Network log (-netLog)", "Logs network traffic. It is heavy. Turn it on to chase desync, then turn it off.", "0", DayZValueKind.LaunchBool, false);
            Add(launch, "freezeCheck", "Freeze check (-freezeCheck)", "Writes a dump and stops the process if the server stays frozen for about five minutes.", "1", DayZValueKind.LaunchBool, false);
            Add(launch, "filePatching", "Allow loose files (-filePatching)", "Loads unpacked files instead of PBOs. For testing a mod, not for a public server.", "0", DayZValueKind.LaunchBool, false);
            Add(launch, "noFilePatching", "Force PBOs only (-noFilePatching)", "Refuses loose files. Current builds already do this unless -filePatching is on.", "0", DayZValueKind.LaunchBool, false);

            const string name = "Name and access";
            Add(name, "hostname", "Server name", "The name in the server browser. Put the useful words first. The list truncates long names.", "My DayZ Server", DayZValueKind.Text, true);
            Add(name, "password", "Join password", "Empty means the server is public.", "", DayZValueKind.Text, true);
            Add(name, "passwordAdmin", "Admin password", "Password for the in-game #login command. Use something long, and do not reuse the join password.", "", DayZValueKind.Text, true);
            Add(name, "description", "Browser description", "Short text in the server details. Use \\n for a line break. 255 characters maximum.", "", DayZValueKind.Text, true);
            Add(name, "motd", "Message of the day", "One chat line per row. Written as motd[] in the config. Not in the stock example.", "", DayZValueKind.Motd, false);
            Add(name, "motdInterval", "MOTD interval (seconds)", "Gap between message lines.", "60", DayZValueKind.Number, false);
            Add(name, "enableWhitelist", "Whitelist only", "1 lets in only Steam IDs from the whitelist file. An empty whitelist locks everyone out, including you.", "0", DayZValueKind.Bool01, true);
            Add(name, "maxPlayers", "Max players", "Slot count. Raising it raises RAM use. This is the same number as Edit Config. Saving either one writes both.", "60", DayZValueKind.Number, true);
            Add(name, "MaxPing", "Max ping kick", "Players above this ping are kicked. The capital M is required. The misspelled or lowercase form is ignored. Not in the stock example.", "300", DayZValueKind.Number, false);
            Add(name, "pingWarning", "Ping warning", "Ping at which the player sees a yellow warning.", "200", DayZValueKind.Number, false);
            Add(name, "pingCritical", "Ping critical", "Ping at which the warning turns red. Keep it below Max ping.", "250", DayZValueKind.Number, false);
            Add(name, "loginQueueConcurrentPlayers", "Login batch", "How many people are processed through login at once, so a reconnect rush does not stall the server.", "5", DayZValueKind.Number, true);
            Add(name, "loginQueueMaxPlayers", "Login queue cap", "How long the waiting line may get before new connections are refused.", "500", DayZValueKind.Number, true);
            Add(name, "respawnTime", "Respawn delay (seconds)", "How long a dead player waits before starting a new character.", "5", DayZValueKind.Number, false);
            Add(name, "disableBanlist", "Ignore ban.txt", "True stops the server from reading ban.txt. Leave this false or the Players and bans tab does nothing.", "false", DayZValueKind.BoolTF, false);
            Add(name, "disablePrioritylist", "Ignore priority.txt", "True stops priority.txt from letting listed players skip the login queue.", "false", DayZValueKind.BoolTF, false);
            Add(name, "disableMultiAccountMitigation", "Disable console multi-account check", "Consoles only. It does nothing for PC players.", "false", DayZValueKind.BoolTF, false);

            const string rules = "Rules of play";
            Add(rules, "disable3rdPerson", "First person only", "1 turns off third person. The real name is disable3rdPerson. disableThirdPerson is a misspelling the server ignores.", "0", DayZValueKind.Bool01, true);
            Add(rules, "disableCrosshair", "Hide crosshair", "1 removes the crosshair.", "0", DayZValueKind.Bool01, true);
            Add(rules, "disablePersonalLight", "No personal light", "1 removes the glow around each character. Left at 0, nights are never fully dark. Not in the stock example.", "1", DayZValueKind.Bool01, false);
            Add(rules, "lightingConfig", "Night lighting", "0 is the brighter night, 1 is the dark night, 2 is the Sakhal night.", "0", DayZValueKind.Choice, false, "0", "1", "2");
            Add(rules, "enableDebugMonitor", "Debug monitor", "1 shows the corner stats panel. Turn it off for a public server.", "0", DayZValueKind.Bool01, false);
            Add(rules, "disableBaseDamage", "Indestructible bases", "1 makes fences and watchtowers indestructible.", "0", DayZValueKind.Bool01, false);
            Add(rules, "disableContainerDamage", "Indestructible containers", "1 makes tents, barrels, crates, and sea chests indestructible.", "0", DayZValueKind.Bool01, false);
            Add(rules, "disableRespawnDialog", "Hide respawn dialog", "1 hides the respawn choice. Used when the mission has one spawn scheme.", "0", DayZValueKind.Bool01, false);
            Add(rules, "disableVoN", "Disable voice", "1 turns off in-game voice.", "0", DayZValueKind.Bool01, true);
            Add(rules, "vonCodecQuality", "Voice quality", "0 to 20. Higher is clearer and uses more bandwidth.", "20", DayZValueKind.Number, true);

            const string time = "Time";
            Add(time, "serverTime", "Start time", "SystemTime uses the machine clock. Or pin it as YYYY/MM/DD/HH/MM, for example 2026/7/1/9/0.", "SystemTime", DayZValueKind.Text, true);
            Add(time, "serverTimeAcceleration", "Time acceleration", "How much faster the clock runs. 12 means a full day passes in two hours. Range 0.1 to 64.", "1", DayZValueKind.Text, true);
            Add(time, "serverNightTimeAcceleration", "Night acceleration", "Extra multiplier for night only, on top of time acceleration. This is how you keep long days and short nights.", "1", DayZValueKind.Text, true);
            Add(time, "serverTimePersistent", "Persistent clock", "1 saves the clock across restarts so the world does not jump back to morning.", "0", DayZValueKind.Bool01, true);

            const string world = "Persistence and mission";
            Add(world, "instanceId", "Instance id", "Which storage folder this server owns. Two servers with the same id will fight over one save. A new server is given a free id, starting from its WindowsGSM server number. Changing this on a server that already has a world points it at a different save folder.", "1", DayZValueKind.Number, true);
            Add(world, "shardId", "Shard id", "Groups servers that share characters. Six characters. 000 to 099 belong to official servers and will refuse to start. Any value removes the server from the Community tab.", "", DayZValueKind.Text, true);
            Add(world, "storageAutoFix", "Auto-fix corrupted saves", "1 replaces a corrupted save with an empty one. The corrupted data is gone, so keep backups.", "1", DayZValueKind.Bool01, true);
            Add(world, "lootHistory", "Loot history files", "How many persistence history files to keep. Dropped from the official docs, still read by configs in the wild.", "1", DayZValueKind.Number, false);
            Add(world, "storeHouseStateDisabled", "Do not save door state", "True stops saving house doors. A workaround for persistence trouble, not a normal setting.", "false", DayZValueKind.BoolTF, false);
            Add(world, "enableCfgGameplayFile", "Use cfggameplay.json", "1 makes the server read cfggameplay.json for stamina, base building, and other gameplay rules. 0 ignores that file.", "0", DayZValueKind.Bool01, true);
            Add(world, "missionTemplate", "Mission template", "Must match a folder in mpmissions, for example dayzOffline.chernarusplus. A typo here is why a server starts and then sits doing nothing. This is the template inside class Missions, and it is the same mission as the Map box in Edit Config. Saving either one writes both.", "dayzOffline.chernarusplus", DayZValueKind.Mission, true);

            const string integrity = "Integrity";
            Add(integrity, "verifySignatures", "Verify signatures", "Checks mod PBOs against their keys. Only 2 is supported.", "2", DayZValueKind.Number, true);
            Add(integrity, "forceSameBuild", "Same build only", "1 requires the client build to match the server.", "1", DayZValueKind.Bool01, true);
            Add(integrity, "allowFilePatching", "Allow file-patching clients", "1 lets a client started with -filePatching connect and load loose files. Turn this off on a public server.", "0", DayZValueKind.Bool01, false);
            Add(integrity, "shotValidation", "Shot validation", "1 keeps server-side shot checks on.", "1", DayZValueKind.Bool01, false);
            Add(integrity, "steamProtocolMaxDataSize", "Steam protocol packet size", "Raises the Steam packet size so a heavily modded server can still show up in the launcher. PC only. Empty leaves the engine default.", "", DayZValueKind.Number, false);
            Add(integrity, "guaranteedUpdates", "Guaranteed updates", "Network protocol flag. Only 1 is valid. It is historical and should stay 1.", "1", DayZValueKind.Number, true);
            Add(integrity, "speedhackDetection", "Speed-hack detection", "1 is strictest, 10 is most lenient. Too strict kicks players whose connection stuttered.", "1", DayZValueKind.Number, false);

            const string logs = "Logs";
            Add(logs, "timeStampFormat", "RPT timestamp", "Full or Short timestamps in the .RPT file.", "Short", DayZValueKind.Choice, false, "Short", "Full");
            Add(logs, "logFile", "Console log file", "Saves the console to this file next to the other logs. Needs -doLogs.", "server_console.log", DayZValueKind.Text, false);
            Add(logs, "logAverageFps", "FPS log interval", "Seconds between average-FPS lines. The useful number when a server is slowly dying. Needs -doLogs. 0 turns it off.", "60", DayZValueKind.Number, false);
            Add(logs, "logMemory", "Memory log interval", "Seconds between memory lines. Needs -doLogs.", "60", DayZValueKind.Number, false);
            Add(logs, "logPlayers", "Player-count log interval", "Seconds between player-count lines. Needs -doLogs.", "60", DayZValueKind.Number, false);
            Add(logs, "serverFpsWarning", "Low FPS warning", "Warn when server FPS stays under this. Minimum 11.", "15", DayZValueKind.Number, false);
            Add(logs, "adminLogPlayerHitsOnly", "Log player hits only", "1 logs hits on players. 0 also logs animals and infected, which buries the useful lines. Needs -adminLog.", "1", DayZValueKind.Bool01, false);
            Add(logs, "adminLogPlacement", "Log placement", "1 logs traps, tents, and other placed objects. Needs -adminLog.", "1", DayZValueKind.Bool01, false);
            Add(logs, "adminLogBuildActions", "Log building", "1 logs building, dismantling, and destroying. Needs -adminLog.", "1", DayZValueKind.Bool01, false);
            Add(logs, "adminLogPlayerList", "Log player positions", "1 writes a player list with positions every few minutes. Needs -adminLog.", "0", DayZValueKind.Bool01, false);

            const string net = "Network";
            Add(net, "networkRangeClose", "Close range (m)", "How far backpacks and other carried containers stay simulated. Raising the ranges raises CPU for every player.", "20", DayZValueKind.Number, false);
            Add(net, "networkRangeNear", "Near range (m)", "How far nearby inventory items stay simulated.", "150", DayZValueKind.Number, false);
            Add(net, "networkRangeFar", "Far range (m)", "How far everything that is not an inventory item stays simulated.", "1000", DayZValueKind.Number, false);
            Add(net, "networkRangeDistantEffect", "Distant effect range (m)", "Range for distant effects, which is why gunshots carry. 4000 is the usual value.", "4000", DayZValueKind.Number, false);
            Add(net, "defaultVisibility", "Terrain view cap (m)", "The server ceiling for terrain view distance. A client can ask for less, not more.", "1375", DayZValueKind.Number, false);
            Add(net, "defaultObjectViewDistance", "Object view cap (m)", "The same ceiling for objects.", "1375", DayZValueKind.Number, false);
            Add(net, "simulatedPlayersBatch", "Players simulated per frame", "Leave this empty and the game simulates every player every frame. A number here is a cap. 20 is only an example from the docs, not the value the game uses when the line is missing.", "", DayZValueKind.Number, false);
            Add(net, "multithreadedReplication", "Multithreaded replication", "1 spreads replication across threads. Thread count comes from dayzSettings.xml, not from here.", "1", DayZValueKind.Bool01, false);

            const string batch = "Object batching";
            Add(batch, "networkObjectBatchCompute", "Objects checked per frame", "How many create and delete entries are checked in one frame. Added in 1.25. Leave it unless you are measuring a stutter.", "1000", DayZValueKind.Number, false);
            Add(batch, "networkObjectBatchSendCreate", "Creates sent per frame", "Maximum objects sent for creation per frame.", "10", DayZValueKind.Number, false);
            Add(batch, "networkObjectBatchSendDelete", "Deletes sent per frame", "Maximum objects sent for deletion per frame.", "10", DayZValueKind.Number, false);
            Add(batch, "networkObjectBatchLogSlow", "Slow-bubble log (seconds)", "How long a network bubble may take before it is logged as slow.", "5", DayZValueKind.Number, false);
            Add(batch, "networkObjectBatchEnforceBandwidthLimits", "Enforce bandwidth limits", "1 limits object creation by bandwidth. Confirm the value against your file before relying on the default.", "0", DayZValueKind.Bool01, false);
            Add(batch, "networkObjectBatchUseEstimatedBandwidth", "Use estimated bandwidth", "0 uses what was actually sent. 1 uses a rough estimate. 0 is the recommended one.", "0", DayZValueKind.Bool01, false);
            Add(batch, "networkObjectBatchUseDynamicMaximumBandwidth", "Dynamic bandwidth cap", "1 makes the limit a fraction of what can currently be sent. 0 makes it a fixed ceiling.", "1", DayZValueKind.Bool01, false);
            Add(batch, "networkObjectBatchBandwidthLimit", "Bandwidth limit", "A fraction from 0 to 1 when the dynamic cap is on, otherwise an absolute number.", "0.8", DayZValueKind.Text, false);

            return list;
        }
    }
}
