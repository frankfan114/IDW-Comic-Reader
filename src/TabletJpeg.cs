using System;
using System.IO;

// Keep the compressed scans of ordinary JPEG pages. Strip APP/COM segments
// (EXIF, embedded thumbnails, etc.) and stop at EOI instead of serving a file.
// Unrecognized formats use the existing image decoder and encoder.
static class TabletJpeg
{
    public static byte[] Read(PageRef page)
    {
        if (page.PdfIndex >= 0 || page.Entry >= 0) return null;
        string ext = Path.GetExtension(page.PathName);
        if (!string.Equals(ext, ".jpg", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(ext, ".jpeg", StringComparison.OrdinalIgnoreCase)) return null;
        string path = Book.LongPath(page.PathName);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            if (stream.Length < 4 || stream.Length > 24 * 1024 * 1024) return null;
            byte[] bytes = new byte[(int)stream.Length];
            for (int n = 0; n < bytes.Length;)
            {
                int read = stream.Read(bytes, n, bytes.Length - n);
                if (read == 0) return null;
                n += read;
            }
            return StripMetadata(bytes);
        }
    }

    internal static byte[] StripMetadata(byte[] bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 255 || bytes[1] != 0xD8) return null;
        int cursor = 2, written = 2;
        bool frame = false, scan = false;
        while (cursor < bytes.Length)
        {
            if (bytes[cursor] != 255) return null;
            while (cursor < bytes.Length && bytes[cursor] == 255) cursor++;
            if (cursor >= bytes.Length) return null;
            int marker = bytes[cursor++];
            if (marker == 0xD9)
            {
                if (!scan) return null;
                bytes[written++] = 255;
                bytes[written++] = 0xD9;
                if (written != bytes.Length) Array.Resize(ref bytes, written);
                return bytes;
            }
            if (cursor + 2 > bytes.Length) return null;
            int length = (bytes[cursor] << 8) | bytes[cursor + 1];
            if (length < 2 || length > bytes.Length - cursor) return null;
            int begin = cursor - 2;
            cursor += length;
            if (marker == 0xFE || marker >= 0xE0 && marker <= 0xEF) continue;
            if (marker == 0xC0 || marker == 0xC2)
            {
                if (frame || length < 11 || bytes[begin + 4] != 8) return null;
                int channels = bytes[begin + 9];
                if ((channels != 1 && channels != 3) || length != 8 + 3 * channels) return null;
                frame = true;
            }
            else if (marker == 0xDA)
            {
                if (!frame || length < 8) return null;
                scan = true;
                // Stuffed bytes and restart markers are part of this scan.
                // Progressive JPEGs have several scans interleaved with tables.
                while (cursor < bytes.Length)
                {
                    int next = Array.IndexOf(bytes, (byte)255, cursor);
                    if (next < 0 || next + 1 >= bytes.Length) return null;
                    int tag = bytes[next + 1];
                    cursor = next;
                    if (tag != 0 && (tag < 0xD0 || tag > 0xD7)) break;
                    cursor += 2;
                }
            }
            else if (marker != 0xDB && marker != 0xC4 && marker != 0xDD) return null;
            if (written != begin) Buffer.BlockCopy(bytes, begin, bytes, written, cursor - begin);
            written += cursor - begin;
        }
        return null;
    }
}
