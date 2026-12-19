using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace WindowsGSM.Functions.ModCatalog
{
    static class CatalogStore
    {
        public static List<CatalogInstall> Load(string serverId)
        {
            string path = RecordPath(serverId);
            if (!File.Exists(path))
            {
                return new List<CatalogInstall>();
            }

            try
            {
                List<CatalogInstall> rows = JsonConvert.DeserializeObject<List<CatalogInstall>>(File.ReadAllText(path));
                return rows ?? new List<CatalogInstall>();
            }
            catch
            {
                return new List<CatalogInstall>();
            }
        }

        public static void Save(string serverId, List<CatalogInstall> rows)
        {
            string path = RecordPath(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonConvert.SerializeObject(rows ?? new List<CatalogInstall>(), Formatting.Indented), new UTF8Encoding(false));
        }

        public static CatalogInstall Find(List<CatalogInstall> rows, string id)
        {
            if (rows == null || string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            foreach (CatalogInstall row in rows)
            {
                if (string.Equals(row.Id, id, StringComparison.OrdinalIgnoreCase))
                {
                    return row;
                }
            }

            return null;
        }

        public static List<CatalogInstall> Enabled(string serverId)
        {
            var enabled = new List<CatalogInstall>();
            foreach (CatalogInstall row in Load(serverId))
            {
                if (row.Enabled)
                {
                    enabled.Add(row);
                }
            }

            return enabled;
        }

        private static string RecordPath(string serverId)
        {
            return ServerPath.GetServersConfigs(serverId, "mod-catalog.json");
        }
    }
}
