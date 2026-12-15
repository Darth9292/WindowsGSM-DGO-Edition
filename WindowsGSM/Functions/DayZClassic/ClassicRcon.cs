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
    /// </summary>
    internal static class ClassicRcon
    {
        public static bool TryRead(string serverId, string game, out int port, out string password)
        {
            port = 0;
            password = string.Empty;
            string path = ClassicServer.BattlEyePath(serverId, game);
            if (!File.Exists(path))
            {
                return false;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            password = Read(lines, "RConPassword");
            port = Parse(Read(lines, "RConPort"));
            return port > 0 && !string.IsNullOrWhiteSpace(password);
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

            var rcon = new BattlEyeRCon();
            using (var cancel = new CancellationTokenSource())
            {
                Exception error = null;
                Task loop = Task.Run(() =>
                {
                    try
                    {
                        rcon.Run("127.0.0.1", port, password, cancel.Token, null, 8);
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

                if (!rcon.LoggedIn)
                {
                    cancel.Cancel();
                    await Finish(loop);
                    rcon.Dispose();
                    results.Add(RconCommandResult.NotSent(error == null ? "BattlEye RCon did not answer on port " + port.ToString(CultureInfo.InvariantCulture) + "." : error.Message));
                    return results;
                }

                foreach (string command in commands)
                {
                    string cleaned = DayZRcon.Clean(command);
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

                    BattlEyeRCon.Reply reply = await rcon.Submit(cleaned, 8000);
                    results.Add(new RconCommandResult
                    {
                        Sent = reply != null && reply.Sent,
                        Text = reply == null || string.IsNullOrWhiteSpace(reply.Text) ? "No reply." : reply.Text
                    });
                }

                cancel.Cancel();
                await Finish(loop);
                rcon.Dispose();
            }

            return results;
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
