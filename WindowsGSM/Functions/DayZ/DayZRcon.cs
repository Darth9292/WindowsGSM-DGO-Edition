using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class RconCommandResult
    {
        public bool Sent;
        public string Text;

        public static RconCommandResult NotSent(string text)
        {
            return new RconCommandResult { Sent = false, Text = text ?? string.Empty };
        }
    }

    public sealed class RconPlayer
    {
        public int Slot { get; set; }
        public string Name { get; set; }
        public string Ping { get; set; }
        public string Address { get; set; }
        public string Guid { get; set; }
    }

    public sealed class RconBan
    {
        public int Slot { get; set; }
        public string Identity { get; set; }
        public string TimeLeft { get; set; }
        public string Reason { get; set; }
    }

    public static class DayZRcon
    {
        private static readonly Regex PlayerLine = new Regex(
            @"^\s*\[?(\d+)\]?\s+(\d{1,3}(?:\.\d{1,3}){3}:\d+)\s+(-?\d+)\s+([0-9a-fA-F]{32})(?:\s*\([^)]*\))?\s*(.*)$",
            RegexOptions.Compiled);

        private static readonly Regex BanLine = new Regex(
            @"^\s*\[?(\d+)\]?\s+([0-9a-fA-F]{32}|\d{1,3}(?:\.\d{1,3}){3})\s+(\S+)\s*(.*)$",
            RegexOptions.Compiled);

        public static string Clean(string command)
        {
            string one = (command ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            if (one.Length > 400)
            {
                one = one.Substring(0, 400);
            }

            return one;
        }

        public static string RejectReason(string command)
        {
            if (string.IsNullOrWhiteSpace(command))
            {
                return "Type a command.";
            }

            string first = command.Split(new[] { ' ' }, 2)[0];
            if (first.Equals("RConPassword", StringComparison.OrdinalIgnoreCase)
                || first.Equals("RConPort", StringComparison.OrdinalIgnoreCase)
                || first.Equals("RConIP", StringComparison.OrdinalIgnoreCase))
            {
                return "That setting stays in BEServer_x64.cfg. Change it there, then restart the server.";
            }

            return null;
        }

        public static bool IsShutdown(string command)
        {
            return string.Equals(Clean(command), "#shutdown", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsRestart(string command)
        {
            return Word(command).Equals("#restart", StringComparison.OrdinalIgnoreCase);
        }

        public static bool TryMaxPing(string serverId, string command, out string message)
        {
            message = null;
            if (!Word(command).Equals("maxping", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string rest = AfterWord(command);
            ServerToolsOptions options = ServerToolsOptions.Load(serverId);
            if (rest.Length == 0)
            {
                message = options.MaxPing > 0
                    ? "Players over " + options.MaxPing + " ping are kicked. DayZ ignores BattlEye's MaxPing command, so this check does it."
                    : "Max ping is off. Send maxping and a number, such as maxping 200. 0 turns it off.";
                return true;
            }

            string number = rest.Split(new[] { ' ' }, 2)[0];
            int value;
            if (number.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                value = 0;
            }
            else if (!int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) || value < 0 || value > 9999)
            {
                message = "Use maxping and a number from 0 to 9999. 0 turns it off.";
                return true;
            }

            options.MaxPing = value;
            options.Save(serverId);
            message = value == 0
                ? "Max ping is off."
                : "Players over " + value.ToString(CultureInfo.InvariantCulture) + " ping will be kicked. The list is checked about every 20 seconds. A ping that has not come in yet is left alone.";
            return true;
        }

        public static bool TryLiveCommand(string command, out string rewritten, out string note)
        {
            rewritten = command;
            note = null;
            if (Word(command).Equals("#kick", StringComparison.OrdinalIgnoreCase))
            {
                rewritten = "kick " + AfterWord(command);
                rewritten = rewritten.Trim();
                return true;
            }

            if (!Word(command).Equals("#exec", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string rest = AfterWord(command);
            if (Word(rest).Equals("kick", StringComparison.OrdinalIgnoreCase))
            {
                rewritten = ("kick " + AfterWord(rest)).Trim();
                return true;
            }

            if (!Word(rest).Equals("ban", StringComparison.OrdinalIgnoreCase))
            {
                note = "DayZ does not run that #exec command. kick and ban are the commands that remove a player.";
                return false;
            }

            string banArgs = AfterWord(rest);
            string player = Word(banArgs);
            int slot;
            if (!int.TryParse(player, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot) || slot < 0)
            {
                note = "DayZ does not apply #exec ban. Use ban, the player number, the minutes, and a reason. 0 minutes is permanent.";
                return false;
            }

            string afterPlayer = AfterWord(banArgs);
            string minutesWord = Word(afterPlayer);
            int minutes;
            string reason;
            if (int.TryParse(minutesWord, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) && minutes >= 0)
            {
                reason = AfterWord(afterPlayer);
            }
            else
            {
                minutes = 0;
                reason = afterPlayer;
            }

            rewritten = "ban " + slot.ToString(CultureInfo.InvariantCulture) + " " + minutes.ToString(CultureInfo.InvariantCulture) + (reason.Length == 0 ? string.Empty : " " + reason);
            return true;
        }

        public static RconPlayer HighestPing(List<RconPlayer> players, int maxPing)
        {
            RconPlayer worst = null;
            int worstPing = maxPing;
            if (players == null)
            {
                return null;
            }

            foreach (RconPlayer player in players)
            {
                int ping;
                if (!int.TryParse(player.Ping, NumberStyles.Integer, CultureInfo.InvariantCulture, out ping) || ping <= worstPing)
                {
                    continue;
                }

                worst = player;
                worstPing = ping;
            }

            return worst;
        }

        private static string Word(string command)
        {
            string text = (command ?? string.Empty).Trim();
            int space = text.IndexOf(' ');
            return space < 0 ? text : text.Substring(0, space);
        }

        private static string AfterWord(string command)
        {
            string text = (command ?? string.Empty).Trim();
            int space = text.IndexOf(' ');
            return space < 0 ? string.Empty : text.Substring(space + 1).Trim();
        }

        public static string Clip(string text, int max)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= max)
            {
                return text ?? string.Empty;
            }

            return text.Substring(0, max);
        }

        public static List<RconPlayer> ParsePlayers(string text)
        {
            var list = new List<RconPlayer>();
            foreach (string line in Lines(text))
            {
                Match match = PlayerLine.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                int slot;
                if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
                {
                    continue;
                }

                string name = match.Groups[5].Value.Trim();
                list.Add(new RconPlayer
                {
                    Slot = slot,
                    Address = match.Groups[2].Value,
                    Ping = match.Groups[3].Value,
                    Guid = match.Groups[4].Value,
                    Name = name.Length == 0 ? "(unnamed)" : name
                });
            }

            return list;
        }

        public static List<RconBan> ParseBans(string text)
        {
            var list = new List<RconBan>();
            foreach (string line in Lines(text))
            {
                Match match = BanLine.Match(line);
                if (!match.Success)
                {
                    continue;
                }

                int slot;
                if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out slot))
                {
                    continue;
                }

                list.Add(new RconBan
                {
                    Slot = slot,
                    Identity = match.Groups[2].Value,
                    TimeLeft = match.Groups[3].Value,
                    Reason = match.Groups[4].Value.Trim()
                });
            }

            return list;
        }

        private static IEnumerable<string> Lines(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                yield break;
            }

            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            foreach (string line in lines)
            {
                yield return line.TrimEnd();
            }
        }
    }
}
