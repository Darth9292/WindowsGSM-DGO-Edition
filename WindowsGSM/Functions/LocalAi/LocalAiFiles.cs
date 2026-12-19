using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.DayZClassic;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.LocalAi
{
    internal static class LocalAiFiles
    {
        public const int DefaultReadLimit = 80000;
        public const int MaxReadLimit = 400000;
        public const int MaxSearchHits = 50;
        public const int MaxListFiles = 2000;
        private const int MaxSearchFileBytes = 4 * 1024 * 1024;

        public static string Normalize(string path)
        {
            string relative = (path ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            if (relative.Equals("WindowsGSM.cfg", StringComparison.OrdinalIgnoreCase))
            {
                return "configs\\WindowsGSM.cfg";
            }

            if (relative.Equals("serverDZ.cfg", StringComparison.OrdinalIgnoreCase))
            {
                return "serverfiles\\serverDZ.cfg";
            }

            return relative;
        }

        public static bool IsWritableText(string path)
        {
            string ext = Path.GetExtension(path ?? string.Empty);
            return ext.Equals(".xml", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cfg", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".txt", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sqf", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".hpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".fsm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ext", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".cpp", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".c", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sqm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ini", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsMissionRelative(string relative)
        {
            if (string.IsNullOrWhiteSpace(relative))
            {
                return false;
            }

            return !(relative.StartsWith("mpmissions\\", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("configs\\", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("serverfiles\\", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("profiles\\", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("epoch-config\\", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("dayzmod-config\\", StringComparison.OrdinalIgnoreCase)
                || relative.Equals("epoch-config", StringComparison.OrdinalIgnoreCase)
                || relative.Equals("dayzmod-config", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("ExpansionMod\\", StringComparison.OrdinalIgnoreCase));
        }

        public static string SecretNote(string fullPath, bool write)
        {
            string name = Path.GetFileName(fullPath ?? string.Empty);
            if (string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            if (name.EndsWith("-admin.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-password.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("-passwords.txt", StringComparison.OrdinalIgnoreCase)
                || (name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) && name.IndexOf("password", StringComparison.OrdinalIgnoreCase) >= 0)
                || name.EndsWith("-hive.txt", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("local-ai.token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("modio", StringComparison.OrdinalIgnoreCase)
                || name.Equals("curseforge", StringComparison.OrdinalIgnoreCase)
                || name.Equals("nexus", StringComparison.OrdinalIgnoreCase)
                || name.Equals("abiotic-modio-token", StringComparison.OrdinalIgnoreCase)
                || name.Equals("eco-modio-token", StringComparison.OrdinalIgnoreCase))
            {
                return write
                    ? "That secret file cannot be written through AI tools."
                    : "That secret file cannot be read through AI tools. Hive login is available from read_hive, with the password hidden.";
            }

            if (name.Equals("WindowsGSM.cfg", StringComparison.OrdinalIgnoreCase) || IsBattlEyeConfig(name))
            {
                return write
                    ? "That settings file cannot be written through AI tools. Use the WindowsGSM desks."
                    : "That settings file cannot be read through AI tools. Use read_settings, with the Steam token hidden.";
            }

            return null;
        }

        public static bool IsBattlEyeConfig(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            return name.StartsWith("BEServer", StringComparison.OrdinalIgnoreCase)
                && name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase);
        }

        public static string ResolveExpansionPath(string serverId, string path)
        {
            string relative = (path ?? string.Empty).Replace('/', '\\');
            if (!relative.StartsWith("ExpansionMod\\", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            string root = Path.GetFullPath(DayZExpansionFiles.ProfilesRoot(serverId));
            string full = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = root.TrimEnd('\\') + "\\";
            if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            return full;
        }

        public static string Resolve(string serverId, string path)
        {
            string relative = Normalize(path);
            string expansion = ResolveExpansionPath(serverId, relative);
            if (expansion != null)
            {
                return expansion;
            }

            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame) && IsMissionRelative(relative))
            {
                return ClassicMissionFiles.Resolve(serverId, ClassicServer.IsEpoch(config.ServerGame), relative);
            }

            if (IsMissionRelative(relative))
            {
                return DayZMissionFiles.ResolveMissionPath(serverId, relative);
            }

            return ResolveServerPath(serverId, relative);
        }

        public static string ResolveServerPath(string serverId, string relativePath)
        {
            string relative = (relativePath ?? string.Empty).Replace('/', '\\').TrimStart('\\');
            string root;
            if (relative.StartsWith("configs\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "configs", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServersConfigs(serverId));
                relative = relative.Length > 8 ? relative.Substring(8) : string.Empty;
            }
            else if (relative.StartsWith("profiles\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "profiles", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "profiles"));
                relative = relative.Length > 9 ? relative.Substring(9) : string.Empty;
            }
            else if (relative.StartsWith("epoch-config\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "epoch-config", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "epoch-config"));
                relative = relative.Length > 13 ? relative.Substring(13) : string.Empty;
            }
            else if (relative.StartsWith("dayzmod-config\\", StringComparison.OrdinalIgnoreCase) || string.Equals(relative, "dayzmod-config", StringComparison.OrdinalIgnoreCase))
            {
                root = Path.GetFullPath(ServerPath.GetServers(serverId, "dayzmod-config"));
                relative = relative.Length > 15 ? relative.Substring(15) : string.Empty;
            }
            else
            {
                root = Path.GetFullPath(ServerPath.GetServersServerFiles(serverId));
                if (relative.StartsWith("serverfiles\\", StringComparison.OrdinalIgnoreCase))
                {
                    relative = relative.Substring(12);
                }
            }

            if (relative.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            string full = Path.GetFullPath(Path.Combine(root, relative));
            string prefix = root.TrimEnd('\\') + "\\";
            if (!full.Equals(root, StringComparison.OrdinalIgnoreCase) && !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("That path is outside this server.");
            }

            return full;
        }

        public static bool IsAllowed(string serverId, string fullPath)
        {
            string full = Path.GetFullPath(fullPath);
            if (StartsWithRoot(full, ServerPath.GetServersServerFiles(serverId))
                || StartsWithRoot(full, ServerPath.GetServersConfigs(serverId))
                || StartsWithRoot(full, ServerPath.GetServers(serverId, "profiles"))
                || StartsWithRoot(full, ServerPath.GetServers(serverId, "epoch-config"))
                || StartsWithRoot(full, ServerPath.GetServers(serverId, "dayzmod-config")))
            {
                return true;
            }

            try
            {
                string expansionRoot = Path.GetFullPath(DayZExpansionFiles.ProfilesRoot(serverId));
                return StartsWithRoot(full, expansionRoot);
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static LocalAiResult Read(string serverId, string path, JObject arguments)
        {
            string relative = Normalize(path);
            if (string.IsNullOrWhiteSpace(relative))
            {
                return LocalAiResult.Fail("Pass path.");
            }

            string full = Resolve(serverId, relative);
            string secret = SecretNote(full, false);
            if (secret != null)
            {
                return LocalAiResult.Fail(secret);
            }

            if (!File.Exists(full))
            {
                return LocalAiResult.Fail("That file is not on disk.");
            }

            string text = File.ReadAllText(full);
            return LocalAiResult.Success(Slice(text, arguments));
        }

        public static string ReadFull(string serverId, string path, out string full, out LocalAiResult error)
        {
            full = null;
            error = null;
            string relative = Normalize(path);
            if (string.IsNullOrWhiteSpace(relative))
            {
                error = LocalAiResult.Fail("Pass path.");
                return null;
            }

            full = Resolve(serverId, relative);
            string secret = SecretNote(full, false);
            if (secret != null)
            {
                error = LocalAiResult.Fail(secret);
                return null;
            }

            if (!File.Exists(full))
            {
                error = LocalAiResult.Fail("That file is not on disk.");
                return null;
            }

            return File.ReadAllText(full);
        }

        public static string Slice(string text, JObject arguments)
        {
            text = text ?? string.Empty;
            int offset = ReadInt(arguments, "offset", 0);
            if (offset < 0)
            {
                offset = 0;
            }

            bool sliced = arguments != null && (arguments["offset"] != null || arguments["limit"] != null);
            int limit = ReadInt(arguments, "limit", sliced ? DefaultReadLimit : MaxReadLimit);
            if (limit <= 0)
            {
                limit = DefaultReadLimit;
            }

            if (limit > MaxReadLimit)
            {
                limit = MaxReadLimit;
            }

            if (!sliced && text.Length <= MaxReadLimit)
            {
                return text;
            }

            if (offset > text.Length)
            {
                offset = text.Length;
            }

            int take = Math.Min(limit, text.Length - offset);
            string slice = take <= 0 ? string.Empty : text.Substring(offset, take);
            bool more = offset + take < text.Length;
            if (!sliced && !more)
            {
                return slice;
            }

            var note = new StringBuilder();
            note.Append(slice);
            if (more || sliced)
            {
                note.Append(Environment.NewLine);
                note.Append("[offset ").Append(offset).Append(" limit ").Append(take).Append(" total ").Append(text.Length);
                if (more)
                {
                    note.Append(" next ").Append(offset + take);
                }

                note.Append(']');
            }

            return note.ToString();
        }

        public static LocalAiResult List(string serverId, string prefix)
        {
            var rows = new JArray();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string filter = Normalize(prefix);
            foreach (FileRoot root in Roots(serverId))
            {
                AddTree(rows, seen, serverId, root, filter);
                if (rows.Count >= MaxListFiles)
                {
                    break;
                }
            }

            return LocalAiResult.Success(rows.ToString(Formatting.None));
        }

        public static LocalAiResult Search(string serverId, string query, string prefix, bool regex)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return LocalAiResult.Fail("Pass query.");
            }

            Regex pattern = null;
            if (regex)
            {
                try
                {
                    pattern = new Regex(query, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                }
                catch (Exception ex)
                {
                    return LocalAiResult.Fail("That search pattern is not valid. " + ex.Message);
                }
            }

            var rows = new JArray();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string filter = Normalize(prefix);
            foreach (FileRoot root in Roots(serverId))
            {
                SearchTree(rows, seen, serverId, root, filter, query, pattern);
                if (rows.Count >= MaxSearchHits)
                {
                    break;
                }
            }

            return LocalAiResult.Success(rows.ToString(Formatting.None));
        }

        public static string ApplyPatch(string text, string oldString, string newString, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(oldString))
            {
                error = "Pass old_string.";
                return null;
            }

            text = text ?? string.Empty;
            newString = newString ?? string.Empty;
            int first = text.IndexOf(oldString, StringComparison.Ordinal);
            if (first < 0)
            {
                error = "That old_string was not found.";
                return null;
            }

            int second = text.IndexOf(oldString, first + oldString.Length, StringComparison.Ordinal);
            if (second >= 0)
            {
                error = "That old_string is not unique.";
                return null;
            }

            return text.Substring(0, first) + newString + text.Substring(first + oldString.Length);
        }

        private static void AddTree(JArray rows, HashSet<string> seen, string serverId, FileRoot root, string filter)
        {
            if (!Directory.Exists(root.FullPath))
            {
                return;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root.FullPath, "*.*", root.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
            }
            catch (Exception)
            {
                return;
            }

            foreach (string file in files)
            {
                if (rows.Count >= MaxListFiles)
                {
                    return;
                }

                if (SkipDirectory(file) || !IsWritableText(file))
                {
                    continue;
                }

                string secret = SecretNote(file, false);
                if (secret != null)
                {
                    continue;
                }

                string relative = RelativePath(root, file);
                if (!MatchesFilter(relative, filter) || !seen.Add(relative))
                {
                    continue;
                }

                var row = new JObject();
                row["path"] = relative;
                row["root"] = root.Name;
                row["bytes"] = new FileInfo(file).Length;
                rows.Add(row);
            }
        }

        private static void SearchTree(JArray rows, HashSet<string> seen, string serverId, FileRoot root, string filter, string query, Regex pattern)
        {
            if (!Directory.Exists(root.FullPath))
            {
                return;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root.FullPath, "*.*", root.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly);
            }
            catch (Exception)
            {
                return;
            }

            foreach (string file in files)
            {
                if (rows.Count >= MaxSearchHits)
                {
                    return;
                }

                if (SkipDirectory(file) || !IsWritableText(file) || SecretNote(file, false) != null)
                {
                    continue;
                }

                string relative = RelativePath(root, file);
                if (!MatchesFilter(relative, filter) || !seen.Add(relative + "|search"))
                {
                    continue;
                }

                FileInfo info;
                try
                {
                    info = new FileInfo(file);
                    if (info.Length > MaxSearchFileBytes)
                    {
                        continue;
                    }
                }
                catch (Exception)
                {
                    continue;
                }

                string[] lines;
                try
                {
                    lines = File.ReadAllLines(file);
                }
                catch (Exception)
                {
                    continue;
                }

                for (int i = 0; i < lines.Length; i++)
                {
                    if (rows.Count >= MaxSearchHits)
                    {
                        return;
                    }

                    string line = lines[i] ?? string.Empty;
                    bool hit = pattern != null
                        ? pattern.IsMatch(line)
                        : line.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!hit)
                    {
                        continue;
                    }

                    string snippet = LocalAiRedact.Apply(line.Trim());
                    if (snippet.Length > 200)
                    {
                        snippet = snippet.Substring(0, 200);
                    }

                    var row = new JObject();
                    row["path"] = relative;
                    row["line"] = i + 1;
                    row["text"] = snippet;
                    rows.Add(row);
                }
            }
        }

        private static List<FileRoot> Roots(string serverId)
        {
            var roots = new List<FileRoot>();
            var config = new ServerConfig(serverId);
            if (ClassicServer.IsClassic(config.ServerGame))
            {
                bool epoch = ClassicServer.IsEpoch(config.ServerGame);
                roots.Add(new FileRoot("mission", ClassicMissionFiles.MissionRoot(serverId, epoch), string.Empty, true));
                roots.Add(new FileRoot(epoch ? "epoch-config" : "dayzmod-config", ClassicServer.Profile(serverId, config.ServerGame), epoch ? "epoch-config" : "dayzmod-config", true));
            }
            else
            {
                roots.Add(new FileRoot("mission", DayZMissionFiles.MissionRoot(serverId), string.Empty, true));
                roots.Add(new FileRoot("profiles", ServerPath.GetServers(serverId, "profiles"), "profiles", true));
                string filesProfiles = Path.Combine(ServerPath.GetServersServerFiles(serverId), "profiles");
                if (Directory.Exists(filesProfiles))
                {
                    roots.Add(new FileRoot("server-profiles", filesProfiles, "serverfiles\\profiles", true));
                }

                try
                {
                    string expansion = DayZExpansionFiles.ProfilesRoot(serverId);
                    if (!string.IsNullOrWhiteSpace(expansion))
                    {
                        roots.Add(new FileRoot("expansion", Path.Combine(expansion, "ExpansionMod"), "ExpansionMod", true));
                    }
                }
                catch (Exception)
                {
                }
            }

            roots.Add(new FileRoot("configs", ServerPath.GetServersConfigs(serverId), "configs", true));
            roots.Add(new FileRoot("serverfiles", ServerPath.GetServersServerFiles(serverId), "serverfiles", false));
            return roots;
        }

        private static string RelativePath(FileRoot root, string file)
        {
            string relative = file.Substring(root.FullPath.TrimEnd('\\').Length).TrimStart('\\');
            if (string.IsNullOrEmpty(root.Prefix))
            {
                return relative;
            }

            return string.IsNullOrEmpty(relative) ? root.Prefix : root.Prefix + "\\" + relative;
        }

        private static bool MatchesFilter(string relative, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter))
            {
                return true;
            }

            return relative.Equals(filter, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(filter.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SkipDirectory(string file)
        {
            string path = file.Replace('/', '\\');
            return path.IndexOf("\\Addons\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\addons\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\Keys\\", StringComparison.OrdinalIgnoreCase) >= 0
                || path.IndexOf("\\keys\\", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool StartsWithRoot(string full, string root)
        {
            string resolved = Path.GetFullPath(root);
            string prefix = resolved.TrimEnd('\\') + "\\";
            return full.Equals(resolved, StringComparison.OrdinalIgnoreCase) || full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        private static int ReadInt(JObject arguments, string name, int fallback)
        {
            if (arguments == null || arguments[name] == null)
            {
                return fallback;
            }

            int value;
            return int.TryParse(arguments[name].ToString(), out value) ? value : fallback;
        }

        private sealed class FileRoot
        {
            public FileRoot(string name, string fullPath, string prefix, bool recursive)
            {
                Name = name;
                FullPath = fullPath;
                Prefix = prefix;
                Recursive = recursive;
            }

            public string Name;
            public string FullPath;
            public string Prefix;
            public bool Recursive;
        }
    }
}
