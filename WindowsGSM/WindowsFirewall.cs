using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NetFwTypeLib;

namespace WindowsGSM
{
    class WindowsFirewall
    {
        private const int AllProfiles = (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_ALL;
        private const string InternetAddresses = "0.0.0.0-9.255.255.255,11.0.0.0-100.63.255.255,100.128.0.0-126.255.255.255,128.0.0.0-169.253.255.255,169.255.0.0-172.15.255.255,172.32.0.0-192.167.255.255,192.169.0.0-255.255.255.255";
        private const string InternetAddressesV6 = "2000::-3fff:ffff:ffff:ffff:ffff:ffff:ffff:ffff";

        private readonly string Name;
        private readonly string Path;

        public WindowsFirewall(string name, string path)
        {
            Name = name;
            Path = path;
        }

        public async Task<bool> IsRuleExist()
        {
            return await Task.Run(() => HasAllProfiles());
        }

        public async Task<bool> AddRule()
        {
            return await Task.Run(() => AllowAllProfiles());
        }

        public void RemoveRule()
        {
            try
            {
                RemoveApplications(false);
            }
            catch
            {
                // ignore
            }
        }

        // Remove every rule whose program lives under this folder.
        public async void RemoveRuleEx()
        {
            await Task.Run(() =>
            {
                try
                {
                    RemoveApplications(true);
                }
                catch
                {
                    // ignore
                }
            });
        }

        private bool HasAllProfiles()
        {
            try
            {
                foreach (INetFwRule rule in RulesForPath(false))
                {
                    if (rule.Enabled && CoversAllProfiles(rule.Profiles))
                    {
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private bool AllowAllProfiles()
        {
            try
            {
                List<INetFwRule> rules = RulesForPath(false);
                int updated = 0;
                foreach (INetFwRule rule in rules)
                {
                    try
                    {
                        rule.Enabled = true;
                        rule.Action = NET_FW_ACTION_.NET_FW_ACTION_ALLOW;
                        rule.Profiles = AllProfiles;
                        updated++;
                    }
                    catch
                    {
                        // A rule owned by policy stays as it is.
                    }
                }

                if (updated > 0)
                {
                    return true;
                }

                INetFwRule created = (INetFwRule)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                created.Name = RuleName();
                created.Description = "Allows this WindowsGSM server program on every firewall profile.";
                created.ApplicationName = Path;
                created.Action = NET_FW_ACTION_.NET_FW_ACTION_ALLOW;
                created.Direction = NET_FW_RULE_DIRECTION_.NET_FW_RULE_DIR_IN;
                created.Enabled = true;
                created.Profiles = AllProfiles;
                created.Protocol = (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_ANY;
                created.InterfaceTypes = "All";
                INetFwPolicy2 policy = Policy();
                try
                {
                    policy.Rules.Add(created);
                }
                catch
                {
                    created.Name = RuleName() + " " + Guid.NewGuid().ToString("N").Substring(0, 8);
                    policy.Rules.Add(created);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private void RemoveApplications(bool folder)
        {
            INetFwPolicy2 policy = Policy();
            var names = new List<string>();
            foreach (INetFwRule rule in RulesForPath(folder))
            {
                if (!string.IsNullOrWhiteSpace(rule.Name))
                {
                    names.Add(rule.Name);
                }
            }

            foreach (string name in names)
            {
                try
                {
                    policy.Rules.Remove(name);
                }
                catch
                {
                    // ignore
                }
            }
        }

        private List<INetFwRule> RulesForPath(bool folder)
        {
            var found = new List<INetFwRule>();
            if (string.IsNullOrWhiteSpace(Path))
            {
                return found;
            }

            string wanted = Path.Trim().TrimEnd('\\');
            foreach (INetFwRule rule in Policy().Rules)
            {
                string application = rule.ApplicationName;
                if (string.IsNullOrWhiteSpace(application))
                {
                    continue;
                }

                string candidate = application.Trim();
                if (folder)
                {
                    if (candidate.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        found.Add(rule);
                    }
                }
                else if (string.Equals(candidate, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    found.Add(rule);
                }
            }

            return found;
        }

        private static bool CoversAllProfiles(int profiles)
        {
            return profiles == AllProfiles || (profiles & 7) == 7;
        }

        private string RuleName()
        {
            string label = string.IsNullOrWhiteSpace(Name) ? System.IO.Path.GetFileName(Path) : Name;
            string name = "WindowsGSM DGO " + label + " " + Path;
            if (name.Length > 230)
            {
                name = name.Substring(0, 230);
            }

            return name;
        }

        public static bool SetLanRules(string serverId, List<int> ports)
        {
            RemoveLanRules(serverId);
            if (string.IsNullOrWhiteSpace(serverId) || ports == null || ports.Count == 0)
            {
                return true;
            }

            var text = new List<string>();
            foreach (int port in ports)
            {
                if (port > 0 && port <= 65535)
                {
                    text.Add(port.ToString());
                }
            }

            if (text.Count == 0)
            {
                return true;
            }

            string portsText = string.Join(",", text.ToArray());
            bool udp = AddLanRule(serverId, " UDP", (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_UDP, portsText, InternetAddresses);
            bool tcp = AddLanRule(serverId, " TCP", (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_TCP, portsText, InternetAddresses);
            AddLanRule(serverId, " UDP6", (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_UDP, portsText, InternetAddressesV6);
            AddLanRule(serverId, " TCP6", (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_TCP, portsText, InternetAddressesV6);
            return udp && tcp;
        }

        public static void RemoveLanRules(string serverId)
        {
            if (string.IsNullOrWhiteSpace(serverId))
            {
                return;
            }

            string prefix = LanRuleName(serverId);
            try
            {
                INetFwPolicy2 policy = Policy();
                var names = new List<string>();
                foreach (INetFwRule rule in policy.Rules)
                {
                    if (string.IsNullOrWhiteSpace(rule.Name))
                    {
                        continue;
                    }

                    if (rule.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        names.Add(rule.Name);
                    }
                }

                foreach (string found in names)
                {
                    try
                    {
                        policy.Rules.Remove(found);
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        }

        private static bool AddLanRule(string serverId, string suffix, int protocol, string portsText, string remoteAddresses)
        {
            try
            {
                INetFwRule created = (INetFwRule)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
                created.Name = LanRuleName(serverId) + suffix;
                created.Description = "Keeps this WindowsGSM test server on the local network.";
                created.Action = NET_FW_ACTION_.NET_FW_ACTION_BLOCK;
                created.Direction = NET_FW_RULE_DIRECTION_.NET_FW_RULE_DIR_IN;
                created.Enabled = true;
                created.Profiles = AllProfiles;
                created.Protocol = protocol;
                created.LocalPorts = portsText;
                created.RemoteAddresses = remoteAddresses;
                created.InterfaceTypes = "All";
                Policy().Rules.Add(created);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string LanRuleName(string serverId)
        {
            return "WindowsGSM DGO LAN " + serverId.Trim();
        }

        private static INetFwPolicy2 Policy()
        {
            return (INetFwPolicy2)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
        }
    }
}
