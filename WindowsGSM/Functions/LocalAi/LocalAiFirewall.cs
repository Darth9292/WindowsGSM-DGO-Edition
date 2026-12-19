using System;
using System.Collections.Generic;
using NetFwTypeLib;

namespace WindowsGSM.Functions.LocalAi
{
    /// <summary>
    /// Removes leftover remote AI firewall rules from earlier builds.
    /// The listener now stays on 127.0.0.1, so those rules are no longer needed.
    /// </summary>
    static class LocalAiFirewall
    {
        private const string BlockName = "WindowsGSM DGO Remote AI";
        private const string AllowName = "WindowsGSM DGO Remote AI Allow";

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

        private static INetFwPolicy2 Policy()
        {
            return (INetFwPolicy2)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
        }
    }
}
