using System;
using System.Collections.Generic;
using System.IO;

namespace WindowsGSM.Functions.Workshop
{
    public sealed class ManualKeyAdd
    {
        public string Name { get; set; }
        public string Error { get; set; }
        public bool Placed { get; set; }
    }

    /// <summary>
    /// .bikey files the user supplies for mods that do not ship a key.
    /// Kept outside the server folder so a mod update does not delete them, then copied into each server's keys folder.
    /// </summary>
    public static class ManualKeys
    {
        private const int MaxBytes = 256 * 1024;

        public static ManualKeyAdd Add(string sourcePath, string serverId)
        {
            var result = new ManualKeyAdd();
            string name = SafeName(sourcePath);
            if (name == null)
            {
                result.Error = "Choose a .bikey file.";
                return result;
            }

            result.Name = name;
            FileInfo info;
            try
            {
                info = new FileInfo(sourcePath);
            }
            catch (Exception)
            {
                result.Error = "Couldn't read " + name + ".";
                return result;
            }

            if (!info.Exists || (info.Attributes & FileAttributes.Directory) == FileAttributes.Directory)
            {
                result.Error = "Choose a .bikey file.";
                return result;
            }

            if (info.Length <= 0)
            {
                result.Error = name + " is empty.";
                return result;
            }

            if (info.Length > MaxBytes)
            {
                result.Error = name + " is too large to be a DayZ key.";
                return result;
            }

            try
            {
                string directory = StoreDirectory();
                Directory.CreateDirectory(directory);
                string stored = Path.Combine(directory, name);
                File.Copy(info.FullName, stored, true);
                File.SetAttributes(stored, FileAttributes.Normal);
            }
            catch (Exception ex)
            {
                result.Error = "Couldn't save " + name + ". " + ex.Message;
                return result;
            }

            result.Placed = Place(serverId, name);
            return result;
        }

        /// <summary>
        /// Copy stored keys into a server keys folder. A key the mod itself ships is copied afterwards and wins on the same file name.
        /// </summary>
        public static List<string> CopyInto(string keysDir)
        {
            var changed = new List<string>();
            string directory = StoreDirectory();
            if (string.IsNullOrWhiteSpace(keysDir) || !Directory.Exists(directory))
            {
                return changed;
            }

            try
            {
                Directory.CreateDirectory(keysDir);
            }
            catch (IOException)
            {
                return changed;
            }
            catch (UnauthorizedAccessException)
            {
                return changed;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*.bikey", SearchOption.TopDirectoryOnly);
            }
            catch (IOException)
            {
                return changed;
            }
            catch (UnauthorizedAccessException)
            {
                return changed;
            }

            foreach (string file in files)
            {
                string name = SafeName(file);
                if (name == null)
                {
                    continue;
                }

                string dest = Path.Combine(keysDir, name);
                try
                {
                    if (File.Exists(dest) && SameBytes(file, dest))
                    {
                        continue;
                    }

                    File.Copy(file, dest, true);
                    File.SetAttributes(dest, FileAttributes.Normal);
                    changed.Add(name);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            return changed;
        }

        public static bool CoversSignatures(string modRoot, string keysDir)
        {
            List<string> needed = SignatureNames(modRoot);
            if (needed.Count == 0 || string.IsNullOrWhiteSpace(keysDir))
            {
                return false;
            }

            foreach (string name in needed)
            {
                if (!File.Exists(Path.Combine(keysDir, name)))
                {
                    return false;
                }
            }

            return true;
        }

        public static string ExpectedKeyLabel(string modRoot)
        {
            List<string> names = SignatureNames(modRoot);
            if (names.Count == 0)
            {
                return null;
            }

            return string.Join(", ", names);
        }

        public static List<string> SignatureNames(string modRoot)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(modRoot) || !Directory.Exists(modRoot))
            {
                return names;
            }

            try
            {
                foreach (string file in Directory.EnumerateFiles(modRoot, "*.bisign", SearchOption.AllDirectories))
                {
                    string key = KeyNameFromBisign(Path.GetFileName(file));
                    if (key == null)
                    {
                        continue;
                    }

                    AddName(names, key + ".bikey");
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }

            return names;
        }

        private static bool Place(string serverId, string name)
        {
            string root = ServerPath.GetServersServerFiles(serverId);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                return false;
            }

            string dest = Path.Combine(root, "keys", name);
            if (!WorkshopModStore.IsInside(root, dest))
            {
                return false;
            }

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(Path.Combine(StoreDirectory(), name), dest, true);
                File.SetAttributes(dest, FileAttributes.Normal);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        private static string StoreDirectory()
        {
            return ServerPath.Get("modkeys");
        }

        private static string SafeName(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            string name;
            try
            {
                name = Path.GetFileName(path);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(name) || name.Length > 120 || name.Length <= ".bikey".Length)
            {
                return null;
            }

            if (!name.EndsWith(".bikey", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return null;
            }

            return name;
        }

        private static string KeyNameFromBisign(string fileName)
        {
            if (string.IsNullOrEmpty(fileName) || !fileName.EndsWith(".bisign", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            string stem = fileName.Substring(0, fileName.Length - ".bisign".Length);
            int marker = stem.LastIndexOf(".pbo.", StringComparison.OrdinalIgnoreCase);
            if (marker < 0 || marker + 5 >= stem.Length)
            {
                return null;
            }

            string key = stem.Substring(marker + 5);
            if (string.IsNullOrWhiteSpace(key) || key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return null;
            }

            return key;
        }

        private static void AddName(List<string> names, string name)
        {
            foreach (string existing in names)
            {
                if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            names.Add(name);
        }

        private static bool SameBytes(string leftPath, string rightPath)
        {
            byte[] left = File.ReadAllBytes(leftPath);
            byte[] right = File.ReadAllBytes(rightPath);
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int i = 0; i < left.Length; i++)
            {
                if (left[i] != right[i])
                {
                    return false;
                }
            }

            return true;
        }
    }
}
