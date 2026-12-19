using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WindowsGSM.Functions
{
    public sealed class DgoReleaseInfo
    {
        public string Tag { get; set; }
        public string ZipUrl { get; set; }
        public string ZipHash { get; set; }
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
                string hash = null;
                JArray assets = json["assets"] as JArray;
                if (assets != null)
                {
                    foreach (JToken asset in assets)
                    {
                        if (string.Equals((string)asset["name"], AssetName, StringComparison.OrdinalIgnoreCase))
                        {
                            url = (string)asset["browser_download_url"];
                            hash = DigestHash((string)asset["digest"]);
                            break;
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(tag) || string.IsNullOrWhiteSpace(url) || !AllowedDownload(url))
                {
                    return null;
                }

                return new DgoReleaseInfo { Tag = tag, ZipUrl = url, ZipHash = hash };
            }
        }

        public static async Task<string> DownloadZipAsync(DgoReleaseInfo release)
        {
            string directory = Path.Combine(Path.GetTempPath(), "WindowsGSM-DGO", Sanitize(release.Tag));
            Directory.CreateDirectory(directory);
            string zipPath = Path.Combine(directory, AssetName);
            if (release == null || !AllowedDownload(release.ZipUrl))
            {
                throw new InvalidOperationException("The release download address is not a GitHub HTTPS file.");
            }

            using (var client = new WebClient())
            {
                client.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
                client.Headers[HttpRequestHeader.UserAgent] = "WindowsGSM-DGO";
                await client.DownloadFileTaskAsync(release.ZipUrl, zipPath);
            }

            if (!string.IsNullOrWhiteSpace(release.ZipHash)
                && !string.Equals(Sha256File(zipPath), release.ZipHash, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    File.Delete(zipPath);
                }
                catch (Exception)
                {
                }

                throw new InvalidOperationException("The Software Updates zip did not match the GitHub release hash.");
            }

            return zipPath;
        }

        private static string DigestHash(string digest)
        {
            if (string.IsNullOrWhiteSpace(digest))
            {
                return null;
            }

            string value = digest.Trim();
            if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                value = value.Substring(7);
            }

            return value.Length == 64 ? value : null;
        }

        private static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var text = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    text.Append(value.ToString("x2"));
                }

                return text.ToString();
            }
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

        private static bool AllowedDownload(string url)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out uri))
            {
                return false;
            }

            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            string host = uri.Host ?? string.Empty;
            return host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                || host.Equals("objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
                || host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase);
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
