using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace WindowsGSM.Functions.DayZClassic
{
    public static class ClassicPbo
    {
        private const uint Vers = 0x56657273;
        private const uint Cprs = 0x43707273;

        public static List<string> List(string pboPath)
        {
            var names = new List<string>();
            foreach (Entry entry in ReadEntries(pboPath))
            {
                names.Add(entry.Name);
            }

            return names;
        }

        public static byte[] ReadFile(string pboPath, string name)
        {
            string wanted = (name ?? string.Empty).Replace('/', '\\');
            foreach (Entry entry in ReadEntries(pboPath))
            {
                if (string.Equals(entry.Name, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    return ReadPayload(pboPath, entry);
                }
            }

            return null;
        }

        public static void ExtractMatching(string pboPath, string destination, string prefix)
        {
            string wanted = (prefix ?? string.Empty).Replace('/', '\\').Trim('\\');
            foreach (Entry entry in ReadEntries(pboPath))
            {
                if (wanted.Length > 0 && entry.Name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) != 0)
                {
                    continue;
                }

                string relative = wanted.Length == 0 ? entry.Name : entry.Name.Substring(Math.Min(entry.Name.Length, wanted.Length)).TrimStart('\\');
                if (relative.Length == 0)
                {
                    relative = Path.GetFileName(entry.Name);
                }

                string dest;
                if (!TrySafeDest(destination, relative, out dest))
                {
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, ReadPayload(pboPath, entry));
            }
        }

        public static void ExtractAll(string pboPath, string destination)
        {
            ExtractMatching(pboPath, destination, string.Empty);
        }

        public static bool TrySafeDest(string destination, string relative, out string dest)
        {
            dest = null;
            if (string.IsNullOrWhiteSpace(destination) || string.IsNullOrWhiteSpace(relative))
            {
                return false;
            }

            string cleaned = relative.Replace('/', '\\');
            if (cleaned.IndexOf("..", StringComparison.Ordinal) >= 0 || Path.IsPathRooted(cleaned))
            {
                return false;
            }

            try
            {
                string root = Path.GetFullPath(destination);
                dest = Path.GetFullPath(Path.Combine(root, cleaned));
                string prefix = root.TrimEnd('\\') + "\\";
                return dest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                dest = null;
                return false;
            }
        }

        private static List<Entry> ReadEntries(string pboPath)
        {
            var entries = new List<Entry>();
            using (var stream = File.OpenRead(pboPath))
            using (var reader = new BinaryReader(stream, Encoding.ASCII))
            {
                while (stream.Position < stream.Length)
                {
                    string name = ReadAscii(reader);
                    uint packing = reader.ReadUInt32();
                    uint original = reader.ReadUInt32();
                    reader.ReadUInt32();
                    reader.ReadUInt32();
                    uint dataSize = reader.ReadUInt32();
                    if (name.Length == 0 && packing == Vers)
                    {
                        SkipProperties(reader);
                        continue;
                    }

                    if (name.Length == 0)
                    {
                        break;
                    }

                    var entry = new Entry();
                    entry.Name = name.Replace('/', '\\');
                    entry.Packing = packing;
                    entry.Original = original;
                    entry.DataSize = dataSize;
                    entries.Add(entry);
                }

                long offset = stream.Position;
                foreach (Entry entry in entries)
                {
                    entry.Offset = offset;
                    offset += entry.DataSize;
                }
            }

            return entries;
        }

        private static byte[] ReadPayload(string pboPath, Entry entry)
        {
            byte[] packed = new byte[entry.DataSize];
            using (var stream = File.OpenRead(pboPath))
            {
                stream.Position = entry.Offset;
                int read = 0;
                while (read < packed.Length)
                {
                    int got = stream.Read(packed, read, packed.Length - read);
                    if (got <= 0)
                    {
                        break;
                    }

                    read += got;
                }
            }

            if (entry.Packing == Cprs)
            {
                return Decompress(packed, (int)entry.Original);
            }

            return packed;
        }

        private static byte[] Decompress(byte[] packed, int original)
        {
            var output = new byte[original];
            int src = 0;
            int dst = 0;
            while (dst < original && src < packed.Length)
            {
                int flags = packed[src++];
                for (int bit = 0; bit < 8 && dst < original && src < packed.Length; bit++)
                {
                    if ((flags & (1 << bit)) != 0)
                    {
                        output[dst++] = packed[src++];
                        continue;
                    }

                    if (src + 1 >= packed.Length)
                    {
                        return Trim(output, dst);
                    }

                    int b1 = packed[src++];
                    int b2 = packed[src++];
                    int dist = b1 | ((b2 & 0xF0) << 4);
                    int length = (b2 & 0x0F) + 3;
                    int from = dst - dist - 1;
                    for (int i = 0; i < length && dst < original; i++)
                    {
                        output[dst] = from + i >= 0 ? output[from + i] : (byte)0x20;
                        dst++;
                    }
                }
            }

            return Trim(output, dst);
        }

        private static byte[] Trim(byte[] data, int length)
        {
            if (length == data.Length)
            {
                return data;
            }

            var trimmed = new byte[length];
            Buffer.BlockCopy(data, 0, trimmed, 0, length);
            return trimmed;
        }

        private static void SkipProperties(BinaryReader reader)
        {
            while (true)
            {
                string key = ReadAscii(reader);
                if (key.Length == 0)
                {
                    return;
                }

                ReadAscii(reader);
            }
        }

        private static string ReadAscii(BinaryReader reader)
        {
            var builder = new StringBuilder();
            while (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                byte value = reader.ReadByte();
                if (value == 0)
                {
                    break;
                }

                builder.Append((char)value);
            }

            return builder.ToString();
        }

        private sealed class Entry
        {
            public string Name;
            public uint Packing;
            public uint Original;
            public uint DataSize;
            public long Offset;
        }
    }
}
