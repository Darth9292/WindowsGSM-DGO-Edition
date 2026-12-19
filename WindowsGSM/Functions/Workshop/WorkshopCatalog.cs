namespace WindowsGSM.Functions.Workshop
{
    /// <summary>
    /// Steam Workshop is published against the game's client app id.
    /// Dedicated server app ids (the ones SteamCMD installs) are different.
    /// </summary>
    public sealed class WorkshopGame
    {
        public WorkshopGame(string workshopAppId, bool loginAnonymous, bool usesDayZLayout, string hint)
        {
            WorkshopAppId = workshopAppId;
            LoginAnonymous = loginAnonymous;
            UsesDayZLayout = usesDayZLayout;
            Hint = hint;
        }

        public string WorkshopAppId { get; }
        public bool LoginAnonymous { get; }
        public bool UsesDayZLayout { get; }
        public string Hint { get; }
    }

    public static class WorkshopCatalog
    {
        private static readonly System.Collections.Generic.Dictionary<string, WorkshopGame> Games = new System.Collections.Generic.Dictionary<string, WorkshopGame>
        {
            { GameServer.DAYZ.FullName, new WorkshopGame("221100", false, true, "Enabled mods load on the next server start. Client + Server mods use -mod, and Server Only mods use -serverMod. Each .bikey is copied into the server keys folder.") },
            { GameServer.ARMA3.FullName, new WorkshopGame("107410", false, true, "Enabled mods load on the next server start with -mod and -serverMod. Each .bikey is copied into the server keys folder.") },
            { GameServer.ARKSE.FullName, new WorkshopGame("346110", true, false, "Enabled mods are unpacked into ShooterGame\\Content\\Mods and written to ActiveMods. The left-most id has the highest priority. The next start loads them.") },
            { GameServer.RUST.FullName, new WorkshopGame("252490", true, false, "Rust Workshop items are skins. The dedicated server does not load them as mods. Gameplay mods are Oxide or Carbon plugins, which this manager does not install.") },
            { GameServer.UNT.FullName, new WorkshopGame("304930", true, false, "Enabled ids are written to Servers\\Default\\WorkshopDownloadConfig.json. The server downloads them on the next start.") },
            { GameServer.CE.FullName, new WorkshopGame("440900", true, false, "Enabled .pak files are copied into ConanSandbox\\Mods and listed in modlist.txt. The next start loads them.") },
            { GameServer.SE.FullName, new WorkshopGame("244850", true, false, "Enabled ids are written into the world's Sandbox_config.sbc. The server downloads them on the next start.") },
            { GameServer.SQ.FullName, new WorkshopGame("393380", true, false, "Enabled items are copied into SquadGame\\Plugins\\Mods. The server loads every folder there. Modded layers still need to be added to the layer rotation.") },
            { GameServer.PS.FullName, new WorkshopGame("736220", true, false, "Enabled items are copied into PostScriptum\\Plugins\\Mods. The server loads every folder there. Modded layers still need to be added to MapRotation.cfg.") },
            { GameServer.GMOD.FullName, new WorkshopGame("4000", true, false, "Enabled ids are written to garrysmod\\cfg\\srcds_workshop_ids.txt, and addon files are copied into garrysmod\\addons. The next start mounts them.") },
            { GameServer.L4D2.FullName, new WorkshopGame("550", true, false, "Enabled .vpk files are copied into left4dead2\\addons\\workshop. The next start mounts them.") },
            { GameServer.TF2.FullName, new WorkshopGame("440", true, false, "Enabled addon files are copied into tf\\addons and maps into tf\\maps. The next start mounts them.") },
            { GameServer.CSGO.FullName, new WorkshopGame("730", true, false, "Enabled map files are copied into csgo\\maps. Put the map name in the Map box before the next start.") },
            { GameServer.CS2.FullName, new WorkshopGame("730", true, false, "The first enabled workshop map is hosted with +host_workshop_map on the next start. The server downloads that map from Steam.") },
            { GameServer.INS.FullName, new WorkshopGame("222880", true, false, "Enabled addon files are copied into insurgency\\addons and maps into insurgency\\maps. The next start mounts them.") },
            { GameServer.NMRIH.FullName, new WorkshopGame("224260", true, false, "Enabled addon files are copied into nmrih\\addons and maps into nmrih\\maps. The next start mounts them.") },
            { GameServer.ZPS.FullName, new WorkshopGame("17500", true, false, "Enabled addon files are copied into zps\\addons and maps into zps\\maps. The next start mounts them.") },
            { GameServer.NUCLEAROPTION.FullName, new WorkshopGame("2168680", true, false, "Steam Workshop here is mostly plane skins and missions. Install a mission, then use Add checked to rotation only when the item is a mission.") },
            { GameServer.PROJECTZOMBOID.FullName, new WorkshopGame("108600", true, false, "Enabled ids are written to WorkshopItems, and the mod ids from mod.info are written to Mods. The next start loads them.") },
            { GameServer.BELLWRIGHT.FullName, new WorkshopGame("1812450", true, false, "Enabled items are copied into bellwright-data\\Mods on the next start.") },
            { GameServer.KF2.FullName, new WorkshopGame("232090", true, false, "Enabled ids are written to ServerSubscribedWorkshopItems. The server downloads them on the next start. A workshop map still has to be named in the Map box after that download.") },
            { GameServer.RS2.FullName, new WorkshopGame("418460", true, false, "Enabled ids are written to ServerSubscribedWorkshopItems. The server downloads them on the next start. A workshop map still has to be named in the Map box after that download.") },
            { GameServer.BT.FullName, new WorkshopGame("602960", true, false, "Enabled items are copied into LocalMods and listed in config_player.xml. The next start loads them.") },
            { GameServer.SW.FullName, new WorkshopGame("573090", true, false, "Enabled items are copied into the server and listed in server_config.xml. The next start loads them.") },
            { GameServer.AVORION.FullName, new WorkshopGame("445220", true, false, "Enabled ids are written to modconfig.lua in the galaxy folder. The server downloads them on the next start.") },
            { GameServer.EGS.FullName, new WorkshopGame("383120", true, false, "A workshop scenario is copied into Content\\Scenarios. The first enabled scenario is selected for a new save. An existing save keeps the scenario it started with.") },
            { GameServer.PALWORLD.FullName, new WorkshopGame("1623730", true, false, "Enabled items are copied into Mods\\Workshop and listed in PalModSettings.ini. Only mods marked for servers load. The next start deploys them.") }
        };

        public static bool TryGet(string serverGame, out WorkshopGame game)
        {
            if (string.IsNullOrWhiteSpace(serverGame))
            {
                game = null;
                return false;
            }

            return Games.TryGetValue(serverGame, out game);
        }
    }
}
