using System;
using System.Diagnostics;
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

            if (captureOutput)
            {
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.RedirectStandardError = true;
                process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
                process.StartInfo.StandardErrorEncoding = Encoding.UTF8;
                var console = new ServerConsole(serverId);
                process.OutputDataReceived += console.AddOutput;
                process.ErrorDataReceived += console.AddOutput;
            }

            process.Start();
            if (captureOutput)
            {
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }

            return process;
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
