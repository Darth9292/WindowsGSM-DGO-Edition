using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.ModCatalog
{
    static class CatalogClients
    {
        private const int PageSize = 25;
        private static readonly Dictionary<string, int> ModIoGames = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public static async Task<CatalogSearchResult> SearchAsync(CatalogGame game, string query, bool includeClientOnly, int page)
        {
            if (game == null)
            {
                throw new InvalidOperationException("This game has no mod catalog.");
            }

            if (page < 1)
            {
                page = 1;
            }

            string needle = (query ?? string.Empty).Trim();
            if (game.Kind == CatalogKind.VintageStory)
            {
                return await SearchVintageAsync(needle, includeClientOnly, page);
            }

            if (game.Kind == CatalogKind.Thunderstore)
            {
                return await SearchThunderstoreAsync(game, needle, page);
            }

            if (game.Kind == CatalogKind.Reforger)
            {
                return await SearchReforgerAsync(needle, page);
            }

            if (game.Kind == CatalogKind.ModIo)
            {
                return await SearchModIoAsync(game, needle, page);
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                return await SearchCurseForgeAsync(needle, page);
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                return await SearchNexusAsync(game, needle, page);
            }

            throw new InvalidOperationException("This catalog is not set up.");
        }

        public static async Task<CatalogMod> LookupAsync(CatalogGame game, string id)
        {
            string clean = NormalizeId(game, id);
            if (string.IsNullOrWhiteSpace(clean))
            {
                throw new InvalidOperationException("Enter a mod id.");
            }

            if (game.Kind == CatalogKind.VintageStory)
            {
                return await LookupVintageAsync(clean);
            }

            if (game.Kind == CatalogKind.Thunderstore)
            {
                return await LookupThunderstoreAsync(clean);
            }

            if (game.Kind == CatalogKind.Reforger)
            {
                return await LookupReforgerAsync(clean);
            }

            if (game.Kind == CatalogKind.ModIo)
            {
                if (!ModApiKeys.Has(ModApiKeys.ModIo))
                {
                    return new CatalogMod { Id = clean, Name = "mod.io " + clean, Side = "both" };
                }

                return await LookupModIoAsync(game, clean);
            }

            if (game.Kind == CatalogKind.CurseForge)
            {
                if (!ModApiKeys.Has(ModApiKeys.CurseForge))
                {
                    return new CatalogMod { Id = clean, Name = "CurseForge " + clean, Side = "both" };
                }

                return await LookupCurseForgeAsync(clean);
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                return await LookupNexusAsync(game, clean);
            }

            throw new InvalidOperationException("This catalog is not set up.");
        }

        public static string NormalizeId(CatalogGame game, string raw)
        {
            string text = (raw ?? string.Empty).Trim();
            if (text.Length == 0 || game == null)
            {
                return text;
            }

            if (game.Kind == CatalogKind.Reforger)
            {
                int slash = text.LastIndexOf('/');
                if (slash >= 0 && slash < text.Length - 1)
                {
                    text = text.Substring(slash + 1);
                }

                return text.Trim().ToUpperInvariant();
            }

            if (game.Kind == CatalogKind.Thunderstore)
            {
                text = text.Replace('\\', '/');
                int package = text.IndexOf("/package/", StringComparison.OrdinalIgnoreCase);
                if (package >= 0)
                {
                    string rest = text.Substring(package + 9).Trim('/');
                    string[] parts = rest.Split('/');
                    if (parts.Length >= 2)
                    {
                        return parts[0] + "/" + parts[1];
                    }
                }

                return text.Trim('/');
            }

            if (game.Kind == CatalogKind.Nexus)
            {
                int mods = text.IndexOf("/mods/", StringComparison.OrdinalIgnoreCase);
                if (mods >= 0)
                {
                    string rest = text.Substring(mods + 6);
                    int cut = rest.IndexOfAny(new[] { '/', '?', '#' });
                    return cut >= 0 ? rest.Substring(0, cut) : rest;
                }
            }

            if (game.Kind == CatalogKind.VintageStory)
            {
                int show = text.LastIndexOf('/');
                if (text.IndexOf("vintagestory.at", StringComparison.OrdinalIgnoreCase) >= 0 && show >= 0)
                {
                    return text.Substring(show + 1);
                }
            }

            string digits = Digits(text);
            if ((game.Kind == CatalogKind.ModIo || game.Kind == CatalogKind.CurseForge || game.Kind == CatalogKind.Nexus) && digits.Length > 0 && digits.Length == text.Length)
            {
                return digits;
            }

            if (game.Kind == CatalogKind.ModIo || game.Kind == CatalogKind.CurseForge)
            {
                if (digits.Length > 0 && text.IndexOf("http", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return digits;
                }
            }

            return text;
        }

        private static async Task<CatalogSearchResult> SearchVintageAsync(string query, bool includeClientOnly, int page)
        {
            string url = "https://mods.vintagestory.at/api/mods?orderby=downloads";
            if (query.Length > 0)
            {
                url += "&text=" + Uri.EscapeDataString(query);
            }

            JObject root = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            JArray mods = root == null ? null : root["mods"] as JArray;
            var matched = new List<CatalogMod>();
            if (mods != null)
            {
                foreach (JToken token in mods)
                {
                    JObject item = token as JObject;
                    if (item == null)
                    {
                        continue;
                    }

                    string side = ((string)item["side"] ?? string.Empty).Trim();
                    if (!includeClientOnly && string.Equals(side, "client", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string alias = (string)item["urlalias"];
                    if (string.IsNullOrWhiteSpace(alias))
                    {
                        alias = item["modid"] == null ? null : item["modid"].ToString();
                    }

                    matched.Add(new CatalogMod
                    {
                        Id = alias,
                        Name = (string)item["name"] ?? alias,
                        Author = (string)item["author"],
                        Side = string.IsNullOrWhiteSpace(side) ? "both" : side,
                        Summary = StripHtml((string)item["summary"]),
                        PageUrl = "https://mods.vintagestory.at/" + alias,
                        Extra = item["downloads"] == null ? string.Empty : item["downloads"].ToString()
                    });
                }
            }

            return Slice(matched, page, null);
        }

        private static async Task<CatalogMod> LookupVintageAsync(string id)
        {
            JObject root = await CatalogHttp.GetJsonAsync("https://mods.vintagestory.at/api/mod/" + Uri.EscapeDataString(id), null) as JObject;
            JObject mod = root == null ? null : root["mod"] as JObject;
            if (mod == null)
            {
                throw new InvalidOperationException("Vintage Story has no mod named " + id + ".");
            }

            string alias = (string)mod["urlalias"] ?? id;
            string download = null;
            string version = null;
            JArray releases = mod["releases"] as JArray;
            if (releases != null && releases.Count > 0)
            {
                JObject latest = releases[0] as JObject;
                if (latest != null)
                {
                    download = (string)latest["mainfile"];
                    version = (string)latest["modversion"];
                }
            }

            return new CatalogMod
            {
                Id = alias,
                Name = (string)mod["name"] ?? alias,
                Author = (string)mod["author"],
                Version = version,
                Side = (string)mod["side"] ?? "both",
                Summary = StripHtml((string)mod["summary"]),
                PageUrl = "https://mods.vintagestory.at/" + alias,
                DownloadUrl = download
            };
        }

        private static async Task<CatalogSearchResult> SearchThunderstoreAsync(CatalogGame game, string query, int page)
        {
            if (query.IndexOf('/') >= 0)
            {
                CatalogMod one = await LookupThunderstoreAsync(NormalizeId(game, query));
                var single = new List<CatalogMod>();
                single.Add(one);
                return new CatalogSearchResult { Mods = single, Page = 1, HasMore = false };
            }

            string url = "https://thunderstore.io/api/cyberstorm/listing/" + game.Community + "/?page=" + page.ToString();
            if (query.Length > 0)
            {
                url += "&q=" + Uri.EscapeDataString(query);
            }

            JObject root = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            var mods = new List<CatalogMod>();
            JArray results = root == null ? null : root["results"] as JArray;
            if (results != null)
            {
                foreach (JToken token in results)
                {
                    CatalogMod mod = ReadThunderstoreListing(token as JObject);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            bool hasMore = root != null && root["next"] != null && root["next"].Type != JTokenType.Null;
            string note = query.Length == 0 ? "Showing the Thunderstore list for this game. Type a name to narrow it." : null;
            return new CatalogSearchResult
            {
                Mods = mods,
                Page = page,
                HasMore = hasMore,
                Note = note
            };
        }

        private static async Task<CatalogMod> LookupThunderstoreAsync(string id)
        {
            string[] parts = (id ?? string.Empty).Split('/');
            if (parts.Length < 2)
            {
                throw new InvalidOperationException("Use a Thunderstore name such as author/ModName.");
            }

            JObject item = await CatalogHttp.GetJsonAsync("https://thunderstore.io/api/experimental/package/" + Uri.EscapeDataString(parts[0]) + "/" + Uri.EscapeDataString(parts[1]) + "/", null) as JObject;
            CatalogMod mod = ReadThunderstore(item);
            if (mod == null)
            {
                throw new InvalidOperationException("Thunderstore has no package named " + id + ".");
            }

            return mod;
        }

        private static CatalogMod ReadThunderstoreListing(JObject item)
        {
            if (item == null)
            {
                return null;
            }

            string ns = (string)item["namespace"];
            string name = (string)item["name"];
            if (string.IsNullOrWhiteSpace(ns) || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            return new CatalogMod
            {
                Id = ns + "/" + name,
                Name = name,
                Author = ns,
                Side = "both",
                Summary = (string)item["description"] ?? string.Empty,
                PageUrl = "https://thunderstore.io/package/" + ns + "/" + name + "/",
                Extra = item["download_count"] == null ? string.Empty : item["download_count"].ToString()
            };
        }

        private static CatalogMod ReadThunderstore(JObject item)
        {
            if (item == null)
            {
                return null;
            }

            string ns = (string)item["namespace"] ?? (string)item["owner"];
            string name = (string)item["name"];
            if (string.IsNullOrWhiteSpace(ns) || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            JObject latest = item["latest"] as JObject;
            return new CatalogMod
            {
                Id = ns + "/" + name,
                Name = name,
                Author = ns,
                Version = latest == null ? null : (string)latest["version_number"],
                Side = "both",
                Summary = latest == null ? string.Empty : ((string)latest["description"] ?? string.Empty),
                PageUrl = (string)item["package_url"],
                DownloadUrl = latest == null ? null : (string)latest["download_url"],
                Extra = latest == null || latest["downloads"] == null ? string.Empty : latest["downloads"].ToString()
            };
        }

        private static async Task<CatalogSearchResult> SearchReforgerAsync(string query, int page)
        {
            string url = "https://api.reforgermods.net/v2/mods?page=" + page.ToString();
            if (query.Length > 0)
            {
                url += "&search=" + Uri.EscapeDataString(query);
            }

            JObject root = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            var mods = new List<CatalogMod>();
            JArray data = root == null ? null : root["data"] as JArray;
            if (data != null)
            {
                foreach (JToken token in data)
                {
                    CatalogMod mod = ReadReforger(token as JObject);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            int totalPages = 1;
            JObject meta = root == null ? null : root["meta"] as JObject;
            if (meta != null && meta["totalPages"] != null)
            {
                totalPages = (int)meta["totalPages"];
            }

            return new CatalogSearchResult
            {
                Mods = mods,
                Page = page,
                HasMore = page < totalPages,
                Note = "Search uses a community index of the Bohemia Workshop."
            };
        }

        private static async Task<CatalogMod> LookupReforgerAsync(string id)
        {
            try
            {
                JObject root = await CatalogHttp.GetJsonAsync("https://api.reforgermods.net/v2/mods/" + Uri.EscapeDataString(id), null) as JObject;
                JObject data = root == null ? null : (root["data"] as JObject ?? root);
                CatalogMod mod = ReadReforger(data);
                if (mod != null)
                {
                    return mod;
                }
            }
            catch
            {
            }

            return new CatalogMod
            {
                Id = id,
                Name = id,
                Side = "both",
                PageUrl = "https://reforger.armaplatform.com/workshop/" + id
            };
        }

        private static CatalogMod ReadReforger(JObject item)
        {
            if (item == null)
            {
                return null;
            }

            string id = (string)item["id"];
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            return new CatalogMod
            {
                Id = id.ToUpperInvariant(),
                Name = (string)item["name"] ?? id,
                Author = (string)item["author"],
                Version = (string)item["version"],
                Side = "both",
                Summary = (string)item["summary"] ?? string.Empty,
                PageUrl = (string)item["workshopUrl"] ?? ("https://reforger.armaplatform.com/workshop/" + id),
                Extra = (string)item["sizeFormatted"]
            };
        }

        private static async Task<CatalogSearchResult> SearchModIoAsync(CatalogGame game, string query, int page)
        {
            RequireKey(ModApiKeys.ModIo, "mod.io");
            int gameId = await ModIoGameIdAsync(game.NameId);
            int offset = (page - 1) * PageSize;
            string url = "https://api.mod.io/v1/games/" + gameId.ToString() + "/mods?api_key=" + Uri.EscapeDataString(ModApiKeys.Read(ModApiKeys.ModIo))
                + "&_limit=" + PageSize.ToString() + "&_offset=" + offset.ToString() + "&_sort=-downloads_total";
            if (query.Length > 0)
            {
                url += "&_q=" + Uri.EscapeDataString(query);
            }

            JObject root = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            var mods = new List<CatalogMod>();
            JArray data = root == null ? null : root["data"] as JArray;
            if (data != null)
            {
                foreach (JToken token in data)
                {
                    CatalogMod mod = ReadModIo(token as JObject, game.NameId);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            int total = 0;
            if (root != null && root["result_total"] != null)
            {
                total = (int)root["result_total"];
            }

            return new CatalogSearchResult
            {
                Mods = mods,
                Page = page,
                HasMore = offset + mods.Count < total
            };
        }

        private static async Task<CatalogMod> LookupModIoAsync(CatalogGame game, string id)
        {
            RequireKey(ModApiKeys.ModIo, "mod.io");
            int gameId = await ModIoGameIdAsync(game.NameId);
            string url = "https://api.mod.io/v1/games/" + gameId.ToString() + "/mods/" + Uri.EscapeDataString(id) + "?api_key=" + Uri.EscapeDataString(ModApiKeys.Read(ModApiKeys.ModIo));
            JObject item = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            CatalogMod mod = ReadModIo(item, game.NameId);
            if (mod == null)
            {
                throw new InvalidOperationException("mod.io has no mod " + id + " for this game.");
            }

            return mod;
        }

        private static async Task<int> ModIoGameIdAsync(string nameId)
        {
            int cached;
            if (ModIoGames.TryGetValue(nameId, out cached))
            {
                return cached;
            }

            string url = "https://api.mod.io/v1/games?name_id=" + Uri.EscapeDataString(nameId) + "&api_key=" + Uri.EscapeDataString(ModApiKeys.Read(ModApiKeys.ModIo));
            JObject root = await CatalogHttp.GetJsonAsync(url, null) as JObject;
            JArray data = root == null ? null : root["data"] as JArray;
            if (data == null || data.Count == 0 || data[0]["id"] == null)
            {
                throw new InvalidOperationException("mod.io did not return a game id for " + nameId + ".");
            }

            int id = (int)data[0]["id"];
            ModIoGames[nameId] = id;
            return id;
        }

        private static CatalogMod ReadModIo(JObject item, string nameId)
        {
            if (item == null || item["id"] == null)
            {
                return null;
            }

            string id = item["id"].ToString();
            string author = null;
            JObject submitted = item["submitted_by"] as JObject;
            if (submitted != null)
            {
                author = (string)submitted["username"];
            }

            return new CatalogMod
            {
                Id = id,
                Name = (string)item["name"] ?? id,
                Author = author,
                Side = "both",
                Summary = (string)item["summary"] ?? string.Empty,
                PageUrl = "https://mod.io/g/" + nameId + "/m/" + ((string)item["name_id"] ?? id),
                Extra = item["stats"] == null || item["stats"]["downloads_total"] == null ? string.Empty : item["stats"]["downloads_total"].ToString()
            };
        }

        private static async Task<CatalogSearchResult> SearchCurseForgeAsync(string query, int page)
        {
            RequireKey(ModApiKeys.CurseForge, "CurseForge");
            int index = (page - 1) * PageSize;
            string url = "https://api.curseforge.com/v1/mods/search?gameId=83374&pageSize=" + PageSize.ToString() + "&index=" + index.ToString() + "&sortField=2&sortOrder=desc";
            if (query.Length > 0)
            {
                url += "&searchFilter=" + Uri.EscapeDataString(query);
            }

            JObject root = await CatalogHttp.GetJsonAsync(url, CurseHeaders()) as JObject;
            var mods = new List<CatalogMod>();
            JArray data = root == null ? null : root["data"] as JArray;
            if (data != null)
            {
                foreach (JToken token in data)
                {
                    CatalogMod mod = ReadCurseForge(token as JObject);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            int total = 0;
            JObject pagination = root == null ? null : root["pagination"] as JObject;
            if (pagination != null && pagination["totalCount"] != null)
            {
                total = (int)pagination["totalCount"];
            }

            return new CatalogSearchResult
            {
                Mods = mods,
                Page = page,
                HasMore = index + mods.Count < total
            };
        }

        private static async Task<CatalogMod> LookupCurseForgeAsync(string id)
        {
            RequireKey(ModApiKeys.CurseForge, "CurseForge");
            JObject root = await CatalogHttp.GetJsonAsync("https://api.curseforge.com/v1/mods/" + Uri.EscapeDataString(id), CurseHeaders()) as JObject;
            JObject data = root == null ? null : root["data"] as JObject;
            CatalogMod mod = ReadCurseForge(data);
            if (mod == null)
            {
                throw new InvalidOperationException("CurseForge has no project " + id + ".");
            }

            return mod;
        }

        private static CatalogMod ReadCurseForge(JObject item)
        {
            if (item == null || item["id"] == null)
            {
                return null;
            }

            string id = item["id"].ToString();
            string author = null;
            JArray authors = item["authors"] as JArray;
            if (authors != null && authors.Count > 0)
            {
                author = (string)authors[0]["name"];
            }

            string page = null;
            JObject links = item["links"] as JObject;
            if (links != null)
            {
                page = (string)links["websiteUrl"];
            }

            return new CatalogMod
            {
                Id = id,
                Name = (string)item["name"] ?? id,
                Author = author,
                Side = "both",
                Summary = (string)item["summary"] ?? string.Empty,
                PageUrl = page,
                Extra = item["downloadCount"] == null ? string.Empty : item["downloadCount"].ToString()
            };
        }

        private static Dictionary<string, string> CurseHeaders()
        {
            var headers = new Dictionary<string, string>();
            headers["x-api-key"] = ModApiKeys.Read(ModApiKeys.CurseForge);
            headers["Accept"] = "application/json";
            return headers;
        }

        private static async Task<CatalogSearchResult> SearchNexusAsync(CatalogGame game, string query, int page)
        {
            RequireKey(ModApiKeys.Nexus, "Nexus");
            if (query.Length == 0)
            {
                return await NexusListAsync(game, "latest_updated", page);
            }

            if (Digits(query) == query)
            {
                CatalogMod one = await LookupNexusAsync(game, query);
                var single = new List<CatalogMod>();
                single.Add(one);
                return new CatalogSearchResult { Mods = single, Page = 1, HasMore = false };
            }

            try
            {
                return await NexusGraphqlAsync(game, query, page);
            }
            catch
            {
                CatalogSearchResult fallback = await NexusListAsync(game, "latest_updated", 1);
                var matched = new List<CatalogMod>();
                foreach (CatalogMod mod in fallback.Mods)
                {
                    string hay = (mod.Name ?? string.Empty) + " " + (mod.Summary ?? string.Empty);
                    if (hay.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        matched.Add(mod);
                    }
                }

                return Slice(matched, page, "Nexus name search used the latest updated list because the search service did not answer.");
            }
        }

        private static async Task<CatalogSearchResult> NexusGraphqlAsync(CatalogGame game, string query, int page)
        {
            int offset = (page - 1) * PageSize;
            string wildcard = query.IndexOf('*') >= 0 ? query : ("*" + query + "*");
            var payload = new JObject();
            payload["query"] = "query Search($filter: ModsFilter, $count: Int, $offset: Int) { mods(filter: $filter, count: $count, offset: $offset) { totalCount nodes { modId name summary author version } } }";
            var variables = new JObject();
            var filter = new JObject();
            filter["gameDomainName"] = new JObject { ["value"] = game.NexusGame, ["op"] = "EQUALS" };
            filter["name"] = new JObject { ["value"] = wildcard, ["op"] = "WILDCARD" };
            variables["filter"] = filter;
            variables["count"] = PageSize;
            variables["offset"] = offset;
            payload["variables"] = variables;

            var headers = NexusHeaders();
            JObject root = await CatalogHttp.PostJsonAsync("https://api.nexusmods.com/v2/graphql", payload.ToString(), headers) as JObject;
            JObject data = root == null ? null : root["data"] as JObject;
            JObject modsNode = data == null ? null : data["mods"] as JObject;
            var mods = new List<CatalogMod>();
            JArray nodes = modsNode == null ? null : modsNode["nodes"] as JArray;
            if (nodes != null)
            {
                foreach (JToken token in nodes)
                {
                    CatalogMod mod = ReadNexus(token as JObject, game.NexusGame);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            int total = mods.Count;
            if (modsNode != null && modsNode["totalCount"] != null)
            {
                total = (int)modsNode["totalCount"];
            }

            return new CatalogSearchResult
            {
                Mods = mods,
                Page = page,
                HasMore = offset + mods.Count < total
            };
        }

        private static async Task<CatalogSearchResult> NexusListAsync(CatalogGame game, string list, int page)
        {
            JArray data = await CatalogHttp.GetJsonAsync("https://api.nexusmods.com/v1/games/" + game.NexusGame + "/mods/" + list + ".json", NexusHeaders()) as JArray;
            var mods = new List<CatalogMod>();
            if (data != null)
            {
                foreach (JToken token in data)
                {
                    CatalogMod mod = ReadNexus(token as JObject, game.NexusGame);
                    if (mod != null)
                    {
                        mods.Add(mod);
                    }
                }
            }

            return Slice(mods, page, "Showing recently updated Nexus mods. Type a name or a Nexus mod id to search.");
        }

        private static async Task<CatalogMod> LookupNexusAsync(CatalogGame game, string id)
        {
            RequireKey(ModApiKeys.Nexus, "Nexus");
            JObject item = await CatalogHttp.GetJsonAsync("https://api.nexusmods.com/v1/games/" + game.NexusGame + "/mods/" + Uri.EscapeDataString(id) + ".json", NexusHeaders()) as JObject;
            CatalogMod mod = ReadNexus(item, game.NexusGame);
            if (mod == null)
            {
                throw new InvalidOperationException("Nexus has no 7 Days to Die mod " + id + ".");
            }

            return mod;
        }

        private static CatalogMod ReadNexus(JObject item, string game)
        {
            if (item == null)
            {
                return null;
            }

            string id = item["mod_id"] != null ? item["mod_id"].ToString() : (item["modId"] == null ? null : item["modId"].ToString());
            if (string.IsNullOrWhiteSpace(id))
            {
                return null;
            }

            return new CatalogMod
            {
                Id = id,
                Name = (string)item["name"] ?? id,
                Author = (string)item["author"],
                Version = (string)item["version"],
                Side = "both",
                Summary = (string)item["summary"] ?? string.Empty,
                PageUrl = "https://www.nexusmods.com/" + game + "/mods/" + id
            };
        }

        private static Dictionary<string, string> NexusHeaders()
        {
            var headers = new Dictionary<string, string>();
            headers["apikey"] = ModApiKeys.Read(ModApiKeys.Nexus);
            headers["Accept"] = "application/json";
            return headers;
        }

        private static void RequireKey(string name, string label)
        {
            if (!ModApiKeys.Has(name))
            {
                throw new InvalidOperationException("Paste your " + label + " API key on the API keys tab first.");
            }
        }

        private static CatalogSearchResult Slice(List<CatalogMod> mods, int page, string note)
        {
            int start = (page - 1) * PageSize;
            var slice = new List<CatalogMod>();
            if (start < mods.Count)
            {
                int take = Math.Min(PageSize, mods.Count - start);
                slice.AddRange(mods.GetRange(start, take));
            }

            return new CatalogSearchResult
            {
                Mods = slice,
                Page = page,
                HasMore = start + slice.Count < mods.Count,
                Note = note
            };
        }

        private static string Digits(string text)
        {
            var digits = new StringBuilder();
            foreach (char character in text ?? string.Empty)
            {
                if (char.IsDigit(character))
                {
                    digits.Append(character);
                }
            }

            return digits.ToString();
        }

        private static string StripHtml(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var clean = new StringBuilder(text.Length);
            bool tag = false;
            foreach (char character in text)
            {
                if (character == '<')
                {
                    tag = true;
                    continue;
                }

                if (character == '>')
                {
                    tag = false;
                    continue;
                }

                if (!tag)
                {
                    clean.Append(character);
                }
            }

            return clean.ToString().Trim();
        }
    }
}
