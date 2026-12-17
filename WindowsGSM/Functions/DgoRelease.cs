using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Cache;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions
{
    public sealed class DgoReleaseInfo
    {
        public string Tag { get; set; }
        public string ZipUrl { get; set; }
    }

    /// <summary>
    /// DGO Edition releases live on Darth9292/WindowsGSM-DGO-Edition.
    /// The patcher looks for the same asset name, WindowsGSM-DGO.zip.
    /// </summary>
    public static class DgoRelease
    {
        public const string LatestApi = "https://api.github.com/repos/Darth9292/WindowsGSM-DGO-Edition/releases/latest";
        public const string AssetName = "WindowsGSM-DGO.zip";
        public const string PatcherName = "DGOPatcher.exe";

        public static bool IsNewer(string remoteTag, string localVersion)
        {
            int[] remote = Parts(remoteTag);
            int[] local = Parts(localVersion);
            if (remote == null || local == null)
            {
                return !string.Equals(remoteTag ?? string.Empty, localVersion ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            int count = Math.Max(remote.Length, local.Length);
            for (int i = 0; i < count; i++)
            {
                int remotePart = i < remote.Length ? remote[i] : 0;
                int localPart = i < local.Length ? local[i] : 0;
                if (remotePart != localPart)
                {
                    return remotePart > localPart;
                }
            }

            return false;
        }

        public static async Task<DgoReleaseInfo> GetLatestAsync()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(LatestApi);
            request.Method = "GET";
            request.UserAgent = "WindowsGSM-DGO";
            request.Accept = "application/vnd.github+json";
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);

            using (WebResponse response = await request.GetResponseAsync())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                JObject json = JObject.Parse(await reader.ReadToEndAsync());
                string tag = (string)json["tag_name"];
                string url = null;
                JArray assets = json["assets"] as JArray;
                if (assets != null)
                {
                    foreach (JToken asset in assets)
                    {
                        if (string.Equals((string)asset["name"], AssetName, StringComparison.OrdinalIgnoreCase))
                        {
                            url = (string)asset["browser_download_url"];
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(url))
                {
                    return null;
                }

                return new DgoReleaseInfo { Tag = tag, ZipUrl = url };
            }
        }

        public static async Task<string> DownloadZipAsync(DgoReleaseInfo release)
        {
            string directory = Path.Combine(Path.GetTempPath(), "WindowsGSM-DGO", Sanitize(release.Tag));
            Directory.CreateDirectory(directory);
            string zipPath = Path.Combine(directory, AssetName);

            using (var client = new WebClient())
            {
                client.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
                client.Headers[HttpRequestHeader.UserAgent] = "WindowsGSM-DGO";
                await client.DownloadFileTaskAsync(release.ZipUrl, zipPath);
            }

            return zipPath;
        }

        public static void ExtractFile(string zipPath, string fileName, string destination)
        {
            using (ZipArchive zip = ZipFile.OpenRead(zipPath))
            {
                ZipArchiveEntry entry = FindEntry(zip, fileName);
                if (entry == null)
                {
                    throw new FileNotFoundException("Release zip is missing " + fileName + ".");
                }

                string directory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                entry.ExtractToFile(destination, true);
            }
        }

        public static ZipArchiveEntry FindEntry(ZipArchive zip, string fileName)
        {
            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                string name = (entry.FullName ?? string.Empty).Replace('\\', '/');
                if (name.Contains("..") || name.IndexOf('/') >= 0)
                {
                    continue;
                }

                if (string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return entry;
                }
            }

            return null;
        }

        private static int[] Parts(string version)
        {
            string text = (version ?? string.Empty).Trim();
            if (text.Length > 0 && (text[0] == 'v' || text[0] == 'V'))
            {
                text = text.Substring(1);
            }

            if (text.Length == 0)
            {
                return null;
            }

            string[] bits = text.Split('.');
            var parts = new int[bits.Length];
            for (int i = 0; i < bits.Length; i++)
            {
                int cut = 0;
                while (cut < bits[i].Length && char.IsDigit(bits[i][cut]))
                {
                    cut++;
                }

                int value;
                if (cut == 0 || !int.TryParse(bits[i].Substring(0, cut), out value))
                {
                    return null;
                }

                parts[i] = value;
            }

            return parts;
        }

        private static string Sanitize(string tag)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                tag = tag.Replace(c, '-');
            }

            return string.IsNullOrWhiteSpace(tag) ? "release" : tag;
        }
    }
}
