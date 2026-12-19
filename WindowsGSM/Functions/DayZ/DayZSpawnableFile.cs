using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZSpawnableRow
    {
        public string Name { get; set; }
        public string Hoarder { get; set; }
        public string Damage { get; set; }
        public string Cargo { get; set; }
        public string Attachments { get; set; }
        public XElement Element { get; set; }
    }

    public sealed class DayZPresetRow
    {
        public string Kind { get; set; }
        public string Name { get; set; }
        public string Chance { get; set; }
        public string Items { get; set; }
        public XElement Element { get; set; }
    }

    public static class DayZSpawnableFile
    {
        public static List<DayZSpawnableRow> LoadSpawnables(string path)
        {
            var rows = new List<DayZSpawnableRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return rows;
            }

            foreach (XElement type in document.Root.Elements("type"))
            {
                var row = new DayZSpawnableRow();
                row.Element = type;
                row.Name = Attr(type, "name");
                row.Hoarder = type.Element("hoarder") == null ? "0" : "1";
                XElement damage = type.Element("damage");
                row.Damage = damage == null ? string.Empty : Attr(damage, "min") + " to " + Attr(damage, "max");
                row.Cargo = Summarize(type, "cargo");
                row.Attachments = Summarize(type, "attachments");
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveSpawnables(string serverId, string relativePath, List<DayZSpawnableRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZSpawnableRow row in rows)
            {
                XElement element = FindNamed(document.Root, row.Name);
                if (element == null)
                {
                    continue;
                }

                bool wantHoarder = row.Hoarder == "1" || string.Equals(row.Hoarder, "true", StringComparison.OrdinalIgnoreCase);
                XElement hoarder = element.Element("hoarder");
                if (wantHoarder && hoarder == null)
                {
                    element.AddFirst(new XElement("hoarder"));
                }
                else if (!wantHoarder && hoarder != null)
                {
                    hoarder.Remove();
                }

                if (!string.IsNullOrWhiteSpace(row.Damage) && row.Damage.IndexOf(" to ", StringComparison.Ordinal) >= 0)
                {
                    string[] parts = row.Damage.Split(new[] { " to " }, StringSplitOptions.None);
                    XElement damage = element.Element("damage");
                    if (damage == null)
                    {
                        damage = new XElement("damage");
                        element.Add(damage);
                    }

                    damage.SetAttributeValue("min", parts[0].Trim());
                    damage.SetAttributeValue("max", parts.Length > 1 ? parts[1].Trim() : parts[0].Trim());
                }
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        public static List<DayZPresetRow> LoadPresets(string path)
        {
            var rows = new List<DayZPresetRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return rows;
            }

            foreach (XElement element in document.Root.Elements())
            {
                var row = new DayZPresetRow();
                row.Element = element;
                row.Kind = element.Name.LocalName;
                row.Name = Attr(element, "name");
                row.Chance = Attr(element, "chance");
                var items = new List<string>();
                foreach (XElement item in element.Elements("item"))
                {
                    items.Add(Attr(item, "name") + " " + Attr(item, "chance"));
                }

                row.Items = string.Join(", ", items.ToArray());
                rows.Add(row);
            }

            return rows;
        }

        public static string SavePresets(string serverId, string relativePath, List<DayZPresetRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZPresetRow row in rows)
            {
                XElement element = FindNamed(document.Root, row.Name);
                if (element == null)
                {
                    continue;
                }

                element.SetAttributeValue("chance", row.Chance ?? string.Empty);
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        private static string Summarize(XElement type, string child)
        {
            var parts = new List<string>();
            foreach (XElement element in type.Elements(child))
            {
                string preset = Attr(element, "preset");
                if (!string.IsNullOrWhiteSpace(preset))
                {
                    parts.Add(preset);
                    continue;
                }

                foreach (XElement item in element.Elements("item"))
                {
                    parts.Add(Attr(item, "name"));
                }
            }

            return string.Join(", ", parts.ToArray());
        }

        private static string Attr(XElement element, string name)
        {
            XAttribute attribute = element.Attribute(name);
            return attribute == null ? string.Empty : attribute.Value;
        }

        private static XElement FindNamed(XElement root, string name)
        {
            if (root == null)
            {
                return null;
            }

            foreach (XElement element in root.Elements())
            {
                XAttribute attribute = element.Attribute("name");
                if (attribute != null && string.Equals(attribute.Value, name, StringComparison.OrdinalIgnoreCase))
                {
                    return element;
                }
            }

            return null;
        }
    }
}
