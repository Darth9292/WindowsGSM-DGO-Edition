using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZGameplayRow
    {
        public string Path { get; set; }
        public string Value { get; set; }
    }

    public static class DayZGameplayFile
    {
        public static List<DayZGameplayRow> Load(string path)
        {
            var rows = new List<DayZGameplayRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            JToken root = JToken.Parse(File.ReadAllText(path));
            Flatten(root, string.Empty, rows);
            return rows;
        }

        public static string Save(string serverId, string relativePath, List<DayZGameplayRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            JToken root = File.Exists(path) ? JToken.Parse(File.ReadAllText(path)) : new JObject();
            foreach (DayZGameplayRow row in rows)
            {
                Set(root, row.Path, row.Value);
            }

            string text = root.ToString(Formatting.Indented);
            return DayZMissionFiles.Save(serverId, relativePath, text);
        }

        private static void Flatten(JToken token, string path, List<DayZGameplayRow> rows)
        {
            if (token is JObject)
            {
                foreach (JProperty property in ((JObject)token).Properties())
                {
                    string next = string.IsNullOrEmpty(path) ? property.Name : path + "." + property.Name;
                    Flatten(property.Value, next, rows);
                }

                return;
            }

            if (token is JArray)
            {
                var row = new DayZGameplayRow();
                row.Path = path;
                row.Value = token.ToString(Formatting.None);
                rows.Add(row);
                return;
            }

            var leaf = new DayZGameplayRow();
            leaf.Path = path;
            leaf.Value = token == null || token.Type == JTokenType.Null ? string.Empty : token.ToString();
            rows.Add(leaf);
        }

        private static void Set(JToken root, string path, string value)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            string[] parts = path.Split('.');
            JToken current = root;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (!(current is JObject))
                {
                    return;
                }

                current = current[parts[i]];
                if (current == null)
                {
                    return;
                }
            }

            if (!(current is JObject))
            {
                return;
            }

            string leaf = parts[parts.Length - 1];
            JToken existing = current[leaf];
            if (existing is JArray)
            {
                try
                {
                    current[leaf] = JToken.Parse(string.IsNullOrWhiteSpace(value) ? "[]" : value);
                }
                catch (Exception)
                {
                }

                return;
            }

            if (existing != null && existing.Type == JTokenType.Boolean)
            {
                bool flag;
                if (bool.TryParse(value, out flag))
                {
                    current[leaf] = flag;
                    return;
                }
            }

            if (existing != null && existing.Type == JTokenType.Integer)
            {
                long number;
                if (long.TryParse(value, out number))
                {
                    current[leaf] = number;
                    return;
                }
            }

            if (existing != null && existing.Type == JTokenType.Float)
            {
                double number;
                if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out number))
                {
                    current[leaf] = number;
                    return;
                }
            }

            current[leaf] = value ?? string.Empty;
        }
    }
}
