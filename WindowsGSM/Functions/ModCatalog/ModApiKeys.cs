using System.IO;
using WindowsGSM.GameServer;

namespace WindowsGSM.Functions.ModCatalog
{
    /// <summary>
    /// User-supplied catalog keys. Each value is stored as its own secret file
    /// under the WindowsGSM configs folder and is never written to a server log.
    /// </summary>
    public static class ModApiKeys
    {
        public const string ModIo = "modio";
        public const string CurseForge = "curseforge";
        public const string Nexus = "nexus";
        public const string AbioticToken = "abiotic-modio-token";
        public const string EcoToken = "eco-modio-token";

        public static string Read(string name)
        {
            return Dedicated.ReadSecret(PathFor(name));
        }

        public static void Write(string name, string value)
        {
            string path = PathFor(name);
            string trimmed = (value ?? string.Empty).Trim();
            if (trimmed.Length == 0)
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }

            Dedicated.WriteSecret(path, trimmed);
        }

        public static bool Has(string name)
        {
            return !string.IsNullOrWhiteSpace(Read(name));
        }

        public static bool HasSearchKey(CatalogGame game)
        {
            if (game == null || !game.NeedsSearchKey)
            {
                return true;
            }

            if (game.Kind == CatalogKind.ModIo)
            {
                return Has(ModIo);
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                return Has(CurseForge);
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                return Has(Nexus);
            }

            return true;
        }

        public static string SearchKeyHint(CatalogGame game)
        {
            if (game == null)
            {
                return string.Empty;
            }

            if (game.Kind == CatalogKind.ModIo)
            {
                return "Paste your mod.io API key on the API keys tab to search. You can still add a mod by id.";
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                return "Paste your CurseForge API key on the API keys tab to search. You can still add a mod by project id.";
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                return "Paste your Nexus API key on the API keys tab to search. Automatic download needs Nexus Premium. A free account can use Install zip.";
            }

            return string.Empty;
        }

        private static string PathFor(string name)
        {
            return ServerPath.Get(ServerPath.FolderName.Configs, "mod-catalog", name + ".key");
        }
    }
}
