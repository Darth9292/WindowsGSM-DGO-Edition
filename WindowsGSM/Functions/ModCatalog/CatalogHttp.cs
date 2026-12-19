using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions.ModCatalog
{
    static class CatalogHttp
    {
        private static readonly HttpClient Client = CreateClient();
        private static readonly Regex SecretQuery = new Regex(@"(?i)([?&](?:api_key|apikey|key|access_token)=)[^&]*|(""(?:ModIoAccessToken|ModioToken|AdminPassword|ServerPassword)""\s*:\s*"")[^""]*|(-(?:AdminPassword|ModioToken|ServerPassword)=)\S+", RegexOptions.Compiled);

        public static async Task<string> GetStringAsync(string url, Dictionary<string, string> headers)
        {
            using (HttpResponseMessage response = await SendAsync(HttpMethod.Get, url, headers, null))
            {
                string body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(ErrorText(response.StatusCode, body, url));
                }

                return body;
            }
        }

        public static async Task<JToken> GetJsonAsync(string url, Dictionary<string, string> headers)
        {
            string body = await GetStringAsync(url, headers);
            return JToken.Parse(body);
        }

        public static async Task<JToken> PostJsonAsync(string url, string json, Dictionary<string, string> headers)
        {
            using (HttpResponseMessage response = await SendAsync(HttpMethod.Post, url, headers, json))
            {
                string body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException(ErrorText(response.StatusCode, body, url));
                }

                return JToken.Parse(body);
            }
        }

        public static async Task<byte[]> GetBytesAsync(string url, Dictionary<string, string> headers)
        {
            using (HttpResponseMessage response = await SendAsync(HttpMethod.Get, url, headers, null))
            {
                if (!response.IsSuccessStatusCode)
                {
                    string body = await response.Content.ReadAsStringAsync();
                    throw new InvalidOperationException(ErrorText(response.StatusCode, body, url));
                }

                return await response.Content.ReadAsByteArrayAsync();
            }
        }

        public static string Redact(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            return SecretQuery.Replace(text, match =>
            {
                if (match.Groups[1].Success)
                {
                    return match.Groups[1].Value + "[redacted]";
                }

                if (match.Groups[2].Success)
                {
                    return match.Groups[2].Value + "[redacted]";
                }

                return match.Groups[3].Value + "[redacted]";
            });
        }

        private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, Dictionary<string, string> headers, string json)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var request = new HttpRequestMessage(method, url))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", "WindowsGSM-DGO");
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (headers != null)
                {
                    foreach (KeyValuePair<string, string> header in headers)
                    {
                        request.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    }
                }

                if (json != null)
                {
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                }

                return await Client.SendAsync(request);
            }
        }

        private static string ErrorText(HttpStatusCode status, string body, string url)
        {
            string detail = string.Empty;
            if (!string.IsNullOrWhiteSpace(body) && body.Length < 240)
            {
                detail = " " + Redact(body.Replace("\r", " ").Replace("\n", " ").Trim());
            }

            return "The catalog answered " + ((int)status).ToString() + " for " + HostOf(url) + "." + detail;
        }

        private static string HostOf(string url)
        {
            try
            {
                return new Uri(url).Host;
            }
            catch
            {
                return "the catalog";
            }
        }

        private static HttpClient CreateClient()
        {
            var handler = new HttpClientHandler();
            handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromMinutes(3);
            return client;
        }
    }
}
