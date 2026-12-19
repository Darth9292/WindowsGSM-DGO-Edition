using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZClassic
{
    public sealed class EpochPriceRow
    {
        public string File { get; set; }
        public string Category { get; set; }
        public string Item { get; set; }
        public string Type { get; set; }
        public string BuyQty { get; set; }
        public string BuyItem { get; set; }
        public string SellQty { get; set; }
        public string SellItem { get; set; }
    }

    public sealed class EpochTraderRow
    {
        public string Trader { get; set; }
        public string Categories { get; set; }
        public string Side { get; set; }
    }

    public sealed class EpochLootRow
    {
        public string File { get; set; }
        public string Group { get; set; }
        public string Kind { get; set; }
        public string Chance { get; set; }
        public string Item { get; set; }
    }

    public static class EpochTraderFile
    {
        private static readonly Regex PriceLine = new Regex(
            @"class\s+(\w+)\s*\{\s*type\s*=\s*""([^""]+)""\s*;\s*buy\[\]\s*=\s*\{([^,]+),""([^""]+)""\}\s*;\s*sell\[\]\s*=\s*\{([^,]+),""([^""]+)""\}\s*;\s*\};",
            RegexOptions.Compiled);

        private static readonly Regex CategoryLine = new Regex(@"class\s+(Category_\d+)", RegexOptions.Compiled);
        private static readonly Regex LootLine = new Regex(@"\{(Loot_\w+)\s*,\s*([^,]+)\s*,\s*([^}]+)\}", RegexOptions.Compiled);
        private static readonly Regex GroupLine = new Regex(@"^(\w+)\[\]\s*=", RegexOptions.Compiled);
        private static readonly Regex MenuLine = new Regex(@"menu_(\w+)\s*=", RegexOptions.Compiled);
        private static readonly Regex SideLine = new Regex(@"""(hero|hostile|neutral|friendly)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public static List<EpochPriceRow> LoadPrices(string serverId)
        {
            var rows = new List<EpochPriceRow>();
            string root = Path.Combine(ClassicMissionFiles.MissionRoot(serverId, true), "dgo_override", "CfgServerTrader", "Category");
            if (!Directory.Exists(root))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(root, "*.hpp"))
            {
                string text = File.ReadAllText(file);
                string category = Path.GetFileNameWithoutExtension(file);
                Match categoryMatch = CategoryLine.Match(text);
                if (categoryMatch.Success)
                {
                    category = categoryMatch.Groups[1].Value;
                }

                foreach (Match match in PriceLine.Matches(text))
                {
                    var row = new EpochPriceRow();
                    row.File = "dgo_override\\CfgServerTrader\\Category\\" + Path.GetFileName(file);
                    row.Category = category;
                    row.Item = match.Groups[1].Value;
                    row.Type = match.Groups[2].Value;
                    row.BuyQty = match.Groups[3].Value.Trim();
                    row.BuyItem = match.Groups[4].Value;
                    row.SellQty = match.Groups[5].Value.Trim();
                    row.SellItem = match.Groups[6].Value;
                    rows.Add(row);
                }
            }

            return rows;
        }

        public static string SavePrices(string serverId, List<EpochPriceRow> rows)
        {
            var byFile = new Dictionary<string, List<EpochPriceRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (EpochPriceRow row in rows)
            {
                List<EpochPriceRow> list;
                if (!byFile.TryGetValue(row.File, out list))
                {
                    list = new List<EpochPriceRow>();
                    byFile[row.File] = list;
                }

                list.Add(row);
            }

            foreach (KeyValuePair<string, List<EpochPriceRow>> pair in byFile)
            {
                string path = ClassicMissionFiles.Resolve(serverId, true, pair.Key);
                string text = File.ReadAllText(path);
                foreach (EpochPriceRow row in pair.Value)
                {
                    string pattern = @"class\s+" + Regex.Escape(row.Item) + @"\s*\{\s*type\s*=\s*""[^""]+""\s*;\s*buy\[\]\s*=\s*\{[^}]+\}\s*;\s*sell\[\]\s*=\s*\{[^}]+\}\s*;\s*\};";
                    string replacement = "class " + row.Item + " {type = \"" + row.Type + "\";buy[] = {" + row.BuyQty + ",\"" + row.BuyItem + "\"};sell[] = {" + row.SellQty + ",\"" + row.SellItem + "\"};};";
                    text = Regex.Replace(text, pattern, replacement);
                }

                string error = ClassicMissionFiles.Save(serverId, true, pair.Key, text);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }

        public static List<EpochTraderRow> LoadTraders(string serverId)
        {
            var rows = new List<EpochTraderRow>();
            string folder = Path.Combine(ClassicMissionFiles.MissionRoot(serverId, true), "dgo_override", "server_traders");
            if (!Directory.Exists(folder))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(folder, "*.sqf"))
            {
                string[] lines = File.ReadAllLines(file);
                EpochTraderRow current = null;
                var categories = new StringBuilder();
                foreach (string line in lines)
                {
                    Match menu = MenuLine.Match(line);
                    if (menu.Success)
                    {
                        if (current != null)
                        {
                            current.Categories = categories.ToString().Trim().TrimEnd(',');
                            rows.Add(current);
                        }

                        current = new EpochTraderRow();
                        current.Trader = menu.Groups[1].Value;
                        categories.Length = 0;
                        continue;
                    }

                    if (current == null)
                    {
                        continue;
                    }

                    Match side = SideLine.Match(line);
                    if (side.Success && string.IsNullOrEmpty(current.Side))
                    {
                        current.Side = side.Groups[1].Value;
                    }

                    foreach (Match cat in Regex.Matches(line, @",\s*(\d+)\]"))
                    {
                        if (categories.Length > 0)
                        {
                            categories.Append(", ");
                        }

                        categories.Append(cat.Groups[1].Value);
                    }
                }

                if (current != null)
                {
                    current.Categories = categories.ToString().Trim().TrimEnd(',');
                    rows.Add(current);
                }
            }

            return rows;
        }

        public static List<EpochLootRow> LoadLoot(string serverId)
        {
            return LoadLoot(serverId, true);
        }

        public static List<EpochLootRow> LoadLoot(string serverId, bool epoch)
        {
            var rows = new List<EpochLootRow>();
            string mission = ClassicMissionFiles.MissionRoot(serverId, epoch);
            string root = Path.Combine(mission, epoch ? "dgo_override" : "dgo_loot", "CfgLoot");
            if (!Directory.Exists(root))
            {
                return rows;
            }

            foreach (string file in Directory.GetFiles(root, "*.hpp", SearchOption.AllDirectories))
            {
                string relative = file.Substring(mission.Length).TrimStart('\\');
                string group = Path.GetFileNameWithoutExtension(file);
                foreach (string line in File.ReadAllLines(file))
                {
                    Match groupMatch = GroupLine.Match(line.Trim());
                    if (groupMatch.Success)
                    {
                        group = groupMatch.Groups[1].Value;
                    }

                    foreach (Match match in LootLine.Matches(line))
                    {
                        var row = new EpochLootRow();
                        row.File = relative;
                        row.Group = group;
                        row.Kind = match.Groups[1].Value;
                        row.Chance = match.Groups[2].Value.Trim();
                        row.Item = match.Groups[3].Value.Trim();
                        rows.Add(row);
                    }
                }
            }

            return rows;
        }

        public static string SaveLoot(string serverId, List<EpochLootRow> rows)
        {
            return SaveLoot(serverId, rows, true);
        }

        public static string SaveLoot(string serverId, List<EpochLootRow> rows, bool epoch)
        {
            var byFile = new Dictionary<string, List<EpochLootRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (EpochLootRow row in rows)
            {
                List<EpochLootRow> list;
                if (!byFile.TryGetValue(row.File, out list))
                {
                    list = new List<EpochLootRow>();
                    byFile[row.File] = list;
                }

                list.Add(row);
            }

            foreach (KeyValuePair<string, List<EpochLootRow>> pair in byFile)
            {
                string path = ClassicMissionFiles.Resolve(serverId, epoch, pair.Key);
                string text = File.ReadAllText(path);
                foreach (EpochLootRow row in pair.Value)
                {
                    string pattern = @"\{" + Regex.Escape(row.Kind) + @"\s*,\s*[^,]+\s*,\s*" + Regex.Escape(row.Item) + @"\}";
                    string replacement = "{" + row.Kind + ",\t\t" + row.Chance + ",\t\t" + row.Item + "}";
                    var regex = new Regex(pattern);
                    text = regex.Replace(text, replacement, 1);
                }

                string error = ClassicMissionFiles.Save(serverId, epoch, pair.Key, text);
                if (error != null)
                {
                    return error;
                }
            }

            return null;
        }
    }
}
