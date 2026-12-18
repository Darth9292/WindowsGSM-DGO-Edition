using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZClassic
{
    /// <summary>
    /// The Arma 2 server.cfg lines the classic tools edit.
    /// A start rewrites that file, so the same list decides what a restart keeps.
    /// </summary>
    internal static class ClassicSettings
    {
        internal enum Kind
        {
            Text,
            Number,
            Decimal,
            Bool,
            Motd,
            Script,
            Port
        }

        internal sealed class Item
        {
            public string Key;
            public string Group;
            public string Label;
            public string Description;
            public Kind Kind;
            public bool StockMod;
            public bool StockEpoch;
            public string ModDefault;
            public string EpochDefault;

            public bool Stock(bool epoch)
            {
                return epoch ? StockEpoch : StockMod;
            }

            public string Fallback(bool epoch)
            {
                return epoch ? EpochDefault : ModDefault;
            }
        }

        public static IReadOnlyList<Item> All { get; } = Build();

        public static Item Find(string key)
        {
            foreach (Item item in All)
            {
                if (item.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            return null;
        }

        public static string Compose(bool epoch, string existing, string hostname, int slots, int port, int query, string admin, string missionFallback, IDictionary<string, string> overlay, bool reset)
        {
            hostname = Clean(hostname);
            if (hostname.Length == 0)
            {
                hostname = epoch ? "DayZ Epoch" : "DayZ Mod";
            }

            admin = Clean(admin);
            var text = new StringBuilder();
            Quote(text, "hostname", hostname);
            Quote(text, "password", Value(epoch, "password", existing, overlay, reset) ?? string.Empty);
            Quote(text, "passwordAdmin", Admin(epoch, existing, overlay, reset, admin));
            Number(text, "maxPlayers", slots.ToString(CultureInfo.InvariantCulture));
            string steamKey = epoch ? "steamport" : "steamPort";
            string queryKey = epoch ? "steamqueryport" : "steamQueryPort";
            Number(text, steamKey, (port + 2).ToString(CultureInfo.InvariantCulture));
            Number(text, queryKey, query.ToString(CultureInfo.InvariantCulture));

            if (epoch)
            {
                text.AppendLine();
                Motd(text, epoch, existing, overlay, reset);
                Number(text, "motdInterval", Int(epoch, "motdInterval", existing, overlay, reset, "0"));
                text.AppendLine();
                Quote(text, "logFile", Or(Value(epoch, "logFile", existing, overlay, reset), "server_log.txt"));
                Number(text, "voteThreshold", Decimal(epoch, "voteThreshold", existing, overlay, reset, "2"));
                Number(text, "voteMissionPlayers", Int(epoch, "voteMissionPlayers", existing, overlay, reset, "999"));
                Quote(text, "timeStampFormat", Or(Value(epoch, "timeStampFormat", existing, overlay, reset), "short"));
                text.AppendLine();
                Number(text, "vonCodecQuality", Int(epoch, "vonCodecQuality", existing, overlay, reset, "11"));
                Number(text, "disableVoN", Int(epoch, "disableVoN", existing, overlay, reset, "0"));
                Number(text, "kickduplicate", Int(epoch, "kickduplicate", existing, overlay, reset, "1"));
                Number(text, "verifySignatures", Int(epoch, "verifySignatures", existing, overlay, reset, "2"));
                Number(text, "persistent", Int(epoch, "persistent", existing, overlay, reset, "1"));
                Number(text, "BattlEye", Int(epoch, "BattlEye", existing, overlay, reset, "1"));
                OptionalNumber(text, epoch, "equalModRequired", existing, overlay, reset);
                Quote(text, "doubleIdDetected", Value(epoch, "doubleIdDetected", existing, overlay, reset) ?? string.Empty);
                text.AppendLine();
                Quote(text, "onUserConnected", Value(epoch, "onUserConnected", existing, overlay, reset) ?? string.Empty);
                Quote(text, "onUserDisconnected", Value(epoch, "onUserDisconnected", existing, overlay, reset) ?? string.Empty);
                Quote(text, "onUnsignedData", Or(Value(epoch, "onUnsignedData", existing, overlay, reset), "kick (_this select 0)"));
                Quote(text, "onHackedData", Or(Value(epoch, "onHackedData", existing, overlay, reset), "kick (_this select 0)"));
                Quote(text, "onDifferentData", Value(epoch, "onDifferentData", existing, overlay, reset) ?? string.Empty);
                text.AppendLine();
                Quote(text, "regularCheck", Value(epoch, "regularCheck", existing, overlay, reset) ?? string.Empty);
                Number(text, "requiredBuild", Int(epoch, "requiredBuild", existing, overlay, reset, "144629"));
            }
            else
            {
                Number(text, "verifySignatures", Int(epoch, "verifySignatures", existing, overlay, reset, "2"));
                Number(text, "BattlEye", Int(epoch, "BattlEye", existing, overlay, reset, "1"));
                Number(text, "disableVoN", Int(epoch, "disableVoN", existing, overlay, reset, "0"));
                Number(text, "vonCodecQuality", Int(epoch, "vonCodecQuality", existing, overlay, reset, "10"));
                Number(text, "persistent", Int(epoch, "persistent", existing, overlay, reset, "1"));
                Motd(text, epoch, existing, overlay, reset);
                Number(text, "motdInterval", Int(epoch, "motdInterval", existing, overlay, reset, "0"));
                Optional(text, epoch, "logFile", existing, overlay, reset, true);
                Optional(text, epoch, "voteThreshold", existing, overlay, reset, false);
                Optional(text, epoch, "voteMissionPlayers", existing, overlay, reset, false);
                Optional(text, epoch, "timeStampFormat", existing, overlay, reset, true);
                Optional(text, epoch, "kickduplicate", existing, overlay, reset, false);
                Optional(text, epoch, "equalModRequired", existing, overlay, reset, false);
                Optional(text, epoch, "doubleIdDetected", existing, overlay, reset, true);
                Optional(text, epoch, "onUserConnected", existing, overlay, reset, true);
                Optional(text, epoch, "onUserDisconnected", existing, overlay, reset, true);
                Optional(text, epoch, "onUnsignedData", existing, overlay, reset, true);
                Optional(text, epoch, "onHackedData", existing, overlay, reset, true);
                Optional(text, epoch, "onDifferentData", existing, overlay, reset, true);
                Optional(text, epoch, "regularCheck", existing, overlay, reset, true);
                string build = Value(epoch, "requiredBuild", existing, overlay, reset);
                if (!string.IsNullOrWhiteSpace(build))
                {
                    Number(text, "requiredBuild", build);
                }
            }

            string mission = Mission(epoch, existing, overlay, reset, missionFallback);
            mission = ClassToken(mission);
            string difficulty = Value(epoch, "difficulty", existing, overlay, reset);
            text.AppendLine("class Missions");
            text.AppendLine("{");
            text.AppendLine(epoch ? "    class Mission1" : "    class DayZ");
            text.AppendLine("    {");
            text.Append("        template = \"").Append(mission).AppendLine("\";");
            if (epoch || !string.IsNullOrWhiteSpace(difficulty))
            {
                if (string.IsNullOrWhiteSpace(difficulty))
                {
                    difficulty = "veteran";
                }

                text.Append("        difficulty = \"").Append(ClassToken(difficulty)).AppendLine("\";");
            }

            text.AppendLine("    };");
            text.AppendLine("};");
            return text.ToString();
        }

        private static void Optional(StringBuilder text, bool epoch, string key, string existing, IDictionary<string, string> overlay, bool reset, bool quoted)
        {
            string value = Value(epoch, key, existing, overlay, reset);
            if (value == null)
            {
                return;
            }

            if (quoted)
            {
                Quote(text, key, value);
            }
            else if (Find(key) != null && Find(key).Kind == Kind.Decimal)
            {
                string rendered = Decimal(epoch, key, existing, overlay, reset, Find(key).Fallback(epoch) ?? "2");
                if (!Regex.IsMatch(rendered, @"^\d+(\.\d+)?$"))
                {
                    return;
                }

                Number(text, key, rendered);
            }
            else
            {
                Number(text, key, value);
            }
        }

        private static void OptionalNumber(StringBuilder text, bool epoch, string key, string existing, IDictionary<string, string> overlay, bool reset)
        {
            string value = Value(epoch, key, existing, overlay, reset);
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            Number(text, key, value);
        }

        private static void Motd(StringBuilder text, bool epoch, string existing, IDictionary<string, string> overlay, bool reset)
        {
            string body = Value(epoch, "motd", existing, overlay, reset);
            var parts = new List<string>();
            foreach (string raw in (body ?? string.Empty).Replace("\r", string.Empty).Split('\n'))
            {
                string line = Clean(raw);
                if (line.Length > 0)
                {
                    parts.Add("\"" + line + "\"");
                }
            }

            if (parts.Count == 0)
            {
                parts.Add(epoch ? "\"DayZ Epoch\"" : "\"DayZ Mod\"");
                if (epoch)
                {
                    parts.Add("\"Have fun!\"");
                }
            }

            text.AppendLine("motd[] = {" + string.Join(",", parts.ToArray()) + "};");
        }

        private static string Mission(bool epoch, string existing, IDictionary<string, string> overlay, bool reset, string missionFallback)
        {
            string stock = epoch ? "DayZ_Epoch_11.Chernarus" : "dayz.chernarus";
            if (reset)
            {
                return stock;
            }

            if (overlay != null && overlay.ContainsKey("template"))
            {
                string chosen = overlay["template"] ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(chosen))
                {
                    return chosen;
                }
            }

            string current = ClassicServer.ReadValue(existing, "template");
            if (!string.IsNullOrWhiteSpace(current))
            {
                return current;
            }

            if (!string.IsNullOrWhiteSpace(missionFallback))
            {
                return missionFallback;
            }

            return stock;
        }

        private static string Admin(bool epoch, string existing, IDictionary<string, string> overlay, bool reset, string secret)
        {
            string value = Value(epoch, "passwordAdmin", existing, overlay, reset);
            if (string.IsNullOrWhiteSpace(value))
            {
                value = secret;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                value = "changeme";
            }

            return Clean(value);
        }

        private static string Int(bool epoch, string key, string existing, IDictionary<string, string> overlay, bool reset, string fallback)
        {
            string value = Value(epoch, key, existing, overlay, reset);
            int number;
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number))
            {
                return fallback;
            }

            return number.ToString(CultureInfo.InvariantCulture);
        }

        private static string Decimal(bool epoch, string key, string existing, IDictionary<string, string> overlay, bool reset, string fallback)
        {
            string value = Value(epoch, key, existing, overlay, reset);
            if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value.Trim(), @"^\d+(\.\d+)?$"))
            {
                return fallback;
            }

            return value.Trim();
        }

        private static string Value(bool epoch, string key, string existing, IDictionary<string, string> overlay, bool reset)
        {
            Item item = Find(key);
            bool stock = item == null || item.Stock(epoch);
            string fallback = item == null ? string.Empty : item.Fallback(epoch);
            if (reset)
            {
                return stock ? (fallback ?? string.Empty) : null;
            }

            if (overlay != null && overlay.ContainsKey(key))
            {
                string chosen = overlay[key] ?? string.Empty;
                if (chosen.Length == 0 && !stock)
                {
                    return null;
                }

                return chosen;
            }

            string current = key.Equals("motd", StringComparison.OrdinalIgnoreCase)
                ? MotdText(existing)
                : ClassicServer.ReadValue(existing, key);
            if (current != null)
            {
                return current;
            }

            return stock ? (fallback ?? string.Empty) : null;
        }

        private static string MotdText(string path)
        {
            string text = ClassicServer.ReadMotd(path);
            if (string.IsNullOrEmpty(text))
            {
                return ClassicServer.ReadValue(path, "motd[]") == null && ClassicServer.ReadValue(path, "motd") == null
                    ? null
                    : string.Empty;
            }

            return text;
        }

        private static string Or(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }

        private static string Clean(string value)
        {
            return (value ?? string.Empty).Replace("\"", string.Empty).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
        }

        private static string ClassToken(string value)
        {
            return Clean(value).Replace("{", string.Empty).Replace("}", string.Empty).Replace(";", string.Empty).Trim();
        }

        private static void Quote(StringBuilder text, string key, string value)
        {
            text.Append(key).Append(" = \"").Append(Clean(value)).AppendLine("\";");
        }

        private static void Number(StringBuilder text, string key, string value)
        {
            text.Append(key).Append(" = ").Append(value).AppendLine(";");
        }

        private static List<Item> Build()
        {
            var list = new List<Item>();

            void Add(string group, string key, string label, string description, Kind kind, bool stockMod, string modDefault, bool stockEpoch, string epochDefault)
            {
                list.Add(new Item
                {
                    Group = group,
                    Key = key,
                    Label = label,
                    Description = description,
                    Kind = kind,
                    StockMod = stockMod,
                    ModDefault = modDefault,
                    StockEpoch = stockEpoch,
                    EpochDefault = epochDefault
                });
            }

            const string ports = "Ports";
            Add(ports, "gamePort", "Game port", "The port players connect to. It is the -port launch parameter, and it is the port WindowsGSM stores for this server. Query becomes this plus 1 and Steam plus 2. BattlEye RCon uses this same port. Arma 2 ignores a different query port. Restart to apply.", Kind.Port, false, "2302", false, "2302");

            const string name = "Name and access";
            Add(name, "hostname", "Server name", "The name in the server browser. The same name is stored for this server in WindowsGSM.", Kind.Text, true, "", true, "");
            Add(name, "password", "Join password", "Empty means the server is public.", Kind.Text, true, "", true, "");
            Add(name, "passwordAdmin", "Admin password", "In game, #login followed by this password. The same value is kept for BattlEye RCon.", Kind.Text, true, "", true, "");
            Add(name, "maxPlayers", "Max players", "Slot count. This is the same number WindowsGSM stores for this server.", Kind.Number, true, "50", true, "50");
            Add(name, "motd", "Message of the day", "One line per row. Written as motd[].", Kind.Motd, true, "", true, "");
            Add(name, "motdInterval", "MOTD interval (seconds)", "Gap between message lines. 0 shows the message once when a player joins.", Kind.Number, true, "0", true, "0");

            const string mission = "Mission";
            Add(mission, "template", "Mission", "The mission folder in MPMissions, without .pbo. The name is written in quotes. An unquoted name makes Arma stop with a semicolon error. This is the same mission as the Map box.", Kind.Text, true, "dayz.chernarus", true, "DayZ_Epoch_11.Chernarus");
            Add(mission, "difficulty", "Difficulty", "regular, veteran, or mercenary. Epoch stock is veteran. DayZ Mod leaves the line out until you set one.", Kind.Text, false, "", true, "veteran");
            Add(mission, "requiredBuild", "Minimum build", "Clients older than this build are refused. 144629 is the current Arma 2 OA build. DayZ Mod leaves the line out until you set one.", Kind.Number, false, "", true, "144629");

            const string rules = "Rules";
            Add(rules, "verifySignatures", "Verify signatures", "2 refuses a mod with no key. 0 turns the check off. The Mods tab writes this when you allow packs that have no key.", Kind.Number, true, "2", true, "2");
            Add(rules, "BattlEye", "BattlEye", "1 starts BattlEye. RCon and the kick and ban buttons need it.", Kind.Bool, true, "1", true, "1");
            Add(rules, "persistent", "Keep the mission running", "1 keeps the mission up after the last player leaves.", Kind.Bool, true, "1", true, "1");
            Add(rules, "disableVoN", "Disable voice", "1 turns off in-game voice.", Kind.Bool, true, "0", true, "0");
            Add(rules, "vonCodecQuality", "Voice quality", "0 to 10 is the useful range. Higher is clearer and uses more bandwidth.", Kind.Number, true, "10", true, "11");
            Add(rules, "kickduplicate", "Kick duplicate id", "1 kicks a second connection from the same player id. The key is lowercase kickduplicate.", Kind.Bool, false, "1", true, "1");
            Add(rules, "equalModRequired", "Exact mod list", "1 refuses a player whose mod list is not the same as the server's. 0 allows extra client mods.", Kind.Bool, false, "0", false, "0");
            Add(rules, "voteMissionPlayers", "Players before a mission vote", "How many players must be on before a mission vote can start. 999 keeps the current mission in place.", Kind.Number, false, "999", true, "999");
            Add(rules, "voteThreshold", "Vote yes share", "Share of votes that must be yes. The old Arma sample uses 0.33. A decimal is kept. When the line is missing, the stock file writes 2, so a mission vote does not pass.", Kind.Decimal, false, "2", true, "2");

            const string log = "Log and checks";
            Add(log, "logFile", "Console log file", "Where the server console log is written, next to the profile. The embedded console reads this file. server_log.txt is the usual name.", Kind.Text, true, "server_log.txt", true, "server_log.txt");
            Add(log, "timeStampFormat", "Log time format", "none, short, or full. Short is the stock Epoch value.", Kind.Text, false, "short", true, "short");
            Add(log, "doubleIdDetected", "Duplicate id command", "Command Arma runs when the same id is already on. Empty runs nothing.", Kind.Script, false, "", true, "");
            Add(log, "onUserConnected", "Player connected command", "Command Arma runs when a player finishes connecting. Empty runs nothing.", Kind.Script, false, "", true, "");
            Add(log, "onUserDisconnected", "Player left command", "Command Arma runs when a player leaves. Empty runs nothing.", Kind.Script, false, "", true, "");
            Add(log, "onUnsignedData", "Unsigned data command", "Command Arma runs when a mod file has no signature. Stock Epoch kicks that player.", Kind.Script, false, "kick (_this select 0)", true, "kick (_this select 0)");
            Add(log, "onHackedData", "Hacked data command", "Command Arma runs when a mod file does not match its signature. Stock Epoch kicks that player.", Kind.Script, false, "kick (_this select 0)", true, "kick (_this select 0)");
            Add(log, "onDifferentData", "Different data command", "Command Arma runs when a player's file differs. Empty runs nothing.", Kind.Script, false, "", true, "");
            Add(log, "regularCheck", "Repeat the signature check", "Command Arma runs on a timer to repeat the signature checks. Empty runs nothing.", Kind.Script, false, "", true, "");
            return list;
        }
    }
}
