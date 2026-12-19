using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using WindowsGSM.Functions;
using WindowsGSM.Functions.DayZClassic;

namespace WindowsGSM.GameServer
{
    /// <summary>
    /// Official DayZ Epoch 1.0.7.1 server and client packs, plus the local database the hive can sign in to.
    /// dayz_code.pbo and dayz_server.pbo are then replaced from DayZ-Epoch-DGO-Edition, one file at a time.
    /// The published server archive password is the one the Epoch team prints on the 1.0.7.1 release.
    /// </summary>
    static class DayZEpochSetup
    {
        private const string ServerUrl = "https://drive.usercontent.google.com/download?id=1jDn86sfTwcRae4NZgHK76k_CaY1jOUP2&export=download&confirm=t";
        private const string ClientUrl = "https://drive.usercontent.google.com/download?id=19iCJevU008g311vsxJNR0PjYmkSv36YK&export=download&confirm=t";
        private const string DgoBase = "https://raw.githubusercontent.com/Darth9292/DayZ-Epoch-DGO-Edition/Release_1.0.7.3/PACKEDMOD/";
        private const string SevenUrl = "https://www.7-zip.org/a/7zr.exe";
        private const string SevenZipHash = "256feca8e274e5da655e2a284fabafd9f554365eb164862089dacd4e8276d282";
        private const string ArchivePassword = "123456";
        private const string ClientArchiveHash = "9eb090d960db714bc59932d73f1df7c5e331b50ba830e5b84e95887a5c901678";
        private const string ServerArchiveHash = "94f427d502d90e64ba89050dd6f67a159047dc780cb828e7dcb53dffb89d0819";
        private const string CodePboHash = "51896a8742efd0a0b5211dff3972af7ccdf333613a53522001370c7a006dec59";
        private const string CodeSignHash = "5580de91a7f806c387f20a8f8fc4a2b416ee32a4f14bdb556e3d3d64cd56e53d";
        private const string ServerPboHash = "007c93c788db1f66b0855527069cca5024d7889e61012d286bc0700b18a27e01";
        private const string ServerSignHash = "683b07118b00d8ccd2c562c3be4c329fc0822ec71e95f310ff65dafe74a37d1f";
        private const string DgoKeyHash = "93c1ebd5b920546e84d4dd18f9c2ed5fa4d133c1f7ec087f0683e99a485bb4d5";
        private const string ModCppHash = "d4a664b5bc366f380a96da59334b42af07d82b7224f6b00fefe88c3a2dd4151b";
        private static readonly SemaphoreSlim Gate = new SemaphoreSlim(1, 1);

        internal sealed class Result
        {
            public string Error;
            public string Notice;
            public string ClientMod;
            public string ServerMod;
            public string Config;
            public string Basic;
            public string Profiles;
            public string BattlEye;
        }

        internal static async Task<Result> Prepare(string serverId, string root, int gamePort)
        {
            var result = new Result();
            result.Profiles = DAYZEPOCH.Profile(serverId);
            result.Config = Path.Combine(result.Profiles, "chernarus.cfg");
            result.Basic = Path.Combine(result.Profiles, "basic.cfg");
            result.BattlEye = Path.Combine(result.Profiles, "BattlEye");
            bool locked = false;
            try
            {
                await Gate.WaitAsync();
                locked = true;
                await PrepareCore(serverId, root, gamePort, result);
            }
            catch (Exception ex)
            {
                result.Error = "Epoch setup stopped: " + Short(ex.Message);
            }
            finally
            {
                if (locked)
                {
                    Gate.Release();
                }
            }

            return result;
        }

        private static async Task PrepareCore(string serverId, string root, int gamePort, Result result)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzepoch-1071");
            Directory.CreateDirectory(cache);
            string seven = Path.Combine(cache, "7zr.exe");
            string tool = await EnsureExe(serverId, seven);
            if (tool != null)
            {
                result.Error = tool;
                return;
            }

            string runtime = await DayZModSetup.Runtimes(serverId, cache);
            string serverUnpack = Path.Combine(cache, "server");
            string clientUnpack = Path.Combine(cache, "client");
            string serverArchive = Path.Combine(cache, "DayZ_Epoch_Server_1.0.7.1.7z");
            string clientArchive = Path.Combine(cache, "DayZ_Epoch_Client_1.0.7.1.7z");
            string serverFile = await EnsureArchive(serverId, serverArchive, ServerUrl, 40000000L, "Downloading the Epoch server files, about 40 MB.");
            if (serverFile != null)
            {
                result.Error = serverFile;
                return;
            }

            if (FindNamed(serverUnpack, "dayz_server.pbo") == null)
            {
                Progress(serverId, "Unpacking the Epoch server files.");
                string extracted = await Extract(seven, serverArchive, serverUnpack, 180000);
                if (extracted != null)
                {
                    DiscardArchive(serverArchive, extracted);
                    result.Error = extracted;
                    return;
                }
            }

            string clientFile = await EnsureArchive(serverId, clientArchive, ClientUrl, 4000000000L, "Downloading the Epoch client, about 4.3 GB. It is kept next to WindowsGSM.exe and shared by every Epoch server.");
            if (clientFile != null)
            {
                result.Error = clientFile;
                return;
            }

            if (FindNamed(clientUnpack, "dayz_code.pbo") == null)
            {
                Progress(serverId, "Unpacking the Epoch client.");
                string extracted = await Extract(seven, clientArchive, clientUnpack, 1200000);
                if (extracted != null)
                {
                    DiscardArchive(clientArchive, extracted);
                    result.Error = extracted;
                    return;
                }
            }

            string clientMod = ModRoot(FindNamed(clientUnpack, "dayz_code.pbo"));
            string serverSource = ModRoot(FindNamed(serverUnpack, "dayz_server.pbo"));
            if (clientMod == null || serverSource == null)
            {
                result.Error = "The Epoch packs did not contain the server and client mods.";
                return;
            }

            string serverMod = Path.Combine(root, "@DayZ_Epoch_Server");
            if (!File.Exists(Path.Combine(serverMod, "addons", "dayz_server.pbo")))
            {
                CopyTree(serverSource, serverMod);
            }

            var notes = new List<string>();
            CopyDlls(serverUnpack, root);
            UnblockInstalled(root);
            EnsureSteamClient(root, notes);
            int placed = DayZClassicMissions.CopyFromUnpack(serverUnpack, root);
            CopyKey(serverUnpack, root);
            Directory.CreateDirectory(Path.Combine(result.Profiles, "Users", "server"));
            HiveLogin hive = EnsureHive(serverId);
            ApplyIni(serverUnpack, result.Profiles, hive);
            WriteBattlEye(serverId, result.BattlEye, gamePort);
            if (runtime != null)
            {
                notes.Add(runtime);
            }

            if (!HasChernarus(root))
            {
                notes.Add("Chernarus was not found in Addons. The SteamCMD account needs to own Arma 2 so the map installs with the server.");
            }

            if (hive.Local)
            {
                string sql = FindNamed(serverUnpack, "epoch.sql");
                string events = FindNamed(serverUnpack, "add_recommended_mysql_events.sql");
                if (sql == null)
                {
                    result.Error = "The Epoch server pack did not contain epoch.sql.";
                    return;
                }

                var job = new DayZModSetup.LocalDatabase();
                job.Database = hive.Database;
                job.Username = hive.Username;
                job.Password = hive.Password;
                job.SqlFiles = new string[] { sql };
                job.EventFile = events;
                job.ReadyQuery = "SELECT (SELECT COUNT(*) FROM information_schema.tables WHERE table_schema='" + hive.Database + "' AND LOWER(table_name)='character_data') + (SELECT COUNT(*) FROM information_schema.routines WHERE routine_schema='" + hive.Database + "' AND LOWER(routine_name)='retobjid');";
                string database = await DayZModSetup.UseLocalDatabase(serverId, job);
                if (database != null)
                {
                    result.Error = database;
                    return;
                }

                notes.Add("Local database " + hive.Database + " is listening on 127.0.0.1 port 3316. The login is configs\\epoch-hive.txt.");
                if (!string.IsNullOrWhiteSpace(job.Warning))
                {
                    notes.Add(job.Warning);
                }
            }
            else
            {
                notes.Add("The hive login is configs\\epoch-hive.txt.");
            }

            if (placed > 0)
            {
                notes.Add("Put " + placed.ToString(CultureInfo.InvariantCulture) + " Epoch mission(s) in MPMissions.");
            }

            string template = DayZClassicMissions.ReadTemplate(result.Config);
            if (string.IsNullOrWhiteSpace(template))
            {
                template = "DayZ_Epoch_11.Chernarus";
            }

            string missionNote = await DayZClassicMissions.Ensure(serverId, root, template);
            if (!DayZClassicMissions.Present(root, template))
            {
                result.Error = string.IsNullOrWhiteSpace(missionNote) ? "Mission " + template + " was not found in MPMissions." : missionNote;
                return;
            }

            if (!string.IsNullOrWhiteSpace(missionNote))
            {
                notes.Add(missionNote);
            }

            string bugNote = EpochBug.Install(root, template);
            if (!string.IsNullOrWhiteSpace(bugNote))
            {
                notes.Add(bugNote);
            }

            result.ClientMod = ClientModArgument(root, clientMod, notes);
            result.ServerMod = "@DayZ_Epoch_Server";
            string dgo = await ApplyDgoPack(serverId, Path.Combine(cache, "dgo"), root, clientMod, serverMod);
            if (dgo != null)
            {
                result.Error = dgo;
                return;
            }

            notes.Add("DGO Epoch replaced dayz_code.pbo, dayz_server.pbo, and mod.cpp from the DayZ-Epoch-DGO-Edition 1.0.7.3 repository.");
            result.Notice = string.Join(" ", notes.ToArray());
        }

        internal static async Task<string> RefreshInstalled(string serverId, string root)
        {
            Progress(serverId, "Checking the Epoch mod on DayZ-Epoch-DGO-Edition.");
            string cache = Path.Combine(MainWindow.WGSM_PATH, "dayzepoch-1071");
            string clientMod = ModRoot(FindNamed(Path.Combine(cache, "client"), "dayz_code.pbo"));
            string linked = Path.Combine(root, "@DayZ_Epoch");
            string serverMod = Path.Combine(root, "@DayZ_Epoch_Server");
            if (!Directory.Exists(linked) && string.IsNullOrWhiteSpace(clientMod))
            {
                return "The Epoch client is not in this server folder yet. Start the server once so the Epoch packs can be installed.";
            }

            if (!Directory.Exists(serverMod))
            {
                return "@DayZ_Epoch_Server is not in this server folder yet. Start the server once so the Epoch packs can be installed.";
            }

            string clientTarget = Directory.Exists(linked) ? linked : clientMod;
            string error = await ApplyDgoPack(serverId, Path.Combine(cache, "dgo"), root, clientTarget, serverMod);
            if (error != null)
            {
                return error;
            }

            long serverBytes = InstalledBytes(serverMod, "dayz_server.pbo");
            Progress(serverId, "The Epoch mod in @DayZ_Epoch and @DayZ_Epoch_Server is the DGO Edition 1.0.7.3 pack. dayz_server.pbo is " + serverBytes.ToString(CultureInfo.InvariantCulture) + " bytes.");
            return null;
        }

        private static long InstalledBytes(string modFolder, string pboName)
        {
            foreach (string addonsName in new[] { "addons", "Addons" })
            {
                string path = Path.Combine(modFolder, addonsName, pboName);
                if (File.Exists(path))
                {
                    return new FileInfo(path).Length;
                }
            }

            return 0;
        }

        private static async Task<string> ApplyDgoPack(string serverId, string folder, string root, string clientMod, string serverMod)
        {
            try
            {
                Directory.CreateDirectory(folder);
                Dictionary<string, string> sums = await LoadPackSums();
                string code = await DownloadChanged(serverId, DgoBase + "%40DayZ_Epoch/addons/dayz_code.pbo", Path.Combine(folder, "dayz_code.pbo"), 30000000L, "dayz_code.pbo");
                RequirePackHash(code, PackHash(sums, "@DayZ_Epoch/addons/dayz_code.pbo", CodePboHash), "dayz_code.pbo");
                string codeSign = await DownloadChanged(serverId, DgoBase + "%40DayZ_Epoch/addons/dayz_code.pbo.DayZEpochDGO.bisign", Path.Combine(folder, "dayz_code.pbo.DayZEpochDGO.bisign"), 400L, "dayz_code.pbo.DayZEpochDGO.bisign");
                RequirePackHash(codeSign, PackHash(sums, "@DayZ_Epoch/addons/dayz_code.pbo.DayZEpochDGO.bisign", CodeSignHash), "dayz_code.pbo.DayZEpochDGO.bisign");
                string server = await DownloadChanged(serverId, DgoBase + "%40DayZ_Epoch_Server/addons/dayz_server.pbo", Path.Combine(folder, "dayz_server.pbo"), 200000L, "dayz_server.pbo");
                RequirePackHash(server, PackHash(sums, "@DayZ_Epoch_Server/addons/dayz_server.pbo", ServerPboHash), "dayz_server.pbo");
                string serverSign = await DownloadChanged(serverId, DgoBase + "%40DayZ_Epoch_Server/addons/dayz_server.pbo.DayZEpochDGO.bisign", Path.Combine(folder, "dayz_server.pbo.DayZEpochDGO.bisign"), 400L, "dayz_server.pbo.DayZEpochDGO.bisign");
                RequirePackHash(serverSign, PackHash(sums, "@DayZ_Epoch_Server/addons/dayz_server.pbo.DayZEpochDGO.bisign", ServerSignHash), "dayz_server.pbo.DayZEpochDGO.bisign");
                string key = await DownloadChanged(serverId, DgoBase + "Keys/DayZEpochDGO.bikey", Path.Combine(folder, "DayZEpochDGO.bikey"), 100L, "DayZEpochDGO.bikey");
                RequirePackHash(key, PackHash(sums, "Keys/DayZEpochDGO.bikey", DgoKeyHash), "DayZEpochDGO.bikey");
                string mod = await DownloadChanged(serverId, DgoBase + "%40DayZ_Epoch/mod.cpp", Path.Combine(folder, "mod.cpp"), 40L, "mod.cpp");
                RequirePackHash(mod, PackHash(sums, "@DayZ_Epoch/mod.cpp", ModCppHash), "mod.cpp");
                PlacePbo(clientMod, "dayz_code.pbo", code, codeSign);
                File.Copy(mod, Path.Combine(clientMod, "mod.cpp"), true);
                string linked = Path.Combine(root, "@DayZ_Epoch");
                if (Directory.Exists(linked))
                {
                    PlacePbo(linked, "dayz_code.pbo", code, codeSign);
                    File.Copy(mod, Path.Combine(linked, "mod.cpp"), true);
                }

                PlacePbo(serverMod, "dayz_server.pbo", server, serverSign);
                string keys = Path.Combine(root, "Keys");
                Directory.CreateDirectory(keys);
                File.Copy(key, Path.Combine(keys, "DayZEpochDGO.bikey"), true);
                return null;
            }
            catch (Exception ex)
            {
                return "The DGO Epoch pack could not be downloaded. " + Short(ex.Message);
            }
        }

        private static async Task<string> DownloadChanged(string serverId, string url, string destination, long minimum, string label)
        {
            string etagPath = destination + ".etag";
            long localLength = File.Exists(destination) ? new FileInfo(destination).Length : -1;
            string localEtag = localLength >= minimum && File.Exists(etagPath) ? File.ReadAllText(etagPath).Trim() : null;
            Tuple<long, string> remote = await RemoteFile(url);
            if (remote != null && remote.Item1 >= minimum && localLength == remote.Item1 && !string.IsNullOrEmpty(localEtag) && string.Equals(localEtag, remote.Item2, StringComparison.Ordinal))
            {
                Progress(serverId, "DGO Epoch " + label + " matches the repository, " + localLength.ToString(CultureInfo.InvariantCulture) + " bytes.");
                return destination;
            }

            if (remote != null && remote.Item1 >= minimum && localLength >= minimum && localLength != remote.Item1)
            {
                Progress(serverId, "DGO Epoch " + label + " is " + localLength.ToString(CultureInfo.InvariantCulture) + " bytes here and " + remote.Item1.ToString(CultureInfo.InvariantCulture) + " bytes in the repository.");
            }

            string conditional = remote == null ? localEtag : null;
            try
            {
                await SaveBody(serverId, url, destination, etagPath, minimum, label, conditional);
            }
            catch (Exception ex)
            {
                if (localLength >= minimum)
                {
                    Progress(serverId, "Could not refresh DGO Epoch " + label + ", so the copy here stays at " + localLength.ToString(CultureInfo.InvariantCulture) + " bytes. " + Short(ex.Message));
                    return destination;
                }

                throw;
            }

            return destination;
        }

        private static async Task<Tuple<long, string>> RemoteFile(string url)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.Method = "HEAD";
            request.UserAgent = "WindowsGSM";
            request.Timeout = 30000;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                {
                    string etag = response.Headers[HttpResponseHeader.ETag];
                    return Tuple.Create(response.ContentLength, etag == null ? string.Empty : etag.Trim());
                }
            }
            catch (WebException)
            {
                return null;
            }
        }

        private static async Task SaveBody(string serverId, string url, string destination, string etagPath, long minimum, string label, string conditional)
        {
            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "WindowsGSM";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 300000;
            request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
            if (!string.IsNullOrEmpty(conditional))
            {
                request.Headers[HttpRequestHeader.IfNoneMatch] = conditional;
            }

            HttpWebResponse response;
            try
            {
                response = (HttpWebResponse)await request.GetResponseAsync();
            }
            catch (WebException ex)
            {
                HttpWebResponse failed = ex.Response as HttpWebResponse;
                if (failed != null && failed.StatusCode == HttpStatusCode.NotModified)
                {
                    failed.Close();
                    long kept = new FileInfo(destination).Length;
                    Progress(serverId, "DGO Epoch " + label + " matches the repository, " + kept.ToString(CultureInfo.InvariantCulture) + " bytes.");
                    return;
                }

                if (failed != null)
                {
                    failed.Close();
                }

                throw;
            }

            using (response)
            {
                if (response.StatusCode == HttpStatusCode.NotModified)
                {
                    long kept = new FileInfo(destination).Length;
                    Progress(serverId, "DGO Epoch " + label + " matches the repository, " + kept.ToString(CultureInfo.InvariantCulture) + " bytes.");
                    return;
                }

                Stream input = response.GetResponseStream();
                if (response.StatusCode != HttpStatusCode.OK || input == null)
                {
                    throw new InvalidOperationException("Download returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                }

                Progress(serverId, "Downloading DGO Epoch " + label + ".");
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                string temp = destination + ".part";
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                try
                {
                    using (input)
                    using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        await input.CopyToAsync(output);
                    }
                }
                catch
                {
                    if (File.Exists(temp))
                    {
                        File.Delete(temp);
                    }

                    throw;
                }

                long length = new FileInfo(temp).Length;
                if (length < minimum || (response.ContentLength > 0 && length != response.ContentLength))
                {
                    File.Delete(temp);
                    throw new InvalidOperationException("The DGO Epoch download for " + label + " was incomplete.");
                }

                if (File.Exists(destination))
                {
                    File.Delete(destination);
                }

                File.Move(temp, destination);
                string etag = response.Headers[HttpResponseHeader.ETag];
                if (string.IsNullOrEmpty(etag))
                {
                    if (File.Exists(etagPath))
                    {
                        File.Delete(etagPath);
                    }
                }
                else
                {
                    File.WriteAllText(etagPath, etag.Trim(), new UTF8Encoding(false));
                }

                Progress(serverId, "DGO Epoch " + label + " is now " + length.ToString(CultureInfo.InvariantCulture) + " bytes.");
            }
        }

        private static void PlacePbo(string modFolder, string pboName, string sourcePbo, string sourceSign)
        {
            if (string.IsNullOrWhiteSpace(modFolder) || !Directory.Exists(modFolder))
            {
                throw new InvalidOperationException("The Epoch mod folder is missing.");
            }

            string addons = Path.Combine(modFolder, "addons");
            if (!Directory.Exists(addons))
            {
                string upper = Path.Combine(modFolder, "Addons");
                addons = Directory.Exists(upper) ? upper : addons;
                Directory.CreateDirectory(addons);
            }

            string destination = Path.Combine(addons, pboName);
            string signature = Path.Combine(addons, pboName + ".DayZEpochDGO.bisign");
            File.Copy(sourcePbo, destination, true);
            File.Copy(sourceSign, signature, true);
            foreach (string old in Directory.GetFiles(addons, pboName + ".*.bisign"))
            {
                if (!string.Equals(Path.GetFileName(old), Path.GetFileName(signature), StringComparison.OrdinalIgnoreCase))
                {
                    File.Delete(old);
                }
            }
        }

        private static async Task<string> EnsureExe(string serverId, string path)
        {
            if (IsExe(path) && string.Equals(Sha256File(path), SevenZipHash, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (File.Exists(path))
            {
                File.Delete(path);
            }

            Progress(serverId, "Downloading 7-Zip so the Epoch packs can be opened.");
            try
            {
                await Download(SevenUrl, path);
            }
            catch (Exception ex)
            {
                return "7-Zip could not be downloaded. " + Short(ex.Message);
            }

            if (!IsExe(path) || !string.Equals(Sha256File(path), SevenZipHash, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return "7-Zip did not download.";
            }

            return null;
        }

        private static async Task<string> EnsureArchive(string serverId, string path, string url, long minimum, string label)
        {
            if (ArchiveReady(path, minimum))
            {
                return null;
            }

            DiscardFile(path);
            Progress(serverId, label);
            try
            {
                await DownloadExact(url, path);
            }
            catch (Exception ex)
            {
                DiscardFile(path);
                return "The Epoch pack could not be downloaded. " + Short(ex.Message);
            }

            if (!ArchiveReady(path, minimum))
            {
                DiscardFile(path);
                return "The Epoch download was not the archive.";
            }

            return null;
        }

        private static async Task<string> Extract(string seven, string archive, string destination, int timeoutMs)
        {
            if (Directory.Exists(destination))
            {
                try
                {
                    Directory.Delete(destination, true);
                }
                catch
                {
                }
            }

            Directory.CreateDirectory(destination);
            string failed = await Run7z(seven, archive, destination, true, timeoutMs);
            if (failed == null)
            {
                return null;
            }

            if (failed.IndexOf("Wrong password", StringComparison.OrdinalIgnoreCase) < 0 && failed.IndexOf("encrypted", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return failed;
            }

            try
            {
                Directory.Delete(destination, true);
            }
            catch
            {
            }

            Directory.CreateDirectory(destination);
            return await Run7z(seven, archive, destination, false, timeoutMs);
        }

        private static async Task<string> Run7z(string seven, string archive, string destination, bool password, int timeoutMs)
        {
            var args = new StringBuilder();
            args.Append("x -y");
            if (password)
            {
                args.Append(" -p").Append(ArchivePassword);
            }

            args.Append(" -o").Append(Dedicated.Quote(destination));
            args.Append(' ').Append(Dedicated.Quote(archive));
            var info = new ProcessStartInfo();
            info.FileName = seven;
            info.Arguments = args.ToString();
            info.WorkingDirectory = Path.GetDirectoryName(seven);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (var process = new Process())
            {
                process.StartInfo = info;
                try
                {
                    process.Start();
                }
                catch (Exception ex)
                {
                    return "7-Zip did not start. " + Short(ex.Message);
                }

                Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                Task<string> errorTask = process.StandardError.ReadToEndAsync();
                bool exited = await Task.Run(() => process.WaitForExit(timeoutMs));
                if (!exited)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch
                    {
                    }

                    return "7-Zip did not finish unpacking.";
                }

                string output = string.Empty;
                string error = string.Empty;
                try
                {
                    output = await outputTask;
                    error = await errorTask;
                }
                catch
                {
                }

                if (process.ExitCode == 0)
                {
                    return null;
                }

                string text = string.IsNullOrWhiteSpace(error) ? output : error;
                return "7-Zip could not open the Epoch pack. " + Short(text.Replace(ArchivePassword, string.Empty));
            }
        }

        private static void CopyDlls(string unpack, string root)
        {
            string tbb = FindNamed(unpack, "tbb.dll");
            if (tbb == null)
            {
                return;
            }

            string dir = Path.GetDirectoryName(tbb);
            string[] names = new string[] { "HiveExt.dll", "DatabaseMySql.dll", "tbb.dll", "tbbmalloc.dll" };
            foreach (string name in names)
            {
                string source = Path.Combine(dir, name);
                string destination = Path.Combine(root, name);
                if (File.Exists(source) && !File.Exists(destination))
                {
                    File.Copy(source, destination);
                }

                if (File.Exists(destination))
                {
                    Unblock(destination);
                }
            }
        }

        private static void UnblockInstalled(string root)
        {
            string[] names = new string[] { "HiveExt.dll", "DatabaseMySql.dll", "tbb.dll", "tbbmalloc.dll", "steamclient.dll", "arma2oaserver.exe" };
            foreach (string name in names)
            {
                string path = Path.Combine(root, name);
                if (File.Exists(path))
                {
                    Unblock(path);
                }
            }
        }

        private static void Unblock(string path)
        {
            try
            {
                string zone = path + ":Zone.Identifier";
                if (File.Exists(zone))
                {
                    File.Delete(zone);
                }
            }
            catch
            {
            }
        }

        private static void EnsureSteamClient(string root, List<string> notes)
        {
            string note = ClassicServer.DropSteamClient(root);
            if (!string.IsNullOrWhiteSpace(note))
            {
                notes.Add(note);
            }
        }

        private static string ClientModArgument(string root, string source, List<string> notes)
        {
            const string name = "@DayZ_Epoch";
            string link = Path.Combine(root, name);
            if (HasDayzCode(link))
            {
                return name;
            }

            if (Directory.Exists(link) && IsEmpty(link))
            {
                try
                {
                    Directory.Delete(link);
                }
                catch
                {
                }
            }

            if (!Directory.Exists(link) && HasDayzCode(source) && CreateJunction(link, source))
            {
                return name;
            }

            notes.Add("The Epoch client is loaded from the download cache.");
            return source;
        }

        private static bool HasDayzCode(string folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                return false;
            }

            return File.Exists(Path.Combine(folder, "addons", "dayz_code.pbo"))
                || File.Exists(Path.Combine(folder, "Addons", "dayz_code.pbo"));
        }

        private static bool IsEmpty(string folder)
        {
            try
            {
                return Directory.GetFileSystemEntries(folder).Length == 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool CreateJunction(string link, string source)
        {
            var info = new ProcessStartInfo();
            info.FileName = "cmd.exe";
            info.Arguments = "/c mklink /J " + Dedicated.Quote(link) + " " + Dedicated.Quote(source);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            try
            {
                using (Process process = Process.Start(info))
                {
                    if (process == null || !process.WaitForExit(10000))
                    {
                        return false;
                    }

                    return process.ExitCode == 0 && HasDayzCode(link);
                }
            }
            catch
            {
                return false;
            }
        }

        private static void CopyKey(string unpack, string root)
        {
            string key = FindNamed(unpack, "DayZEpoch1071.bikey");
            if (key == null)
            {
                return;
            }

            string keys = Path.Combine(root, "Keys");
            Directory.CreateDirectory(keys);
            string destination = Path.Combine(keys, "DayZEpoch1071.bikey");
            if (!File.Exists(destination))
            {
                File.Copy(key, destination);
            }
        }

        private static void CopyTree(string source, string destination)
        {
            string root = Path.GetFullPath(source).TrimEnd(Path.DirectorySeparatorChar);
            Directory.CreateDirectory(destination);
            foreach (string dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
            {
                string relative = dir.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                Directory.CreateDirectory(Path.Combine(destination, relative));
            }

            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string relative = file.Substring(root.Length).TrimStart(Path.DirectorySeparatorChar);
                string target = Path.Combine(destination, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (!File.Exists(target))
                {
                    File.Copy(file, target);
                }
            }
        }

        private static HiveLogin EnsureHive(string serverId)
        {
            string path = ServerPath.GetServersConfigs(serverId, "epoch-hive.txt");
            Dictionary<string, string> values = ReadKeys(path);
            string host = Value(values, "Host", "127.0.0.1").Trim();
            bool loopback = host.Length == 0 || host == "127.0.0.1" || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "::1";
            var login = new HiveLogin();
            login.Local = Value(values, "Local", "1").Trim() != "0" && loopback;
            int id = 1;
            int.TryParse(serverId, NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
            if (id < 1)
            {
                id = 1;
            }

            string fallback = "epoch" + id.ToString(CultureInfo.InvariantCulture);
            if (!login.Local)
            {
                login.Host = host.Length == 0 ? "127.0.0.1" : host;
                login.Port = ParsePort(Value(values, "Port", "3306"));
                login.Database = SafeName(Value(values, "Database", string.Empty), fallback);
                login.Username = SafeName(Value(values, "Username", string.Empty), "epoch");
                login.Password = Value(values, "Password", string.Empty);
                return login;
            }

            string database = Value(values, "Database", string.Empty).Trim();
            if (database.Length == 0 || database.Equals("epoch", StringComparison.OrdinalIgnoreCase))
            {
                database = fallback;
            }

            string user = Value(values, "Username", string.Empty).Trim();
            if (user.Length == 0)
            {
                user = "epoch";
            }

            string password = Value(values, "Password", string.Empty).Trim();
            login.Host = "127.0.0.1";
            login.Port = 3316;
            login.Database = SafeName(database, fallback);
            login.Username = SafeName(user, "epoch");
            login.Password = DayZModSetup.SharedPassword(login.Username, password);
            WriteHive(path, login);
            return login;
        }

        private static void WriteHive(string path, HiveLogin login)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var text = new StringBuilder();
            text.AppendLine("# Local=1 starts a database on this PC, on 127.0.0.1 port 3316. Local=0 uses the host below.");
            text.AppendLine("Local=1");
            text.Append("Host=").AppendLine(login.Host);
            text.Append("Port=").AppendLine(login.Port.ToString(CultureInfo.InvariantCulture));
            text.Append("Database=").AppendLine(login.Database);
            text.Append("Username=").AppendLine(login.Username);
            text.Append("Password=").AppendLine(login.Password);
            File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        }

        private static void ApplyIni(string unpack, string profiles, HiveLogin hive)
        {
            Directory.CreateDirectory(profiles);
            string destination = Path.Combine(profiles, "HiveExt.ini");
            if (!File.Exists(destination))
            {
                string shipped = FindNamed(unpack, "HiveExt.ini");
                if (shipped != null)
                {
                    File.Copy(shipped, destination);
                }
                else
                {
                    File.WriteAllText(destination, "[Database]" + Environment.NewLine + "Type = MySQL" + Environment.NewLine, new UTF8Encoding(false));
                }
            }

            SetIni(destination, "Type", "MySQL", false);
            SetIni(destination, "Host", hive.Host, true);
            SetIni(destination, "Port", hive.Port.ToString(CultureInfo.InvariantCulture), true);
            SetIni(destination, "Database", hive.Database, true);
            SetIni(destination, "Username", hive.Username, true);
            SetIni(destination, "Password", hive.Password, true);
        }

        internal static void WriteBattlEye(string serverId, string directory, int gamePort)
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "BEServer.cfg");
            string portLine = "RConPort " + ClassicServer.RconPort(gamePort).ToString(CultureInfo.InvariantCulture);
            string password = Dedicated.ReadSecret(ServerPath.GetServersConfigs(serverId, "epoch-admin.txt"));
            if (string.IsNullOrWhiteSpace(password))
            {
                password = "changeme";
            }

            password = password.Trim();
            if (!File.Exists(path))
            {
                var text = new StringBuilder();
                text.Append("RConPassword ").AppendLine(password);
                text.AppendLine(portLine);
                text.AppendLine("MaxPing 300");
                text.AppendLine("MaxAddBackpackCargoPerInterval 20 1");
                text.AppendLine("MaxAddMagazineCargoPerInterval 400 1");
                text.AppendLine("MaxAddWeaponCargoPerInterval 75 1");
                text.AppendLine("MaxCreateVehiclePerInterval 150 1");
                text.AppendLine("MaxDeleteVehiclePerInterval 100 1");
                text.AppendLine("MaxSetDamagePerInterval 3 1");
                text.AppendLine("MaxSetPosPerInterval 10 1");
                File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
                ClassicServer.FillRconPassword(serverId, DAYZEPOCH.FullName, gamePort);
                return;
            }

            var lines = new List<string>(File.ReadAllLines(path));
            bool foundPort = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("RConPort", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = portLine;
                    foundPort = true;
                }
                else if (trimmed.StartsWith("RConPassword", StringComparison.OrdinalIgnoreCase) && trimmed.IndexOf("ChangeMe", StringComparison.Ordinal) >= 0)
                {
                    lines[i] = "RConPassword " + password;
                }
            }

            if (!foundPort)
            {
                lines.Add(portLine);
            }

            File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
            ClassicServer.FillRconPassword(serverId, DAYZEPOCH.FullName, gamePort);
        }

        private static bool HasChernarus(string root)
        {
            string[] dirs = new string[]
            {
                Path.Combine(root, "Addons"),
                Path.Combine(root, "addons"),
                Path.Combine(root, "Expansion", "Addons"),
                Path.Combine(root, "expansion", "addons")
            };
            foreach (string dir in dirs)
            {
                if (File.Exists(Path.Combine(dir, "chernarus.pbo")))
                {
                    return true;
                }
            }

            return false;
        }

        private static string FindNamed(string root, string name)
        {
            if (!Directory.Exists(root))
            {
                return null;
            }

            foreach (string file in Directory.GetFiles(root, name, SearchOption.AllDirectories))
            {
                if (file.IndexOf("Old Binaries", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    continue;
                }

                return file;
            }

            return null;
        }

        private static string ModRoot(string pbo)
        {
            if (string.IsNullOrWhiteSpace(pbo))
            {
                return null;
            }

            DirectoryInfo addons = Directory.GetParent(pbo);
            if (addons == null || addons.Parent == null)
            {
                return null;
            }

            return addons.Parent.FullName;
        }

        private static async Task Download(string url, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + ".part";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Mozilla/5.0";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 300000;
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                using (Stream input = response.GetResponseStream())
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (response.StatusCode != HttpStatusCode.OK || input == null)
                    {
                        throw new InvalidOperationException("Download returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                    }

                    await input.CopyToAsync(output);
                }
            }
            catch
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                throw;
            }

            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(temp, destination);
        }

        private static async Task DownloadExact(string url, string destination)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            string temp = destination + ".part";
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }

            var request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "Mozilla/5.0";
            request.Timeout = 120000;
            request.ReadWriteTimeout = 300000;
            long expected;
            try
            {
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                using (Stream input = response.GetResponseStream())
                using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (response.StatusCode != HttpStatusCode.OK || input == null)
                    {
                        throw new InvalidOperationException("Download returned " + ((int)response.StatusCode).ToString(CultureInfo.InvariantCulture));
                    }

                    expected = response.ContentLength;
                    if (expected < 1)
                    {
                        throw new InvalidOperationException("The download did not report its size.");
                    }

                    await input.CopyToAsync(output);
                }
            }
            catch
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }

                throw;
            }

            if (new FileInfo(temp).Length != expected)
            {
                File.Delete(temp);
                throw new InvalidOperationException("The download stopped early.");
            }

            if (File.Exists(destination))
            {
                File.Delete(destination);
            }

            File.Move(temp, destination);
            File.WriteAllText(destination + ".size", expected.ToString(CultureInfo.InvariantCulture), new UTF8Encoding(false));
        }

        private static bool ArchiveReady(string path, long minimum)
        {
            string sidecar = path + ".size";
            if (!File.Exists(sidecar) || !Is7z(path))
            {
                return false;
            }

            long expected;
            if (!long.TryParse(File.ReadAllText(sidecar).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out expected) || expected < minimum)
            {
                return false;
            }

            try
            {
                if (new FileInfo(path).Length != expected)
                {
                    return false;
                }

                if (path.EndsWith("DayZ_Epoch_Client_1.0.7.1.7z", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Sha256File(path), ClientArchiveHash, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (path.EndsWith("DayZ_Epoch_Server_1.0.7.1.7z", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(Sha256File(path), ServerArchiveHash, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static async Task<Dictionary<string, string>> LoadPackSums()
        {
            try
            {
                var request = (HttpWebRequest)WebRequest.Create(DgoBase + "SHA256SUMS");
                request.UserAgent = "WindowsGSM";
                request.Timeout = 30000;
                request.CachePolicy = new RequestCachePolicy(RequestCacheLevel.BypassCache);
                using (var response = (HttpWebResponse)await request.GetResponseAsync())
                using (var reader = new StreamReader(response.GetResponseStream()))
                {
                    return ParsePackSums(await reader.ReadToEndAsync());
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static Dictionary<string, string> ParsePackSums(string text)
        {
            var sums = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(text))
            {
                return sums;
            }

            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int split = line.IndexOf(' ');
                if (split <= 0)
                {
                    continue;
                }

                string hash = line.Substring(0, split).Trim();
                string name = line.Substring(split).Trim().TrimStart('*').Replace('\\', '/');
                if (hash.Length == 64 && name.Length > 0)
                {
                    sums[name] = hash;
                }
            }

            return sums;
        }

        private static string PackHash(Dictionary<string, string> sums, string name, string fallback)
        {
            string hash;
            if (sums != null && sums.TryGetValue(name, out hash) && !string.IsNullOrWhiteSpace(hash)
                && !string.Equals(hash, fallback, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(name + " on GitHub does not match the pack hash built into WindowsGSM.");
            }

            return fallback;
        }

        private static void RequirePackHash(string path, string expected, string label)
        {
            if (string.IsNullOrWhiteSpace(expected) || !string.Equals(Sha256File(path), expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(label + " did not match the published pack hash.");
            }
        }

        private static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream stream = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(stream);
                var text = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    text.Append(value.ToString("x2"));
                }

                return text.ToString();
            }
        }

        private static void DiscardArchive(string archive, string error)
        {
            if (CorruptArchive(error))
            {
                DiscardFile(archive);
            }
        }

        private static bool CorruptArchive(string error)
        {
            if (string.IsNullOrEmpty(error))
            {
                return false;
            }

            string[] markers = new string[]
            {
                "as archive",
                "unexpected end",
                "data error",
                "crc failed",
                "headers error"
            };
            foreach (string marker in markers)
            {
                if (error.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static void DiscardFile(string path)
        {
            foreach (string file in new string[] { path, path + ".size", path + ".part" })
            {
                if (string.IsNullOrWhiteSpace(file) || !File.Exists(file))
                {
                    continue;
                }

                try
                {
                    File.Delete(file);
                }
                catch
                {
                }
            }
        }

        private static bool Is7z(string path)
        {
            byte[] magic = new byte[] { 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C };
            return StartsWith(path, magic);
        }

        private static bool IsExe(string path)
        {
            return StartsWith(path, new byte[] { 0x4D, 0x5A }) && new FileInfo(path).Length >= 400000;
        }

        private static bool StartsWith(string path, byte[] magic)
        {
            try
            {
                using (var stream = File.OpenRead(path))
                {
                    if (stream.Length < magic.Length)
                    {
                        return false;
                    }

                    byte[] head = new byte[magic.Length];
                    if (stream.Read(head, 0, head.Length) != magic.Length)
                    {
                        return false;
                    }

                    for (int i = 0; i < magic.Length; i++)
                    {
                        if (head[i] != magic[i])
                        {
                            return false;
                        }
                    }

                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static int ParsePort(string text)
        {
            int port;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) && port > 0 && port <= 65535)
            {
                return port;
            }

            return 3306;
        }

        private static string SafeName(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return fallback;
            }

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_';
                if (!ok)
                {
                    return fallback;
                }
            }

            return value;
        }

        private static Dictionary<string, string> ReadKeys(string path)
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(path))
            {
                return values;
            }

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                int eq = line.IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
            }

            return values;
        }

        private static string Value(Dictionary<string, string> values, string key, string fallback)
        {
            string found;
            if (values != null && values.TryGetValue(key, out found))
            {
                return found ?? string.Empty;
            }

            return fallback;
        }

        private static void SetIni(string path, string key, string value, bool overwrite)
        {
            var lines = new List<string>(File.Exists(path) ? File.ReadAllLines(path) : new string[0]);
            bool found = false;
            for (int i = 0; i < lines.Count; i++)
            {
                string current = CfgKey(lines[i]);
                if (current != null && current.Equals(key, StringComparison.OrdinalIgnoreCase))
                {
                    if (overwrite)
                    {
                        lines[i] = key + " = " + (value ?? string.Empty);
                    }

                    found = true;
                    break;
                }
            }

            if (!found)
            {
                int insert = 0;
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i].Trim().Equals("[Database]", StringComparison.OrdinalIgnoreCase))
                    {
                        insert = i + 1;
                        break;
                    }
                }

                lines.Insert(insert, key + " = " + (value ?? string.Empty));
            }

            File.WriteAllLines(path, lines.ToArray());
        }

        private static string CfgKey(string line)
        {
            string trimmed = line.Trim();
            int eq = trimmed.IndexOf('=');
            if (eq <= 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(";", StringComparison.Ordinal))
            {
                return null;
            }

            return trimmed.Substring(0, eq).Trim();
        }

        private static void Progress(string serverId, string text)
        {
            try
            {
                var window = Application.Current == null ? null : Application.Current.MainWindow as MainWindow;
                if (window == null)
                {
                    return;
                }

                if (window.Dispatcher.CheckAccess())
                {
                    window.Log(serverId, text);
                    return;
                }

                window.Dispatcher.BeginInvoke(new Action(() => window.Log(serverId, text)));
            }
            catch
            {
            }
        }

        private static string Short(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "unknown error";
            }

            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (text.Length > 180)
            {
                text = text.Substring(0, 180);
            }

            return text;
        }

        private sealed class HiveLogin
        {
            public bool Local;
            public string Host;
            public int Port;
            public string Database;
            public string Username;
            public string Password;
        }
    }
}
