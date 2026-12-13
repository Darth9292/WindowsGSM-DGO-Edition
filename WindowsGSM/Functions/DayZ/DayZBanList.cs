using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZBan
    {
        public string SteamId;
        public string Reason;
    }

    public static class DayZBanList
    {
        public static string BanFile(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            var config = new ServerConfig(serverId);
            string profiles = DayZLaunchLine.Value(config.ServerParam, "profiles");
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                string folder = Path.IsPathRooted(profiles) ? profiles : Path.Combine(root, profiles);
                string inProfiles = Path.Combine(folder, "ban.txt");
                if (File.Exists(inProfiles))
                {
                    return inProfiles;
                }
            }

            string besideServer = Path.Combine(root, "ban.txt");
            if (File.Exists(besideServer))
            {
                return besideServer;
            }

            foreach (string name in new[] { "profiles", "profile" })
            {
                string candidate = Path.Combine(root, name, "ban.txt");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            if (!string.IsNullOrWhiteSpace(profiles))
            {
                string folder = Path.IsPathRooted(profiles) ? profiles : Path.Combine(root, profiles);
                Directory.CreateDirectory(folder);
                return Path.Combine(folder, "ban.txt");
            }

            return besideServer;
        }

        public static List<DayZBan> Load(string serverId)
        {
            var bans = new List<DayZBan>();
            string path = BanFile(serverId);
            if (!File.Exists(path))
            {
                return bans;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#"))
                {
                    continue;
                }

                Match match = Regex.Match(line, @"^(\d{17})(?:\s*//\s*(.*))?$");
                if (!match.Success)
                {
                    continue;
                }

                bans.Add(new DayZBan
                {
                    SteamId = match.Groups[1].Value,
                    Reason = match.Groups[2].Success ? match.Groups[2].Value.Trim() : string.Empty
                });
            }

            return bans;
        }

        public static void Save(string serverId, IList<DayZBan> bans)
        {
            string path = BanFile(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>
            {
                "// DayZ ban.txt. A banned player who is already connected stays until the next restart.",
                "// Format: Steam64 // reason"
            };
            foreach (DayZBan ban in bans)
            {
                if (string.IsNullOrWhiteSpace(ban.SteamId))
                {
                    continue;
                }

                string reason = (ban.Reason ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                lines.Add(string.IsNullOrEmpty(reason) ? ban.SteamId.Trim() : ban.SteamId.Trim() + " // " + reason);
            }

            File.WriteAllLines(path, lines);
        }

        public static string Add(string serverId, string steamId, string reason)
        {
            steamId = (steamId ?? string.Empty).Trim();
            if (!Regex.IsMatch(steamId, @"^\d{17}$"))
            {
                return "A Steam64 id is 17 digits.";
            }

            List<DayZBan> bans = Load(serverId);
            DayZBan existing = null;
            foreach (DayZBan ban in bans)
            {
                if (ban.SteamId == steamId)
                {
                    existing = ban;
                    break;
                }
            }

            if (existing == null)
            {
                bans.Add(new DayZBan { SteamId = steamId, Reason = reason ?? string.Empty });
            }
            else
            {
                existing.Reason = reason ?? string.Empty;
            }

            Save(serverId, bans);
            return null;
        }

        public static bool Remove(string serverId, string steamId)
        {
            steamId = (steamId ?? string.Empty).Trim();
            List<DayZBan> bans = Load(serverId);
            int removed = bans.RemoveAll(ban => ban.SteamId == steamId);
            if (removed == 0)
            {
                return false;
            }

            Save(serverId, bans);
            return true;
        }
    }
}
