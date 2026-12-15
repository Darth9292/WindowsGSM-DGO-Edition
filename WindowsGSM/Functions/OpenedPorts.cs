using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WindowsGSM.Functions
{
    /// <summary>
    /// Ports the user has already opened on the PC or forwarded on the VPS.
    /// A new server takes a free set from this list before it is given a port
    /// that is not on the list.
    /// </summary>
    public static class OpenedPorts
    {
        private const string RegistryPath = @"SOFTWARE\WindowsGSM";
        private const string ValueName = "OpenedPorts";
        private const int MaxRange = 2000;
        private const int QueryWindow = 256;

        public static string Load()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RegistryPath, false))
                {
                    return key?.GetValue(ValueName) as string ?? string.Empty;
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        public static void Save(string text)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RegistryPath))
                {
                    key?.SetValue(ValueName, text ?? string.Empty);
                }
            }
            catch
            {
                // The next start reads an empty list and uses the usual numbering.
            }
        }

        public static HashSet<int> Parse(string text)
        {
            var ports = new HashSet<int>();
            if (string.IsNullOrWhiteSpace(text))
            {
                return ports;
            }

            string normalized = text.Replace('\u2013', '-').Replace('\u2014', '-');
            foreach (Match match in Regex.Matches(normalized, @"(\d{1,5})\s*-\s*(\d{1,5})|(\d{1,5})"))
            {
                if (match.Groups[1].Success)
                {
                    if (!int.TryParse(match.Groups[1].Value, out int start) || !int.TryParse(match.Groups[2].Value, out int end))
                    {
                        continue;
                    }

                    if (end < start)
                    {
                        int swap = start;
                        start = end;
                        end = swap;
                    }

                    if (end - start > MaxRange)
                    {
                        continue;
                    }

                    for (int port = start; port <= end; port++)
                    {
                        Add(ports, port);
                    }
                }
                else
                {
                    if (int.TryParse(match.Groups[3].Value, out int port))
                    {
                        Add(ports, port);
                    }
                }
            }

            return ports;
        }

        /// <summary>
        /// Ports an existing server is treated as holding, so a new server does not reuse them.
        /// </summary>
        public static void Claim(HashSet<int> used, string game, int gamePort, int queryPort, int defaultGame, int defaultQuery, int increment)
        {
            if (used == null || !InRange(gamePort))
            {
                return;
            }

            if (increment < 1)
            {
                increment = 1;
            }

            for (int offset = 0; offset < increment; offset++)
            {
                Add(used, gamePort + offset);
            }

            foreach (int offset in ExtraOffsets(game))
            {
                Add(used, gamePort + offset);
            }

            Add(used, queryPort);
            Add(used, SidePort(game, gamePort, queryPort > 0 ? queryPort : Formula(gamePort, defaultGame, defaultQuery)));
        }

        public static PortChoice Choose(string game, int defaultGame, int defaultQuery, int increment, HashSet<int> used, Func<int> fallbackGamePort)
        {
            if (increment < 1)
            {
                increment = 1;
            }

            if (used == null)
            {
                used = new HashSet<int>();
            }

            var opened = Parse(Load());
            if (opened.Count == 0)
            {
                return FromFallback(defaultGame, defaultQuery, fallbackGamePort, null, used);
            }

            if (TryFit(game, defaultGame, defaultQuery, increment, opened, used, false, out PortChoice listed))
            {
                return listed;
            }

            if (TryFit(game, defaultGame, defaultQuery, increment, opened, used, true, out PortChoice partial))
            {
                return partial;
            }

            return FromFallback(defaultGame, defaultQuery, fallbackGamePort, "The opened list did not have a free set for this game.", used);
        }

        private static bool TryFit(string game, int defaultGame, int defaultQuery, int increment, HashSet<int> opened, HashSet<int> used, bool allowNewSide, out PortChoice choice)
        {
            choice = null;
            foreach (int gamePort in Candidates(defaultGame, opened))
            {
                var block = new HashSet<int>();
                if (!TakeBlock(gamePort, increment, ExtraOffsets(game), opened, used, block))
                {
                    continue;
                }

                int queryOffset = defaultQuery - defaultGame;
                int formula = Formula(gamePort, defaultGame, defaultQuery);
                int query;
                bool queryOnList;
                if (queryOffset >= 0 && block.Contains(gamePort + queryOffset))
                {
                    query = gamePort + queryOffset;
                    queryOnList = true;
                }
                else if (!TryPickQuery(formula, defaultQuery, opened, used, block, game, allowNewSide, out query, out queryOnList))
                {
                    continue;
                }

                int side = SidePort(game, gamePort, query);
                if (side != 0 && (side < 0 || side == query || block.Contains(side) || used.Contains(side)))
                {
                    continue;
                }

                bool sideOnList = side == 0 || opened.Contains(side);
                if (!sideOnList && !allowNewSide)
                {
                    continue;
                }

                var ports = new List<int>(block);
                if (queryOnList && !block.Contains(query))
                {
                    ports.Add(query);
                }

                if (side > 0 && sideOnList)
                {
                    ports.Add(side);
                }

                ports.Sort();
                choice = new PortChoice
                {
                    GamePort = gamePort,
                    QueryPort = query,
                    Note = Describe(ports, query, queryOnList, side, sideOnList)
                };
                return true;
            }

            return false;
        }

        private static bool TakeBlock(int gamePort, int increment, int[] extras, HashSet<int> opened, HashSet<int> used, HashSet<int> block)
        {
            for (int offset = 0; offset < increment; offset++)
            {
                if (!Take(gamePort + offset, opened, used, block))
                {
                    return false;
                }
            }

            foreach (int offset in extras)
            {
                if (offset < increment)
                {
                    continue;
                }

                if (!Take(gamePort + offset, opened, used, block))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool Take(int port, HashSet<int> opened, HashSet<int> used, HashSet<int> block)
        {
            if (!InRange(port) || !opened.Contains(port) || used.Contains(port) || block.Contains(port))
            {
                return false;
            }

            block.Add(port);
            return true;
        }

        private static bool TryPickQuery(int formula, int defaultQuery, HashSet<int> opened, HashSet<int> used, HashSet<int> block, string game, bool allowNew, out int query, out bool onList)
        {
            query = 0;
            onList = false;
            if (IsFreeListed(formula, opened, used, block) && QueryFits(game, formula, opened, used, block))
            {
                query = formula;
                onList = true;
                return true;
            }

            if (defaultQuery != formula && IsFreeListed(defaultQuery, opened, used, block) && QueryFits(game, defaultQuery, opened, used, block))
            {
                query = defaultQuery;
                onList = true;
                return true;
            }

            int bestDistance = int.MaxValue;
            int best = 0;
            foreach (int port in opened)
            {
                if (port == formula || port == defaultQuery || !IsFreeListed(port, opened, used, block) || !QueryFits(game, port, opened, used, block))
                {
                    continue;
                }

                int distance = Math.Abs(port - defaultQuery);
                if (distance > QueryWindow)
                {
                    continue;
                }

                if (distance < bestDistance || (distance == bestDistance && (best == 0 || port < best)))
                {
                    bestDistance = distance;
                    best = port;
                }
            }

            if (best > 0)
            {
                query = best;
                onList = true;
                return true;
            }

            if (!allowNew || !InRange(formula) || used.Contains(formula) || block.Contains(formula))
            {
                return false;
            }

            query = formula;
            onList = false;
            return true;
        }

        private static bool IsFreeListed(int port, HashSet<int> opened, HashSet<int> used, HashSet<int> block)
        {
            return InRange(port) && opened.Contains(port) && !used.Contains(port) && !block.Contains(port);
        }

        private static bool QueryFits(string game, int query, HashSet<int> opened, HashSet<int> used, HashSet<int> block)
        {
            if (game != GameServer.BELLWRIGHT.FullName)
            {
                return true;
            }

            int ping = query + 100;
            return InRange(ping) && opened.Contains(ping) && !used.Contains(ping) && !block.Contains(ping);
        }

        private static IEnumerable<int> Candidates(int defaultGame, HashSet<int> opened)
        {
            if (opened.Contains(defaultGame))
            {
                yield return defaultGame;
            }

            var rest = new List<int>();
            foreach (int port in opened)
            {
                if (port != defaultGame)
                {
                    rest.Add(port);
                }
            }

            rest.Sort();
            foreach (int port in rest)
            {
                yield return port;
            }
        }

        private static int[] ExtraOffsets(string game)
        {
            if (game == GameServer.DAYZ.FullName)
            {
                // The step of 2 already covers the game port and the client port.
                // RCon is four past the game port. The next game port is two ahead, so it stays free.
                return new[] { 4 };
            }

            return new int[0];
        }

        private static int SidePort(string game, int gamePort, int queryPort)
        {
            if (game == GameServer.SONSOFTHEFOREST.FullName)
            {
                int blob = 9700 + (gamePort - 8766);
                return InRange(blob) ? blob : -1;
            }

            if (game == GameServer.BELLWRIGHT.FullName)
            {
                int ping = queryPort + 100;
                return InRange(ping) ? ping : -1;
            }

            if (game == GameServer.ARMAREFORGER.FullName)
            {
                int rcon = 19999 + (gamePort - 2001);
                return InRange(rcon) ? rcon : -1;
            }

            return 0;
        }

        private static PortChoice FromFallback(int defaultGame, int defaultQuery, Func<int> fallbackGamePort, string note, HashSet<int> used)
        {
            int gamePort = fallbackGamePort != null ? fallbackGamePort() : defaultGame;
            int queryPort = Formula(gamePort, defaultGame, defaultQuery);
            int usualQuery = queryPort;
            if (used != null)
            {
                int guard = 0;
                while (used.Contains(queryPort) && queryPort < 65535 && guard < 200)
                {
                    queryPort++;
                    guard++;
                }
            }

            if (queryPort != usualQuery)
            {
                string moved = "Query " + usualQuery.ToString(CultureInfo.InvariantCulture) + " was already in use, so this server uses " + queryPort.ToString(CultureInfo.InvariantCulture) + ".";
                note = string.IsNullOrEmpty(note) ? moved : note + " " + moved;
            }
            else if (!string.IsNullOrEmpty(note))
            {
                note = note + " The server is on port " + gamePort.ToString(CultureInfo.InvariantCulture) + ", query " + queryPort.ToString(CultureInfo.InvariantCulture) + ".";
            }

            return new PortChoice
            {
                GamePort = gamePort,
                QueryPort = queryPort,
                Note = note
            };
        }

        private static int Formula(int gamePort, int defaultGame, int defaultQuery)
        {
            return gamePort - defaultGame + defaultQuery;
        }

        private static string Describe(List<int> ports, int query, bool queryOnList, int side, bool sideOnList)
        {
            if (queryOnList && sideOnList)
            {
                return "Opened ports: " + string.Join(", ", ports) + ".";
            }

            var missing = new List<string>();
            if (!queryOnList)
            {
                missing.Add("query " + query);
            }

            if (side > 0 && !sideOnList)
            {
                missing.Add(side.ToString());
            }

            return "Opened ports: " + string.Join(", ", ports) + ". Not on the list: " + string.Join(", ", missing) + ".";
        }

        private static void Add(HashSet<int> ports, int port)
        {
            if (InRange(port))
            {
                ports.Add(port);
            }
        }

        private static bool InRange(int port)
        {
            return port >= 1 && port <= 65535;
        }
    }

    public class PortChoice
    {
        public int GamePort { get; set; }
        public int QueryPort { get; set; }
        public string Note { get; set; }
    }
}
