using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM.Functions.DayZClassic
{
    /// <summary>
    /// One-shot BattlEye commands for an Arma 2 DayZ Mod or Epoch server.
    /// The password and port live in the profile BattlEye\BEServer.cfg.
    /// The game socket is bound to -ip, so the server address is dialed first. Loopback is the fallback when no address is set.
    /// </summary>
    internal static class ClassicRcon
    {
        public static bool TryRead(string serverId, string game, out int port, out string password)
        {
            port = 0;
            password = string.Empty;
            string path = NewestConfig(ClassicServer.BattlEyePath(serverId, game));
            if (path == null)
            {
                return false;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            password = Read(lines, "RConPassword");
            port = ServerGamePort(serverId);
            if (port <= 0)
            {
                port = Parse(Read(lines, "RConPort"));
            }

            return port > 0 && !string.IsNullOrWhiteSpace(password);
        }

        private static int ServerGamePort(string serverId)
        {
            try
            {
                var data = new WindowsGSM.Functions.ServerConfig(serverId);
                return Parse(data.ServerPort);
            }
            catch (Exception)
            {
                return 0;
            }
        }

        public static async Task<RconCommandResult> CommandAsync(string serverId, string game, string command)
        {
            var replies = await CommandsAsync(serverId, game, new[] { command });
            return replies.Count == 0 ? RconCommandResult.NotSent("RCon did not answer.") : replies[0];
        }

        public static async Task<List<RconCommandResult>> CommandsAsync(string serverId, string game, IList<string> commands)
        {
            var results = new List<RconCommandResult>();
            if (commands == null || commands.Count == 0)
            {
                return results;
            }

            int port;
            string password;
            if (!TryRead(serverId, game, out port, out password))
            {
                results.Add(RconCommandResult.NotSent("BattlEye RCon is not set up yet. Start the server once."));
                return results;
            }

            var tried = new List<string>();
            BattlEyeRCon rcon = null;
            CancellationTokenSource cancel = null;
            Task loop = null;
            Exception error = null;
            foreach (Attempt attempt in Attempts(serverId))
            {
                tried.Add(attempt.Host);
                error = null;
                rcon = new BattlEyeRCon();
                cancel = new CancellationTokenSource();
                BattlEyeRCon session = rcon;
                CancellationToken token = cancel.Token;
                Attempt dial = attempt;
                loop = Task.Run(() =>
                {
                    try
                    {
                        session.Run(dial.Host, port, password, token, null, 8, dial.BindLocal);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                });

                DateTime deadline = DateTime.UtcNow.AddSeconds(10);
                while (DateTime.UtcNow < deadline && !rcon.LoggedIn && error == null && !loop.IsCompleted)
                {
                    await Task.Delay(200);
                }

                if (rcon.LoggedIn)
                {
                    break;
                }

                cancel.Cancel();
                await Finish(loop);
                rcon.Dispose();
                rcon = null;
                cancel.Dispose();
                cancel = null;
                if (error != null && error.Message != null && error.Message.IndexOf("refused the RCon password", StringComparison.Ordinal) >= 0)
                {
                    break;
                }
            }

            if (rcon == null || !rcon.LoggedIn)
            {
                string where = string.Join(" or ", tried.ToArray());
                string message = error == null || error is TimeoutException
                    ? "BattlEye RCon did not answer on port " + port.ToString(CultureInfo.InvariantCulture) + " at " + where + "."
                    : error.Message;
                results.Add(RconCommandResult.NotSent(message));
                return results;
            }

            using (cancel)
            {
                var heard = new List<string>();
                var heardGate = new object();
                Action<string> onMessage = line =>
                {
                    if (string.IsNullOrWhiteSpace(line))
                    {
                        return;
                    }

                    string text = line.Trim();
                    if (text.IndexOf("logged in", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return;
                    }

                    lock (heardGate)
                    {
                        heard.Add(text);
                    }
                };
                rcon.ServerMessage += onMessage;
                await Task.Delay(400);
                lock (heardGate)
                {
                    heard.Clear();
                }

                try
                {
                    foreach (string command in commands)
                    {
                        string cleaned = DayZRcon.Clean(command);
                        string rewritten;
                        string note;
                        if (!DayZRcon.TryLiveCommand(cleaned, out rewritten, out note))
                        {
                            results.Add(new RconCommandResult { Sent = true, Text = note });
                            continue;
                        }

                        cleaned = rewritten;
                        string rejected = DayZRcon.RejectReason(cleaned);
                        if (rejected != null)
                        {
                            if (rejected.IndexOf("BEServer", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                rejected = "That setting stays in BattlEye\\BEServer.cfg. Change it there, then restart the server.";
                            }

                            results.Add(RconCommandResult.NotSent(rejected));
                            continue;
                        }

                        lock (heardGate)
                        {
                            heard.Clear();
                        }

                        BattlEyeRCon.Reply reply = await rcon.Submit(cleaned, 8000);
                        string extra = null;
                        if (reply != null && reply.Sent && reply.Answered && string.IsNullOrWhiteSpace(reply.Text))
                        {
                            await Task.Delay(750);
                            lock (heardGate)
                            {
                                if (heard.Count > 0)
                                {
                                    extra = string.Join(Environment.NewLine, heard.ToArray());
                                }
                            }
                        }

                        results.Add(new RconCommandResult
                        {
                            Sent = reply != null && reply.Sent,
                            Text = ReplyText(cleaned, reply, extra)
                        });
                    }
                }
                finally
                {
                    rcon.ServerMessage -= onMessage;
                }

                cancel.Cancel();
                await Finish(loop);
                rcon.Dispose();
            }

            return results;
        }

        /// <summary>
        /// Classic BattlEye accepts kick, ban, lock, say, and #shutdown with a sequence-only reply.
        /// players and bans put their text in that same reply. A later console line can arrive as a server message.
        /// </summary>
        private static string ReplyText(string command, BattlEyeRCon.Reply reply, string extra)
        {
            if (reply == null)
            {
                return "RCon did not answer.";
            }

            if (!reply.Sent)
            {
                return string.IsNullOrWhiteSpace(reply.Text) ? "RCon is not connected." : reply.Text;
            }

            if (!reply.Answered)
            {
                return string.IsNullOrWhiteSpace(reply.Text) ? "BattlEye did not answer." : reply.Text;
            }

            if (!string.IsNullOrWhiteSpace(reply.Text))
            {
                return reply.Text;
            }

            if (!string.IsNullOrWhiteSpace(extra))
            {
                return extra;
            }

            if (DayZRcon.IsShutdown(command))
            {
                return "Shutdown sent.";
            }

            return "Sent. BattlEye returned no text.";
        }

        private static string NewestConfig(string path)
        {
            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return File.Exists(path) ? path : null;
            }

            string chosen = null;
            DateTime chosenTime = DateTime.MinValue;
            foreach (string file in Directory.GetFiles(directory, "BEServer*.cfg"))
            {
                string name = Path.GetFileName(file);
                bool main = name.Equals("BEServer.cfg", StringComparison.OrdinalIgnoreCase);
                bool active = name.IndexOf("_active_", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!main && !active)
                {
                    continue;
                }

                int port;
                string password;
                if (!Readable(file, out port, out password))
                {
                    continue;
                }

                DateTime written = File.GetLastWriteTimeUtc(file);
                if (chosen == null || written >= chosenTime)
                {
                    chosen = file;
                    chosenTime = written;
                }
            }

            return chosen;
        }

        private static bool Readable(string path, out int port, out string password)
        {
            port = 0;
            password = string.Empty;
            if (!File.Exists(path))
            {
                return false;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            password = Read(lines, "RConPassword");
            port = Parse(Read(lines, "RConPort"));
            return port > 0 && !string.IsNullOrWhiteSpace(password);
        }

        private struct Attempt
        {
            public string Host;
            public bool BindLocal;
        }

        private static IEnumerable<Attempt> Attempts(string serverId)
        {
            string ip = null;
            try
            {
                var data = new WindowsGSM.Functions.ServerConfig(serverId);
                WindowsGSM.Functions.LanOnly.ApplyBind(data);
                ip = data.ServerIP == null ? string.Empty : data.ServerIP.Trim().Trim('"');
            }
            catch (Exception)
            {
                ip = null;
            }

            if (ip != null && ip.Length > 0 && ip != "0.0.0.0" && ip != "127.0.0.1" && !ip.Equals("localhost", StringComparison.OrdinalIgnoreCase) && ip != "::1")
            {
                yield return new Attempt { Host = ip, BindLocal = false };
            }

            yield return new Attempt { Host = "127.0.0.1", BindLocal = false };
        }

        private static async Task Finish(Task loop)
        {
            try
            {
                await Task.WhenAny(loop, Task.Delay(2000));
            }
            catch (Exception)
            {
            }
        }

        private static string Read(List<string> lines, string key)
        {
            foreach (string raw in lines)
            {
                string trimmed = raw.Trim();
                if (!trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string rest = trimmed.Substring(key.Length).Trim();
                if (rest.StartsWith("=", StringComparison.Ordinal))
                {
                    rest = rest.Substring(1).Trim();
                }

                return rest;
            }

            return null;
        }

        private static int Parse(string text)
        {
            int port;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
            {
                return port;
            }

            return 0;
        }
    }
}
