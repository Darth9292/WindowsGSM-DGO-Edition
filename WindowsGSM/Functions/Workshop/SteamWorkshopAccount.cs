using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Newtonsoft.Json;
using WindowsGSM.Functions;
using WindowsGSM.Installer;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class WorkshopOwnModsResult
    {
        public List<WorkshopItem> Items { get; set; } = new List<WorkshopItem>();
        public string Error { get; set; }
        public bool NeedsGuardCode { get; set; }
        public string GuardHint { get; set; }
    }

    /// <summary>
    /// Lists workshop files published by the saved SteamCMD account, including unlisted items.
    /// Public workshop search does not return unlisted files. The publisher's own login does.
    /// </summary>
    public sealed class SteamWorkshopAccount
    {
        private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
        private PendingLogin _pending;

        static SteamWorkshopAccount()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        public WorkshopOwnModsResult Load(string workshopAppId, string guardCode, Action<string> progress = null)
        {
            var result = new WorkshopOwnModsResult();
            if (string.IsNullOrWhiteSpace(workshopAppId) || !Regex.IsMatch(workshopAppId, @"^\d+$"))
            {
                result.Error = "This game has no Steam Workshop app id.";
                return result;
            }

            string username;
            string password;
            if (!new SteamCMD().TryGetSavedAccount(out username, out password))
            {
                result.Error = "Save the Steam account in Tools, Steam Login. My mods uses that login.";
                return result;
            }

            try
            {
                string steamId;
                string refresh;
                if (_pending == null && TryReadSession(username, out steamId, out refresh))
                {
                    Report(progress, "Loading your workshop mods.");
                    string pageError;
                    List<WorkshopItem> saved = LoadPages(workshopAppId, steamId, refresh, out pageError);
                    if (saved != null)
                    {
                        result.Items = saved;
                        if (saved.Count == 0)
                        {
                            result.Error = "That Steam account has no workshop mods for this game.";
                        }

                        return result;
                    }

                    DeleteSession();
                }

                if (_pending != null && !string.Equals(_pending.Username, username, StringComparison.Ordinal))
                {
                    _pending = null;
                }

                if (_pending == null)
                {
                    string startError = BeginLogin(username, password);
                    if (startError != null)
                    {
                        result.Error = startError;
                        return result;
                    }
                }

                if (_pending.CodeType == 2 || _pending.CodeType == 3)
                {
                    if (!string.IsNullOrWhiteSpace(guardCode))
                    {
                        string codeError = SubmitCode(guardCode.Trim());
                        if (codeError != null)
                        {
                            result.Error = codeError;
                            return result;
                        }
                    }
                    else if (!_pending.NeedsApproval || !_pending.AskedForCode)
                    {
                        _pending.AskedForCode = true;
                        result.NeedsGuardCode = true;
                        result.GuardHint = GuardHint(_pending);
                        return result;
                    }
                }

                Report(progress, WaitingMessage(_pending));
                string refreshToken;
                string pollError = Poll(progress, out steamId, out refreshToken);
                if (pollError != null)
                {
                    result.Error = pollError;
                    return result;
                }

                SaveSession(username, steamId, refreshToken);
                _pending = null;
                Report(progress, "Signed in. Loading your workshop mods.");
                string listError;
                List<WorkshopItem> items = LoadPages(workshopAppId, steamId, refreshToken, out listError);
                if (items == null)
                {
                    DeleteSession();
                    result.Error = listError ?? "Steam signed in, but the workshop list did not load.";
                    return result;
                }

                result.Items = items;
                if (items.Count == 0)
                {
                    result.Error = "That Steam account has no workshop mods for this game.";
                }
            }
            catch (Exception ex)
            {
                result.Error = "Couldn't reach Steam. " + ex.Message;
            }

            return result;
        }

        private string BeginLogin(string username, string password)
        {
            HttpResult key = Post(
                "https://api.steampowered.com/IAuthenticationService/GetPasswordRSAPublicKey/v1/?account_name=" + Uri.EscapeDataString(username),
                null,
                null);
            string problem = LoginProblem(key);
            if (problem != null)
            {
                return problem;
            }

            string modulus = Quoted(key.Body, "publickey_mod");
            string exponent = Quoted(key.Body, "publickey_exp");
            string timestamp = Digits(key.Body, "timestamp");
            if (string.IsNullOrEmpty(modulus) || string.IsNullOrEmpty(exponent) || string.IsNullOrEmpty(timestamp))
            {
                return "Steam didn't provide a login key.";
            }

            string encrypted = EncryptPassword(password, modulus, exponent);
            string json = "{\"account_name\":" + JsonConvert.SerializeObject(username)
                + ",\"encrypted_password\":" + JsonConvert.SerializeObject(encrypted)
                + ",\"encryption_timestamp\":" + JsonConvert.SerializeObject(timestamp)
                + ",\"remember_login\":true,\"persistence\":1,\"platform_type\":2,\"website_id\":\"Community\",\"device_friendly_name\":\"WindowsGSM\"}";
            HttpResult began = Post(
                "https://api.steampowered.com/IAuthenticationService/BeginAuthSessionViaCredentials/v1/",
                "input_json=" + Uri.EscapeDataString(json),
                null);
            problem = LoginProblem(began);
            if (problem != null)
            {
                return problem;
            }

            string clientId = Digits(began.Body, "client_id");
            string requestId = Quoted(began.Body, "request_id");
            string steamId = Digits(began.Body, "steamid");
            if (string.IsNullOrEmpty(clientId) || string.IsNullOrEmpty(requestId) || string.IsNullOrEmpty(steamId))
            {
                return "Steam didn't start the login.";
            }

            int codeType = 0;
            bool needsApproval = false;
            foreach (Match match in Regex.Matches(began.Body ?? string.Empty, "confirmation_?[Tt]ype\"?\\s*:\\s*\"?(\\d+)"))
            {
                int type;
                if (!int.TryParse(match.Groups[1].Value, out type))
                {
                    continue;
                }

                if (type == 2 || type == 3)
                {
                    if (codeType != 2)
                    {
                        codeType = type;
                    }
                }
                else if (type == 4 || type == 5)
                {
                    needsApproval = true;
                    if (codeType == 0)
                    {
                        codeType = type;
                    }
                }
            }

            int interval = 5;
            int parsedInterval;
            if (int.TryParse(Digits(began.Body, "interval"), out parsedInterval))
            {
                if (parsedInterval < 1)
                {
                    interval = 1;
                }
                else if (parsedInterval > 5)
                {
                    interval = 5;
                }
                else
                {
                    interval = parsedInterval;
                }
            }

            _pending = new PendingLogin
            {
                Username = username,
                ClientId = clientId,
                RequestId = requestId,
                SteamId = steamId,
                CodeType = codeType,
                Interval = interval,
                NeedsApproval = needsApproval
            };
            return null;
        }

        private static string GuardHint(PendingLogin pending)
        {
            string hint = pending.CodeType == 2
                ? "Enter the Steam Guard code from the email, then choose Send code."
                : "Enter the code from the Steam authenticator, then choose Send code.";
            if (pending.NeedsApproval)
            {
                hint += " Or approve the prompt in the Steam app, then choose My mods again.";
            }

            return hint;
        }

        private static string WaitingMessage(PendingLogin pending)
        {
            if (pending.CodeType == 4 || (pending.NeedsApproval && pending.CodeType != 0))
            {
                return "Approve the sign-in in the Steam mobile app.";
            }

            if (pending.CodeType == 5)
            {
                return "Approve the sign-in email from Steam.";
            }

            return "Finishing the Steam sign-in.";
        }

        private string SubmitCode(string code)
        {
            string json = "{\"client_id\":" + JsonConvert.SerializeObject(_pending.ClientId)
                + ",\"steamid\":" + JsonConvert.SerializeObject(_pending.SteamId)
                + ",\"code\":" + JsonConvert.SerializeObject(code)
                + ",\"code_type\":" + _pending.CodeType + "}";
            HttpResult updated = Post(
                "https://api.steampowered.com/IAuthenticationService/UpdateAuthSessionWithSteamGuardCode/v1/",
                "input_json=" + Uri.EscapeDataString(json),
                null);
            string problem = LoginProblem(updated);
            if (problem != null)
            {
                return problem;
            }

            _pending.CodeType = 0;
            _pending.NeedsApproval = false;
            return null;
        }

        private string Poll(Action<string> progress, out string steamId, out string refreshToken)
        {
            steamId = _pending.SteamId;
            refreshToken = null;
            int interval = _pending.Interval < 1 ? 5 : _pending.Interval;
            bool waitingOnYou = _pending.CodeType == 4 || _pending.CodeType == 5 || (_pending.NeedsApproval && _pending.CodeType != 0);
            int attempts = waitingOnYou ? 2 : 4;
            for (int attempt = 0; attempt < attempts; attempt++)
            {
                if (attempt > 0)
                {
                    Thread.Sleep(interval * 1000);
                    Report(progress, "Still waiting for Steam to finish the sign-in.");
                }

                string json = "{\"client_id\":" + JsonConvert.SerializeObject(_pending.ClientId)
                    + ",\"request_id\":" + JsonConvert.SerializeObject(_pending.RequestId) + "}";
                HttpResult polled = Post(
                    "https://api.steampowered.com/IAuthenticationService/PollAuthSessionStatus/v1/",
                    "input_json=" + Uri.EscapeDataString(json),
                    null);
                string problem = LoginProblem(polled);
                if (problem != null)
                {
                    _pending = null;
                    return problem;
                }

                string nextId = Digits(polled.Body, "new_client_id");
                if (!string.IsNullOrEmpty(nextId))
                {
                    _pending.ClientId = nextId;
                }

                if (polled.Body != null && Regex.IsMatch(polled.Body, "\"had_remote_interaction\"\\s*:\\s*true"))
                {
                    Report(progress, "The Steam app is showing the approval. Accept it there.");
                }

                string agreement = Quoted(polled.Body, "agreement_session_url");
                if (!string.IsNullOrEmpty(agreement))
                {
                    return "Steam needs an agreement accepted before this login can finish. Accept it on the Steam website, then choose My mods again.";
                }

                refreshToken = Quoted(polled.Body, "refresh_token");
                string polledId = Digits(polled.Body, "steamid");
                if (!string.IsNullOrEmpty(polledId))
                {
                    steamId = polledId;
                }

                if (!string.IsNullOrEmpty(refreshToken))
                {
                    return null;
                }

                _pending.Polls++;
            }

            if (_pending.Polls >= 18)
            {
                _pending = null;
                return "That sign-in expired. Choose My mods again.";
            }

            if (_pending.CodeType == 4 || _pending.CodeType == 5 || _pending.NeedsApproval)
            {
                return "Steam is still waiting for approval. Approve it in the Steam app, then choose My mods again.";
            }

            return "Steam didn't finish signing in. Choose My mods again.";
        }

        private static void Report(Action<string> progress, string message)
        {
            if (progress == null || string.IsNullOrEmpty(message))
            {
                return;
            }

            try
            {
                progress(message);
            }
            catch
            {
            }
        }

        private List<WorkshopItem> LoadPages(string workshopAppId, string steamId, string refreshToken, out string error)
        {
            error = null;
            var cookies = new CookieContainer();
            if (!SignCommunity(cookies, steamId, refreshToken, out error))
            {
                return null;
            }

            var ids = new List<string>();
            for (int page = 1; page <= 15; page++)
            {
                string url = "https://steamcommunity.com/profiles/" + steamId
                    + "/myworkshopfiles/?appid=" + workshopAppId
                    + "&browsefilter=myfiles&numperpage=30&p=" + page;
                HttpResult pageResult = Get(url, cookies);
                if (page == 1 && !LoggedIn(pageResult))
                {
                    error = "Steam didn't keep the login, so unlisted mods stayed hidden.";
                    return null;
                }

                int before = ids.Count;
                AddIds(ids, pageResult.Body, @"sharedfile_(\d+)");
                AddIds(ids, pageResult.Body, @"data-publishedfileid=""(\d+)""");
                if (page == 1 && ids.Count == before)
                {
                    AddIds(ids, pageResult.Body, @"filedetails/\?id=(\d+)");
                    break;
                }

                if (ids.Count == before)
                {
                    break;
                }
            }

            if (ids.Count == 0)
            {
                return new List<WorkshopItem>();
            }

            string detailError;
            List<WorkshopItem> detailed = new SteamWorkshopClient().GetDetails(ids, out detailError);
            var byId = new Dictionary<string, WorkshopItem>();
            foreach (WorkshopItem item in detailed)
            {
                byId[item.Id] = item;
            }

            var ordered = new List<WorkshopItem>();
            foreach (string id in ids)
            {
                WorkshopItem item;
                if (!byId.TryGetValue(id, out item))
                {
                    item = new WorkshopItem
                    {
                        Id = id,
                        Title = "Workshop item " + id,
                        Summary = "Unlisted or hidden in public search."
                    };
                }

                ordered.Add(item);
            }

            return ordered;
        }

        private static bool SignCommunity(CookieContainer cookies, string steamId, string refreshToken, out string error)
        {
            error = null;
            string sessionId = SessionId();
            cookies.Add(new Uri("https://steamcommunity.com/"), new Cookie("sessionid", sessionId));
            string body = "nonce=" + Uri.EscapeDataString(refreshToken)
                + "&sessionid=" + sessionId
                + "&redir=" + Uri.EscapeDataString("https://steamcommunity.com/login/home/?goto=");
            HttpResult finalized = Post("https://login.steampowered.com/jwt/finalizelogin", body, cookies);
            if (string.IsNullOrWhiteSpace(finalized.Body) || finalized.Body.IndexOf("transfer_info", StringComparison.Ordinal) < 0)
            {
                error = "Steam didn't accept the saved login.";
                return false;
            }

            Newtonsoft.Json.Linq.JObject root;
            try
            {
                root = Newtonsoft.Json.Linq.JObject.Parse(finalized.Body);
            }
            catch
            {
                error = "Steam didn't accept the saved login.";
                return false;
            }

            string signedIn = steamId;
            Newtonsoft.Json.Linq.JToken idToken = root["steamID"];
            if (idToken != null && !string.IsNullOrWhiteSpace(idToken.ToString()))
            {
                signedIn = idToken.ToString();
            }

            Newtonsoft.Json.Linq.JArray transfers = root["transfer_info"] as Newtonsoft.Json.Linq.JArray;
            if (transfers == null)
            {
                error = "Steam didn't accept the saved login.";
                return false;
            }

            foreach (Newtonsoft.Json.Linq.JToken transfer in transfers)
            {
                string url = transfer.Value<string>("url");
                Newtonsoft.Json.Linq.JToken param = transfer["params"];
                if (string.IsNullOrWhiteSpace(url) || param == null)
                {
                    continue;
                }

                string nonce = param.Value<string>("nonce");
                string auth = param.Value<string>("auth");
                if (string.IsNullOrEmpty(nonce) || string.IsNullOrEmpty(auth))
                {
                    continue;
                }

                string transferBody = "nonce=" + Uri.EscapeDataString(nonce)
                    + "&auth=" + Uri.EscapeDataString(auth)
                    + "&steamID=" + Uri.EscapeDataString(signedIn);
                Post(url, transferBody, cookies);
            }

            return true;
        }

        private static bool LoggedIn(HttpResult page)
        {
            if (page == null || string.IsNullOrEmpty(page.Body))
            {
                return false;
            }

            if (!string.IsNullOrEmpty(page.FinalUrl) && page.FinalUrl.IndexOf("/login", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return false;
            }

            return Regex.IsMatch(page.Body, "g_steamID\\s*=\\s*\"?\\d{17}");
        }

        private static void AddIds(List<string> ids, string html, string pattern)
        {
            if (string.IsNullOrEmpty(html))
            {
                return;
            }

            foreach (Match match in Regex.Matches(html, pattern, RegexOptions.IgnoreCase))
            {
                string id = match.Groups[1].Value;
                if (!ids.Contains(id))
                {
                    ids.Add(id);
                }
            }
        }

        private static string LoginProblem(HttpResult result)
        {
            if (result == null)
            {
                return "Couldn't reach Steam.";
            }

            if (result.EResult == 5)
            {
                return "Steam didn't accept that username or password.";
            }

            if (result.EResult == 65 || result.EResult == 88)
            {
                return "Steam didn't accept that Guard code.";
            }

            if (result.EResult == 84 || result.EResult == 87)
            {
                return "Steam is limiting login attempts. Wait a few minutes and try again.";
            }

            if (result.Status >= 400 && result.EResult != 1)
            {
                return "Steam didn't accept the login.";
            }

            return null;
        }

        private static string EncryptPassword(string password, string modulusHex, string exponentHex)
        {
            var rsa = new RSACryptoServiceProvider();
            try
            {
                rsa.PersistKeyInCsp = false;
                rsa.ImportParameters(new RSAParameters
                {
                    Modulus = HexToBytes(modulusHex),
                    Exponent = HexToBytes(exponentHex)
                });
                return Convert.ToBase64String(rsa.Encrypt(Encoding.UTF8.GetBytes(password), false));
            }
            finally
            {
                rsa.PersistKeyInCsp = false;
                rsa.Clear();
            }
        }

        private static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex))
            {
                return new byte[0];
            }

            if (hex.Length % 2 == 1)
            {
                hex = "0" + hex;
            }

            var bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }

            return bytes;
        }

        private static string Quoted(string json, string name)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            Match match = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"([^\"]*)\"");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static string Digits(string json, string name)
        {
            if (string.IsNullOrEmpty(json))
            {
                return null;
            }

            Match match = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"?(\\d+)");
            return match.Success ? match.Groups[1].Value : null;
        }

        private static string SessionId()
        {
            var bytes = new byte[12];
            using (var random = RandomNumberGenerator.Create())
            {
                random.GetBytes(bytes);
            }

            var text = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                text.Append(value.ToString("x2"));
            }

            return text.ToString();
        }

        private static string SessionPath()
        {
            return ServerPath.GetBin("steamcmd", "workshop.session");
        }

        private static bool TryReadSession(string username, out string steamId, out string refreshToken)
        {
            steamId = null;
            refreshToken = null;
            string path = SessionPath();
            if (!File.Exists(path))
            {
                return false;
            }

            string savedUser = null;
            foreach (string raw in File.ReadAllLines(path))
            {
                int split = raw.IndexOf('=');
                if (split <= 0)
                {
                    continue;
                }

                string key = raw.Substring(0, split);
                string value = raw.Substring(split + 1);
                if (key == "user")
                {
                    savedUser = value;
                }
                else if (key == "steamid")
                {
                    steamId = value;
                }
                else if (key == "refresh")
                {
                    refreshToken = value;
                }
            }

            if (!string.Equals(savedUser, username, StringComparison.Ordinal)
                || string.IsNullOrWhiteSpace(steamId)
                || string.IsNullOrWhiteSpace(refreshToken))
            {
                steamId = null;
                refreshToken = null;
                return false;
            }

            return true;
        }

        private static void SaveSession(string username, string steamId, string refreshToken)
        {
            string path = SessionPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllLines(path, new[]
            {
                "user=" + username,
                "steamid=" + steamId,
                "refresh=" + refreshToken
            });
        }

        private static void DeleteSession()
        {
            string path = SessionPath();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }

        private static HttpResult Post(string url, string body, CookieContainer cookies)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = string.IsNullOrEmpty(body) ? "GET" : "POST";
            request.CookieContainer = cookies ?? new CookieContainer();
            Apply(request);
            if (!string.IsNullOrEmpty(body))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(body);
                request.ContentType = "application/x-www-form-urlencoded";
                request.ContentLength = bytes.Length;
                using (Stream stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }

            return Read(request);
        }

        private static HttpResult Get(string url, CookieContainer cookies)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "GET";
            request.CookieContainer = cookies ?? new CookieContainer();
            request.Accept = "text/html";
            Apply(request);
            return Read(request);
        }

        private static void Apply(HttpWebRequest request)
        {
            request.UserAgent = UserAgent;
            request.Timeout = 20000;
            request.ReadWriteTimeout = 20000;
            request.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            request.AllowAutoRedirect = true;
            request.ServicePoint.Expect100Continue = false;
        }

        private static HttpResult Read(HttpWebRequest request)
        {
            var result = new HttpResult();
            try
            {
                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    Fill(result, response);
                }
            }
            catch (WebException ex)
            {
                var response = ex.Response as HttpWebResponse;
                if (response == null)
                {
                    throw;
                }

                using (response)
                {
                    Fill(result, response);
                }
            }

            return result;
        }

        private static void Fill(HttpResult result, HttpWebResponse response)
        {
            result.Status = (int)response.StatusCode;
            result.FinalUrl = response.ResponseUri == null ? null : response.ResponseUri.AbsoluteUri;
            int eresult;
            int.TryParse(response.Headers["X-eresult"], out eresult);
            result.EResult = eresult;
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                result.Body = reader.ReadToEnd();
            }
        }

        private sealed class PendingLogin
        {
            public string Username;
            public string ClientId;
            public string RequestId;
            public string SteamId;
            public int CodeType;
            public int Interval;
            public int Polls;
            public bool NeedsApproval;
            public bool AskedForCode;
        }

        private sealed class HttpResult
        {
            public string Body;
            public string FinalUrl;
            public int Status;
            public int EResult;
        }
    }
}
