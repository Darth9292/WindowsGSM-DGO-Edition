using System;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace WindowsGSM.Functions
{
    /// <summary>
    /// Keeps automatic starts, restarts, and updates from landing on every server at once.
    /// </summary>
    public static class ServerStagger
    {
        public const string RegistryValue = "StaggerMinutes";

        private static readonly object Gate = new object();
        private static DateTime _nextUtc = DateTime.MinValue;

        public static int Minutes()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\WindowsGSM"))
                {
                    object raw = key == null ? null : key.GetValue(RegistryValue);
                    int minutes;
                    if (raw != null && int.TryParse(raw.ToString(), out minutes))
                    {
                        if (minutes < 0)
                        {
                            return 0;
                        }

                        return minutes > 60 ? 60 : minutes;
                    }
                }
            }
            catch (Exception)
            {
                return 0;
            }

            return 0;
        }

        public static void Save(int minutes)
        {
            if (minutes < 0)
            {
                minutes = 0;
            }

            if (minutes > 60)
            {
                minutes = 60;
            }

            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\WindowsGSM"))
            {
                if (key != null)
                {
                    key.SetValue(RegistryValue, minutes.ToString());
                }
            }
        }

        public static async Task Wait(Action<string> log, string what)
        {
            int minutes = Minutes();
            if (minutes < 1)
            {
                return;
            }

            TimeSpan delay;
            lock (Gate)
            {
                DateTime now = DateTime.UtcNow;
                delay = now < _nextUtc ? _nextUtc - now : TimeSpan.Zero;
                DateTime slot = now < _nextUtc ? _nextUtc : now;
                _nextUtc = slot.AddMinutes(minutes);
            }

            if (delay <= TimeSpan.Zero)
            {
                return;
            }

            int seconds = (int)Math.Ceiling(delay.TotalSeconds);
            if (log != null)
            {
                log("Waiting " + seconds + " seconds so " + what + " does not overlap another server.");
            }

            await Task.Delay(delay);
        }
    }
}
