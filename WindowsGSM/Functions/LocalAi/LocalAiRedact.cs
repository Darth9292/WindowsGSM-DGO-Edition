using System;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions.LocalAi
{
    public static class LocalAiRedact
    {
        private static readonly Regex Secret = new Regex(
            "(?i)(\"(?:password|passwordAdmin|adminPassword|rconPassword|token|steamLogin|gslt|secret|discordwebhook)\"\\s*:\\s*\")([^\"]*)(\")|(passwordAdmin|password|RConPassword|steamLogin|servergslt|serverPassword|discordwebhook)\\s*=\\s*([^;\\r\\n]+)|(-(?:AdminPassword|Password|ServerPassword|ModioToken)=)(\\S+)|(RConPassword\\s+)(\\S+)",
            RegexOptions.Compiled);

        public static string Apply(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return text;
            }

            return Secret.Replace(text, Replace);
        }

        private static string Replace(Match match)
        {
            if (match.Groups[1].Success)
            {
                return match.Groups[1].Value + "[redacted]" + match.Groups[3].Value;
            }

            if (match.Groups[4].Success)
            {
                return match.Groups[4].Value + "= [redacted]";
            }

            if (match.Groups[6].Success)
            {
                return match.Groups[6].Value + "[redacted]";
            }

            if (match.Groups[8].Success)
            {
                return match.Groups[8].Value + "[redacted]";
            }

            return "[redacted]";
        }
    }
}
