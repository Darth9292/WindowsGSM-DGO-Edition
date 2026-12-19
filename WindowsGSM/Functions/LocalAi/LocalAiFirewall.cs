using System;
using System.Collections.Generic;
using NetFwTypeLib;

namespace WindowsGSM.Functions.LocalAi
{
    /// <summary>
    /// Opens the remote AI port to private and tunnel addresses, and keeps it
    /// off the public internet. The token is still required.
    /// </summary>
    static class LocalAiFirewall
    {
        private const int AllProfiles = (int)NET_FW_PROFILE_TYPE2_.NET_FW_PROFILE2_ALL;
        private const string BlockName = "WindowsGSM DGO Remote AI";
        private const string AllowName = "WindowsGSM DGO Remote AI Allow";
        private const string InternetAddresses = "0.0.0.0-9.255.255.255,11.0.0.0-100.63.255.255,100.128.0.0-126.255.255.255,128.0.0.0-169.253.255.255,169.255.0.0-172.15.255.255,172.32.0.0-192.167.255.255,192.169.0.0-255.255.255.255";
        private const string PrivateAddresses = "127.0.0.0-127.255.255.255,10.0.0.0-10.255.255.255,100.64.0.0-100.127.255.255,172.16.0.0-172.31.255.255,192.168.0.0-192.168.255.255";

        public static bool Sync(bool remoteEnabled, int port)
        {
            Clear();
            if (!remoteEnabled || port < 1 || port > 65535)
            {
                return true;
            }

            try
            {
                AddRule(BlockName, "Blocks the WindowsGSM remote AI port from the public internet.", NET_FW_ACTION_.NET_FW_ACTION_BLOCK, port, InternetAddresses);
                AddRule(AllowName, "Allows the WindowsGSM remote AI port from private and tunnel addresses.", NET_FW_ACTION_.NET_FW_ACTION_ALLOW, port, PrivateAddresses);
                return true;
            }
            catch (Exception)
            {
                Clear();
                return false;
            }
        }

        public static void Clear()
        {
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

                    if (rule.Name.Equals(BlockName, StringComparison.OrdinalIgnoreCase) || rule.Name.Equals(AllowName, StringComparison.OrdinalIgnoreCase))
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
                    catch (Exception)
                    {
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static void AddRule(string name, string description, NET_FW_ACTION_ action, int port, string remoteAddresses)
        {
            INetFwRule created = (INetFwRule)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
            created.Name = name;
            created.Description = description;
            created.Action = action;
            created.Direction = NET_FW_RULE_DIRECTION_.NET_FW_RULE_DIR_IN;
            created.Enabled = true;
            created.Profiles = AllProfiles;
            created.Protocol = (int)NET_FW_IP_PROTOCOL_.NET_FW_IP_PROTOCOL_TCP;
            created.LocalPorts = port.ToString();
            created.RemoteAddresses = remoteAddresses;
            created.InterfaceTypes = "All";
            Policy().Rules.Add(created);
        }

        private static INetFwPolicy2 Policy()
        {
            return (INetFwPolicy2)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
        }
    }
}
