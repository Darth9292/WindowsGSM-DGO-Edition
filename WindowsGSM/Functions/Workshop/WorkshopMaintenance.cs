using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsGSM.Functions.Workshop
{
    public static class WorkshopMaintenance
    {
        public static async Task<string> UpdateOutdatedAsync(string serverId, string gameName, Action<string> log)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(gameName, out game))
            {
                return "This game has no Steam Workshop.";
            }

            var store = new WorkshopModStore();
            List<InstalledWorkshopMod> mods = store.Load(serverId, game);
            List<InstalledWorkshopMod> targets = mods
                .Where(mod => mod.Active && !string.IsNullOrWhiteSpace(mod.WorkshopId))
                .ToList();
            if (targets.Count == 0)
            {
                return "No enabled mods have a workshop id.";
            }

            Tuple<List<WorkshopItem>, string> boxed = await Task.Run(() =>
            {
                string detailError;
                List<WorkshopItem> items = new SteamWorkshopClient().GetDetails(targets.Select(mod => mod.WorkshopId).ToList(), out detailError);
                return Tuple.Create(items, detailError);
            });
            List<WorkshopItem> details = boxed.Item1;
            string error = boxed.Item2;
            if (details.Count == 0 && !string.IsNullOrWhiteSpace(error))
            {
                return error;
            }

            var installer = new WorkshopInstaller();
            int updated = 0;
            int current = 0;
            int recorded = 0;
            int failed = 0;
            foreach (InstalledWorkshopMod mod in targets)
            {
                WorkshopItem item = details.FirstOrDefault(detail => detail.Id == mod.WorkshopId);
                if (item == null)
                {
                    failed++;
                    Say(log, "Steam has no details for " + (string.IsNullOrWhiteSpace(mod.Title) ? mod.WorkshopId : mod.Title) + ".");
                    continue;
                }

                if (mod.TimeUpdated <= 0)
                {
                    mod.TimeUpdated = item.TimeUpdated;
                    if (!string.IsNullOrWhiteSpace(item.Title))
                    {
                        mod.Title = item.Title;
                    }

                    recorded++;
                    Say(log, "Recorded the current version of " + mod.Title + " without downloading. The next check can see if it changes.");
                    continue;
                }

                if (item.TimeUpdated <= mod.TimeUpdated)
                {
                    current++;
                    continue;
                }

                Say(log, "Updating " + (string.IsNullOrWhiteSpace(mod.Title) ? mod.WorkshopId : mod.Title) + ".");
                WorkshopInstallResult result = await installer.InstallAsync(
                    game,
                    serverId,
                    mod.WorkshopId,
                    string.IsNullOrWhiteSpace(mod.Title) ? item.Title : mod.Title,
                    mod.FolderName,
                    mod.KeyFiles,
                    KeysUsedByOthers(mods, mod),
                    line => Say(log, line));
                if (result.Cancelled)
                {
                    store.Save(serverId, mods, game.UsesDayZLayout);
                    return "Cancelled. Updated " + updated + " before the stop.";
                }

                if (!result.Ok || result.Mod == null)
                {
                    failed++;
                    Say(log, result.Error ?? "The update failed.");
                    continue;
                }

                mod.FolderName = result.Mod.FolderName;
                mod.KeyFiles = result.Mod.KeyFiles ?? new List<string>();
                mod.Title = result.Mod.Title;
                mod.TimeUpdated = item.TimeUpdated > 0 ? item.TimeUpdated : mod.TimeUpdated;
                mod.FilesPresent = true;
                updated++;
            }

            store.Save(serverId, mods, game.UsesDayZLayout);
            return "Updated " + updated + ", already current " + current + ", recorded " + recorded + " without downloading, failed " + failed + ".";
        }

        public static string CheckOutdated(string serverId, string gameName)
        {
            WorkshopGame game;
            if (!WorkshopCatalog.TryGet(gameName, out game))
            {
                return "This game has no Steam Workshop.";
            }

            var store = new WorkshopModStore();
            List<InstalledWorkshopMod> mods = store.Load(serverId, game);
            List<InstalledWorkshopMod> targets = mods
                .Where(mod => mod.Active && !string.IsNullOrWhiteSpace(mod.WorkshopId))
                .ToList();
            if (targets.Count == 0)
            {
                return "No enabled mods have a workshop id.";
            }

            string error;
            List<WorkshopItem> details = new SteamWorkshopClient().GetDetails(targets.Select(mod => mod.WorkshopId).ToList(), out error);
            if (details.Count == 0 && !string.IsNullOrWhiteSpace(error))
            {
                return error;
            }

            var outdated = new List<string>();
            int recorded = 0;
            bool changed = false;
            foreach (InstalledWorkshopMod mod in targets)
            {
                WorkshopItem item = details.FirstOrDefault(detail => detail.Id == mod.WorkshopId);
                if (item == null)
                {
                    continue;
                }

                if (mod.TimeUpdated <= 0)
                {
                    mod.TimeUpdated = item.TimeUpdated;
                    recorded++;
                    changed = true;
                    continue;
                }

                if (item.TimeUpdated > mod.TimeUpdated)
                {
                    outdated.Add(string.IsNullOrWhiteSpace(mod.Title) ? mod.FolderName : mod.Title);
                }
            }

            if (changed)
            {
                store.Save(serverId, mods, game.UsesDayZLayout);
            }

            if (outdated.Count == 0)
            {
                return recorded > 0
                    ? "No updates found. Recorded the current version of " + recorded + " mod" + (recorded == 1 ? "" : "s") + " that had no saved time, so the next check can compare them."
                    : "No enabled mods have a newer version on Steam.";
            }

            return outdated.Count + " update" + (outdated.Count == 1 ? "" : "s") + ": " + string.Join(", ", outdated);
        }

        private static List<string> KeysUsedByOthers(IList<InstalledWorkshopMod> mods, InstalledWorkshopMod skip)
        {
            var names = new List<string>();
            foreach (InstalledWorkshopMod mod in mods)
            {
                if (mod == skip || mod.KeyFiles == null)
                {
                    continue;
                }

                names.AddRange(mod.KeyFiles);
            }

            return names;
        }

        private static void Say(Action<string> log, string line)
        {
            if (log == null || string.IsNullOrEmpty(line))
            {
                return;
            }

            Application app = Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(new Action(() => log(line)));
                return;
            }

            log(line);
        }
    }
}
