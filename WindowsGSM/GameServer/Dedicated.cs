using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WindowsGSM.Functions;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Shared install, launch, and stop steps for a SteamCMD dedicated server.
    /// Each game class still owns its ports, config, and launch arguments.
    /// </summary>
    static class Dedicated
    {
        public static async Task<Process> Install(ServerConfig server, string appId, bool anonymous)
        {
            var steam = new Installer.SteamCMD();
            Process process = await steam.Install(server.ServerID, string.Empty, appId, true, anonymous);
            return process;
        }

        public static async Task<Process> Update(ServerConfig server, string appId, bool anonymous, bool validate, string custom, Action<string> setError)
        {
            var result = await Installer.SteamCMD.UpdateEx(server.ServerID, appId, validate, custom: custom, loginAnonymous: anonymous);
            if (setError != null)
            {
                setError(result.Item2);
            }

            return result.Item1;
        }

        public static string LocalBuild(string serverId, string appId)
        {
            return new Installer.SteamCMD().GetLocalBuild(serverId, appId);
        }

        public static Task<string> RemoteBuild(string appId)
        {
            return new Installer.SteamCMD().GetRemoteBuild(appId);
        }

        public static bool Installed(string serverId, string relativeExe)
        {
            return File.Exists(ServerPath.GetServersServerFiles(serverId, relativeExe));
        }

        public static Process Launch(string serverId, string exePath, string arguments, string workingDirectory, bool captureOutput, bool captureInput)
        {
            return Launch(serverId, exePath, arguments, workingDirectory, captureOutput, captureInput, false);
        }

        public static Process Launch(string serverId, string exePath, string arguments, string workingDirectory, bool captureOutput, bool captureInput, bool mirrorLog)
        {
            return Launch(serverId, exePath, arguments, workingDirectory, captureOutput, captureInput, mirrorLog, false);
        }

        public static Process Launch(string serverId, string exePath, string arguments, string workingDirectory, bool captureOutput, bool captureInput, bool mirrorLog, bool watchWindow)
        {
            bool readPipes = captureOutput || mirrorLog;
            var process = new Process
            {
                StartInfo =
                {
                    FileName = exePath,
                    Arguments = arguments ?? string.Empty,
                    WorkingDirectory = workingDirectory,
                    WindowStyle = ProcessWindowStyle.Minimized,
                    UseShellExecute = false
                },
                EnableRaisingEvents = true
            };

            if (captureInput)
            {
                process.StartInfo.RedirectStandardInput = true;
            }

            if (readPipes)
            {
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
                process.StartInfo.StandardErrorEncoding = Encoding.UTF8;
            }

            if (captureOutput)
            {
                var console = new ServerConsole(serverId);
                process.OutputDataReceived += console.AddOutput;
                process.ErrorDataReceived += console.AddOutput;
            }

            if (mirrorLog)
            {
                int kept = 0;
                DataReceivedEventHandler mirror = (sender, args) =>
                {
                    if (kept >= 120 || string.IsNullOrWhiteSpace(args.Data))
                    {
                        return;
                    }

                    if (args.Data.IndexOf("Updating base class", StringComparison.Ordinal) >= 0)
                    {
                        return;
                    }

                    kept++;
                    MirrorConsole(serverId, args.Data);
                };
                process.OutputDataReceived += mirror;
                process.ErrorDataReceived += mirror;
            }

            process.Start();
            if (readPipes)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            if (mirrorLog || watchWindow)
            {
                WatchWindows(serverId, process, arguments, workingDirectory);
            }

            return process;
        }

        /// <summary>
        /// arma2oaserver.exe is a windowed program. It never gets a Win32 console, so AttachConsole cannot type into it.
        /// Its own window is titled "ArmA 2 OA Console version 1.64 : port N", and that window reads the word shutdown.
        /// </summary>
        public static Process LaunchInConsole(string serverId, string exePath, string arguments, string workingDirectory, bool watchWindow)
        {
            Process process = StartInNewConsole(exePath, arguments, workingDirectory);
            if (process == null)
            {
                MirrorConsole(serverId, "The server could not be given its own console (" + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ").");
                return Launch(serverId, exePath, arguments, workingDirectory, false, false, false, watchWindow);
            }

            if (watchWindow)
            {
                WatchWindows(serverId, process, arguments, workingDirectory);
            }

            return process;
        }

        private static Process StartInNewConsole(string exePath, string arguments, string workingDirectory)
        {
            var command = new StringBuilder(32768);
            command.Append('"').Append(exePath).Append('"');
            if (!string.IsNullOrEmpty(arguments))
            {
                command.Append(' ').Append(arguments);
            }

            var startup = new STARTUPINFO();
            startup.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            startup.dwFlags = 0x00000001;
            startup.wShowWindow = 7;
            PROCESS_INFORMATION info;
            const uint createNewConsole = 0x00000010;
            if (!CreateProcess(exePath, command, IntPtr.Zero, IntPtr.Zero, false, createNewConsole, IntPtr.Zero, workingDirectory, ref startup, out info))
            {
                return null;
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
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// A missing-file box or a crash box keeps arma2oaserver.exe alive and writes nothing to the report.
        /// Dedicated host created is a console line. logFile writes it to server_log.txt. The .rpt stays on Connected to Steam servers until a player joins.
        /// </summary>
        private static void WatchWindows(string serverId, Process process, string arguments, string workingDirectory)
        {
            Task.Run(() =>
            {
                int[] waits = new int[] { 12000, 30000, 45000 };
                foreach (int wait in waits)
                {
                    Thread.Sleep(wait);
                    try
                    {
                        if (process.HasExited)
                        {
                            MirrorConsole(serverId, "Server process exited with code " + process.ExitCode.ToString());
                            return;
                        }
                    }
                    catch
                    {
                        return;
                    }

                    string seen = DescribeWindows(process);
                    string console = ReadConsoleText(process);
                    string note = string.IsNullOrWhiteSpace(seen) ? "No Arma window is open." : "Window: " + seen;
                    if (!string.IsNullOrWhiteSpace(console))
                    {
                        note += " Console: " + console;
                    }

                    string log = ReadServerLog(arguments, workingDirectory);
                    if (!string.IsNullOrWhiteSpace(log))
                    {
                        note += " " + log;
                    }

                    string sockets = UdpBinds(process.Id);
                    if (!string.IsNullOrWhiteSpace(sockets))
                    {
                        note += " UDP: " + sockets;
                    }

                    string battleye = BattlEyeState(arguments);
                    if (!string.IsNullOrWhiteSpace(battleye))
                    {
                        note += " " + battleye;
                    }

                    MirrorConsole(serverId, note);
                }
            });
        }

        private static string ReadServerLog(string arguments, string workingDirectory)
        {
            string path = NewestServerLog(arguments, workingDirectory);
            if (path == null)
            {
                return "server_log.txt was not written.";
            }

            string tail = TailText(path, 900);
            if (string.IsNullOrWhiteSpace(tail))
            {
                return "server_log.txt is empty.";
            }

            tail = Regex.Replace(tail, @"(?i)(RConPassword\s+)\S+|(\bpasswordAdmin\s*=\s*"")[^""]*|(\b(?:password|passwd)\s*[=:]\s*)\S+", "$1$2$3");
            tail = tail.Replace("\r", " ").Replace("\n", " | ");
            if (tail.Length > 700)
            {
                tail = tail.Substring(tail.Length - 700, 700);
            }

            return "server_log: " + tail;
        }

        private static string NewestServerLog(string arguments, string workingDirectory)
        {
            var dirs = new List<string>();
            if (!string.IsNullOrWhiteSpace(workingDirectory))
            {
                dirs.Add(workingDirectory);
            }

            string profiles = ArgumentValue(arguments, "profiles");
            if (!string.IsNullOrWhiteSpace(profiles))
            {
                dirs.Add(profiles);
                string profileName = ArgumentValue(arguments, "name");
                if (!string.IsNullOrWhiteSpace(profileName))
                {
                    dirs.Add(Path.Combine(profiles, profileName));
                }

                dirs.Add(Path.Combine(profiles, "BattlEye"));
                string users = Path.Combine(profiles, "Users");
                if (Directory.Exists(users))
                {
                    try
                    {
                        dirs.AddRange(Directory.GetDirectories(users));
                    }
                    catch
                    {
                    }
                }
            }

            string best = null;
            DateTime bestTime = DateTime.MinValue;
            foreach (string dir in dirs)
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                {
                    continue;
                }

                foreach (string name in new string[] { "server_log.txt", "server_log-live.txt", "server_console.log", "beserver.log" })
                {
                    string path = Path.Combine(dir, name);
                    if (!File.Exists(path))
                    {
                        continue;
                    }

                    DateTime written;
                    try
                    {
                        written = File.GetLastWriteTimeUtc(path);
                    }
                    catch
                    {
                        continue;
                    }

                    if (best == null || written > bestTime)
                    {
                        best = path;
                        bestTime = written;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// The addresses this process is listening on. A stop can only reach RCon when 127.0.0.1 or 0.0.0.0 is in this list.
        /// </summary>
        private static string UdpBinds(int pid)
        {
            IntPtr buffer = IntPtr.Zero;
            try
            {
                int size = 0;
                GetExtendedUdpTable(IntPtr.Zero, ref size, true, 2, 1, 0);
                if (size < 4)
                {
                    return null;
                }

                buffer = Marshal.AllocHGlobal(size);
                if (GetExtendedUdpTable(buffer, ref size, true, 2, 1, 0) != 0)
                {
                    return null;
                }

                int count = Marshal.ReadInt32(buffer);
                var found = new List<string>();
                for (int i = 0; i < count && found.Count < 16; i++)
                {
                    int offset = 4 + (i * 12);
                    if (offset + 12 > size)
                    {
                        break;
                    }

                    if (Marshal.ReadInt32(buffer, offset + 8) != pid)
                    {
                        continue;
                    }

                    var address = new byte[4];
                    Marshal.Copy(IntPtr.Add(buffer, offset), address, 0, 4);
                    var portBytes = new byte[2];
                    Marshal.Copy(IntPtr.Add(buffer, offset + 4), portBytes, 0, 2);
                    int port = (portBytes[0] << 8) | portBytes[1];
                    found.Add(new IPAddress(address).ToString() + ":" + port.ToString(CultureInfo.InvariantCulture));
                }

                return found.Count == 0 ? null : string.Join(" ", found.ToArray());
            }
            catch (Exception)
            {
                return null;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedUdpTable(IntPtr table, ref int size, bool order, uint family, uint tableClass, uint reserved);

        private static string BattlEyeState(string arguments)
        {
            var dirs = new List<string>();
            string bePath = ArgumentValue(arguments, "BEpath");
            string profiles = ArgumentValue(arguments, "profiles");
            if (!string.IsNullOrWhiteSpace(bePath))
            {
                dirs.Add(bePath);
            }

            if (!string.IsNullOrWhiteSpace(profiles))
            {
                dirs.Add(Path.Combine(profiles, "BattlEye"));
            }

            bool cfg = false;
            foreach (string dir in dirs)
            {
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                if (File.Exists(Path.Combine(dir, "BEServer.cfg")))
                {
                    cfg = true;
                }

                try
                {
                    if (Directory.GetFiles(dir, "BEServer_active_*.cfg").Length > 0 && !File.Exists(Path.Combine(dir, "BEServer.cfg")))
                    {
                        return "BattlEye loaded BEServer.cfg.";
                    }
                }
                catch
                {
                }
            }

            if (cfg)
            {
                return "BEServer.cfg is in the BattlEye folder. Arma 2 leaves that file in place while it runs.";
            }

            return "BattlEye folder has no BEServer.cfg.";
        }

        private static string ArgumentValue(string arguments, string name)
        {
            if (string.IsNullOrEmpty(arguments) || string.IsNullOrEmpty(name))
            {
                return null;
            }

            Match match = Regex.Match(arguments, "(?i)(?:^|\\s)\"?-" + Regex.Escape(name) + "=(?:\"([^\"]*)\"|([^\"\\s]+))");
            if (!match.Success)
            {
                return null;
            }

            return match.Groups[1].Length > 0 ? match.Groups[1].Value : match.Groups[2].Value;
        }

        private static string TailText(string path, int maxChars)
        {
            try
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (stream.Length > maxChars)
                    {
                        stream.Seek(-maxChars, SeekOrigin.End);
                    }

                    using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch
            {
                return null;
            }
        }

        private static string DescribeWindows(Process process)
        {
            uint pid;
            try
            {
                pid = (uint)process.Id;
            }
            catch
            {
                return null;
            }

            var found = new List<string>();
            EnumWindowsProc callback = (hWnd, lParam) =>
            {
                if (!IsWindowVisible(hWnd) || found.Count >= 4)
                {
                    return found.Count < 4;
                }

                uint windowPid;
                GetWindowThreadProcessId(hWnd, out windowPid);
                string title = WindowText(hWnd);
                bool ours = windowPid == pid;
                bool arma = title.IndexOf("arma", StringComparison.OrdinalIgnoreCase) >= 0
                    || title.IndexOf("battleye", StringComparison.OrdinalIgnoreCase) >= 0
                    || title.IndexOf("battleeye", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!ours && !arma)
                {
                    return true;
                }

                var bits = new List<string>();
                if (!string.IsNullOrWhiteSpace(title))
                {
                    bits.Add(title);
                }

                EnumChildWindows(hWnd, (child, unused) =>
                {
                    string childText = WindowText(child);
                    if (!string.IsNullOrWhiteSpace(childText) && bits.Count < 6 && !bits.Contains(childText))
                    {
                        bits.Add(childText);
                    }

                    return true;
                }, IntPtr.Zero);

                if (bits.Count > 0)
                {
                    found.Add(string.Join(" | ", bits.ToArray()));
                }

                return found.Count < 4;
            };

            try
            {
                EnumWindows(callback, IntPtr.Zero);
            }
            catch
            {
                return null;
            }

            if (found.Count == 0)
            {
                return null;
            }

            string text = string.Join(" ; ", found.ToArray());
            if (text.Length > 500)
            {
                text = text.Substring(0, 500);
            }

            return text;
        }

        private static string ReadConsoleText(Process process)
        {
            lock (ConsoleLock)
            {
                bool attached = false;
                IntPtr handle = IntPtr.Zero;
                try
                {
                    FreeConsole();
                    attached = AttachConsole((uint)process.Id);
                    if (!attached)
                    {
                        return "attach failed (" + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ")";
                    }

                    handle = CreateFile("CONOUT$", 0x80000000 | 0x40000000, 0x00000001 | 0x00000002, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                    {
                        return "screen buffer unavailable (" + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + ")";
                    }

                    short top = 0;
                    ConsoleScreenBufferInfo info;
                    if (GetConsoleScreenBufferInfo(handle, out info))
                    {
                        top = info.Window.Top;
                    }

                    var lines = new List<string>();
                    var buffer = new char[200];
                    for (short row = top; row < top + 40; row++)
                    {
                        uint read;
                        var coord = new ConsoleCoord();
                        coord.X = 0;
                        coord.Y = row;
                        if (!ReadConsoleOutputCharacter(handle, buffer, (uint)buffer.Length, coord, out read) || read == 0)
                        {
                            break;
                        }

                        string line = new string(buffer, 0, (int)read).Trim();
                        if (line.Length > 0)
                        {
                            lines.Add(line);
                        }
                    }

                    if (lines.Count == 0)
                    {
                        return "screen is blank";
                    }

                    string text = string.Join(" / ", lines.ToArray());
                    if (text.Length > 700)
                    {
                        text = text.Substring(0, 700);
                    }

                    return text;
                }
                catch
                {
                    return null;
                }
                finally
                {
                    if (handle != IntPtr.Zero && handle != new IntPtr(-1))
                    {
                        CloseHandle(handle);
                    }

                    if (attached)
                    {
                        FreeConsole();
                    }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ConsoleCoord
        {
            public short X;
            public short Y;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool ReadConsoleOutputCharacter(IntPtr hConsoleOutput, [Out] char[] lpCharacter, uint nLength, ConsoleCoord dwReadCoord, out uint lpNumberOfCharsRead);

        [StructLayout(LayoutKind.Sequential)]
        private struct ConsoleRect
        {
            public short Left;
            public short Top;
            public short Right;
            public short Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ConsoleScreenBufferInfo
        {
            public ConsoleCoord Size;
            public ConsoleCoord CursorPosition;
            public ushort Attributes;
            public ConsoleRect Window;
            public ConsoleCoord MaximumWindowSize;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFile(string fileName, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr templateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetConsoleScreenBufferInfo(IntPtr handle, out ConsoleScreenBufferInfo info);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private static string WindowText(IntPtr hWnd)
        {
            var buffer = new StringBuilder(512);
            GetWindowText(hWnd, buffer, buffer.Capacity);
            return buffer.ToString().Trim();
        }

        private static readonly object ConsoleLogLock = new object();

        private static void MirrorConsole(string serverId, string line)
        {
            try
            {
                string logPath = ServerPath.GetLogs();
                Directory.CreateDirectory(logPath);
                string logFile = Path.Combine(logPath, "L" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                string log = "[" + DateTime.Now.ToString("MM/dd/yyyy-HH:mm:ss") + "][#" + serverId + "] [console] " + line + Environment.NewLine;
                lock (ConsoleLogLock)
                {
                    File.AppendAllText(logFile, log);
                }
            }
            catch
            {
            }
        }

        public static async Task Stop(Process process, bool writeQuit, int waitMs)
        {
            await Task.Run(() =>
            {
                if (process == null)
                {
                    return;
                }

                try
                {
                    if (process.HasExited)
                    {
                        return;
                    }

                    if (writeQuit && process.StartInfo.RedirectStandardInput)
                    {
                        process.StandardInput.WriteLine("quit");
                        process.StandardInput.Flush();
                        if (process.WaitForExit(waitMs))
                        {
                            return;
                        }
                    }
                    else if (!writeQuit)
                    {
                        ServerConsole.SendMessageToMainWindow(process.MainWindowHandle, "quit");
                        if (process.WaitForExit(waitMs))
                        {
                            return;
                        }
                    }
                }
                catch (Exception)
                {
                }

                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill();
                    }
                }
                catch (Exception)
                {
                }
            });
        }

        public static int Number(string text, int fallback)
        {
            int value;
            if (!int.TryParse(text, out value) || value < 1 || value > 65535)
            {
                return fallback;
            }

            return value;
        }

        public static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", string.Empty) + "\"";
        }

        public static string Token(int length)
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
            byte[] bytes = new byte[length];
            using (RandomNumberGenerator rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            var text = new char[length];
            for (int i = 0; i < length; i++)
            {
                text[i] = chars[bytes[i] % chars.Length];
            }

            return new string(text);
        }

        private static readonly object ConsoleLock = new object();

        /// <summary>
        /// Types shutdown into the Arma 2 console window for this port. The executable's command word is shutdown, with no hash.
        /// A hash is the in-game chat form, and posting that into the window does not stop the process.
        /// </summary>
        public static bool SendArmaShutdown(Process process, int port)
        {
            IntPtr window = FindArmaConsole(process, port);
            if (window == IntPtr.Zero)
            {
                return false;
            }

            ShowWindow(window, 9);
            TypeLine(window, "shutdown");
            TryFocusKeys(window, "shutdown{ENTER}");
            return true;
        }

        private static IntPtr FindArmaConsole(Process process, int port)
        {
            uint ownPid = 0;
            try
            {
                if (process != null && !process.HasExited)
                {
                    ownPid = (uint)process.Id;
                }
            }
            catch
            {
                ownPid = 0;
            }

            string portText = port > 0 ? "port " + port.ToString(CultureInfo.InvariantCulture) : null;
            IntPtr titled = IntPtr.Zero;
            IntPtr owned = IntPtr.Zero;
            EnumWindowsProc callback = (hWnd, unused) =>
            {
                if (!IsWindowVisible(hWnd))
                {
                    return true;
                }

                string title = WindowText(hWnd);
                if (title.IndexOf("OA Console", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return true;
                }

                if (portText != null && title.IndexOf(portText, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    return true;
                }

                uint windowPid;
                GetWindowThreadProcessId(hWnd, out windowPid);
                if (ownPid != 0 && windowPid == ownPid)
                {
                    owned = hWnd;
                    return false;
                }

                if (titled == IntPtr.Zero)
                {
                    titled = hWnd;
                }

                return true;
            };

            try
            {
                EnumWindows(callback, IntPtr.Zero);
            }
            catch
            {
                return IntPtr.Zero;
            }

            return owned != IntPtr.Zero ? owned : titled;
        }

        private static void TypeLine(IntPtr window, string line)
        {
            foreach (char character in line)
            {
                short scan = VkKeyScan(character);
                int virtualKey = scan < 0 ? 0 : scan & 0xFF;
                SendMessageTimeout(window, 0x0100, (IntPtr)virtualKey, IntPtr.Zero, 0x0002, 400, out _);
                SendMessageTimeout(window, 0x0102, (IntPtr)character, IntPtr.Zero, 0x0002, 400, out _);
                SendMessageTimeout(window, 0x0101, (IntPtr)virtualKey, IntPtr.Zero, 0x0002, 400, out _);
            }

            SendMessageTimeout(window, 0x0100, (IntPtr)0x0D, IntPtr.Zero, 0x0002, 400, out _);
            SendMessageTimeout(window, 0x0102, (IntPtr)'\r', IntPtr.Zero, 0x0002, 400, out _);
            SendMessageTimeout(window, 0x0101, (IntPtr)0x0D, IntPtr.Zero, 0x0002, 400, out _);
        }

        private static void TryFocusKeys(IntPtr window, string keys)
        {
            uint thread = GetWindowThreadProcessId(window, out _);
            uint current = GetCurrentThreadId();
            bool attached = false;
            try
            {
                attached = AttachThreadInput(current, thread, true);
                SetForegroundWindow(window);
                if (GetForegroundWindow() != window)
                {
                    return;
                }

                ServerConsole.SendWaitToMainWindow(keys);
            }
            catch
            {
            }
            finally
            {
                if (attached)
                {
                    AttachThreadInput(current, thread, false);
                }
            }
        }

        /// <summary>
        /// Types one line into a real console. Arma 2's dedicated server is windowed, so this stays for the other games.
        /// </summary>
        public static bool SendConsoleLine(Process process, string line)
        {
            if (process == null || string.IsNullOrEmpty(line))
            {
                return false;
            }

            try
            {
                if (process.HasExited)
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }

            var records = new INPUT_RECORD[line.Length * 2 + 2];
            int index = 0;
            foreach (char character in line)
            {
                records[index++] = Key(character, true);
                records[index++] = Key(character, false);
            }

            records[index++] = Key('\r', true);
            records[index] = Key('\r', false);

            lock (ConsoleLock)
            {
                bool attached = false;
                try
                {
                    FreeConsole();
                    attached = AttachConsole((uint)process.Id);
                    if (!attached)
                    {
                        return false;
                    }

                    IntPtr input = GetStdHandle(-10);
                    if (input == IntPtr.Zero || input == new IntPtr(-1))
                    {
                        return false;
                    }

                    uint written;
                    return WriteConsoleInput(input, records, (uint)records.Length, out written) && written == (uint)records.Length;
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
                }
            }
        }

        /// <summary>
        /// Ctrl+C on that server's console. Valheim and the other Unity servers save when they receive it.
        /// </summary>
        public static bool RequestSave(Process process)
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

                    ignored = SetConsoleCtrlHandler(IgnoreCtrl, true);
                    if (!ignored)
                    {
                        return false;
                    }

                    bool sent = GenerateConsoleCtrlEvent(0, 0);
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
                        SetConsoleCtrlHandler(IgnoreCtrl, false);
                    }

                    if (attached)
                    {
                        FreeConsole();
                    }
                }
            }
        }

        private static bool IgnoreCtrl(uint ctrlType)
        {
            return true;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWnd, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int command);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachState);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
        private struct INPUT_RECORD
        {
            [FieldOffset(0)]
            public ushort EventType;
            [FieldOffset(4)]
            public KEY_EVENT_RECORD KeyEvent;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct KEY_EVENT_RECORD
        {
            public int KeyDown;
            public ushort RepeatCount;
            public ushort VirtualKeyCode;
            public ushort VirtualScanCode;
            public char UnicodeChar;
            public uint ControlKeyState;
        }

        private static INPUT_RECORD Key(char character, bool down)
        {
            ushort virtualKey = 0;
            uint control = 0;
            if (character == '\r')
            {
                virtualKey = 0x0D;
            }
            else
            {
                short scan = VkKeyScan(character);
                if (scan >= 0)
                {
                    virtualKey = (ushort)(scan & 0xFF);
                    int state = (scan >> 8) & 0xFF;
                    if ((state & 1) != 0)
                    {
                        control |= 0x0010;
                    }

                    if ((state & 2) != 0)
                    {
                        control |= 0x0008;
                    }

                    if ((state & 4) != 0)
                    {
                        control |= 0x0002;
                    }
                }
            }

            return new INPUT_RECORD
            {
                EventType = 1,
                KeyEvent = new KEY_EVENT_RECORD
                {
                    KeyDown = down ? 1 : 0,
                    RepeatCount = 1,
                    VirtualKeyCode = virtualKey,
                    UnicodeChar = character,
                    ControlKeyState = control
                }
            };
        }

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
        private static extern bool AttachConsole(uint processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int handle);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool WriteConsoleInput(IntPtr consoleInput, INPUT_RECORD[] buffer, uint length, out uint written);

        [DllImport("user32.dll")]
        private static extern short VkKeyScan(char character);

        [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
        private static extern bool FreeConsole();

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCtrlHandler(ConsoleCtrlHandler handler, bool add);

        [DllImport("kernel32.dll")]
        private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);

        private delegate bool ConsoleCtrlHandler(uint ctrlType);

        public static void WriteSecret(string path, string value)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, value + Environment.NewLine, new UTF8Encoding(false));
        }

        public static string ReadSecret(string path)
        {
            if (!File.Exists(path))
            {
                return string.Empty;
            }

            string line = File.ReadAllText(path).Trim();
            if (line.StartsWith("#", StringComparison.Ordinal))
            {
                return string.Empty;
            }

            return line;
        }
    }
}
