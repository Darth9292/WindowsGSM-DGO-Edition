using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace WindowsGSM.Functions.Workshop
{
    /// <summary>
    /// ARK workshop downloads arrive as compressed .z files. The dedicated server
    /// loads the unpacked files and a matching .mod file under Content\Mods.
    /// </summary>
    public static class ArkWorkshop
    {
        public static bool Stage(string serverRoot, string workshopId, string source, out string error)
        {
            error = null;
            try
            {
                string cooked = FindCooked(source);
                if (cooked == null)
                {
                    error = "Workshop item " + workshopId + " has no WindowsNoEditor folder.";
                    return false;
                }

                string modsRoot = Path.Combine(serverRoot, "ShooterGame", "Content", "Mods");
                Directory.CreateDirectory(modsRoot);
                string dest = Path.Combine(modsRoot, workshopId);
                string staging = Path.Combine(modsRoot, ".wgsm-" + workshopId);
                DeleteDirectory(staging);
                CopyDirectory(cooked, staging);
                UnpackTree(staging);
                if (!WriteModFile(staging, workshopId))
                {
                    DeleteDirectory(staging);
                    error = "Workshop item " + workshopId + " is missing mod.info or modmeta.info.";
                    return false;
                }

                DeleteDirectory(dest);
                Directory.Move(staging, dest);
                string built = Path.Combine(dest, ".mod");
                string named = Path.Combine(modsRoot, workshopId + ".mod");
                File.Copy(built, named, true);
                File.SetAttributes(named, FileAttributes.Normal);
                File.WriteAllText(Path.Combine(dest, ".wgsm-workshop"), workshopId);
                return true;
            }
            catch (Exception ex)
            {
                error = "Could not unpack workshop item " + workshopId + ". " + ex.Message;
                return false;
            }
        }

        public static void Remove(string serverRoot, string workshopId)
        {
            string modsRoot = Path.Combine(serverRoot, "ShooterGame", "Content", "Mods");
            string dest = Path.Combine(modsRoot, workshopId);
            string marker = Path.Combine(dest, ".wgsm-workshop");
            if (File.Exists(marker))
            {
                DeleteDirectory(dest);
            }

            string named = Path.Combine(modsRoot, workshopId + ".mod");
            if (File.Exists(named) && !Directory.Exists(dest))
            {
                File.SetAttributes(named, FileAttributes.Normal);
                File.Delete(named);
            }
        }

        public static bool Ready(string serverRoot, string workshopId)
        {
            string dest = Path.Combine(serverRoot, "ShooterGame", "Content", "Mods", workshopId);
            string named = Path.Combine(serverRoot, "ShooterGame", "Content", "Mods", workshopId + ".mod");
            return Directory.Exists(dest) && File.Exists(named) && !HasPackedFile(dest);
        }

        private static string FindCooked(string source)
        {
            if (string.IsNullOrWhiteSpace(source) || !Directory.Exists(source))
            {
                return null;
            }

            string direct = Path.Combine(source, "WindowsNoEditor");
            if (Directory.Exists(direct))
            {
                return direct;
            }

            foreach (string dir in Directory.GetDirectories(source, "WindowsNoEditor", SearchOption.AllDirectories))
            {
                return dir;
            }

            if (File.Exists(Path.Combine(source, "mod.info")))
            {
                return source;
            }

            return null;
        }

        private static void UnpackTree(string root)
        {
            foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".uncompressed_size", StringComparison.OrdinalIgnoreCase))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    continue;
                }

                if (!name.EndsWith(".z", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string dest = file.Substring(0, file.Length - 2);
                UnpackFile(file, dest);
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
        }

        private static void UnpackFile(string source, string dest)
        {
            using (FileStream input = File.OpenRead(source))
            using (FileStream output = File.Create(dest))
            {
                byte[] header = ReadExact(input, 8);
                long chunkSize = ReadInt64(input);
                ReadExact(input, 8);
                long fileSize = ReadInt64(input);
                if (chunkSize == -1641380927L)
                {
                    chunkSize = 131072L;
                }

                if (chunkSize <= 0 || fileSize < 0)
                {
                    throw new InvalidDataException("The compressed workshop file has a bad header.");
                }

                long runs = (fileSize + chunkSize - 1L) / chunkSize;
                var sizes = new long[runs];
                for (int i = 0; i < runs; i++)
                {
                    sizes[i] = ReadInt64(input);
                    ReadExact(input, 8);
                }

                for (int i = 0; i < runs; i++)
                {
                    byte[] packed = ReadExact(input, (int)sizes[i]);
                    byte[] plain = Inflate(packed);
                    output.Write(plain, 0, plain.Length);
                }
            }

            File.SetAttributes(dest, FileAttributes.Normal);
        }

        private static byte[] Inflate(byte[] packed)
        {
            if (packed.Length < 6)
            {
                throw new InvalidDataException("A compressed workshop chunk is too small.");
            }

            using (var input = new MemoryStream(packed, 2, packed.Length - 6))
            using (var deflate = new DeflateStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                deflate.CopyTo(output);
                return output.ToArray();
            }
        }

        private static bool WriteModFile(string folder, string workshopId)
        {
            string info = Path.Combine(folder, "mod.info");
            string meta = Path.Combine(folder, "modmeta.info");
            if (!File.Exists(info) || !File.Exists(meta))
            {
                string existing = Path.Combine(folder, ".mod");
                return File.Exists(existing);
            }

            List<string> maps = ReadMaps(info);
            List<KeyValuePair<string, string>> pairs = ReadMeta(meta);
            string path = Path.Combine(folder, ".mod");
            using (FileStream file = File.Create(path))
            using (var writer = new BinaryWriter(file, Encoding.UTF8))
            {
                ulong id;
                ulong.TryParse(workshopId, out id);
                if (id <= uint.MaxValue)
                {
                    writer.Write((uint)id);
                    writer.Write(0);
                }
                else
                {
                    writer.Write(id);
                }

                WriteUe4(writer, "ModName");
                WriteUe4(writer, string.Empty);
                writer.Write(maps.Count);
                foreach (string map in maps)
                {
                    WriteUe4(writer, map);
                }

                writer.Write(4280483635u);
                writer.Write(2);
                bool modType = false;
                foreach (KeyValuePair<string, string> pair in pairs)
                {
                    if (pair.Key == "ModType")
                    {
                        modType = true;
                        break;
                    }
                }

                writer.Write(modType ? (byte)1 : (byte)0);
                writer.Write(pairs.Count);
                foreach (KeyValuePair<string, string> pair in pairs)
                {
                    WriteUe4(writer, pair.Key);
                    WriteUe4(writer, pair.Value);
                }
            }

            return true;
        }

        private static List<string> ReadMaps(string path)
        {
            var maps = new List<string>();
            using (FileStream file = File.OpenRead(path))
            using (var reader = new BinaryReader(file, Encoding.UTF8))
            {
                ReadUe4(reader);
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string map = ReadUe4(reader);
                    if (!string.IsNullOrEmpty(map))
                    {
                        maps.Add(map);
                    }
                }
            }

            return maps;
        }

        private static List<KeyValuePair<string, string>> ReadMeta(string path)
        {
            var pairs = new List<KeyValuePair<string, string>>();
            using (FileStream file = File.OpenRead(path))
            using (var reader = new BinaryReader(file, Encoding.UTF8))
            {
                int count = reader.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    string key = ReadUe4(reader);
                    string value = ReadUe4(reader);
                    if (!string.IsNullOrEmpty(key) && value != null)
                    {
                        pairs.Add(new KeyValuePair<string, string>(key, value));
                    }
                }
            }

            return pairs;
        }

        private static void WriteUe4(BinaryWriter writer, string value)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            writer.Write(bytes.Length + 1);
            writer.Write(bytes);
            writer.Write((byte)0);
        }

        private static string ReadUe4(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0)
            {
                count = -count;
            }

            if (count <= 0)
            {
                return string.Empty;
            }

            byte[] bytes = reader.ReadBytes(count);
            int length = bytes.Length;
            if (length > 0 && bytes[length - 1] == 0)
            {
                length--;
            }

            return Encoding.UTF8.GetString(bytes, 0, length);
        }

        private static bool HasPackedFile(string root)
        {
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.z", SearchOption.AllDirectories))
                {
                    return true;
                }
            }
            catch (IOException)
            {
            }

            return false;
        }

        private static long ReadInt64(Stream stream)
        {
            byte[] bytes = ReadExact(stream, 8);
            return BitConverter.ToInt64(bytes, 0);
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            byte[] bytes = new byte[count];
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(bytes, read, count - read);
                if (n <= 0)
                {
                    throw new EndOfStreamException("The compressed workshop file ended early.");
                }

                read += n;
            }

            return bytes;
        }

        private static void CopyDirectory(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string file in Directory.GetFiles(source))
            {
                string target = Path.Combine(dest, Path.GetFileName(file));
                File.Copy(file, target, true);
                File.SetAttributes(target, FileAttributes.Normal);
            }

            foreach (string dir in Directory.GetDirectories(source))
            {
                CopyDirectory(dir, Path.Combine(dest, Path.GetFileName(dir)));
            }
        }

        private static void DeleteDirectory(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }

            foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(path, true);
        }
    }
}
