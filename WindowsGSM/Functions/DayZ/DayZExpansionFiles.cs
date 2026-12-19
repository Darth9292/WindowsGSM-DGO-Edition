using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZExpansionFile
    {
        public string RelativePath { get; set; }
        public string FullPath { get; set; }
        public string Kind { get; set; }
        public bool Exists { get; set; }
        public long Bytes { get; set; }
    }

    public sealed class DayZMarketRow
    {
        public string File { get; set; }
        public string ClassName { get; set; }
        public string MinPrice { get; set; }
        public string MaxPrice { get; set; }
        public string SellPercent { get; set; }
        public string MinStock { get; set; }
        public string MaxStock { get; set; }
    }

    public sealed class DayZTraderRow
    {
        public string File { get; set; }
        public string DisplayName { get; set; }
        public string Categories { get; set; }
        public string Currencies { get; set; }
    }

    public sealed class DayZZoneRow
    {
        public string File { get; set; }
        public string Name { get; set; }
        public string Radius { get; set; }
        public string BuyPercent { get; set; }
        public string SellPercent { get; set; }
    }

    public static class DayZExpansionFiles
    {
        public static string ProfilesRoot(string serverId)
        {
            string files = ServerPath.GetServersServerFiles(serverId);
            var config = new ServerConfig(serverId);
            string profiles = DayZLaunchLine.Value(config.ServerParam, "profiles");
            if (string.IsNullOrWhiteSpace(profiles))
            {
                profiles = "profiles";
            }

            if (Path.IsPathRooted(profiles))
            {
                string full = Path.GetFullPath(profiles);
                string serverRoot = Path.GetFullPath(ServerPath.GetServers(serverId));
                string prefix = serverRoot.TrimEnd('\\') + "\\";
                if (full.Equals(serverRoot, StringComparison.OrdinalIgnoreCase) || full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return full;
                }

                return Path.Combine(files, "profiles");
            }

            return Path.Combine(files, profiles);
        }

        public static string ExpansionRoot(string serverId)
        {
            return Path.Combine(ProfilesRoot(serverId), "ExpansionMod");
        }

        public static List<DayZExpansionFile> List(string serverId)
        {
            var files = new List<DayZExpansionFile>();
            AddFolder(files, Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "traderzones"), "zone", "expansion\\traderzones");
            AddFile(files, Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "settings", "MarketSettings.json"), "settings", "expansion\\settings\\MarketSettings.json");
            AddFolder(files, Path.Combine(ExpansionRoot(serverId), "Market"), "market", "ExpansionMod\\Market");
            AddFolder(files, Path.Combine(ExpansionRoot(serverId), "Traders"), "trader", "ExpansionMod\\Traders");
            return files;
        }

        public static List<DayZMarketRow> LoadMarket(string serverId)
        {
            var rows = new List<DayZMarketRow>();
            string folder = Path.Combine(ExpansionRoot(serverId), "Market");
            if (!Directory.Exists(folder))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                JObject document = JObject.Parse(File.ReadAllText(file));
                JArray items = document["Items"] as JArray;
                if (items == null)
                {
                    continue;
                }

                foreach (JToken item in items)
                {
                    var row = new DayZMarketRow();
                    row.File = Path.GetFileName(file);
                    row.ClassName = Value(item, "ClassName");
                    row.MinPrice = Value(item, "MinPriceThreshold");
                    row.MaxPrice = Value(item, "MaxPriceThreshold");
                    row.SellPercent = Value(item, "SellPricePercent");
                    row.MinStock = Value(item, "MinStockThreshold");
                    row.MaxStock = Value(item, "MaxStockThreshold");
                    rows.Add(row);
                }
            }

            return rows;
        }

        public static string SaveMarket(string serverId, List<DayZMarketRow> rows)
        {
            var byFile = new Dictionary<string, List<DayZMarketRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (DayZMarketRow row in rows)
            {
                List<DayZMarketRow> list;
                if (!byFile.TryGetValue(row.File, out list))
                {
                    list = new List<DayZMarketRow>();
                    byFile[row.File] = list;
                }

                list.Add(row);
            }

            foreach (KeyValuePair<string, List<DayZMarketRow>> pair in byFile)
            {
                string path = Path.Combine(ExpansionRoot(serverId), "Market", pair.Key);
                JObject document = JObject.Parse(File.ReadAllText(path));
                JArray items = document["Items"] as JArray;
                if (items == null)
                {
                    continue;
                }

                foreach (DayZMarketRow row in pair.Value)
                {
                    foreach (JToken item in items)
                    {
                        if (!string.Equals(Value(item, "ClassName"), row.ClassName, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        SetNumber(item, "MinPriceThreshold", row.MinPrice);
                        SetNumber(item, "MaxPriceThreshold", row.MaxPrice);
                        SetNumber(item, "SellPricePercent", row.SellPercent);
                        SetNumber(item, "MinStockThreshold", row.MinStock);
                        SetNumber(item, "MaxStockThreshold", row.MaxStock);
                    }
                }

                string error = SaveJson(serverId, path, document);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }

        public static List<DayZTraderRow> LoadTraders(string serverId)
        {
            var rows = new List<DayZTraderRow>();
            string folder = Path.Combine(ExpansionRoot(serverId), "Traders");
            if (!Directory.Exists(folder))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                JObject document = JObject.Parse(File.ReadAllText(file));
                var row = new DayZTraderRow();
                row.File = Path.GetFileName(file);
                row.DisplayName = Value(document, "DisplayName");
                row.Categories = Join(document["Categories"] as JArray);
                row.Currencies = Join(document["Currencies"] as JArray);
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveTraders(string serverId, List<DayZTraderRow> rows)
        {
            foreach (DayZTraderRow row in rows)
            {
                string path = Path.Combine(ExpansionRoot(serverId), "Traders", row.File);
                JObject document = JObject.Parse(File.ReadAllText(path));
                document["DisplayName"] = row.DisplayName ?? string.Empty;
                document["Categories"] = Split(row.Categories);
                document["Currencies"] = Split(row.Currencies);
                string error = SaveJson(serverId, path, document);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }

        public static List<DayZZoneRow> LoadZones(string serverId)
        {
            var rows = new List<DayZZoneRow>();
            string folder = Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "traderzones");
            if (!Directory.Exists(folder))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                JObject document = JObject.Parse(File.ReadAllText(file));
                var row = new DayZZoneRow();
                row.File = Path.GetFileName(file);
                row.Name = Value(document, "m_DisplayName");
                row.Radius = Value(document, "Radius");
                row.BuyPercent = Value(document, "BuyPricePercent");
                row.SellPercent = Value(document, "SellPricePercent");
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveZones(string serverId, List<DayZZoneRow> rows)
        {
            foreach (DayZZoneRow row in rows)
            {
                string path = Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "traderzones", row.File);
                JObject document = JObject.Parse(File.ReadAllText(path));
                document["m_DisplayName"] = row.Name ?? string.Empty;
                SetNumber(document, "Radius", row.Radius);
                SetNumber(document, "BuyPricePercent", row.BuyPercent);
                SetNumber(document, "SellPricePercent", row.SellPercent);
                string error = SaveJson(serverId, path, document);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }

        public static List<DayZGameplayRow> LoadSettings(string serverId)
        {
            string path = Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "settings", "MarketSettings.json");
            return File.Exists(path) ? DayZGameplayFile.Load(path) : new List<DayZGameplayRow>();
        }

        public static string SaveSettings(string serverId, List<DayZGameplayRow> rows)
        {
            string path = Path.Combine(DayZMissionFiles.MissionRoot(serverId), "expansion", "settings", "MarketSettings.json");
            if (!File.Exists(path))
            {
                return "MarketSettings.json is missing.";
            }

            JToken root = JToken.Parse(File.ReadAllText(path));
            foreach (DayZGameplayRow row in rows)
            {
                SetPath(root, row.Path, row.Value);
            }

            return SaveJson(serverId, path, root);
        }

        public static string Read(string serverId, DayZExpansionFile file)
        {
            return File.ReadAllText(file.FullPath);
        }

        public static string SaveRaw(string serverId, DayZExpansionFile file, string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "The file was left unchanged because it is not valid JSON. The file is empty.";
            }

            JToken document;
            try
            {
                document = JToken.Parse(text);
            }
            catch (Exception ex)
            {
                return "The file was left unchanged because it is not valid JSON. " + ex.Message;
            }

            return SaveJson(serverId, file.FullPath, document);
        }

        private static string SaveJson(string serverId, string path, JToken document)
        {
            if (File.Exists(path))
            {
                string backupRoot = ServerPath.GetServersCache(serverId, "mission-backup");
                string backup = Path.Combine(backupRoot, BackupName(serverId, path));
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                File.Copy(path, backup, true);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, document.ToString(Formatting.Indented));
            return null;
        }

        private static void AddFolder(List<DayZExpansionFile> files, string folder, string kind, string prefix)
        {
            if (!Directory.Exists(folder))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(folder, "*.json"))
            {
                AddFile(files, file, kind, prefix + "\\" + Path.GetFileName(file));
            }
        }

        private static void AddFile(List<DayZExpansionFile> files, string full, string kind, string relative)
        {
            var item = new DayZExpansionFile();
            item.FullPath = full;
            item.RelativePath = relative;
            item.Kind = kind;
            item.Exists = File.Exists(full);
            item.Bytes = item.Exists ? new FileInfo(full).Length : 0;
            files.Add(item);
        }

        private static string Value(JToken token, string name)
        {
            JToken value = token[name];
            return value == null ? string.Empty : value.ToString();
        }

        private static void SetNumber(JToken token, string name, string value)
        {
            double number;
            if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number))
            {
                token[name] = number;
            }
        }

        private static string Join(JArray array)
        {
            if (array == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            foreach (JToken item in array)
            {
                parts.Add(item.ToString());
            }

            return string.Join(", ", parts.ToArray());
        }

        private static JArray Split(string text)
        {
            var array = new JArray();
            if (string.IsNullOrWhiteSpace(text))
            {
                return array;
            }

            foreach (string part in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                array.Add(part.Trim());
            }

            return array;
        }

        private static void SetPath(JToken root, string path, string value)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string[] parts = path.Split('.');
            JToken current = root;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                current = current[parts[i]];
                if (current == null)
                {
                    return;
                }
            }

            current[parts[parts.Length - 1]] = value ?? string.Empty;
        }

        private static string BackupName(string serverId, string path)
        {
            string full = Path.GetFullPath(path);
            string profiles = Path.GetFullPath(ProfilesRoot(serverId));
            string mission = Path.GetFullPath(DayZMissionFiles.MissionRoot(serverId));
            if (full.StartsWith(profiles.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(profiles.TrimEnd('\\').Length).TrimStart('\\');
            }

            if (full.StartsWith(mission.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
            {
                return full.Substring(mission.TrimEnd('\\').Length).TrimStart('\\');
            }

            return Path.GetFileName(path);
        }
    }
}
