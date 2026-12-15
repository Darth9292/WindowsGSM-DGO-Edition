using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.Arma3
{
    public sealed class Arma3Ban
    {
        public string Identity;
        public string Reason;
    }

    public static class Arma3BanList
    {
        public static string BanFile(string serverId)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            string[] candidates =
            {
                Path.Combine(root, "profile", "ban.txt"),
                Path.Combine(root, "profile", "Users", "server", "ban.txt"),
                Path.Combine(root, "ban.txt")
            };
            foreach (string candidate in candidates)
            {
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            string folder = Path.Combine(root, "profile");
            Directory.CreateDirectory(folder);
            return Path.Combine(folder, "ban.txt");
        }

        public static List<Arma3Ban> Load(string serverId)
        {
            var bans = new List<Arma3Ban>();
            string path = BanFile(serverId);
            if (!File.Exists(path))
            {
                return bans;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//"))
                {
                    continue;
                }

                Match match = Regex.Match(line, @"^(?:guid\s+)?([0-9A-Fa-f]{32}|\d{17})(?:\s*//\s*(.*))?$", RegexOptions.IgnoreCase);
                if (!match.Success)
                {
                    continue;
                }

                bans.Add(new Arma3Ban
                {
                    Identity = match.Groups[1].Value,
                    Reason = match.Groups[2].Success ? match.Groups[2].Value.Trim() : string.Empty
                });
            }

            return bans;
        }

        public static void Save(string serverId, IList<Arma3Ban> bans)
        {
            string path = BanFile(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = new List<string>();
            foreach (Arma3Ban ban in bans)
            {
                string id = (ban.Identity ?? string.Empty).Trim();
                if (!Regex.IsMatch(id, @"^([0-9A-Fa-f]{32}|\d{17})$"))
                {
                    continue;
                }

                string reason = (ban.Reason ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
                lines.Add(string.IsNullOrEmpty(reason) ? id : id + " // " + reason);
            }

            File.WriteAllLines(path, lines);
        }
    }
}
