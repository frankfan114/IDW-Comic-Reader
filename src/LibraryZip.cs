using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

// Stored ZIP entries keep JPEGs directly sliceable in Safari. Each entry is
// small, but its absolute offset and the whole library can exceed 4 GiB.
internal static class LibraryZip
{
    sealed class Entry
    {
        public byte[] Name;
        public long Offset;
        public uint Checksum, Size;
        public long Start => Offset + 30 + Name.Length;
    }

    static readonly uint[] CrcTable = Table();
    static uint[] Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int i = 0; i < 8; i++) c = (c >> 1) ^ ((c & 1) == 0 ? 0 : 0xEDB88320u);
            table[n] = c;
        }
        return table;
    }

    static uint Crc(byte[] bytes)
    {
        uint c = uint.MaxValue;
        var lookup = CrcTable;
        foreach (byte b in bytes) c = lookup[(byte)(c ^ b)] ^ (c >> 8);
        return ~c;
    }

    static void Common(BinaryWriter w, Entry entry, bool wide)
    {
        w.Write((ushort)(wide ? 45 : 20));
        w.Write((ushort)0); // ASCII names
        w.Write((ushort)0); // stored
        w.Write((ushort)0);
        w.Write((ushort)33); // 1980-01-01
        w.Write(entry.Checksum);
        w.Write(entry.Size);
        w.Write(entry.Size);
        w.Write((ushort)entry.Name.Length);
        w.Write((ushort)(wide ? 12 : 0));
    }

    static Entry Add(BinaryWriter w, string name, byte[] bytes)
    {
        var entry = new Entry { Name = Encoding.ASCII.GetBytes(name),
            Offset = w.BaseStream.Position, Checksum = Crc(bytes), Size = (uint)bytes.Length };
        w.Write(0x04034b50u);
        Common(w, entry, false);
        w.Write(entry.Name);
        w.Write(bytes);
        return entry;
    }

    static void DirectoryEntry(BinaryWriter w, Entry entry)
    {
        bool wide = entry.Offset >= uint.MaxValue;
        w.Write(0x02014b50u);
        w.Write((ushort)45);
        Common(w, entry, wide);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write((ushort)0);
        w.Write(0u);
        w.Write(wide ? uint.MaxValue : (uint)entry.Offset);
        w.Write(entry.Name);
        if (wide)
        {
            w.Write((ushort)1);
            w.Write((ushort)8);
            w.Write(entry.Offset);
        }
    }

    static void Finish(BinaryWriter w, List<Entry> entries, Entry index)
    {
        long start = w.BaseStream.Position;
        foreach (var entry in entries) DirectoryEntry(w, entry);
        long end = w.BaseStream.Position;
        long size = end - start;
        if (start >= uint.MaxValue || size >= uint.MaxValue || entries.Count >= ushort.MaxValue)
        {
            w.Write(0x06064b50u);
            w.Write(44L);
            w.Write((ushort)45);
            w.Write((ushort)45);
            w.Write(0L);
            w.Write((long)entries.Count);
            w.Write((long)entries.Count);
            w.Write(size);
            w.Write(start);
            w.Write(0x07064b50u);
            w.Write(0u);
            w.Write(end);
            w.Write(1u);
        }
        w.Write(0x06054b50u);
        w.Write(0u);
        ushort count = (ushort)Math.Min(entries.Count, ushort.MaxValue);
        w.Write(count);
        w.Write(count);
        w.Write((uint)Math.Min(size, uint.MaxValue));
        w.Write((uint)Math.Min(start, uint.MaxValue));
        // Fixed-width locator in the standard ZIP comment. No file scanning on open.
        string locator = string.Format(CultureInfo.InvariantCulture,
            "IDWREAD1{0:X16}{1:X8}{2:X8}", index.Start, index.Size, index.Checksum);
        w.Write((ushort)locator.Length);
        w.Write(Encoding.ASCII.GetBytes(locator));
    }

    internal static void Write(Stream output, byte[] catalog, int count, Func<int, byte[]> read,
        Action<int> progress)
    {
        if (count < 1 || count > 1000000) throw new InvalidDataException();
        var entries = new List<Entry>(count + 1);
        using (var writer = new BinaryWriter(output, Encoding.UTF8, true))
        {
            var json = new StringBuilder("{\"book\":").Append(Encoding.UTF8.GetString(catalog)).Append(",\"pages\":[");
            for (int n = 0; n < count; n++)
            {
                var image = read(n);
                if (image == null || image.Length < 4 || image[0] != 255 || image[1] != 216 ||
                    image[image.Length - 2] != 255 || image[image.Length - 1] != 217)
                    throw new InvalidDataException();
                var entry = Add(writer, "pages/" + (n + 1).ToString("D7", CultureInfo.InvariantCulture) + ".jpg", image);
                entries.Add(entry);
                if (n > 0) json.Append(',');
                json.AppendFormat(CultureInfo.InvariantCulture, "[{0},{1},{2}]", entry.Start, entry.Size, entry.Checksum);
                progress(n + 1);
            }
            byte[] bytes = Encoding.UTF8.GetBytes(json.Append("]}").ToString());
            if (bytes.Length > 64 * 1024 * 1024) throw new InvalidDataException();
            var index = Add(writer, "idw-library.json", bytes);
            entries.Add(index);
            Finish(writer, entries, index);
        }
    }
}
