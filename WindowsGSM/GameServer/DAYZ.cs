using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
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
                DayZConfigFile.SyncRuntime(configPath, _serverData.ServerMaxPlayer ?? Maxplayers, _serverData.ServerQueryPort ?? QueryPort, _serverData.ServerPort ?? Port);
                DayZConfigFile.AssignInstanceId(configPath, _serverData.ServerID);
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
            try
            {
                DayZChatRelay.Prepare(_serverData.ServerID);
                int stale = DayZChatRelay.ClearStaleCopies(_serverData.ServerID);
                if (stale > 0)
                {
                    Note("Removed a leftover BattlEye config so RCon uses the password in BEServer_x64.cfg.");
                }
            }
            catch (Exception ex)
            {
                Note("Could not prepare BattlEye RCon. " + ex.Message);
            }

            string param = BuildArguments(root);
            string profiles = ProfilesDirectory(root, param);
            string exe = Functions.ServerPath.GetServersServerFiles(_serverData.ServerID, StartPath);
            Process p = StartInConsoleGroup(exe, param, root);
            if (p == null)
            {
                return null;
            }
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

        public async Task<bool> Stop(Process p)
        {
            return await Task.Run(() => RequestSave(p));
        }

        private Process StartInConsoleGroup(string exe, string arguments, string workingDirectory)
        {
            var command = new StringBuilder(32768);
            command.Append('"').Append(exe).Append('"');
            if (!string.IsNullOrEmpty(arguments))
            {
                command.Append(' ').Append(arguments);
            }

            var startup = new STARTUPINFO();
            startup.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            startup.dwFlags = 0x00000001;
            startup.wShowWindow = 7;
            PROCESS_INFORMATION info;
            // CREATE_NEW_CONSOLE only. CREATE_NEW_PROCESS_GROUP turns Ctrl+C off, and DayZ saves on Ctrl+C.
            const uint flags = 0x00000010;
            if (!CreateProcess(exe, command, IntPtr.Zero, IntPtr.Zero, false, flags, IntPtr.Zero, workingDirectory, ref startup, out info))
            {
                Note("DayZ could not be started in its own console (" + Marshal.GetLastWin32Error() + "). Stop will still ask it to save.");
                try
                {
                    var fallback = new Process
                    {
                        StartInfo =
                        {
                            WorkingDirectory = workingDirectory,
                            FileName = exe,
                            Arguments = arguments ?? string.Empty,
                            WindowStyle = ProcessWindowStyle.Minimized,
                            UseShellExecute = false
                        },
                        EnableRaisingEvents = true
                    };
                    fallback.Start();
                    return fallback;
                }
                catch (Exception ex)
                {
                    Error = ex.Message;
                    return null;
                }
            }

            if (info.hThread != IntPtr.Zero)
            {
                CloseHandle(info.hThread);
            }

            if (info.hProcess != IntPtr.Zero)
            {
                CloseHandle(info.hProcess);
            }

            try
            {
                Process process = Process.GetProcessById(info.dwProcessId);
                process.EnableRaisingEvents = true;
                return process;
            }
            catch (Exception ex)
            {
                Error = "DayZ started but the process could not be tracked. " + ex.Message;
                return null;
            }
        }

        private static bool RequestSave(Process process)
        {
            if (process == null)
            {
                return false;
            }

            try
            {
                if (process.HasExited)
                {
                    return true;
                }
            }
            catch
            {
                return true;
            }

            lock (ConsoleLock)
            {
                bool attached = false;
                bool ignored = false;
                try
                {
                    FreeConsole();
                    attached = AttachConsole((uint)process.Id);
                    if (!attached)
                    {
                        return false;
                    }

                    ignored = SetConsoleCtrlHandler(KeepWindowsGsmAlive, true);
                    if (!ignored)
                    {
                        return false;
                    }

                    // Ctrl+C goes to this console only, so a second server on its own console is left alone.
                    // Ctrl+Break covers a server that was started earlier, when Ctrl+C was turned off.
                    bool sent = GenerateConsoleCtrlEvent(0, 0);
                    sent = GenerateConsoleCtrlEvent(1, (uint)process.Id) || sent;
                    if (sent)
                    {
                        Thread.Sleep(300);
                    }

                    return sent;
                }
                catch
                {
                    return false;
                }
                finally
                {
                    if (ignored)
                    {
                        SetConsoleCtrlHandler(KeepWindowsGsmAlive, false);
                    }

                    if (attached)
                    {
                        FreeConsole();
                    }
                }
            }
        }

        private string BuildArguments(string root)
        {
            try
            {
                Note(DayZSharedSettings.AlignForStart(_serverData));
                Note(DayZSharedSettings.AlignModsForStart(_serverData));
                Note(WorkshopInstaller.SyncKeys(_serverData.ServerID));
            }
            catch (Exception ex)
            {
                Note("Could not line up the Map box and serverDZ.cfg before start. " + ex.Message);
            }

            string original = _serverData.ServerParam ?? string.Empty;
            string configName = DayZLaunchLine.Value(original, "config") ?? "serverDZ.cfg";
            string configPath = Path.IsPathRooted(configName) ? configName : Path.Combine(root, configName);
            try
            {
                DayZConfigFile.SyncRuntime(configPath, _serverData.ServerMaxPlayer, _serverData.ServerQueryPort, _serverData.ServerPort);
            }
            catch (Exception ex)
            {
                Note("Could not update the DayZ config before start. " + ex.Message);
            }

            if (!File.Exists(configPath))
            {
                Note(Path.GetFileName(configPath) + " not found (" + configPath + ")");
            }

            int gamePort;
            int queryPort;
            if (int.TryParse(_serverData.ServerPort, out gamePort) && int.TryParse(_serverData.ServerQueryPort, out queryPort) && queryPort >= gamePort && queryPort <= gamePort + 2)
            {
                Note("Query port " + queryPort + " sits on the game ports " + gamePort + " to " + (gamePort + 2) + ". Move the query port so the server can show in the browser.");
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

        private void Note(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            Notice = string.IsNullOrEmpty(Notice) ? text : Notice + " " + text;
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
            else
            {
                foreach (string item in DayZLaunchLine.List(original, flag))
                {
                    DayZLaunchLine.AddList(mods, item);
                }
            }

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

        private static readonly object ConsoleLock = new object();
        private static readonly ConsoleCtrlDelegate KeepWindowsGsmAlive = ctrlType => true;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcess(string applicationName, StringBuilder commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint creationFlags, IntPtr environment, string currentDirectory, ref STARTUPINFO startupInfo, out PROCESS_INFORMATION processInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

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
