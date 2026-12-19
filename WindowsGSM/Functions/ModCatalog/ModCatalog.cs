using System;
using System.Collections.Generic;

namespace WindowsGSM.Functions.ModCatalog
{
    public enum CatalogKind
    {
        VintageStory,
        Thunderstore,
        Reforger,
        ModIo,
        CurseForge,
        Nexus
    }

    public sealed class CatalogGame
    {
        public CatalogGame(CatalogKind kind, string sourceName, string hint, string community, string nameId, string packNamespace, string packName, string nexusGame)
        {
            Kind = kind;
            SourceName = sourceName;
            Hint = hint;
            Community = community;
            NameId = nameId;
            PackNamespace = packNamespace;
            PackName = packName;
            NexusGame = nexusGame;
        }

        public CatalogKind Kind { get; }
        public string SourceName { get; }
        public string Hint { get; }
        public string Community { get; }
        public string NameId { get; }
        public string PackNamespace { get; }
        public string PackName { get; }
        public string NexusGame { get; }

        public bool NeedsSearchKey
        {
            get
            {
                return Kind == CatalogKind.ModIo || Kind == CatalogKind.CurseForge || Kind == CatalogKind.Nexus;
            }
        }

        public bool InstallsById
        {
            get
            {
                return Kind == CatalogKind.Reforger || Kind == CatalogKind.ModIo || Kind == CatalogKind.CurseForge;
            }
        }
    }

    public sealed class CatalogMod
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Author { get; set; }
        public string Version { get; set; }
        public string Side { get; set; }
        public string Summary { get; set; }
        public string PageUrl { get; set; }
        public string DownloadUrl { get; set; }
        public string Extra { get; set; }
    }

    public sealed class CatalogInstall
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Version { get; set; }
        public string Side { get; set; }
        public string Source { get; set; }
        public bool Enabled { get; set; }
        public List<string> Files { get; set; }
    }

    public sealed class CatalogSearchResult
    {
        public List<CatalogMod> Mods { get; set; }
        public int Page { get; set; }
        public bool HasMore { get; set; }
        public string Note { get; set; }
    }

    public static class ModCatalog
    {
        private static readonly Dictionary<string, CatalogGame> Games = new Dictionary<string, CatalogGame>
        {
            { GameServer.VTS.FullName, new CatalogGame(CatalogKind.VintageStory, "Vintage Story Mod DB", "Zip files go in data\\Mods and stay zipped. Client-only mods stay hidden unless you ask for them. Players are prompted to download server and universal mods.", null, null, null, null, null) },
            { GameServer.VALHEIM.FullName, new CatalogGame(CatalogKind.Thunderstore, "Thunderstore", "The first install adds the Valheim BepInEx pack, then plugin files go in BepInEx\\plugins. Many mods need the same files on each player's game. This catalog is community Thunderstore, not an official Iron Gate workshop.", "valheim", null, "denikson", "BepInExPack_Valheim", null) },
            { GameServer.ROR2.FullName, new CatalogGame(CatalogKind.Thunderstore, "Thunderstore", "The first install adds the Risk of Rain 2 BepInEx pack, then plugin files go in BepInEx\\plugins. Shared content mods need matching clients. The dedicated server build can lag the Steam client.", "riskofrain2", null, "bbepis", "BepInExPack", null) },
            { GameServer.ARMAREFORGER.FullName, new CatalogGame(CatalogKind.Reforger, "Arma Reforger Workshop", "Enabled ids are written to Configs\\server.json. The server downloads those workshop mods on the next start. Search uses a community index of the Bohemia Workshop. You can also paste a workshop id.", null, null, null, null, null) },
            { GameServer.MORDHAU.FullName, new CatalogGame(CatalogKind.ModIo, "mod.io", "Enabled ids are written as Mods= lines in Game.ini. The server downloads them on the next start. Search needs your own mod.io API key. You can still add a mod by its resource id without searching.", null, "mordhau", null, null, null) },
            { GameServer.ECO.FullName, new CatalogGame(CatalogKind.ModIo, "mod.io", "Enabled ids are written to SubscribedMods in Configs\\ModKit.eco. The server downloads them after it starts. Search needs your own mod.io API key. You can still add a mod by its resource id.", null, "eco", null, null, null) },
            { GameServer.ABIOTICFACTOR.FullName, new CatalogGame(CatalogKind.ModIo, "mod.io", "Enabled ids are added to the start line as -Mods=. Search needs your own mod.io API key. A personal mod.io token on the API keys tab lets the server keep downloaded mods and pull dependencies. You can still add a mod by its resource id.", null, "abiotic-factor", null, null, null) },
            { GameServer.ARKSA.FullName, new CatalogGame(CatalogKind.CurseForge, "CurseForge", "Enabled CurseForge project ids are added to the start line as -mods=. The server downloads them. Search needs your own CurseForge API key. You can still add a mod by its project id.", null, null, null, null, null) },
            { GameServer.SDTD.FullName, new CatalogGame(CatalogKind.Nexus, "Nexus Mods", "A downloaded zip is unpacked into Mods. Stock folders such as 0_TFP_Harmony stay. Search needs your own Nexus API key. Automatic download from Nexus works for a Premium account. A free account can still search, then place a downloaded zip with Install zip.", null, null, null, null, "7daystodie") }
        };

        public static bool TryGet(string serverGame, out CatalogGame game)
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
