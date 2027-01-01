using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading;

// One temporary, seekable ZIP per sharing session. Never materialize the
// library as a browser Blob. A closed server also closes the delete-on-close handle.
sealed partial class TabletServer
{
    const string ArchivePath = "/archive/IDW-Library.zip";
    readonly object archiveLock = new object();
    readonly string archiveCookie = "idwzip=" + Convert.ToBase64String(RandomBytes(24)).Replace('+', '-').Replace('/', '_');
    FileStream archive;
    Timer archiveExpiry;
    volatile int packaged;
    int readers;
    bool building, failedExport;

    void CloseArchive()
    {
        lock (archiveLock)
        {
            archiveExpiry?.Dispose();
            archiveExpiry = null;
            archive?.Dispose();
            archive = null;
        }
    }

    void TouchArchive()
    {
        if (archiveExpiry == null)
            archiveExpiry = new Timer(_ =>
            {
                lock (archiveLock)
                {
                    if (readers == 0) CloseArchive();
                    else TouchArchive();
                }
            }, null, Timeout.Infinite, Timeout.Infinite);
        archiveExpiry.Change(TimeSpan.FromMinutes(30), Timeout.InfiniteTimeSpan);
    }

    void BuildArchive(object unused)
    {
        FileStream file = null;
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "IDW-" + Guid.NewGuid().ToString("N") + ".tmp");
            file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete,
                262144, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
            LibraryZip.Write(file, catalog, pages.Length, n =>
            {
                if (stopped) throw new OperationCanceledException();
                renders.Wait();
                try { return RenderTabletPage(n, false); }
                finally { renders.Release(); }
            }, n => packaged = n);
            file.Flush();
            lock (archiveLock)
            {
                if (stopped) return;
                archive = file;
                file = null;
                TouchArchive();
            }
        }
        catch (Exception) { lock (archiveLock) failedExport = true; }
        finally
        {
            file?.Dispose();
            lock (archiveLock) building = false;
        }
    }

    // Called only with a valid reader bearer token. The native Safari download
    // uses its own HttpOnly cookie, scoped to just the attachment URL.
    void ArchiveStatus(NetworkStream stream, bool start)
    {
        string state, cookie = null;
        long size;
        int progress;
        lock (archiveLock)
        {
            if (stopped) return;
            if (start && archive == null && !building)
            {
                packaged = 0;
                failedExport = false;
                building = true;
                ThreadPool.QueueUserWorkItem(BuildArchive);
            }
            if (archive != null)
            {
                TouchArchive();
                cookie = archiveCookie + "; Path=/archive/; HttpOnly; SameSite=Strict; Max-Age=14400";
            }
            state = archive != null ? "ready" : building ? "building" : failedExport ? "error" : "expired";
            size = archive?.Length ?? 0;
            progress = packaged;
        }
        string body = string.Format(CultureInfo.InvariantCulture,
            "{{\"state\":\"{0}\",\"pages\":{1},\"size\":{2}}}", state, progress, size);
        Reply(stream, "200 OK", "application/json", Encoding.UTF8.GetBytes(body), cookie);
    }

    internal static bool ZipRange(string range, long size, out long start, out long end)
    {
        start = 0;
        end = size - 1;
        if (range == null) return true;
        if (size <= 0 || !range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        var fields = range.Substring(6).Split('-');
        if (fields.Length != 2) return false;
        bool Number(string s, out long value) => long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        if (fields[0].Length == 0)
        {
            if (!Number(fields[1], out long last) || last == 0) return false;
            start = Math.Max(size - last, 0);
            return true;
        }
        if (!Number(fields[0], out start) || start >= size) return false;
        if (fields[1].Length != 0)
        {
            if (!Number(fields[1], out long tail) || tail < start) return false;
            end = Math.Min(end, tail);
        }
        return true;
    }

    void SendArchive(NetworkStream stream, Dictionary<string,string> headers, bool head)
    {
        if (!headers.TryGetValue("Cookie", out string cookies) ||
            !Array.Exists(cookies.Split(';'), part => part.Trim() == archiveCookie))
        { Reply(stream, "401 Unauthorized"); return; }

        FileStream input = null;
        lock (archiveLock)
        {
            if (!stopped && archive != null && readers < 3)
            {
                input = new FileStream(archive.Name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    131072, FileOptions.SequentialScan);
                readers++;
            }
        }
        if (input == null) { Reply(stream, "503 Unavailable"); return; }
        try
        {
            void Header(string value)
            {
                var bytes = Encoding.ASCII.GetBytes(value);
                stream.Write(bytes, 0, bytes.Length);
            }
            long length = input.Length;
            string tag = "\"" + Path.GetFileNameWithoutExtension(input.Name) + "\"";
            headers.TryGetValue("Range", out string range);
            if (head || headers.TryGetValue("If-Range", out string test) && test != tag) range = null;
            if (!ZipRange(range, length, out long start, out long end))
            {
                Header("HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */" +
                    length + "\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                return;
            }
            long left = end - start + 1;
            string status = range == null ? "200 OK\r\n" : "206 Partial Content\r\nContent-Range: bytes " +
                start + "-" + end + "/" + length + "\r\n";
            Header("HTTP/1.1 " + status + "Content-Type: application/zip\r\nContent-Disposition: attachment; filename=\"IDW-Library.zip\"\r\n" +
                "Cache-Control: private, no-store\r\nAccept-Ranges: bytes\r\nETag: " + tag + "\r\nContent-Length: " + left +
                "\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n");
            if (head) return;
            input.Position = start;
            var buffer = new byte[131072];
            while (!stopped && left > 0)
            {
                int n = input.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                if (n == 0) break;
                stream.Write(buffer, 0, n);
                left -= n;
            }
        }
        finally
        {
            input.Dispose();
            lock (archiveLock)
            {
                readers--;
                if (!stopped) TouchArchive();
            }
        }
    }
}
