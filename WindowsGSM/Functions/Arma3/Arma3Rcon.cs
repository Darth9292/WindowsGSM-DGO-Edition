using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WindowsGSM.Functions.DayZ;

namespace WindowsGSM.Functions.Arma3
{
    public static class Arma3Rcon
    {
        public static int PortFor(int gamePort)
        {
            if (gamePort < 1)
            {
                return 2307;
            }

            int port = gamePort + 5;
            return port > 65535 ? 2307 : port;
        }

        public static string ConfigPath(string serverId)
        {
            return Path.Combine(ServerPath.GetServersServerFiles(serverId), "BattlEye", "BEServer_x64.cfg");
        }

        public static string Prepare(string serverId, int gamePort)
        {
            string path = ConfigPath(serverId);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var lines = File.Exists(path) ? new List<string>(File.ReadAllLines(path)) : new List<string>();
            string password = Read(lines, "RConPassword");
            if (string.IsNullOrWhiteSpace(password))
            {
                password = Password();
                Upsert(lines, "RConPassword", password);
            }

            int port = Parse(Read(lines, "RConPort"));
            int preferred = PortFor(gamePort);
            if (port < 1 || port > 65535 || OverlapsGame(port, gamePort))
            {
                port = preferred;
                Upsert(lines, "RConPort", port.ToString(CultureInfo.InvariantCulture));
            }

            if (Read(lines, "RestrictRCon") == null)
            {
                Upsert(lines, "RestrictRCon", "1");
            }

            File.WriteAllLines(path, lines);
            return "BattlEye RCon is on 127.0.0.1:" + port + ". The password stays in BattlEye\\BEServer_x64.cfg.";
        }

        public static bool TryRead(string serverId, out int port, out string password)
        {
            port = 0;
            password = string.Empty;
            string path = ConfigPath(serverId);
            if (!File.Exists(path))
            {
                return false;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            password = Read(lines, "RConPassword");
            port = Parse(Read(lines, "RConPort"));
            return port > 0 && !string.IsNullOrWhiteSpace(password);
        }

        public static async Task<RconCommandResult> CommandAsync(string serverId, string command)
        {
            var replies = await CommandsAsync(serverId, new[] { command });
            return replies.Count == 0 ? RconCommandResult.NotSent("RCon did not answer.") : replies[0];
        }

        public static async Task<List<RconCommandResult>> CommandsAsync(string serverId, IList<string> commands)
        {
            var results = new List<RconCommandResult>();
            if (commands == null || commands.Count == 0)
            {
                return results;
            }

            int port;
            string password;
            if (!TryRead(serverId, out port, out password))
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
                    results.Add(RconCommandResult.NotSent(error == null ? "BattlEye RCon did not answer on port " + port + "." : error.Message));
                    return results;
                }

                foreach (string command in commands)
                {
                    string cleaned = DayZRcon.Clean(command);
                    string rejected = DayZRcon.RejectReason(cleaned);
                    if (rejected != null)
                    {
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

        private static bool OverlapsGame(int port, int gamePort)
        {
            return gamePort > 0 && port >= gamePort && port <= gamePort + 4;
        }

        private static string Read(List<string> lines, string key)
        {
            foreach (string raw in lines)
            {
                string trimmed = raw.Trim();
                if (trimmed.StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    string rest = trimmed.Substring(key.Length).Trim();
                    if (rest.StartsWith("="))
                    {
                        rest = rest.Substring(1).Trim();
                    }

                    return rest;
                }
            }

            return null;
        }

        private static void Upsert(List<string> lines, string key, string value)
        {
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].TrimStart().StartsWith(key, StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = key + " " + value;
                    return;
                }
            }

            lines.Add(key + " " + value);
        }

        private static int Parse(string value)
        {
            int port;
            return int.TryParse((value ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) ? port : 0;
        }

        private static string Password()
        {
            const string alphabet = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            var bytes = new byte[20];
            using (var rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(bytes);
            }

            var chars = new char[bytes.Length];
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i] = alphabet[bytes[i] % alphabet.Length];
            }

            return new string(chars);
        }
    }
}
