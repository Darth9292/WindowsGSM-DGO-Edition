using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using WindowsGSM.Functions.DayZ;
using WindowsGSM.Functions.Workshop;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// 
    /// Note:
    /// I have tested the input output thing.
    /// 
    /// RedirectStandardInput:  NO WORKING
    /// RedirectStandardOutput: NO WORKING
    /// RedirectStandardError:  NO WORKING
    /// SendKeys Input Method:  NO WORKING
    /// 
    /// Therefore, traditional method is used.
    /// 
    /// </summary>
    class DAYZ
    {
        private readonly Functions.ServerConfig _serverData;

        public string Error;
        public string Notice;

        public const string FullName = "DayZ Dedicated Server";
        public string StartPath = "DayZServer_x64.exe";
        public bool AllowsEmbedConsole = true;
        public int PortIncrements = 2;
        public dynamic QueryMethod = new Query.A2S();
        public bool loginAnonymous = false;

        public string Port = "2302";
        public string QueryPort = "27016";
        public string Defaultmap = "dayzOffline.chernarusplus";
        public string Maxplayers = "60";
        public string Additional = "-config=serverDZ.cfg -profiles=profile -doLogs -adminLog -freezeCheck";

        public string AppId = "223350";

        public DAYZ(Functions.ServerConfig serverData)
        {
            _serverData = serverData;
        }

        public async void CreateServerCFG()
        {
            string configPath = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, "serverDZ.cfg");
            if (await Functions.Github.DownloadGameServerConfig(configPath, FullName))
            {
                string configText = File.ReadAllText(configPath);
                configText = configText.Replace("{{hostname}}", _serverData.ServerName);
                configText = configText.Replace("{{maxplayers}}", _serverData.ServerMaxPlayer ?? Maxplayers);
                File.WriteAllText(configPath, configText);
            }

            try
            {
                DayZConfigFile.SyncRuntime(configPath, _serverData.ServerMaxPlayer ?? Maxplayers, _serverData.ServerQueryPort ?? QueryPort);
            }
            catch (Exception ex)
            {
                Notice = "Could not finish serverDZ.cfg. " + ex.Message;
            }
        }

        public async Task<Process> Start()
        {
            // Use DZSALModServer.exe if the exe exist, otherwise use original
            string dzsaPath = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, "DZSALModServer.exe");
            if (File.Exists(dzsaPath))
            {
                StartPath = "DZSALModServer.exe";

                WindowsFirewall firewall = new WindowsFirewall(StartPath, dzsaPath);
                if (!await firewall.IsRuleExist())
                {
                    await firewall.AddRule();
                }
            }
            else
            {
                string serverPath = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
                if (!File.Exists(serverPath))
                {
                    Error = $"{StartPath} not found ({serverPath})";
                    return null;
                }
            }

            string root = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID);
            string param = BuildArguments(root);
            string profiles = ProfilesDirectory(root, param);

            Process p = new Process
            {
                StartInfo =
                {
                    WorkingDirectory = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID),
                    FileName = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath),
                    Arguments = param,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    UseShellExecute = false
                },
                EnableRaisingEvents = true
            };
            p.Start();
            if (AllowsEmbedConsole)
            {
                if (DayZLaunchLine.HasFlag(param, "noLogs"))
                {
                    new Functions.ServerConsole(_serverData.ServerID).Publish("[WindowsGSM] -noLogs is set, so there is no DayZ log to show.");
                }
                else
                {
                    DayZRptLog.Follow(p, profiles, _serverData.ServerID);
                }
            }

            return p;
        }

        public async Task Stop(Process p)
        {
            await Task.Run(() =>
            {
                if (p == null || p.HasExited)
                {
                    return;
                }

                SignalCtrlC(p);
                if (!p.HasExited)
                {
                    try
                    {
                        p.CloseMainWindow();
                    }
                    catch
                    {
                        // The window may already be gone.
                    }
                }
            });
        }

        private string BuildArguments(string root)
        {
            string original = _serverData.ServerParam ?? string.Empty;
            string configName = DayZLaunchLine.Value(original, "config") ?? "serverDZ.cfg";
            string configPath = Path.IsPathRooted(configName) ? configName : Path.Combine(root, configName);
            try
            {
                DayZConfigFile.SyncRuntime(configPath, _serverData.ServerMaxPlayer, _serverData.ServerQueryPort);
            }
            catch (Exception ex)
            {
                Notice = "Could not update the DayZ config before start. " + ex.Message;
            }

            if (!File.Exists(configPath))
            {
                Notice = Path.GetFileName(configPath) + " not found (" + configPath + ")";
            }

            int gamePort;
            int queryPort;
            if (int.TryParse(_serverData.ServerPort, out gamePort) && int.TryParse(_serverData.ServerQueryPort, out queryPort) && queryPort >= gamePort && queryPort <= gamePort + 2)
            {
                Notice = "Query port " + queryPort + " sits on the game ports " + gamePort + " to " + (gamePort + 2) + ". Move the query port so the server can show in the browser.";
            }

            string param = DayZLaunchLine.Without(original, "port", "ip", "mod", "serverMod");
            if (AllowsEmbedConsole && !DayZLaunchLine.HasFlag(param, "doLogs") && !DayZLaunchLine.HasFlag(param, "noLogs"))
            {
                param = (param + " -doLogs").Trim();
            }

            if (!string.IsNullOrEmpty(_serverData.ServerIP))
            {
                param += " -ip=" + _serverData.ServerIP;
            }

            if (!string.IsNullOrEmpty(_serverData.ServerPort))
            {
                param += " -port=" + _serverData.ServerPort;
            }

            if (DayZLaunchLine.Value(original, "mission") == null)
            {
                string mission = MissionArgument(root);
                if (!string.IsNullOrEmpty(mission))
                {
                    param += " " + Quote("-mission=" + mission);
                }
            }

            string mods = JoinMods(original, "mod", WorkshopModStore.ClientModsFile);
            if (!string.IsNullOrEmpty(mods))
            {
                param += " " + Quote("-mod=" + mods);
            }

            string serverMods = JoinMods(original, "serverMod", WorkshopModStore.ServerModsFile);
            if (!string.IsNullOrEmpty(serverMods))
            {
                param += " " + Quote("-serverMod=" + serverMods);
            }

            string profiles = DayZLaunchLine.Value(param, "profiles");
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                try
                {
                    Directory.CreateDirectory(Path.IsPathRooted(profiles) ? profiles : Path.Combine(root, profiles));
                }
                catch
                {
                    // DayZ will report a missing profile folder itself.
                }
            }

            return param.Trim();
        }

        private string MissionArgument(string root)
        {
            string map = string.IsNullOrWhiteSpace(_serverData.ServerMap) ? Defaultmap : _serverData.ServerMap.Trim();
            if (!Regex.IsMatch(map, @"\A[A-Za-z0-9_.-]+\z") || map == "." || map == "..")
            {
                Notice = "Map must be a mission folder name, for example dayzOffline.chernarusplus. The mission already in serverDZ.cfg will be used.";
                return null;
            }

            string folder = Path.Combine(root, "mpmissions", map);
            if (!Directory.Exists(folder))
            {
                Notice = "Mission folder not found (" + folder + "). The mission already in serverDZ.cfg will be used.";
                return null;
            }

            return folder;
        }

        private string JoinMods(string original, string flag, string fileName)
        {
            var mods = new List<string>();
            string path = Functions.ServerPath.GetServersConfigs(_serverData.ServerID, fileName);
            if (File.Exists(path))
            {
                foreach (string line in File.ReadLines(path))
                {
                    DayZLaunchLine.AddList(mods, line);
                }
            }

            DayZLaunchLine.AddList(mods, string.Join(";", DayZLaunchLine.List(original, flag)));
            return mods.Count == 0 ? string.Empty : string.Join(";", mods);
        }

        private static string ProfilesDirectory(string root, string param)
        {
            string profiles = DayZLaunchLine.Value(param, "profiles");
            if (string.IsNullOrWhiteSpace(profiles))
            {
                return root;
            }

            return Path.IsPathRooted(profiles) ? profiles : Path.Combine(root, profiles);
        }

        private static string Quote(string value)
        {
            if (value.IndexOf(' ') >= 0 || value.IndexOf('\t') >= 0)
            {
                return "\"" + value + "\"";
            }

            return value;
        }

        private static bool SignalCtrlC(Process process)
        {
            lock (ConsoleLock)
            {
                bool attached = false;
                bool ignored = false;
                try
                {
                    if (process.HasExited)
                    {
                        return true;
                    }

                    attached = AttachConsole((uint)process.Id);
                    if (!attached)
                    {
                        return false;
                    }

                    ignored = SetConsoleCtrlHandler(null, true);
                    if (!ignored || !GenerateConsoleCtrlEvent(0, 0))
                    {
                        return false;
                    }

                    try
                    {
                        process.WaitForExit(15000);
                        return process.HasExited;
                    }
                    catch
                    {
                        return false;
                    }
                }
                catch
                {
                    return false;
                }
                finally
                {
                    if (attached)
                    {
                        FreeConsole();
                    }

                    if (ignored)
                    {
                        SetConsoleCtrlHandler(null, false);
                    }
                }
            }
        }

        private static readonly object ConsoleLock = new object();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlDelegate handler, bool add);

        [DllImport("kernel32.dll")]
        private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);

        private delegate bool ConsoleCtrlDelegate(uint ctrlType);

        public async Task<Process> Install()
        {
            var steamCMD = new Installer.SteamCMD();
            Process p = await steamCMD.Install(_serverData.ServerID, string.Empty, AppId, true, loginAnonymous);
            Error = steamCMD.Error;

            return p;
        }

        public async Task<Process> Update(bool validate = false, string custom = null)
        {
            var (p, error) = await Installer.SteamCMD.UpdateEx(_serverData.ServerID, AppId, validate, custom: custom, loginAnonymous: loginAnonymous);
            Error = error;
            return p;
        }

        public bool IsInstallValid()
        {
            return File.Exists(Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath));
        }

        public bool IsImportValid(string path)
        {
            string importPath = Path.Combine(path, StartPath);
            Error = $"Invalid Path! Fail to find {Path.GetFileName(StartPath)}";
            return File.Exists(importPath);
        }

        public string GetLocalBuild()
        {
            var steamCMD = new Installer.SteamCMD();
            return steamCMD.GetLocalBuild(_serverData.ServerID, AppId);
        }

        public async Task<string> GetRemoteBuild()
        {
            var steamCMD = new Installer.SteamCMD();
            return await steamCMD.GetRemoteBuild(AppId);
        }
    }
}
