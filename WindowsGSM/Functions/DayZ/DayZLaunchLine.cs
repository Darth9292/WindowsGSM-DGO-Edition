using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.DayZ
{
    public sealed class DayZLaunchState
    {
        public string Config = "serverDZ.cfg";
        public bool ConfigWasPresent;
        public string Profiles;
        public string LimitFps;
        public string CpuCount;
        public string BePath;
        public string Storage;
        public bool DoLogs;
        public bool AdminLog;
        public bool NetLog;
        public bool FreezeCheck;
        public bool FilePatching;
        public bool NoFilePatching;
    }

    public static class DayZLaunchLine
    {
        public static DayZLaunchState Read(string serverParam)
        {
            string param = serverParam ?? string.Empty;
            return new DayZLaunchState
            {
                Config = Value(param, "config") ?? "serverDZ.cfg",
                ConfigWasPresent = Value(param, "config") != null,
                Profiles = Value(param, "profiles") ?? string.Empty,
                LimitFps = Value(param, "limitFPS") ?? string.Empty,
                CpuCount = Value(param, "cpuCount") ?? string.Empty,
                BePath = Value(param, "BEpath") ?? string.Empty,
                Storage = Value(param, "storage") ?? string.Empty,
                DoLogs = HasFlag(param, "doLogs"),
                AdminLog = HasFlag(param, "adminLog"),
                NetLog = HasFlag(param, "netLog"),
                FreezeCheck = HasFlag(param, "freezeCheck"),
                FilePatching = HasFlag(param, "filePatching"),
                NoFilePatching = HasFlag(param, "noFilePatching")
            };
        }

        public static string Write(string serverParam, DayZLaunchState state)
        {
            string param = serverParam ?? string.Empty;
            param = Regex.Replace(param, @"(?i)(?:^|\s)-(doLogs|adminLog|netLog|freezeCheck|filePatching|noFilePatching)(?=\s|$)", " ");
            param = Regex.Replace(param, @"(?i)(?:^|\s)-(config|profiles|limitFPS|cpuCount|BEpath|storage|port)=(?:""[^""]*""|\S+)", " ");
            param = Regex.Replace(param, @"\s+", " ").Trim();

            var built = new StringBuilder(param);
            AppendValue(built, "config", state.Config);
            AppendValue(built, "profiles", state.Profiles);
            AppendValue(built, "limitFPS", state.LimitFps);
            AppendValue(built, "cpuCount", state.CpuCount);
            AppendValue(built, "BEpath", state.BePath);
            AppendValue(built, "storage", state.Storage);
            AppendFlag(built, "doLogs", state.DoLogs);
            AppendFlag(built, "adminLog", state.AdminLog);
            AppendFlag(built, "netLog", state.NetLog);
            AppendFlag(built, "freezeCheck", state.FreezeCheck);
            AppendFlag(built, "filePatching", state.FilePatching);
            AppendFlag(built, "noFilePatching", state.NoFilePatching);
            return built.ToString().Trim();
        }

        public static string Value(string param, string name)
        {
            List<ArgSpan> args = FindArgs(param ?? string.Empty, name);
            if (args.Count == 0)
            {
                return null;
            }

            return args[0].Value;
        }

        public static bool HasFlag(string param, string name)
        {
            return Regex.IsMatch(param ?? string.Empty, "(?i)(?:^|\\s)-" + Regex.Escape(name) + "(?=\\s|$)");
        }

        private static void AppendValue(StringBuilder built, string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (built.Length > 0)
            {
                built.Append(' ');
            }

            built.Append('-').Append(name).Append('=');
            if (value.IndexOf(' ') >= 0)
            {
                built.Append('"').Append(value).Append('"');
            }
            else
            {
                built.Append(value);
            }
        }

        public static string SetValue(string serverParam, string name, string value)
        {
            string param = Without(serverParam, name);
            if (string.IsNullOrWhiteSpace(value))
            {
                return param;
            }

            return AppendToken(param, "-" + name + "=" + Quote(value.Trim()));
        }

        public static string SetList(string serverParam, string name, IList<string> values)
        {
            string param = Without(serverParam, name);
            var clean = new List<string>();
            if (values != null)
            {
                foreach (string value in values)
                {
                    AddList(clean, value);
                }
            }

            if (clean.Count == 0)
            {
                return param;
            }

            return AppendToken(param, "-" + name + "=" + Quote(string.Join(";", clean)));
        }

        public static string Without(string serverParam, params string[] names)
        {
            string param = serverParam ?? string.Empty;
            foreach (string name in names)
            {
                param = RemoveArgs(param, name);
            }

            return Regex.Replace(param, "\\s+", " ").Trim();
        }

        public static List<string> List(string serverParam, string name)
        {
            var items = new List<string>();
            foreach (ArgSpan arg in FindArgs(serverParam ?? string.Empty, name))
            {
                AddList(items, arg.Value);
            }

            return items;
        }

        private struct ArgSpan
        {
            public int Start;
            public int End;
            public string Value;
        }

        private static List<ArgSpan> FindArgs(string param, string name)
        {
            var found = new List<ArgSpan>();
            if (string.IsNullOrEmpty(param) || string.IsNullOrEmpty(name))
            {
                return found;
            }

            string needle = "-" + name;
            int from = 0;
            while (from < param.Length)
            {
                int dash = param.IndexOf(needle, from, StringComparison.OrdinalIgnoreCase);
                if (dash < 0)
                {
                    break;
                }

                int afterName = dash + needle.Length;
                if (afterName < param.Length)
                {
                    char next = param[afterName];
                    if (next != '=' && !char.IsWhiteSpace(next))
                    {
                        from = dash + 1;
                        continue;
                    }
                }

                if (!ArgStarts(param, dash))
                {
                    from = dash + 1;
                    continue;
                }

                int start = dash;
                if (dash > 0 && (param[dash - 1] == '"' || param[dash - 1] == '\''))
                {
                    start = dash - 1;
                }

                int cursor = afterName;
                while (cursor < param.Length && char.IsWhiteSpace(param[cursor]))
                {
                    cursor++;
                }

                if (cursor >= param.Length || param[cursor] != '=')
                {
                    from = dash + 1;
                    continue;
                }

                cursor++;
                while (cursor < param.Length && char.IsWhiteSpace(param[cursor]))
                {
                    cursor++;
                }

                int end;
                string value = ReadArgValue(param, start, cursor, out end);
                found.Add(new ArgSpan { Start = start, End = end, Value = value });
                from = end > dash ? end : dash + needle.Length;
            }

            return found;
        }

        private static bool ArgStarts(string param, int dash)
        {
            int at = dash;
            if (at > 0 && (param[at - 1] == '"' || param[at - 1] == '\''))
            {
                at--;
            }

            return at == 0 || char.IsWhiteSpace(param[at - 1]);
        }

        private static string ReadArgValue(string param, int start, int valueAt, out int end)
        {
            if (valueAt >= param.Length)
            {
                end = param.Length;
                return string.Empty;
            }

            bool wrapped = start < valueAt && (param[start] == '"' || param[start] == '\'');
            if (!wrapped && (param[valueAt] == '"' || param[valueAt] == '\''))
            {
                char quote = param[valueAt];
                int close = param.IndexOf(quote, valueAt + 1);
                if (close < 0)
                {
                    end = param.Length;
                    return param.Substring(valueAt + 1).Trim();
                }

                end = close + 1;
                return param.Substring(valueAt + 1, close - valueAt - 1);
            }

            if (wrapped)
            {
                char quote = param[start];
                int close = param.IndexOf(quote, valueAt);
                if (close < 0)
                {
                    end = param.Length;
                    return param.Substring(valueAt).Trim();
                }

                end = close + 1;
                return param.Substring(valueAt, close - valueAt);
            }

            int stop = valueAt;
            while (stop < param.Length && !char.IsWhiteSpace(param[stop]))
            {
                stop++;
            }

            end = stop;
            return param.Substring(valueAt, stop - valueAt);
        }

        private static string RemoveArgs(string param, string name)
        {
            List<ArgSpan> cuts = FindArgs(param, name);
            cuts.Sort((left, right) => right.Start.CompareTo(left.Start));
            foreach (ArgSpan cut in cuts)
            {
                if (cut.End <= cut.Start || cut.Start < 0 || cut.End > param.Length)
                {
                    continue;
                }

                param = param.Remove(cut.Start, cut.End - cut.Start).Insert(cut.Start, " ");
            }

            param = Regex.Replace(
                param,
                "(?i)(?:^|\\s)\"?-" + Regex.Escape(name) + "(?=\\s|\"|$)",
                " ");
            return param;
        }

        public static void AddList(List<string> items, string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (string part in raw.Split(';'))
            {
                string item = part.Trim().Trim('"');
                if (item.Length == 0)
                {
                    continue;
                }

                bool exists = false;
                foreach (string have in items)
                {
                    if (string.Equals(have, item, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }

                if (!exists)
                {
                    items.Add(item);
                }
            }
        }

        private static string AppendToken(string param, string token)
        {
            if (string.IsNullOrEmpty(param))
            {
                return token;
            }

            return param + " " + token;
        }

        private static string Quote(string value)
        {
            if (value.IndexOf(' ') >= 0 || value.IndexOf('\t') >= 0)
            {
                return "\"" + value + "\"";
            }

            return value;
        }

        private static void AppendFlag(StringBuilder built, string name, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            if (built.Length > 0)
            {
                built.Append(' ');
            }

            built.Append('-').Append(name);
        }
    }
}
