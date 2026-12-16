using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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

            if (mirrorLog)
            {
                WatchWindows(serverId, process);
            }

            return process;
        }

        /// <summary>
        /// A missing-file box or a crash box keeps arma2oaserver.exe alive and writes nothing to the report.
        /// The window title is the only place that text appears.
        /// </summary>
        private static void WatchWindows(string serverId, Process process)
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

                    MirrorConsole(serverId, note);
                }
            });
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
                bool arma = title.IndexOf("arma", StringComparison.OrdinalIgnoreCase) >= 0;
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

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(uint processId);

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
