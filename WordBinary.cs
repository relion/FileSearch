using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FileSearch
{
    /// <summary>
    /// Reads the text of a Word 97-2003 .doc file without Word or any library.
    /// A .doc is a "compound file" (a small file system inside one file). The text lives in the
    /// "WordDocument" stream, in pieces; the piece table in the "0Table"/"1Table" stream says
    /// where each piece is and whether it is 8-bit (Windows-1252) or UTF-16 (used for Hebrew).
    /// Word 6/95 and encrypted files are not supported (returns null).
    /// </summary>
    public static class WordBinary
    {
        public static string ExtractText(string path)
        {
            var info = new FileInfo(path);
            if (info.Length < 512 || info.Length > 512L * 1024 * 1024) return null;
            byte[] file;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                file = new byte[fs.Length];
                int read = 0, r;
                while (read < file.Length && (r = fs.Read(file, read, file.Length - read)) > 0) read += r;
            }

            var cfb = new CompoundFile(file);
            byte[] wd = cfb.ReadStream("WordDocument");
            if (wd == null || wd.Length < 0x01AA) return null;

            if (U16(wd, 0) != 0xA5EC) return null;          // wIdent
            if (U16(wd, 2) < 0x00C1) return null;           // nFib: older than Word 97
            ushort flags = U16(wd, 0x0A);
            if ((flags & 0x0100) != 0) return null;         // fEncrypted

            byte[] table = cfb.ReadStream((flags & 0x0200) != 0 ? "1Table" : "0Table");
            if (table == null) return null;

            uint fcClx = U32(wd, 0x01A2), lcbClx = U32(wd, 0x01A6);
            if (lcbClx == 0 || fcClx + lcbClx > table.Length) return null;
            return ReadPieces(wd, table, (int)fcClx, (int)lcbClx);
        }

        static string ReadPieces(byte[] wd, byte[] table, int pos, int len)
        {
            int end = pos + len;
            // Clx = any number of Prc (0x01 + 2-byte size + data), then one Pcdt (0x02 + 4-byte size + PlcPcd).
            while (pos < end && table[pos] == 0x01) pos += 3 + U16(table, pos + 1);
            if (pos >= end || table[pos] != 0x02) return null;
            int lcb = (int)U32(table, pos + 1);
            int plc = pos + 5;
            int n = (lcb - 4) / 12;                          // (n+1) CPs of 4 bytes + n PCDs of 8 bytes
            if (n <= 0 || plc + lcb > table.Length) return null;

            var cp1252 = Encoding.GetEncoding(1252);
            var raw = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                int cpStart = (int)U32(table, plc + i * 4);
                int cpEnd = (int)U32(table, plc + (i + 1) * 4);
                int count = cpEnd - cpStart;
                if (count <= 0) continue;

                uint fc = U32(table, plc + (n + 1) * 4 + i * 8 + 2);
                bool compressed = (fc & 0x40000000) != 0;
                if (compressed)
                {
                    int off = (int)((fc & ~0x40000000u) / 2);
                    if (off < 0 || off + count > wd.Length) continue;
                    raw.Append(cp1252.GetString(wd, off, count));
                }
                else
                {
                    int off = (int)fc;
                    if (off < 0 || off + count * 2 > wd.Length) continue;
                    raw.Append(Encoding.Unicode.GetString(wd, off, count * 2));
                }
            }
            return Clean(raw);
        }

        /// <summary>Turns Word's control characters into plain text and drops field codes (keeps their results).</summary>
        static string Clean(StringBuilder raw)
        {
            var sb = new StringBuilder(raw.Length);
            var fields = new Stack<bool>();                  // true = inside the field's result part
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                switch (ch)
                {
                    case '\x13': fields.Push(false); continue;              // field begin (instruction follows)
                    case '\x14': if (fields.Count > 0) { fields.Pop(); fields.Push(true); } continue; // separator
                    case '\x15': if (fields.Count > 0) fields.Pop(); continue;                         // field end
                }
                if (fields.Count > 0 && !fields.Peek()) continue;           // field instruction text

                switch (ch)
                {
                    case '\r': case '\x0B': case '\x0C': sb.Append('\n'); break;
                    case '\x07': sb.Append('\t'); break;                    // table cell / row end
                    case '\x1E': sb.Append('-'); break;                     // non-breaking hyphen
                    case '\xA0': sb.Append(' '); break;
                    case '\x1F': case '\x01': case '\x08': case '\0': break; // optional hyphen, pictures, objects
                    default: sb.Append(ch); break;
                }
            }
            return sb.ToString();
        }

        static ushort U16(byte[] b, int o) => (ushort)(b[o] | b[o + 1] << 8);
        static uint U32(byte[] b, int o) => (uint)(b[o] | b[o + 1] << 8 | b[o + 2] << 16 | b[o + 3] << 24);

        /// <summary>Minimal reader for the Compound File Binary format (read-only, streams by name).</summary>
        sealed class CompoundFile
        {
            const uint EndOfChain = 0xFFFFFFFE;
            readonly byte[] f;
            readonly int sectorSize, miniSectorSize;
            readonly uint miniCutoff;
            readonly uint[] fat, miniFat;
            readonly List<(string Name, int Type, uint Start, long Size)> entries = new List<(string, int, uint, long)>();
            byte[] miniStream;

            public CompoundFile(byte[] file)
            {
                f = file;
                if (U32(f, 0) != 0xE011CFD0 || U32(f, 4) != 0xE11AB1A1) throw new InvalidDataException("Not a compound file");
                sectorSize = 1 << U16(f, 0x1E);
                miniSectorSize = 1 << U16(f, 0x20);
                uint fatCount = U32(f, 0x2C), firstDir = U32(f, 0x30);
                miniCutoff = U32(f, 0x38);
                uint firstMiniFat = U32(f, 0x3C), firstDifat = U32(f, 0x44);

                // FAT sector list: 109 entries in the header, then the DIFAT chain.
                var fatSectors = new List<uint>();
                for (int i = 0; i < 109 && fatSectors.Count < fatCount; i++) fatSectors.Add(U32(f, 0x4C + i * 4));
                uint difat = firstDifat;
                int per = sectorSize / 4 - 1, guard = 0;
                while (fatSectors.Count < fatCount && difat < EndOfChain - 1 && guard++ < 100000)
                {
                    int o = Offset(difat);
                    for (int i = 0; i < per && fatSectors.Count < fatCount; i++) fatSectors.Add(U32(f, o + i * 4));
                    difat = U32(f, o + per * 4);
                }

                var fatList = new List<uint>();
                foreach (var s in fatSectors)
                {
                    int o = Offset(s);
                    for (int i = 0; i < sectorSize / 4; i++) fatList.Add(U32(f, o + i * 4));
                }
                fat = fatList.ToArray();

                byte[] mf = ReadChain(firstMiniFat, -1);
                miniFat = new uint[mf.Length / 4];
                for (int i = 0; i < miniFat.Length; i++) miniFat[i] = U32(mf, i * 4);

                byte[] dir = ReadChain(firstDir, -1);
                for (int o = 0; o + 128 <= dir.Length; o += 128)
                {
                    int nameLen = U16(dir, o + 64);
                    string name = nameLen >= 2 ? Encoding.Unicode.GetString(dir, o, Math.Min(64, nameLen) - 2) : "";
                    long size = U32(dir, o + 120);
                    if (sectorSize == 4096) size |= (long)U32(dir, o + 124) << 32;
                    entries.Add((name, dir[o + 66], U32(dir, o + 116), size));
                }
            }

            int Offset(uint sector)
            {
                long o = (sector + 1L) * sectorSize;
                if (o < 0 || o + sectorSize > f.Length) throw new InvalidDataException("Bad sector");
                return (int)o;
            }

            byte[] ReadChain(uint start, long size)
            {
                var ms = new MemoryStream();
                uint s = start;
                int guard = 0;
                // Stops at the end-of-chain marker, at an invalid sector, or on a loop in a damaged file.
                while (s < fat.Length && guard++ <= fat.Length)
                {
                    ms.Write(f, Offset(s), sectorSize);
                    s = fat[s];
                }
                var data = ms.ToArray();
                if (size >= 0 && size < data.Length) Array.Resize(ref data, (int)size);
                return data;
            }

            public byte[] ReadStream(string name)
            {
                foreach (var e in entries)
                {
                    if (e.Type != 2 || !string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (e.Size >= miniCutoff) return ReadChain(e.Start, e.Size);

                    // Small stream: stored in 64-byte mini sectors inside the root entry's stream.
                    if (miniStream == null)
                    {
                        var root = entries.Find(x => x.Type == 5);
                        miniStream = ReadChain(root.Start, root.Size);
                    }
                    var ms = new MemoryStream();
                    uint s = e.Start;
                    int guard = 0;
                    while (s != EndOfChain && s < miniFat.Length && ms.Length < e.Size && guard++ < miniFat.Length + 1)
                    {
                        long o = (long)s * miniSectorSize;
                        if (o + miniSectorSize > miniStream.Length) break;
                        ms.Write(miniStream, (int)o, miniSectorSize);
                        s = miniFat[s];
                    }
                    var data = ms.ToArray();
                    if (e.Size < data.Length) Array.Resize(ref data, (int)e.Size);
                    return data;
                }
                return null;
            }
        }
    }
}
