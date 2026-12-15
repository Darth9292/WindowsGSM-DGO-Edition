namespace WindowsGSM.Functions.Workshop
{
    /// <summary>
    /// Steam Workshop is published against the game's client app id.
    /// Dedicated server app ids (the ones SteamCMD installs) are different.
    /// </summary>
    public sealed class WorkshopGame
    {
        public WorkshopGame(string workshopAppId, bool loginAnonymous, bool usesDayZLayout)
        {
            WorkshopAppId = workshopAppId;
            LoginAnonymous = loginAnonymous;
            UsesDayZLayout = usesDayZLayout;
        }

        public string WorkshopAppId { get; }
        public bool LoginAnonymous { get; }
        public bool UsesDayZLayout { get; }
    }

    public static class WorkshopCatalog
    {
        private static readonly System.Collections.Generic.Dictionary<string, WorkshopGame> Games = new System.Collections.Generic.Dictionary<string, WorkshopGame>
        {
            { GameServer.DAYZ.FullName, new WorkshopGame("221100", false, true) },
            { GameServer.ARKSE.FullName, new WorkshopGame("346110", true, false) },
            { GameServer.RUST.FullName, new WorkshopGame("252490", true, false) },
            { GameServer.UNT.FullName, new WorkshopGame("304930", true, false) },
            { GameServer.CE.FullName, new WorkshopGame("440900", true, false) },
            { GameServer.SE.FullName, new WorkshopGame("244850", true, false) },
            { GameServer.SDTD.FullName, new WorkshopGame("251570", true, false) },
            { GameServer.SQ.FullName, new WorkshopGame("393380", true, false) },
            { GameServer.GMOD.FullName, new WorkshopGame("4000", true, false) },
            { GameServer.L4D2.FullName, new WorkshopGame("550", true, false) },
            { GameServer.TF2.FullName, new WorkshopGame("440", true, false) },
            { GameServer.CSGO.FullName, new WorkshopGame("730", true, false) },
            { GameServer.CSS.FullName, new WorkshopGame("240", true, false) },
            { GameServer.INS.FullName, new WorkshopGame("222880", true, false) },
            { GameServer.INSS.FullName, new WorkshopGame("581320", true, false) },
            { GameServer.NMRIH.FullName, new WorkshopGame("224260", true, false) },
            { GameServer.DODS.FullName, new WorkshopGame("300", true, false) },
            { GameServer.HL2DM.FullName, new WorkshopGame("320", true, false) },
            { GameServer.MORDHAU.FullName, new WorkshopGame("629760", true, false) },
            { GameServer.NUCLEAROPTION.FullName, new WorkshopGame("2168680", true, false) },
            { GameServer.PROJECTZOMBOID.FullName, new WorkshopGame("108600", true, false) },
            { GameServer.BELLWRIGHT.FullName, new WorkshopGame("1812450", true, false) },
            { GameServer.ARMA3.FullName, new WorkshopGame("107410", false, true) }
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
