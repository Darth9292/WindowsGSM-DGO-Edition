using System.Collections.Generic;

namespace WindowsGSM.Functions.Arma3
{
    public enum Arma3ValueKind
    {
        Text,
        Number,
        Bool01,
        BoolTF,
        Choice,
        Motd,
        Mission,
        GamePort,
        Network
    }

    public sealed class Arma3Setting
    {
        public string Key;
        public string Group;
        public string Label;
        public string Description;
        public string Example;
        public Arma3ValueKind Kind;
        public bool InStockExample;
        public bool Quoted;
        public string[] Choices;

        public static IReadOnlyList<Arma3Setting> All { get; } = Build();

        private static List<Arma3Setting> Build()
        {
            var list = new List<Arma3Setting>();

            void Add(string group, string key, string label, string description, string example, Arma3ValueKind kind, bool inStock, bool quoted, params string[] choices)
            {
                list.Add(new Arma3Setting
                {
                    Group = group,
                    Key = key,
                    Label = label,
                    Description = description,
                    Example = example,
                    Kind = kind,
                    InStockExample = inStock,
                    Quoted = quoted,
                    Choices = choices
                });
            }

            const string ports = "Ports";
            Add(ports, "gamePort", "Game port (-port)", "The UDP port players connect on. Steam query is the next port, Steam master is two above, and BattlEye traffic is four above. A second server steps six ports ahead so those five ports plus RCon do not overlap. Restart to apply.", "2302", Arma3ValueKind.GamePort, false, false);

            const string name = "Name and access";
            Add(name, "hostname", "Server name", "The name in the server browser.", "My Arma 3 Server", Arma3ValueKind.Text, true, true);
            Add(name, "password", "Join password", "Empty means the server is public. The official example leaves this line out.", "", Arma3ValueKind.Text, true, true);
            Add(name, "passwordAdmin", "Admin password", "In game, #login followed by this password makes you admin. It is written once when the server is created. The same value is in configs\\arma3-admin.txt.", "", Arma3ValueKind.Text, true, true);
            Add(name, "serverCommandPassword", "Script admin password", "Password for serverCommand from a mission. Leave it empty unless a mission needs it.", "", Arma3ValueKind.Text, false, true);
            Add(name, "maxPlayers", "Max players", "Slot count, including a headless client. The mission's own role count can still cap it lower. This is the same number as Edit Config.", "40", Arma3ValueKind.Number, true, false);
            Add(name, "persistent", "Keep the mission running", "1 keeps the mission going after the last player leaves. The official example turns this on.", "1", Arma3ValueKind.Bool01, true, false);
            Add(name, "loopback", "LAN only", "1 hides the server from the internet list and only allows connections from this machine.", "0", Arma3ValueKind.Bool01, false, false);
            Add(name, "upnp", "UPnP port mapping", "1 asks the router to open the ports. A blocked router can stall startup for several minutes.", "0", Arma3ValueKind.Bool01, false, false);

            const string voice = "Voice";
            Add(voice, "disableVoN", "Disable voice", "1 turns off in-game voice. The official example leaves voice on.", "0", Arma3ValueKind.Bool01, true, false);
            Add(voice, "vonCodecQuality", "Voice quality", "1 to 30. 1-10 is narrow, 11-20 is wide, 21-30 is ultra-wide. Higher uses more bandwidth. The official example uses 10.", "10", Arma3ValueKind.Number, true, false);
            Add(voice, "vonCodec", "Voice codec", "0 is the older Speex codec. 1 is Opus. The engine default is 1.", "1", Arma3ValueKind.Choice, false, false, "0", "1");

            const string vote = "Voting";
            Add(vote, "voteMissionPlayers", "Players before the mission vote", "How many people have to be connected before the mission screen appears, when this file has not already picked a mission.", "1", Arma3ValueKind.Number, true, false);
            Add(vote, "voteThreshold", "Vote threshold", "Fraction of players needed to pass a vote. 0.33 is one third. 9999 disables voting. The official example uses 0.33.", "0.33", Arma3ValueKind.Text, true, false);

            const string motd = "Welcome message";
            Add(motd, "motd", "Message of the day", "One line per row. The official example includes a welcome line.", "", Arma3ValueKind.Motd, true, true);
            Add(motd, "motdInterval", "Seconds between lines", "How long each welcome line stays up.", "5", Arma3ValueKind.Number, true, false);

            const string mission = "Mission";
            Add(mission, "template", "Mission", "The mission file in mpmissions, without .pbo. The official co-op mission that ships with the server is MP_COOP_m01.Altis. This is the same mission as the Map box. A rotation with more than one mission is left alone on start.", "MP_COOP_m01.Altis", Arma3ValueKind.Mission, true, true);
            Add(mission, "difficulty", "Difficulty", "Recruit, Regular, Veteran, or Custom. The official example uses Regular. A mission rotation can override this.", "Regular", Arma3ValueKind.Choice, true, true, "Recruit", "Regular", "Veteran", "Custom");
            Add(mission, "forcedDifficulty", "Force difficulty", "Pins a difficulty even when the mission cycle does not. Empty leaves the mission's own difficulty.", "", Arma3ValueKind.Choice, false, true, "", "Recruit", "Regular", "Veteran", "Custom");
            Add(mission, "autoSelectMission", "Auto-select the next mission", "Starts the next mission and waits in role select, so the browser can show the mission. The official example leaves this off.", "false", Arma3ValueKind.BoolTF, false, false);
            Add(mission, "randomMissionOrder", "Random mission order", "Picks the next mission at random from the rotation.", "false", Arma3ValueKind.BoolTF, false, false);
            Add(mission, "skipLobby", "Skip the lobby", "Sends a joining player past role selection when the mission itself does not say otherwise.", "false", Arma3ValueKind.BoolTF, false, false);

            const string rules = "Rules";
            Add(rules, "drawingInMap", "Map drawing", "False stops players drawing on the map. The engine default is true. The official example does not set it.", "true", Arma3ValueKind.BoolTF, false, false);
            Add(rules, "MaxPing", "Max ping", "Kick a player above this ping. -1 means off.", "-1", Arma3ValueKind.Number, false, false);
            Add(rules, "MaxPacketLoss", "Max packet loss", "Kick a player above this packet loss. -1 means off.", "-1", Arma3ValueKind.Number, false, false);
            Add(rules, "MaxDesync", "Max desync", "Kick a player above this desync. -1 means off.", "-1", Arma3ValueKind.Number, false, false);
            Add(rules, "DisconnectTimeout", "Disconnect timeout (seconds)", "How long to wait after traffic stops before dropping a player. The engine default is 15. Range 1 to 90.", "15", Arma3ValueKind.Number, false, false);
            Add(rules, "kickDuplicate", "Kick duplicate ids", "1 kicks a second player who has the same id. The official example turns this on.", "1", Arma3ValueKind.Bool01, true, false);
            Add(rules, "requiredBuild", "Minimum build", "Clients older than this build cannot join. 0 means any build.", "0", Arma3ValueKind.Number, false, false);

            const string integrity = "Integrity";
            Add(integrity, "BattlEye", "BattlEye", "1 runs BattlEye. Leave this on for a public server. The official example turns it on.", "1", Arma3ValueKind.Bool01, true, false);
            Add(integrity, "verifySignatures", "Verify signatures", "2 refuses unsigned or unknown mods. The official example uses 2.", "2", Arma3ValueKind.Choice, true, false, "0", "2");
            Add(integrity, "allowedFilePatching", "File patching", "0 blocks file-patching clients. 1 allows a headless client. 2 allows everyone. The official example uses 1 so a headless client can connect.", "1", Arma3ValueKind.Choice, true, false, "0", "1", "2");
            Add(integrity, "equalModRequired", "Exact mod list", "1 requires the player's -mod line to match the server. Outdated, and off unless you set it.", "0", Arma3ValueKind.Bool01, false, false);
            Add(integrity, "statisticsEnabled", "Analytics", "0 opts this server out of Arma 3 analytics. The engine default is 1.", "1", Arma3ValueKind.Bool01, false, false);

            const string log = "Logging";
            Add(log, "timeStampFormat", "RPT timestamps", "none, short, or full. The official example uses short.", "short", Arma3ValueKind.Choice, true, true, "none", "short", "full");
            Add(log, "logFile", "Console log file", "Writes the server console into this file beside the other logs. The official example uses server_console.log.", "server_console.log", Arma3ValueKind.Text, true, true);
            Add(log, "enablePlayerDiag", "Player network log", "1 logs bandwidth and desync every 60 seconds.", "0", Arma3ValueKind.Bool01, false, false);
            Add(log, "idleFPSLimit", "Idle FPS cap", "Caps the frame rate when nobody is connected. 5 to 60. The engine default is 30.", "30", Arma3ValueKind.Number, false, false);

            const string events = "Events";
            Add(events, "onUserConnected", "On connect", "Script command when a player connects. Empty runs nothing.", "", Arma3ValueKind.Text, true, true);
            Add(events, "onUserDisconnected", "On disconnect", "Script command when a player leaves.", "", Arma3ValueKind.Text, true, true);
            Add(events, "doubleIdDetected", "On duplicate id", "Script command when two players share an id.", "", Arma3ValueKind.Text, true, true);
            Add(events, "onUnsignedData", "On unsigned data", "The official example kicks that player.", "kick (_this select 0)", Arma3ValueKind.Text, true, true);
            Add(events, "onHackedData", "On tampered data", "The official example kicks that player.", "kick (_this select 0)", Arma3ValueKind.Text, true, true);

            const string network = "Network (basic.cfg)";
            Add(network, "MinBandwidth", "Minimum bandwidth", "The official basic.cfg example. Left alone after the file is created, unless you change it here.", "800000", Arma3ValueKind.Network, true, false);
            Add(network, "MaxBandwidth", "Maximum bandwidth", "The official basic.cfg example.", "25000000", Arma3ValueKind.Network, true, false);
            Add(network, "MaxMsgSend", "Max messages per frame", "The official example uses 384. The engine default is 128, and a value the machine cannot keep up with causes desync.", "384", Arma3ValueKind.Network, true, false);
            Add(network, "MaxSizeGuaranteed", "Guaranteed packet size", "The official basic.cfg example.", "512", Arma3ValueKind.Network, true, false);
            Add(network, "MaxSizeNonguaranteed", "Unguaranteed packet size", "The official basic.cfg example.", "256", Arma3ValueKind.Network, true, false);
            Add(network, "MinErrorToSend", "Minimum error to send", "The official basic.cfg example.", "0.003", Arma3ValueKind.Network, true, false);
            Add(network, "MaxCustomFileSize", "Max custom file size", "The official basic.cfg example.", "100000", Arma3ValueKind.Network, true, false);
            Add(network, "steamProtocolMaxDataSize", "Steam query packet size", "In server.cfg, not basic.cfg. Raising it past 1024 can fragment UDP packets. It also lets a long mod list show in the launcher.", "1024", Arma3ValueKind.Number, false, false);
            return list;
        }
    }
}
