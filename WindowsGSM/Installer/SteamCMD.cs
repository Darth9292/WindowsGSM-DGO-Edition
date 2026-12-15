using System;
using System.Threading.Tasks;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using WindowsGSM.Functions;

namespace WindowsGSM.Installer
{
    /// <summary>
    /// This script is very old, so it doesn't written in the best practice, but at least it works
    /// </summary>
    public class SteamCMD
    {
        private static readonly string _exeFile = "steamcmd.exe";
        private static readonly string _installPath = ServerPath.GetBin("steamcmd");
        private static readonly string _userDataPath = Path.Combine(_installPath, "userData.txt");
        private string _param;
        public string Error;

        public SteamCMD()
        {
            Directory.CreateDirectory(_installPath);
        }

        private static async Task<bool> Download()
        {
            Directory.CreateDirectory(_installPath);
            var exePath = Path.Combine(_installPath, _exeFile);
            if (File.Exists(exePath)) { return true; }
            
            try
            {
                var zipPath = Path.Combine(_installPath, "steamcmd.zip");
                using (var webClient = new WebClient())
                {
                    await webClient.DownloadFileTaskAsync("https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip", zipPath);
                }

                //Extract steamcmd.zip and delete the zip
                await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, _installPath));
                await Task.Run(() => File.Delete(zipPath));

                return true;
            }
            catch
            {
                return false;
            }
        }

        // Old parameter script
        public void SetParameter(string installDir, string modName, string appId, bool validate, bool loginAnonymous = true)
        {
            _param = $"+force_install_dir \"{installDir}\"";

            if (loginAnonymous)
            {
                _param += " +login anonymous";
            }
            else
            {
                string steamUser = null, steamPass = null;

                if (File.Exists(_userDataPath))
                {
                    string[] lines = File.ReadAllLines(_userDataPath);

                    foreach (string line in lines)
                    {
                        if (line[0] == '/' && line[1] == '/')
                        {
                            continue;
                        }

                        string[] keyvalue = line.Split(new char[] { '=' }, 2);
                        if (keyvalue[0] == "steamUser")
                        {
                            steamUser = keyvalue[1].Trim('\"');
                        }
                        else if(keyvalue[0] == "steamPass")
                        {
                            steamPass = keyvalue[1].Trim('\"');
                        }
                    }
                }
                else
                {
                    CreateUserDataTxtIfNotExist();
                }

                if (string.IsNullOrWhiteSpace(steamUser) || string.IsNullOrWhiteSpace(steamPass))
                {
                    _param = null;
                    return;
                }

                _param += $" +login \"{steamUser}\" \"{steamPass}\"";
            }

            _param += (string.IsNullOrWhiteSpace(modName) ? string.Empty : $" +app_set_config 90 mod {modName}") + $" +app_update {appId}" + (validate ? " validate" : "");
            
            if (appId == "90")
            {
                //Install 4 more times if hlds.exe
                for (int i = 0; i < 4; i++)
                {
                    _param += $" +app_update {appId}" + (validate ? " validate" : string.Empty);
                }
            }

            _param += " +quit";
        }

        // New parameter script
        public static string GetParameter(string forceInstallDir, string appId, bool validate = true, bool loginAnonymous = true, string modName = null, string custom = null)
        {
            var sb = new StringBuilder();

            // Set up force_install_dir parameter
            sb.Append($"+force_install_dir \"{forceInstallDir}\"");

            // Set up login parameter
            if (loginAnonymous)
            {
                sb.Append(" +login anonymous");
            }
            else
            {
                var (username, password) = GetSteamUsernamePassword();
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password)) { return null; }
                sb.Append($" +login \"{username}\" \"{password}\"");
            }

            // Set up app_set_config parameter
            sb.Append(!string.IsNullOrWhiteSpace(modName) ? $" +app_set_config {appId} mod \"{modName}\"" : string.Empty);

            // Install 4 more times if hlds.exe (appId = 90)
            for (var i = 0; i < 4; i++)
            {
                // Set up app_update parameter
                sb.Append($" +app_update {appId}");

                // Set up app_update extra parameter
                sb.Append(!string.IsNullOrWhiteSpace(custom) ? $" {custom}" : string.Empty); // custom parameter like -beta latest_experimental

                // Set up app_update validate parameter
                sb.Append(validate ? " validate" : string.Empty);

                if (appId != "90") { break; }
            }

            // Set up quit parameter
            sb.Append(" +quit");

            return sb.ToString();
        }

        /// <summary>
        /// One SteamCMD login that installs several apps into the same folder, in order.
        /// </summary>
        public static string GetAppChain(string forceInstallDir, string[] appIds, bool validate, bool loginAnonymous)
        {
            if (appIds == null || appIds.Length == 0)
            {
                return null;
            }

            var sb = new StringBuilder();
            sb.Append("+force_install_dir \"").Append(forceInstallDir).Append("\"");
            if (loginAnonymous)
            {
                sb.Append(" +login anonymous");
            }
            else
            {
                var login = GetSteamUsernamePassword();
                if (string.IsNullOrWhiteSpace(login.Item1) || string.IsNullOrWhiteSpace(login.Item2))
                {
                    return null;
                }

                sb.Append(" +login \"").Append(login.Item1).Append("\" \"").Append(login.Item2).Append("\"");
            }

            foreach (string appId in appIds)
            {
                sb.Append(" +app_update ").Append(appId);
                if (validate)
                {
                    sb.Append(" validate");
                }
            }

            sb.Append(" +quit");
            return sb.ToString();
        }

        public async Task<Process> InstallChain(string serverId, string[] appIds, bool loginAnonymous)
        {
            Directory.CreateDirectory(Path.Combine(ServerPath.GetServersServerFiles(serverId), "steamapps"));
            _param = GetAppChain(ServerPath.GetServersServerFiles(serverId), appIds, true, loginAnonymous);
            Process process = await Run();
            if (process != null)
            {
                SendEnterPreventFreeze(process);
            }

            return process;
        }

        public static async Task<(Process, string)> UpdateChain(string serverId, string[] appIds, bool validate, bool loginAnonymous)
        {
            string param = GetAppChain(ServerPath.GetServersServerFiles(serverId), appIds, validate, loginAnonymous);
            if (param == null)
            {
                return (null, "Steam account not set up");
            }

            string exePath = Path.Combine(_installPath, _exeFile);
            if (!File.Exists(exePath) && !await Download())
            {
                return (null, "Unable to download steamcmd");
            }

            Directory.CreateDirectory(Path.Combine(ServerPath.GetServersServerFiles(serverId), "steamapps"));
            var process = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = _installPath,
                    FileName = exePath,
                    Arguments = param,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                },
                EnableRaisingEvents = true
            };
            var serverConsole = new ServerConsole(serverId);
            process.OutputDataReceived += serverConsole.AddOutput;
            process.ErrorDataReceived += serverConsole.AddOutput;
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return (process, null);
        }

        /// <summary>
        /// Re-check Arma 2, Operation Arrowhead, and the dedicated server in that order.
        /// Validating Arma 2 alone would put its files back on top of Operation Arrowhead.
        /// </summary>
        public static async Task<string> RepairApps(string installDir, string[] appIds, bool loginAnonymous, Action<string> log)
        {
            string param = GetAppChain(installDir, appIds, true, loginAnonymous);
            if (param == null)
            {
                return "Steam account is not set up, so Arma 2 could not be repaired.";
            }

            string exePath = Path.Combine(_installPath, _exeFile);
            if (!File.Exists(exePath) && !await Download())
            {
                return "SteamCMD could not be downloaded, so Arma 2 could not be repaired.";
            }

            string password = null;
            if (!loginAnonymous)
            {
                var login = GetSteamUsernamePassword();
                password = login.Item2;
            }

            Directory.CreateDirectory(Path.Combine(installDir, "steamapps"));
            var process = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = _installPath,
                    FileName = exePath,
                    Arguments = param,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            };

            string summary = null;
            object gate = new object();
            DateTime lastProgress = DateTime.MinValue;
            DataReceivedEventHandler onLine = (sender, args) =>
            {
                string line = args.Data;
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                string trimmed = line.Trim();
                if (trimmed.IndexOf("+login", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return;
                }

                if (!string.IsNullOrEmpty(password) && password.Length >= 4 && trimmed.IndexOf(password, StringComparison.Ordinal) >= 0)
                {
                    return;
                }

                bool progress = trimmed.IndexOf("Update state", StringComparison.OrdinalIgnoreCase) >= 0;
                bool important = trimmed.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0
                    || trimmed.IndexOf("ERROR", StringComparison.OrdinalIgnoreCase) >= 0
                    || trimmed.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0
                    || trimmed.IndexOf("subscription", StringComparison.OrdinalIgnoreCase) >= 0
                    || trimmed.IndexOf("fully installed", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!progress && !important)
                {
                    return;
                }

                lock (gate)
                {
                    if (progress && (DateTime.UtcNow - lastProgress).TotalSeconds < 20)
                    {
                        return;
                    }

                    if (progress)
                    {
                        lastProgress = DateTime.UtcNow;
                    }

                    if (important)
                    {
                        summary = trimmed.Length > 240 ? trimmed.Substring(0, 240) : trimmed;
                    }
                }

                if (log != null)
                {
                    log(trimmed.Length > 240 ? trimmed.Substring(0, 240) : trimmed);
                }
            };

            process.OutputDataReceived += onLine;
            process.ErrorDataReceived += onLine;
            try
            {
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch
            {
                return "SteamCMD did not start, so Arma 2 could not be repaired.";
            }

            bool exited = await Task.Run(() => process.WaitForExit(45 * 60 * 1000));
            if (!exited)
            {
                try
                {
                    process.Kill();
                }
                catch
                {
                }

                return "SteamCMD did not finish repairing Arma 2.";
            }

            return string.IsNullOrWhiteSpace(summary) ? "SteamCMD finished checking Arma 2." : summary;
        }

        // New parameter script
        private static (string, string) GetSteamUsernamePassword()
        {
            if (!File.Exists(_userDataPath))
            {
                return (null, null);
            }

            string username = null, password = null;
            foreach (var line in File.ReadAllLines(_userDataPath).ToList())
            {
                if (line[0] == '/' && line[1] == '/') { continue; } // Skip the line if it is a comment line
                var keyValue = line.Split(new[] { '=' }, 2);
                switch (keyValue[0])
                {
                    case "steamUser": username = keyValue[1].Substring(1, keyValue[1].Length - 2); break;
                    case "steamPass": password = keyValue[1].Substring(1, keyValue[1].Length - 2); break;
                }
            }

            return (username, password);
        }

        public async Task<Process> Run()
        {
            string exePath = Path.Combine(_installPath, _exeFile);
            if (!File.Exists(exePath))
            {
                //If steamcmd.exe not exists, download steamcmd.exe
                if (!await Download())
                {
                    Error = $"Fail to download {_exeFile}";
                    return null;
                }
            }

            if (_param == null)
            {
                Error = "Steam account is not set";
                return null;
            }

            //Console.WriteLine($"SteamCMD Param: {_param}");

            var firewall = new WindowsFirewall(_exeFile, exePath);
            if (!await firewall.IsRuleExist())
            {
                await firewall.AddRule();
            }

            Process p = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = _installPath,
                    FileName = exePath,
                    Arguments = _param,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                },
                EnableRaisingEvents = true
            };
            p.Start();

            return p;
        }

        public async Task<Process> Install(string serverId, string modName, string appId, bool validate = true, bool loginAnonymous = true)
        {
            // Fix the SteamCMD issue
            Directory.CreateDirectory(Path.Combine(ServerPath.GetServersServerFiles(serverId), "steamapps"));

            SetParameter(ServerPath.GetServersServerFiles(serverId), modName, appId, validate, loginAnonymous);
            Process p = await Run();
            SendEnterPreventFreeze(p);
            return p;
        }

        // New
        public static async Task<(Process, string)> UpdateEx(string serverId, string appId, bool validate = true, bool loginAnonymous = true, string modName = null, string custom = null, bool embedConsole = true)
        {
            string param = GetParameter(ServerPath.GetServersServerFiles(serverId), appId, validate, loginAnonymous, modName, custom);
            if (param == null)
            {
                return (null, "Steam account not set up");
            }

            string exePath = Path.Combine(_installPath, _exeFile);
            if (!File.Exists(exePath) && !await Download())
            {
                return (null, "Unable to download steamcmd");
            }

            // Fix the SteamCMD issue
            Directory.CreateDirectory(Path.Combine(ServerPath.GetServersServerFiles(serverId), "steamapps"));

            var p = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = _installPath,
                    FileName = exePath,
                    Arguments = param,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    UseShellExecute = false
                },
                EnableRaisingEvents = true
            };

            if (embedConsole)
            {
                p.StartInfo.CreateNoWindow = true;
                p.StartInfo.StandardOutputEncoding = Encoding.UTF8;
                p.StartInfo.StandardErrorEncoding = Encoding.UTF8;
                p.StartInfo.RedirectStandardInput = true;
                p.StartInfo.RedirectStandardOutput = true;
                p.StartInfo.RedirectStandardError = true;
                var serverConsole = new ServerConsole(serverId);
                p.OutputDataReceived += serverConsole.AddOutput;
                p.ErrorDataReceived += serverConsole.AddOutput;
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                return (p, null);
            }

            p.Start();
            return (p, null);
        }

        // Old
        public async Task<bool> Update(string serverId, string modName, string appId, bool validate, bool loginAnonymous = true)
        {
            SetParameter(Functions.ServerPath.GetServersServerFiles(serverId), modName, appId, validate, loginAnonymous);

            Process p = await Run();
            if (p == null)
            {
                return false;
            }

            SendEnterPreventFreeze(p);

            await Task.Run(() => p.WaitForExit());

            if (p.ExitCode != 0)
            {
                Error = $"Exit code: {p.ExitCode.ToString()}";
                return false;
            }

            return true;
        }

        private async void SendEnterPreventFreeze(Process p)
        {
            try
            {
                await Task.Delay(300000);

                // Send enter 3 times per 3 seconds
                for (int i = 0; i < 3; i++)
                {
                    await Task.Delay(3000);

                    if (p == null || p.HasExited) { break; }
                    p.StandardInput.WriteLine(string.Empty);
                }

                // Wait 5 minutes
                await Task.Delay(300000);

                // Send enter 3 times per 3 seconds
                for (int i = 0; i < 3; i++)
                {
                    await Task.Delay(3000);

                    if (p == null || p.HasExited) { break; }
                    p.StandardInput.WriteLine(string.Empty);
                }
            }
            catch
            {

            }
        }

        public string GetLocalBuild(string serverId, string appId)
        {
            string manifestFile = $"appmanifest_{appId}.acf";
            string manifestPath = Path.Combine(ServerPath.GetServersServerFiles(serverId), "steamapps", manifestFile);

            if (!File.Exists(manifestPath))
            {
                Error = $"{manifestFile} is missing.";
                return string.Empty;
            }

            string text;
            try
            {
                text = File.ReadAllText(manifestPath);
            }
            catch (Exception e)
            {
                Error = $"Fail to get local build {e.Message}";
                return string.Empty;
            }

            Regex regex = new Regex("\"buildid\".{1,}\"(.*?)\"");
            var matches = regex.Matches(text);

            if (matches.Count != 1 || matches[0].Groups.Count != 2)
            {
                Error = $"Fail to get local build";
                return string.Empty;
            }

            return matches[0].Groups[1].Value;
        }

        public async Task<string> GetRemoteBuild(string appId)
        {
            string exePath = Path.Combine(_installPath, "steamcmd.exe");
            if (!File.Exists(exePath))
            {
                //If steamcmd.exe not exists, download steamcmd.exe
                if (!await Download())
                {
                    Error = "Fail to download steamcmd.exe";
                    return string.Empty;
                }
            }

            WindowsFirewall firewall = new WindowsFirewall("steamcmd.exe", exePath);
            if (!await firewall.IsRuleExist())
            {
                await firewall.AddRule();
            }

            // Removes appinfo.vdf as a fix for not always getting up to date version info from SteamCMD.
            await Task.Run(() =>
            {
                string vdfPath = Path.Combine(_installPath, "appcache", "appinfo.vdf");
                try
                {
                    if (File.Exists(vdfPath))
                    {
                        File.Delete(vdfPath);
                        Debug.WriteLine($"Deleted appinfo.vdf ({vdfPath})");
                    }
                }
                catch
                {
                    Debug.WriteLine($"File to delete appinfo.vdf ({vdfPath})");
                }
            });

            Process p = new Process
            {
                StartInfo =
                {
                    FileName = exePath,
                    //Sometimes it fails to get if appID < 90
                    Arguments = $"+login anonymous +app_info_update 1 +app_info_print {appId} +app_info_print {appId} +app_info_print {appId} +app_info_print {appId} +quit",
                    WindowStyle = ProcessWindowStyle.Minimized,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                }
            };
            p.Start();
            SendEnterPreventFreeze(p);

            string output = await p.StandardOutput.ReadToEndAsync();
            Regex regex = new Regex("\"public\"\r\n.{0,}{\r\n.{0,}\"buildid\".{1,}\"(.*?)\"");
            var matches = regex.Matches(output);

            if (matches.Count < 1 || matches[1].Groups.Count < 2)
            {
                Error = $"Fail to get remote build";
                return string.Empty;
            }

            return matches[0].Groups[1].Value;
        }

        public async Task<Process> StartWorkshopDownload(string workshopAppId, string workshopFileId, bool loginAnonymous, Action<string> onLine)
        {
            if (string.IsNullOrWhiteSpace(workshopAppId) || string.IsNullOrWhiteSpace(workshopFileId)
                || !Regex.IsMatch(workshopAppId, @"^\d+$") || !Regex.IsMatch(workshopFileId, @"^\d+$"))
            {
                Error = "Workshop id is not a number";
                return null;
            }

            string exePath = Path.Combine(_installPath, _exeFile);
            if (!File.Exists(exePath) && !await Download())
            {
                Error = $"Fail to download {_exeFile}";
                return null;
            }

            string login;
            if (loginAnonymous)
            {
                login = "+login anonymous";
            }
            else
            {
                var account = ReadAccountSafe();
                if (string.IsNullOrWhiteSpace(account.Item1) || string.IsNullOrWhiteSpace(account.Item2))
                {
                    Error = "Steam account is not set";
                    return null;
                }

                login = $"+login \"{account.Item1}\" \"{account.Item2}\"";
            }

            var firewall = new WindowsFirewall(_exeFile, exePath);
            if (!await firewall.IsRuleExist())
            {
                await firewall.AddRule();
            }

            var process = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = _installPath,
                    FileName = exePath,
                    Arguments = $"{login} +workshop_download_item {workshopAppId} {workshopFileId} +quit",
                    WindowStyle = ProcessWindowStyle.Minimized,
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                },
                EnableRaisingEvents = true
            };

            process.OutputDataReceived += (sender, args) =>
            {
                if (args.Data != null && onLine != null)
                {
                    onLine(args.Data);
                }
            };
            process.ErrorDataReceived += (sender, args) =>
            {
                if (args.Data != null && onLine != null)
                {
                    onLine(args.Data);
                }
            };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }

        public static string WorkshopContentDirectory(string workshopAppId, string workshopFileId)
        {
            return Path.Combine(_installPath, "steamapps", "workshop", "content", workshopAppId, workshopFileId);
        }

        private static Tuple<string, string> ReadAccountSafe()
        {
            if (!File.Exists(_userDataPath))
            {
                return Tuple.Create<string, string>(null, null);
            }

            string username = null;
            string password = null;
            foreach (string raw in File.ReadAllLines(_userDataPath))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("//"))
                {
                    continue;
                }

                int split = line.IndexOf('=');
                if (split <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, split).Trim();
                string value = line.Substring(split + 1).Trim().Trim('"');
                if (key == "steamUser")
                {
                    username = value;
                }
                else if (key == "steamPass")
                {
                    password = value;
                }
            }

            return Tuple.Create(username, password);
        }

        public string SavedUsername
        {
            get
            {
                Tuple<string, string> account = ReadAccountSafe();
                return account.Item1 ?? string.Empty;
            }
        }

        public bool HasSavedPassword
        {
            get
            {
                Tuple<string, string> account = ReadAccountSafe();
                return !string.IsNullOrEmpty(account.Item2);
            }
        }

        public bool TryGetSavedAccount(out string username, out string password)
        {
            Tuple<string, string> account = ReadAccountSafe();
            username = account.Item1 ?? string.Empty;
            password = account.Item2 ?? string.Empty;
            return username.Length > 0 && password.Length > 0;
        }

        public string SaveAccount(string username, string newPassword)
        {
            username = (username ?? string.Empty).Trim();
            newPassword = newPassword ?? string.Empty;
            if (username.Length == 0)
            {
                return "Type the Steam username.";
            }

            if (username.IndexOf('"') >= 0 || newPassword.IndexOf('"') >= 0)
            {
                return "The username and password cannot contain a quote.";
            }

            string password = newPassword;
            if (password.Length == 0)
            {
                password = ReadAccountSafe().Item2 ?? string.Empty;
            }

            if (password.Length == 0)
            {
                return "Type the Steam password.";
            }

            CreateUserDataTxtIfNotExist();
            var lines = new List<string>(File.ReadAllLines(_userDataPath));
            bool wroteUser = false;
            bool wrotePass = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith("//"))
                {
                    continue;
                }

                int split = line.IndexOf('=');
                if (split <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, split).Trim();
                if (key == "steamUser")
                {
                    lines[i] = "steamUser=\"" + username + "\"";
                    wroteUser = true;
                }
                else if (key == "steamPass")
                {
                    lines[i] = "steamPass=\"" + password + "\"";
                    wrotePass = true;
                }
            }

            if (!wroteUser)
            {
                lines.Add("steamUser=\"" + username + "\"");
            }

            if (!wrotePass)
            {
                lines.Add("steamPass=\"" + password + "\"");
            }

            File.WriteAllLines(_userDataPath, lines);
            return null;
        }

        public void CreateUserDataTxtIfNotExist()
        {
            Directory.CreateDirectory(_installPath);
            if (!File.Exists(_userDataPath))
            {
                File.Create(_userDataPath).Dispose();

                using (TextWriter textwriter = new StreamWriter(_userDataPath))
                {
                    textwriter.WriteLine("// For security and compatibility reasons, WindowsGSM suggests you to create a new steam account.");
                    textwriter.WriteLine("// More info: (https://docs.windowsgsm.com/installer/steamcmd)");
                    textwriter.WriteLine("// ");
                    textwriter.WriteLine("// Username and password - No Steam Guard             (Supported + Auto update supported) (Recommended)");
                    textwriter.WriteLine("// Username and password - Steam Guard via Email      (Supported + Auto update supported)");
                    textwriter.WriteLine("// Username and password - Steam Guard via Smartphone (Supported + Auto update NOT supported)");
                    textwriter.WriteLine("// ");
                    textwriter.WriteLine("steamUser=\"\"");
                    textwriter.WriteLine("steamPass=\"\"");
                }
            }
        }
    }
}
