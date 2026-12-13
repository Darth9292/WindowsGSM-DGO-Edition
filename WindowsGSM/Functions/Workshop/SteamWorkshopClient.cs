using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class WorkshopItem
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Summary { get; set; }
        public string PreviewUrl { get; set; }
        public long FileSize { get; set; }
        public long TimeUpdated { get; set; }
        public long Subscriptions { get; set; }
    }

    public sealed class WorkshopQueryResult
    {
        public List<WorkshopItem> Items { get; set; } = new List<WorkshopItem>();
        public string Error { get; set; }
        public bool LookedUpById { get; set; }
    }

    /// <summary>
    /// Browses the public Steam Workshop page, then loads titles from
    /// ISteamRemoteStorage/GetPublishedFileDetails, which does not need a Web API key.
    /// </summary>
    public sealed class SteamWorkshopClient
    {
        private const string UserAgent = "WindowsGSM-DGO-ModManager/1.0";

        static SteamWorkshopClient()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public WorkshopQueryResult Search(string workshopAppId, string query, int page)
        {
            var result = new WorkshopQueryResult();
            if (page < 1)
            {
                page = 1;
            }

            try
            {
                List<string> ids = ExtractIds(query);
                result.LookedUpById = ids.Count > 0;
                if (ids.Count == 0)
                {
                    string html = Download(BrowseUrl(workshopAppId, query, page));
                    ids = ExtractIdsFromHtml(html);
                    if (ids.Count == 0)
                    {
                        result.Error = string.IsNullOrWhiteSpace(query)
                            ? "Steam didn't return any workshop mods. Check the connection and try again."
                            : "No workshop mods matched that search. Try another name, or paste a workshop URL or ID.";
                        return result;
                    }
                }

                string error;
                result.Items = GetDetails(ids, out error);
                result.Error = error;
                if (result.Items.Count == 0 && string.IsNullOrWhiteSpace(result.Error))
                {
                    result.Error = "Steam didn't return details for those workshop items.";
                }
            }
            catch (Exception ex)
            {
                result.Error = "Couldn't reach Steam. " + ex.Message;
            }

            return result;
        }

        public List<WorkshopItem> GetDetails(IReadOnlyList<string> ids, out string error)
        {
            error = null;
            var items = new List<WorkshopItem>();
            if (ids == null || ids.Count == 0)
            {
                return items;
            }

            for (int offset = 0; offset < ids.Count; offset += 50)
            {
                int count = Math.Min(50, ids.Count - offset);
                var body = new StringBuilder();
                body.Append("itemcount=").Append(count);
                for (int i = 0; i < count; i++)
                {
                    body.Append("&publishedfileids[").Append(i).Append("]=").Append(ids[offset + i]);
                }

                string json = Upload(
                    "https://api.steampowered.com/ISteamRemoteStorage/GetPublishedFileDetails/v1/",
                    body.ToString());
                JObject root = JObject.Parse(json);
                JToken response = root["response"];
                if (response == null)
                {
                    error = "Steam returned an unexpected workshop response.";
                    continue;
                }

                JArray details = response["publishedfiledetails"] as JArray;
                if (details == null)
                {
                    continue;
                }

                foreach (JToken token in details)
                {
                    if (Long(token, "result") != 1)
                    {
                        continue;
                    }

                    string id = token.Value<string>("publishedfileid");
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    items.Add(new WorkshopItem
                    {
                        Id = id,
                        Title = string.IsNullOrWhiteSpace(token.Value<string>("title")) ? "Workshop item " + id : token.Value<string>("title"),
                        Summary = PlainText(token.Value<string>("description")),
                        PreviewUrl = token.Value<string>("preview_url"),
                        FileSize = Long(token, "file_size"),
                        TimeUpdated = Long(token, "time_updated"),
                        Subscriptions = Long(token, "subscriptions")
                    });
                }
            }

            return items;
        }

        public List<string> ParseIds(string text)
        {
            return ExtractIds(text);
        }

        /// <summary>
        /// Returns the workshop ids inside a collection, in Steam's sort order.
        /// An empty list with no error means the id is a normal mod, not a collection.
        /// </summary>
        public List<string> GetCollectionItemIds(string collectionId, out string error)
        {
            error = null;
            var ids = new List<string>();
            if (string.IsNullOrWhiteSpace(collectionId) || !Regex.IsMatch(collectionId, @"^\d+$"))
            {
                error = "That collection id is not a number.";
                return ids;
            }

            try
            {
                string json = Upload(
                    "https://api.steampowered.com/ISteamRemoteStorage/GetCollectionDetails/v1/",
                    "collectioncount=1&publishedfileids[0]=" + collectionId);
                JObject root = JObject.Parse(json);
                JArray details = root["response"] == null ? null : root["response"]["collectiondetails"] as JArray;
                if (details == null || details.Count == 0)
                {
                    error = "Steam did not return that collection.";
                    return ids;
                }

                JToken item = details[0];
                long result = Long(item, "result");
                if (result == 9)
                {
                    return ids;
                }

                if (result != 1)
                {
                    error = "Steam could not read that collection.";
                    return ids;
                }

                JArray children = item["children"] as JArray;
                if (children == null)
                {
                    return ids;
                }

                var ordered = new List<KeyValuePair<int, string>>();
                foreach (JToken child in children)
                {
                    string id = child.Value<string>("publishedfileid");
                    if (string.IsNullOrWhiteSpace(id))
                    {
                        continue;
                    }

                    ordered.Add(new KeyValuePair<int, string>((int)Long(child, "sortorder"), id));
                }

                ordered.Sort((left, right) => left.Key.CompareTo(right.Key));
                foreach (KeyValuePair<int, string> pair in ordered)
                {
                    if (!ids.Contains(pair.Value))
                    {
                        ids.Add(pair.Value);
                    }
                }
            }
            catch (Exception ex)
            {
                error = "Couldn't reach Steam. " + ex.Message;
            }

            return ids;
        }

        private static string BrowseUrl(string workshopAppId, string query, int page)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return "https://steamcommunity.com/workshop/browse/?appid=" + workshopAppId
                    + "&browsesort=trend&section=readytouseitems&actualsort=trend&p=" + page;
            }

            return "https://steamcommunity.com/workshop/browse/?appid=" + workshopAppId
                + "&searchtext=" + Uri.EscapeDataString(query.Trim())
                + "&childpublishedfileid=0&browsesort=textsearch&section=readytouseitems&actualsort=textsearch&p=" + page;
        }

        private static List<string> ExtractIds(string query)
        {
            var ids = new List<string>();
            if (string.IsNullOrWhiteSpace(query))
            {
                return ids;
            }

            string text = query.Trim();
            if (text.IndexOf("id=", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                AddMatches(ids, text, @"id=(\d+)");
                return ids;
            }

            if (Regex.IsMatch(text, @"^\d+$"))
            {
                ids.Add(text);
                return ids;
            }

            string[] parts = text.Split(new[] { ' ', ',', ';', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1)
            {
                bool allNumeric = true;
                foreach (string part in parts)
                {
                    if (!Regex.IsMatch(part, @"^\d+$"))
                    {
                        allNumeric = false;
                        break;
                    }
                }

                if (allNumeric)
                {
                    foreach (string part in parts)
                    {
                        if (!ids.Contains(part))
                        {
                            ids.Add(part);
                        }
                    }
                }
            }

            return ids;
        }

        private static List<string> ExtractIdsFromHtml(string html)
        {
            var ids = new List<string>();
            if (string.IsNullOrEmpty(html))
            {
                return ids;
            }

            AddMatches(ids, html, @"filedetails/\?id=(\d+)");
            if (ids.Count > 30)
            {
                ids.RemoveRange(30, ids.Count - 30);
            }

            return ids;
        }

        private static void AddMatches(List<string> ids, string text, string pattern)
        {
            foreach (Match match in Regex.Matches(text, pattern, RegexOptions.IgnoreCase))
            {
                string id = match.Groups[1].Value;
                if (!ids.Contains(id))
                {
                    ids.Add(id);
                }
            }
        }

        private static long Long(JToken token, string name)
        {
            JToken value = token[name];
            if (value == null || value.Type == JTokenType.Null)
            {
                return 0;
            }

            long number;
            return long.TryParse(value.ToString(), out number) ? number : 0;
        }

        private static string PlainText(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            string text = raw.Length > 2000 ? raw.Substring(0, 2000) : raw;
            text = Regex.Replace(text, "<[^>]+>", " ");
            text = Regex.Replace(text, @"\[[^\]]+\]", " ");
            text = WebUtility.HtmlDecode(text);
            text = Regex.Replace(text, @"\s+", " ").Trim();
            if (text.Length > 280)
            {
                text = text.Substring(0, 280).Trim() + "...";
            }

            return text;
        }

        private static string Download(string url)
        {
            using (var client = new WorkshopWebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = UserAgent;
                client.Encoding = Encoding.UTF8;
                return client.DownloadString(url);
            }
        }

        private static string Upload(string url, string body)
        {
            using (var client = new WorkshopWebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = UserAgent;
                client.Headers[HttpRequestHeader.ContentType] = "application/x-www-form-urlencoded";
                client.Encoding = Encoding.UTF8;
                return client.UploadString(url, body);
            }
        }

        private sealed class WorkshopWebClient : WebClient
        {
            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest request = base.GetWebRequest(address);
                request.Timeout = 20000;
                return request;
            }
        }
    }
}
