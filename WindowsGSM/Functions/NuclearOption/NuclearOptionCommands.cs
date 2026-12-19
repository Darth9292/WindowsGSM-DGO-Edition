using System;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM.Functions.NuclearOption
{
    /// <summary>
    /// Turns a typed command into a Nuclear Option remote command.
    /// The dedicated server does not take console input. Stop still ends the process.
    /// </summary>
    static class NuclearOptionCommands
    {
        public static async Task<RconCommandResult> CommandAsync(string serverId, string command)
        {
            string cleaned = (command ?? string.Empty).Trim();
            if (cleaned.Length == 0)
            {
                return RconCommandResult.NotSent("Type a command first.");
            }

            if (IsShutdown(cleaned))
            {
                return RconCommandResult.NotSent("Nuclear Option has no remote shutdown. Stop ends the process.");
            }

            string name;
            string[] arguments;
            string problem = Parse(cleaned, out name, out arguments);
            if (problem != null)
            {
                return RconCommandResult.NotSent(problem);
            }

            if (name == "kick-player" || name == "banlist-add" || name == "banlist-remove" || name == "unkick-player")
            {
                if (arguments.Length == 0)
                {
                    return RconCommandResult.NotSent("That command needs a Steam ID or a player number from the player list.");
                }

                arguments[0] = await NuclearOptionRemote.ResolveSteamId(serverId, arguments[0]);
            }

            if (name == "banlist-reload")
            {
                RemoteReply reload = await NuclearOptionRemote.ReloadBansAsync(serverId);
                return FromReply(reload);
            }

            RemoteReply reply = await NuclearOptionRemote.SendForServer(serverId, name, arguments);
            return FromReply(reply);
        }

        public static async Task TrySay(string serverId, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            try
            {
                await NuclearOptionRemote.SendForServer(serverId, "send-chat-message", text.Trim());
            }
            catch (Exception)
            {
            }
        }

        public static string FormatPlayers(string body)
        {
            var lines = new StringBuilder();
            foreach (NuclearPlayer player in NuclearOptionRemote.ParsePlayers(body))
            {
                string index = string.IsNullOrWhiteSpace(player.PlayerIndex) || player.PlayerIndex == "0" ? "-" : player.PlayerIndex;
                lines.Append(index).Append(". ").Append(player.SteamId);
                if (!string.IsNullOrWhiteSpace(player.Faction))
                {
                    lines.Append(" — ").Append(player.Faction);
                }

                if (!string.IsNullOrWhiteSpace(player.ServerTag))
                {
                    lines.Append(" — ").Append(player.ServerTag);
                }

                lines.Append('\n');
            }

            return lines.ToString().TrimEnd();
        }

        public static bool IsShutdown(string command)
        {
            string value = (command ?? string.Empty).Trim();
            return value.Equals("#shutdown", StringComparison.OrdinalIgnoreCase)
                || value.Equals("shutdown", StringComparison.OrdinalIgnoreCase)
                || value.Equals("#stop", StringComparison.OrdinalIgnoreCase);
        }

        private static RconCommandResult FromReply(RemoteReply reply)
        {
            if (reply == null)
            {
                return RconCommandResult.NotSent("The remote command did not return a reply.");
            }

            return new RconCommandResult
            {
                Sent = reply.Ok || reply.Status > 0,
                Text = reply.Summary
            };
        }

        private static string Parse(string command, out string name, out string[] arguments)
        {
            name = null;
            arguments = new string[0];
            string[] parts = Split(command);
            if (parts.Length == 0)
            {
                return "Type a command first.";
            }

            string verb = parts[0];
            if (verb.StartsWith("#", StringComparison.Ordinal))
            {
                verb = verb.Substring(1);
            }

            if (EqualsAny(verb, "players", "get-player-list"))
            {
                name = "get-player-list";
                return null;
            }

            if (EqualsAny(verb, "say", "send-chat-message"))
            {
                string text = Rest(command, parts[0]);
                if (text.Length == 0)
                {
                    return "Usage: say <message>";
                }

                name = "send-chat-message";
                arguments = new[] { text };
                return null;
            }

            if (EqualsAny(verb, "kick", "kick-player"))
            {
                if (parts.Length < 2)
                {
                    return "Usage: kick <steam id or player#>";
                }

                name = "kick-player";
                arguments = new[] { parts[1] };
                return null;
            }

            if (EqualsAny(verb, "ban", "banlist-add"))
            {
                if (parts.Length < 2)
                {
                    return "Usage: ban <steam id or player#> [reason]";
                }

                name = "banlist-add";
                string reason = Rest(command, parts[0] + " " + parts[1]);
                arguments = reason.Length == 0 ? new[] { parts[1] } : new[] { parts[1], reason };
                return null;
            }

            if (EqualsAny(verb, "unban", "banlist-remove"))
            {
                if (parts.Length < 2)
                {
                    return "Usage: unban <steam id>";
                }

                name = "banlist-remove";
                arguments = new[] { parts[1] };
                return null;
            }

            if (EqualsAny(verb, "unkick", "unkick-player"))
            {
                if (parts.Length < 2)
                {
                    return "Usage: unkick <steam id or player#>";
                }

                name = "unkick-player";
                arguments = new[] { parts[1] };
                return null;
            }

            if (EqualsAny(verb, "reload", "reload-config"))
            {
                name = "reload-config";
                return null;
            }

            if (EqualsAny(verb, "reloadbans", "reload-bans", "banlist-reload"))
            {
                name = "banlist-reload";
                return null;
            }

            if (verb.IndexOf('-') >= 0)
            {
                name = verb;
                if (parts.Length == 1)
                {
                    return null;
                }

                arguments = new string[parts.Length - 1];
                Array.Copy(parts, 1, arguments, 0, arguments.Length);
                if (name == "send-chat-message" || name == "set-mission-rotation")
                {
                    arguments = new[] { Rest(command, parts[0]) };
                }

                return null;
            }

            return "Unknown Nuclear Option command. Try players, say, kick, ban, unban, reload-config, or a remote command name such as get-mission.";
        }

        private static string[] Split(string command)
        {
            return command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static string Rest(string command, string head)
        {
            string text = command.Trim();
            if (text.Length <= head.Length)
            {
                return string.Empty;
            }

            return text.Substring(head.Length).Trim();
        }

        private static bool EqualsAny(string value, params string[] names)
        {
            foreach (string name in names)
            {
                if (value.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
