using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZEventRow
    {
        public string Name { get; set; }
        public string Nominal { get; set; }
        public string Min { get; set; }
        public string Max { get; set; }
        public string Lifetime { get; set; }
        public string Restock { get; set; }
        public string Active { get; set; }
        public string Children { get; set; }
        public XElement Element { get; set; }
    }

    public sealed class DayZKeyRow
    {
        public string Name { get; set; }
        public string Type { get; set; }
        public string Value { get; set; }
        public XElement Element { get; set; }
    }

    public sealed class DayZCoreRow
    {
        public string Kind { get; set; }
        public string Name { get; set; }
        public string Value { get; set; }
        public XElement Element { get; set; }
    }

    public static class DayZEventsFile
    {
        public static List<DayZEventRow> LoadEvents(string path)
        {
            var rows = new List<DayZEventRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return rows;
            }

            foreach (XElement element in document.Root.Elements("event"))
            {
                var row = new DayZEventRow();
                row.Element = element;
                row.Name = Attr(element, "name");
                row.Nominal = Child(element, "nominal");
                row.Min = Child(element, "min");
                row.Max = Child(element, "max");
                row.Lifetime = Child(element, "lifetime");
                row.Restock = Child(element, "restock");
                row.Active = Child(element, "active");
                row.Children = Children(element);
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveEvents(string serverId, string relativePath, List<DayZEventRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZEventRow row in rows)
            {
                XElement element = FindNamed(document.Root, "event", row.Name);
                if (element == null)
                {
                    continue;
                }

                SetChild(element, "nominal", row.Nominal);
                SetChild(element, "min", row.Min);
                SetChild(element, "max", row.Max);
                SetChild(element, "lifetime", row.Lifetime);
                SetChild(element, "restock", row.Restock);
                SetChild(element, "active", row.Active);
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        public static List<DayZKeyRow> LoadGlobals(string path)
        {
            var rows = new List<DayZKeyRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return rows;
            }

            foreach (XElement element in document.Root.Elements("var"))
            {
                var row = new DayZKeyRow();
                row.Element = element;
                row.Name = Attr(element, "name");
                row.Type = Attr(element, "type");
                row.Value = Attr(element, "value");
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveGlobals(string serverId, string relativePath, List<DayZKeyRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZKeyRow row in rows)
            {
                XElement element = FindNamed(document.Root, "var", row.Name);
                if (element == null)
                {
                    continue;
                }

                element.SetAttributeValue("value", row.Value ?? string.Empty);
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        public static List<DayZKeyRow> LoadEconomy(string path)
        {
            var rows = new List<DayZKeyRow>();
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
                var row = new DayZKeyRow();
                row.Element = element;
                row.Name = element.Name.LocalName;
                row.Type = "init=" + Attr(element, "init") + " load=" + Attr(element, "load") + " respawn=" + Attr(element, "respawn") + " save=" + Attr(element, "save");
                row.Value = row.Type;
                rows.Add(row);
            }

            return rows;
        }

        public static string SaveEconomy(string serverId, string relativePath, List<DayZKeyRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZKeyRow row in rows)
            {
                if (document.Root == null || string.IsNullOrWhiteSpace(row.Value))
                {
                    continue;
                }

                XElement element = document.Root.Element(row.Name);
                if (element == null)
                {
                    continue;
                }

                ApplyFlags(element, row.Value);
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        public static List<DayZCoreRow> LoadCore(string path)
        {
            var rows = new List<DayZCoreRow>();
            if (!File.Exists(path))
            {
                return rows;
            }

            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return rows;
            }

            foreach (XElement element in document.Root.Descendants("rootclass"))
            {
                var row = new DayZCoreRow();
                row.Kind = "rootclass";
                row.Name = Attr(element, "name");
                row.Value = Attr(element, "act");
                row.Element = element;
                rows.Add(row);
            }

            foreach (XElement element in document.Root.Descendants("default"))
            {
                var row = new DayZCoreRow();
                row.Kind = "default";
                row.Name = Attr(element, "name");
                row.Value = Attr(element, "value");
                row.Element = element;
                rows.Add(row);
            }

            foreach (XElement ce in document.Root.Elements("ce"))
            {
                string folder = Attr(ce, "folder");
                foreach (XElement file in ce.Elements("file"))
                {
                    var row = new DayZCoreRow();
                    row.Kind = "ce";
                    row.Name = folder + "\\" + Attr(file, "name");
                    row.Value = Attr(file, "type");
                    row.Element = file;
                    rows.Add(row);
                }
            }

            return rows;
        }

        public static string SaveCore(string serverId, string relativePath, List<DayZCoreRow> rows)
        {
            string path = DayZMissionFiles.ResolveMissionPath(serverId, relativePath);
            XDocument document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            foreach (DayZCoreRow row in rows)
            {
                if (document.Root == null)
                {
                    continue;
                }

                if (row.Kind == "default")
                {
                    foreach (XElement element in document.Root.Descendants("default"))
                    {
                        if (string.Equals(Attr(element, "name"), row.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            element.SetAttributeValue("value", row.Value ?? string.Empty);
                        }
                    }
                }
                else if (row.Kind == "rootclass")
                {
                    foreach (XElement element in document.Root.Descendants("rootclass"))
                    {
                        if (string.Equals(Attr(element, "name"), row.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            element.SetAttributeValue("act", row.Value ?? string.Empty);
                        }
                    }
                }
                else if (row.Kind == "ce")
                {
                    foreach (XElement ce in document.Root.Elements("ce"))
                    {
                        string folder = Attr(ce, "folder");
                        foreach (XElement file in ce.Elements("file"))
                        {
                            string name = folder + "\\" + Attr(file, "name");
                            if (string.Equals(name, row.Name, StringComparison.OrdinalIgnoreCase))
                            {
                                file.SetAttributeValue("type", row.Value ?? string.Empty);
                            }
                        }
                    }
                }
            }

            return DayZMissionFiles.Save(serverId, relativePath, DayZTypesFile.WriteXml(document));
        }

        public static string RegisterTypesFile(string serverId, string folder, string fileName)
        {
            if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(fileName))
            {
                return "Type a folder and a file name.";
            }

            folder = folder.Trim().Replace('/', '\\');
            fileName = Path.GetFileName(fileName.Trim());
            if (folder.IndexOf("..", StringComparison.Ordinal) >= 0 || fileName.IndexOf("..", StringComparison.Ordinal) >= 0)
            {
                return "That path is outside this mission.";
            }

            string relativeCore = "cfgeconomycore.xml";
            string corePath = DayZMissionFiles.ResolveMissionPath(serverId, relativeCore);
            if (!File.Exists(corePath))
            {
                return "cfgeconomycore.xml is missing.";
            }

            XDocument document = XDocument.Load(corePath, LoadOptions.PreserveWhitespace);
            if (document.Root == null)
            {
                return "cfgeconomycore.xml has no root.";
            }

            XElement ce = null;
            foreach (XElement element in document.Root.Elements("ce"))
            {
                if (string.Equals(Attr(element, "folder"), folder, StringComparison.OrdinalIgnoreCase))
                {
                    ce = element;
                    break;
                }
            }

            if (ce == null)
            {
                ce = new XElement("ce", new XAttribute("folder", folder));
                document.Root.Add(ce);
            }

            bool found = false;
            foreach (XElement file in ce.Elements("file"))
            {
                if (string.Equals(Attr(file, "name"), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                ce.Add(new XElement("file", new XAttribute("name", fileName), new XAttribute("type", "types")));
            }

            string typesRelative = Path.Combine(folder, fileName);
            string typesPath = DayZMissionFiles.ResolveMissionPath(serverId, typesRelative);
            if (!File.Exists(typesPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(typesPath));
                File.WriteAllText(typesPath, "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n<types>\r\n</types>\r\n");
            }

            return DayZMissionFiles.Save(serverId, relativeCore, DayZTypesFile.WriteXml(document));
        }

        private static void ApplyFlags(XElement element, string text)
        {
            string[] parts = text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                element.SetAttributeValue(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim());
            }
        }

        private static string Children(XElement element)
        {
            XElement children = element.Element("children");
            if (children == null)
            {
                return string.Empty;
            }

            var names = new List<string>();
            foreach (XElement child in children.Elements("child"))
            {
                names.Add(Attr(child, "type"));
            }

            return string.Join(", ", names.ToArray());
        }

        private static string Child(XElement element, string name)
        {
            XElement child = element.Element(name);
            return child == null ? string.Empty : (child.Value ?? string.Empty).Trim();
        }

        private static void SetChild(XElement element, string name, string value)
        {
            XElement child = element.Element(name);
            if (child == null)
            {
                element.Add(new XElement(name, value ?? string.Empty));
                return;
            }

            child.Value = value ?? string.Empty;
        }

        private static string Attr(XElement element, string name)
        {
            XAttribute attribute = element.Attribute(name);
            return attribute == null ? string.Empty : attribute.Value;
        }

        private static XElement FindNamed(XElement root, string child, string name)
        {
            if (root == null)
            {
                return null;
            }

            foreach (XElement element in root.Elements(child))
            {
                if (string.Equals(Attr(element, "name"), name, StringComparison.OrdinalIgnoreCase))
                {
                    return element;
                }
            }

            return null;
        }
    }
}
