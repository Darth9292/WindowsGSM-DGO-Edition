using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZTypeRow
    {
        public bool Selected { get; set; }
        public string File { get; set; }
        public string Name { get; set; }
        public string Nominal { get; set; }
        public string Min { get; set; }
        public string Lifetime { get; set; }
        public string Restock { get; set; }
        public string QuantMin { get; set; }
        public string QuantMax { get; set; }
        public string Cost { get; set; }
        public string Category { get; set; }
        public string Usage { get; set; }
        public string Value { get; set; }
        public string Flags { get; set; }
        public string Warning { get; set; }
        public XElement Element { get; set; }
    }

    public sealed class DayZTypesDocument
    {
        public string Path;
        public string RelativePath;
        public XDocument Document;
        public List<DayZTypeRow> Rows = new List<DayZTypeRow>();
    }

    public static class DayZTypesFile
    {
        public static List<DayZTypesDocument> LoadAll(string serverId)
        {
            var documents = new List<DayZTypesDocument>();
            foreach (DayZMissionFile file in DayZMissionFiles.List(serverId))
            {
                if (!file.Exists)
                {
                    continue;
                }

                if (!IsTypesFile(file))
                {
                    continue;
                }

                documents.Add(Load(file.FullPath, file.RelativePath));
            }

            return documents;
        }

        public static DayZTypesDocument Load(string path, string relativePath)
        {
            var loaded = new DayZTypesDocument();
            loaded.Path = path;
            loaded.RelativePath = relativePath;
            loaded.Document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
            if (loaded.Document.Root == null)
            {
                return loaded;
            }

            foreach (XElement type in loaded.Document.Root.Elements("type"))
            {
                loaded.Rows.Add(ReadRow(type, relativePath));
            }

            return loaded;
        }

        public static string Save(string serverId, DayZTypesDocument loaded)
        {
            if (loaded == null || loaded.Document == null)
            {
                return "Nothing was loaded.";
            }

            string name = Path.GetFileName(loaded.RelativePath ?? string.Empty) ?? string.Empty;
            if (name.IndexOf("spawnabletypes", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "That file is not a types file.";
            }

            string currentPath = DayZMissionFiles.ResolveMissionPath(serverId, loaded.RelativePath);
            if (!string.Equals(Path.GetFullPath(loaded.Path ?? string.Empty), Path.GetFullPath(currentPath), StringComparison.OrdinalIgnoreCase))
            {
                return "The mission changed. Reload types before saving.";
            }

            DayZTypesDocument fresh = Load(currentPath, loaded.RelativePath);
            foreach (DayZTypeRow row in loaded.Rows)
            {
                DayZTypeRow target = null;
                foreach (DayZTypeRow candidate in fresh.Rows)
                {
                    if (string.Equals(candidate.Name, row.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        target = candidate;
                        break;
                    }
                }

                if (target == null)
                {
                    continue;
                }

                target.Nominal = row.Nominal;
                target.Min = row.Min;
                target.Lifetime = row.Lifetime;
                target.Restock = row.Restock;
                target.QuantMin = row.QuantMin;
                target.QuantMax = row.QuantMax;
                target.Cost = row.Cost;
                target.Category = row.Category;
                target.Usage = row.Usage;
                target.Value = row.Value;
                target.Flags = row.Flags;
                WriteRow(target);
            }

            string text = WriteXml(fresh.Document);
            return DayZMissionFiles.Save(serverId, loaded.RelativePath, text);
        }

        private static bool IsTypesFile(DayZMissionFile file)
        {
            if (file == null)
            {
                return false;
            }

            if (IsSpawnableFile(file))
            {
                return false;
            }

            return IsTypesPath(file.RelativePath, file.Kind);
        }

        private static bool IsSpawnableFile(DayZMissionFile file)
        {
            string kind = file.Kind ?? string.Empty;
            if (kind.IndexOf("spawnable", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return true;
            }

            string name = Path.GetFileName(file.RelativePath) ?? string.Empty;
            return name.IndexOf("spawnabletypes", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool IsTypesPath(string relativePath, string kind)
        {
            string name = Path.GetFileName(relativePath ?? string.Empty) ?? string.Empty;
            if (name.IndexOf("spawnabletypes", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            if (string.Equals(kind, "types", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return name.Equals("types.xml", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_types.xml", StringComparison.OrdinalIgnoreCase);
        }

        public static DayZTypeRow Find(IEnumerable<DayZTypesDocument> documents, string name)
        {
            foreach (DayZTypesDocument document in documents)
            {
                foreach (DayZTypeRow row in document.Rows)
                {
                    if (string.Equals(row.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        return row;
                    }
                }
            }

            return null;
        }

        private static DayZTypeRow ReadRow(XElement type, string relativePath)
        {
            var row = new DayZTypeRow();
            row.Element = type;
            row.File = relativePath;
            row.Name = Attr(type, "name");
            row.Nominal = Child(type, "nominal");
            row.Min = Child(type, "min");
            row.Lifetime = Child(type, "lifetime");
            row.Restock = Child(type, "restock");
            row.QuantMin = Child(type, "quantmin");
            row.QuantMax = Child(type, "quantmax");
            row.Cost = Child(type, "cost");
            row.Category = Names(type, "category");
            row.Usage = Names(type, "usage");
            row.Value = Names(type, "value");
            row.Flags = Flags(type.Element("flags"));
            row.Warning = Warning(row);
            return row;
        }

        private static void WriteRow(DayZTypeRow row)
        {
            if (row == null || row.Element == null)
            {
                return;
            }

            SetChild(row.Element, "nominal", row.Nominal);
            SetChild(row.Element, "min", row.Min);
            SetChild(row.Element, "lifetime", row.Lifetime);
            SetChild(row.Element, "restock", row.Restock);
            SetChild(row.Element, "quantmin", row.QuantMin);
            SetChild(row.Element, "quantmax", row.QuantMax);
            SetChild(row.Element, "cost", row.Cost);
            SetNames(row.Element, "category", row.Category);
            SetNames(row.Element, "usage", row.Usage);
            SetNames(row.Element, "value", row.Value);
            SetFlags(row.Element, row.Flags);
            row.Warning = Warning(row);
        }

        private static string Warning(DayZTypeRow row)
        {
            int nominal;
            int min;
            bool hasNominal = int.TryParse(row.Nominal, NumberStyles.Integer, CultureInfo.InvariantCulture, out nominal);
            bool hasMin = int.TryParse(row.Min, NumberStyles.Integer, CultureInfo.InvariantCulture, out min);
            if (hasNominal && hasMin && nominal < min)
            {
                return "nominal is below min";
            }

            if (string.IsNullOrWhiteSpace(row.Usage) && (row.Flags == null || row.Flags.IndexOf("crafted=1", StringComparison.OrdinalIgnoreCase) < 0))
            {
                return "no usage";
            }

            return string.Empty;
        }

        private static string Flags(XElement flags)
        {
            if (flags == null)
            {
                return string.Empty;
            }

            var parts = new List<string>();
            foreach (XAttribute attribute in flags.Attributes())
            {
                parts.Add(attribute.Name.LocalName + "=" + attribute.Value);
            }

            return string.Join(" ", parts.ToArray());
        }

        private static void SetFlags(XElement type, string text)
        {
            XElement flags = type.Element("flags");
            if (flags == null)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    return;
                }

                flags = new XElement("flags");
                type.Add(flags);
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            string[] parts = text.Split(new[] { ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string part in parts)
            {
                int eq = part.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                flags.SetAttributeValue(part.Substring(0, eq).Trim(), part.Substring(eq + 1).Trim());
            }
        }

        private static string Names(XElement type, string child)
        {
            var names = new List<string>();
            foreach (XElement element in type.Elements(child))
            {
                string name = Attr(element, "name");
                if (!string.IsNullOrWhiteSpace(name))
                {
                    names.Add(name);
                }
            }

            return string.Join(", ", names.ToArray());
        }

        private static void SetNames(XElement type, string child, string text)
        {
            var wanted = new List<string>();
            if (!string.IsNullOrWhiteSpace(text))
            {
                foreach (string part in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string name = part.Trim();
                    if (name.Length > 0)
                    {
                        wanted.Add(name);
                    }
                }
            }

            List<XElement> existing = type.Elements(child).ToList();
            if (wanted.Count == 0)
            {
                return;
            }

            foreach (XElement element in existing)
            {
                element.Remove();
            }

            XElement after = type.Element("flags") ?? type.Element("cost") ?? type.Elements().LastOrDefault();
            foreach (string name in wanted)
            {
                var element = new XElement(child, new XAttribute("name", name));
                if (after == null)
                {
                    type.Add(element);
                }
                else
                {
                    after.AddAfterSelf(element);
                    after = element;
                }
            }
        }

        private static string Child(XElement type, string name)
        {
            XElement child = type.Element(name);
            return child == null ? string.Empty : (child.Value ?? string.Empty).Trim();
        }

        private static void SetChild(XElement type, string name, string value)
        {
            XElement child = type.Element(name);
            if (child == null)
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    return;
                }

                type.AddFirst(new XElement(name, value.Trim()));
                return;
            }

            child.Value = value == null ? string.Empty : value.Trim();
        }

        private static string Attr(XElement element, string name)
        {
            XAttribute attribute = element.Attribute(name);
            return attribute == null ? string.Empty : attribute.Value;
        }

        public static string WriteXml(XDocument document)
        {
            var settings = new XmlWriterSettings();
            settings.Encoding = new UTF8Encoding(false);
            settings.Indent = true;
            settings.IndentChars = "    ";
            settings.OmitXmlDeclaration = false;
            settings.NewLineChars = "\r\n";
            var builder = new StringBuilder();
            using (var writer = XmlWriter.Create(new Utf8StringWriter(builder), settings))
            {
                document.Save(writer);
            }

            return builder.ToString();
        }

        private sealed class Utf8StringWriter : StringWriter
        {
            public Utf8StringWriter(StringBuilder builder) : base(builder)
            {
            }

            public override Encoding Encoding
            {
                get { return new UTF8Encoding(false); }
            }
        }
    }
}
