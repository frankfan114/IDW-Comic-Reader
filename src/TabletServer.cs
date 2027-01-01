using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

sealed class TabletNetwork
{
    public readonly IPAddress Address;
    readonly IPAddress mask;
    readonly string name;
    internal TabletNetwork(IPAddress local, IPAddress mask, string name)
    {
        Address = local;
        this.mask = mask;
        this.name = name;
    }
    public override string ToString() => name + "   ·   " + Address;

    static bool Private(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168;
    }
    public bool Contains(IPAddress remote)
    {
        if (IPAddress.IsLoopback(Address)) return remote.Equals(Address);
        if (!Private(remote) || !Private(Address)) return false;
        var a = Address.GetAddressBytes();
        var b = remote.GetAddressBytes();
        var m = mask.GetAddressBytes();
        for (int i = 0; i < 4; i++)
            if ((a[i] & m[i]) != (b[i] & m[i])) return false;
        return true;
    }
    public string TrustKey { get; private set; }
    static Dictionary<Guid,string> Profiles()
    {
        var result = new Dictionary<Guid,string>();
        try
        {
            foreach (var profile in Windows.Networking.Connectivity.NetworkInformation.GetConnectionProfiles())
            {
                if (profile.GetNetworkConnectivityLevel() == Windows.Networking.Connectivity.NetworkConnectivityLevel.None)
                    continue;
                var adapter = profile.NetworkAdapter;
                if (adapter == null || adapter.NetworkItem == null || adapter.NetworkItem.NetworkId == Guid.Empty ||
                    string.IsNullOrWhiteSpace(profile.ProfileName)) continue;
                result[adapter.NetworkAdapterId] = adapter.NetworkItem.NetworkId + "|" + profile.ProfileName;
            }
        }
        catch (Exception) { result.Clear(); } // Manual sharing still works without a profile.
        return result;
    }
    internal static string Identity(Guid adapter, string profile, IPAddress address, IPAddress mask) =>
        TabletDevices.Fingerprint(adapter + "|" + profile + "|" + address + "|" + mask);

    public static IEnumerable<TabletNetwork> Available()
    {
        var profiles = Profiles();
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                   (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet))
            .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            .ThenByDescending(n => n.GetIPProperties().GatewayAddresses.Count);
        foreach (var adapter in adapters)
            foreach (var addr in adapter.GetIPProperties().UnicastAddresses)
                if (Private(addr.Address) && addr.IPv4Mask != null && !addr.IPv4Mask.Equals(IPAddress.Any))
                {
                    var nic = new TabletNetwork(addr.Address, addr.IPv4Mask, adapter.Name);
                    if (Guid.TryParse(adapter.Id, out var id) && profiles.TryGetValue(id, out string profile))
                        nic.TrustKey = Identity(id, profile, addr.Address, addr.IPv4Mask);
                    yield return nic;
                }
    }
}

// Book content is read-only. Only the shared page index can change.
// Bind to a single adapter without reserving a system-wide HTTP namespace.
sealed partial class TabletServer : IDisposable
{
    public const int DefaultPort = 8765;
    readonly TabletNetwork network;
    readonly TcpListener listener;
    readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
    readonly SemaphoreSlim renders = new SemaphoreSlim(2);
    readonly PageRef[] pages;
    readonly byte[] html, catalog;
    readonly string host;
    readonly string token = Convert.ToBase64String(RandomBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public readonly string Pin = (BitConverter.ToUInt32(RandomBytes(4), 0) % 100000000).ToString("D8", CultureInfo.InvariantCulture);
    public string Url => "http://" + host + "/";
    public string QrUrl => Url + "#" + token;
    volatile bool stopped;
    int failures;
    DateTime retry;
    static byte[] RandomBytes(int count)
    {
        byte[] result = new byte[count];
        using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(result);
        return result;
    }

    // Updates are conditional on the revision last seen by this browser.
    // A delayed packet or a tab waking up cannot replace a newer bookmark.
    readonly object progressLock = new object();
    readonly Func<TabletServer, int, long, bool> changePage;
    int position;
    long revision;

    public bool Publish(int page, long? expected = null)
    {
        lock (progressLock)
        {
            if (stopped || page < 0 || page >= pages.Length || (expected.HasValue && expected != revision)) return false;
            if (position != page)
            {
                position = page;
                revision++;
            }
            return true;
        }
    }

    byte[] Progress(bool legacy = false)
    {
        lock (progressLock)
        {
            var page = position.ToString(CultureInfo.InvariantCulture);
            return Encoding.ASCII.GetBytes(legacy ? page : "{\"page\":" + page +
                ",\"revision\":" + revision.ToString(CultureInfo.InvariantCulture) + "}");
        }
    }

    void Move(NetworkStream stream, Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("X-Reader-Page", out var rawPage) ||
            !int.TryParse(rawPage, NumberStyles.None, CultureInfo.InvariantCulture, out int page) || page < 0 || page >= pages.Length ||
            !headers.TryGetValue("X-Reader-Revision", out var rawRevision) ||
            !long.TryParse(rawRevision, NumberStyles.None, CultureInfo.InvariantCulture, out long expected))
        { Reply(stream, "400 Bad Request"); return; }
        bool accepted = changePage == null ? Publish(page, expected) : changePage(this, page, expected);
        Reply(stream, accepted ? "200 OK" : "409 Conflict", "application/json", Progress());
    }

    // Invalidate stored pages when the reading order or source files change.
    // Only the opaque edition identifier and aggregate size leave the computer.
    static (string Edition, long Bytes) OfflineInfo(PageRef[] pages, string id)
    {
        var names = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;
        var stamp = new StringBuilder(id);
        foreach (var page in pages)
        {
            if (!names.TryGetValue(page.PathName, out var file))
            {
                try
                {
                    file = new FileInfo(Book.LongPath(page.PathName));
                    if (!file.Exists) return (null, 0);
                    bytes += file.Length;
                    stamp.Append('|').Append(file.Length).Append(':').Append(file.LastWriteTimeUtc.Ticks);
                    names.Add(page.PathName, file);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
                { return (null, 0); }
            }
            stamp.Append('\n').Append(page.PathName).Append('|').Append(page.Entry).Append('|').Append(page.PdfIndex);
        }
        return (TabletDevices.Fingerprint(stamp.ToString()), bytes);
    }

    public TabletServer(TabletNetwork network, Book book, int position, int port = DefaultPort,
        Func<TabletServer, int, long, bool> changePage = null)
    {
        this.network = network;
        this.position = position;
        this.changePage = changePage;
        pages = book.Pages.ToArray();
        using (var htmlFile = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tablet.html"))
        using (var input = new StreamReader(htmlFile))
        using (var offline = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("TabletOffline.js")))
            html = Encoding.UTF8.GetBytes(input.ReadToEnd().Replace("/* Offline module */", offline.ReadToEnd()));

        var parts = book.Parts.Select(p => new
        {
            title = p.Title, start = p.Start, end = p.End,
            series = p.Node?.Series, serial = p.Node?.Serial,
            era = p.Node?.Moment.Era.Name, moment = p.Node?.Moment.Name, lane = p.Node?.Kind
        }).ToArray();
        var json = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        string id;
        using (var sha = SHA256.Create())
            id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(book.Location))).Replace("-", "").Substring(0, 24);
        var (edition, sourceBytes) = OfflineInfo(pages, id);
        catalog = Encoding.UTF8.GetBytes(json.Serialize(new { id, edition, sourceBytes, position, name = book.Name, count = pages.Length, parts }));
        listener = new TcpListener(network.Address, port) { ExclusiveAddressUse = true };
        try
        {
            listener.Start(12);
            host = listener.LocalEndpoint.ToString();
            listener.BeginAcceptTcpClient(Accept, null);
        }
        catch { listener.Stop(); throw; }
    }

    void Accept(IAsyncResult pending)
    {
        TcpClient client = null;
        try
        {
            client = listener.EndAcceptTcpClient(pending);
            lock (clients)
            {
                if (stopped || clients.Count >= 16 || !network.Contains(((IPEndPoint)client.Client.RemoteEndPoint).Address))
                    client.Close();
                else
                {
                    clients.Add(client);
                    ThreadPool.QueueUserWorkItem(Serve, client);
                }
            }
        }
        catch (SocketException) { client?.Close(); }
        catch (InvalidOperationException) { client?.Close(); }
        lock (clients)
        {
            if (!stopped)
            {
                try { listener.BeginAcceptTcpClient(Accept, null); }
                catch (SocketException) { Dispose(); }
            }
        }
    }

    public void Dispose()
    {
        lock (clients)
        {
            if (stopped) return;
            stopped = true;
            listener.Stop();
            foreach (var client in clients) client.Close();
            CloseArchive();
        }
    }

    static string[] Headers(NetworkStream stream)
    {
        // One bounded request per connection, no request body or pipelining.
        var buffer = new byte[8192];
        int total = 0;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (total < buffer.Length && watch.ElapsedMilliseconds < 5000)
        {
            int n = stream.Read(buffer, total, buffer.Length - total);
            if (n == 0) break;
            int start = Math.Max(0, total - 3);
            total += n;
            for (int i = start; i + 3 < total; i++)
                if (buffer[i] == 13 && buffer[i + 1] == 10 && buffer[i + 2] == 13 && buffer[i + 3] == 10)
                    return Encoding.ASCII.GetString(buffer, 0, i).Split(new[] { "\r\n" }, StringSplitOptions.None);
        }
        return null;
    }

    public volatile TabletDevices Devices;
    static bool DevicePath(string path) => path == "/device/remember" || path == "/device/resume" || path == "/device/forget";
    void Device(NetworkStream stream, string path, Dictionary<string, string> headers)
    {
        if (!headers.TryGetValue("Origin", out var origin) || origin != "http://" + host ||
            !headers.TryGetValue("X-Reader-Device", out var flag) || flag != "1")
        { Reply(stream, "403 Forbidden"); return; }
        if (path == "/device/remember" && (!headers.TryGetValue("Authorization", out var auth) || auth != "Bearer " + token))
        { Reply(stream, "401 Unauthorized"); return; }
        headers.TryGetValue("Cookie", out var existing);
        string updated;
        try
        {
            lock (clients)
            {
                if (stopped) return;
                updated = Devices?.Update(path.Substring("/device/".Length), existing);
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        { Reply(stream, "503 Unavailable"); return; }
        if (updated == null) { Reply(stream, "204 No Content"); return; }
        Reply(stream, "200 OK", "text/plain", path == "/device/resume" ? Encoding.ASCII.GetBytes(token) : null, updated);
    }

    void Serve(object state)
    {
        var client = (TcpClient)state;
        try
        {
            lock (clients)
            {
                if (stopped) return;
                client.NoDelay = true;
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 15000;
            }
            using (NetworkStream stream = client.GetStream())
            {
                var lines = Headers(stream);
                if (lines == null || stopped) return;
                var request = lines[0].Split(' ');
                if (request.Length != 3 || (request[0] != "GET" && !(request[0] == "HEAD" && request[1] == ArchivePath) && !(request[0] == "POST" && (request[1] == "/sync" || request[1] == "/archive/prepare" || DevicePath(request[1])))) || request[2] != "HTTP/1.1")
                { Reply(stream, "400 Bad Request"); return; }
                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in lines.Skip(1))
                {
                    int colon = line.IndexOf(':');
                    if (colon < 1) return;
                    var key = line.Substring(0, colon);
                    if (headers.ContainsKey(key)) return;
                    headers.Add(key, line.Substring(colon + 1).Trim());
                }
                if (!headers.TryGetValue("Host", out var name) || name != host ||
                    headers.TryGetValue("Origin", out var origin) && origin != "http://" + host)
                { Reply(stream, "403 Forbidden"); return; }
                if (headers.ContainsKey("Transfer-Encoding") ||
                    (headers.TryGetValue("Content-Length", out var length) && length != "0"))
                { Reply(stream, "400 Bad Request"); return; }
                string path = request[1];
                if (path == ArchivePath) { SendArchive(stream, headers, request[0] == "HEAD"); return; }
                if (DevicePath(path))
                {
                    if (request[0] == "POST") Device(stream, path, headers);
                    else Reply(stream, "405 Method Not Allowed");
                    return;
                }
                if (path == "/") { Reply(stream, "200 OK", "text/html; charset=utf-8", html); return; }
                if (path == "/pair")
                {
                    headers.TryGetValue("X-Pair-Code", out var pin);
                    string status = Pair(pin);
                    Reply(stream, status, "text/plain", status == "200 OK" ? Encoding.ASCII.GetBytes(token) : null);
                    return;
                }
                if (!headers.TryGetValue("Authorization", out var auth) || auth != "Bearer " + token)
                { Reply(stream, "401 Unauthorized"); return; }
                bool preview = path.StartsWith("/preview/", StringComparison.Ordinal);
                if (path == "/archive/prepare") ArchiveStatus(stream, request[0] == "POST");
                else if (path == "/sync" && request[0] == "POST") Move(stream, headers);
                else if (path == "/sync") Reply(stream, "200 OK", "application/json", Progress());
                else if (path == "/book") Reply(stream, "200 OK", "application/json; charset=utf-8", catalog);
                else if (path == "/position")
                    Reply(stream, "200 OK", "application/json", Progress(true));
                else if ((preview || path.StartsWith("/page/", StringComparison.Ordinal)) &&
                    int.TryParse(path.Substring(preview ? 9 : 6), NumberStyles.None, CultureInfo.InvariantCulture, out int page) &&
                    page >= 0 && page < pages.Length)
                {
                    if (!renders.Wait(3000)) { Reply(stream, "503 Busy"); return; }
                    byte[] image;
                    try
                    {
                        if (stopped) return;
                        image = RenderTabletPage(page, preview);
                    }
                    catch (Exception) { Reply(stream, "500 Page Unavailable"); return; }
                    finally { renders.Release(); }
                    if (!stopped) Reply(stream, "200 OK", "image/jpeg", image);
                }
                else Reply(stream, "404 Not Found");
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
        catch (InvalidOperationException) { }
        finally
        {
            client.Close();
            lock (clients) clients.Remove(client);
        }
    }

    byte[] RenderTabletPage(int page, bool preview)
    {
        var image = preview ? null : TabletJpeg.Read(pages[page]);
        if (image != null) return image;
        var jpeg = new JpegBitmapEncoder { QualityLevel = preview ? 78 : 93 };
        jpeg.Frames.Add(BitmapFrame.Create(pages[page].Load(preview ? 768 : 0)));
        using (var data = new MemoryStream()) { jpeg.Save(data); return data.ToArray(); }
    }

    string Pair(string pin)
    {
        lock (clients)
        {
            if (DateTime.UtcNow < retry) return "429 Too Many Requests";
            if (pin == Pin) { failures = 0; return "200 OK"; }
            if (++failures >= 5)
            {
                failures = 0;
                retry = DateTime.UtcNow.AddMinutes(1);
                return "429 Too Many Requests";
            }
            return "401 Unauthorized";
        }
    }
    static void Reply(Stream stream, string status, string type = "text/plain", byte[] body = null, string cookie = null)
    {
        string headers = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " +
            (body?.Length ?? 0) + "\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
            (cookie == null ? "" : "Set-Cookie: " + cookie + "\r\n") +
            "X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
            "img-src blob: data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\n\r\n";
        byte[] head = Encoding.ASCII.GetBytes(headers);
        stream.Write(head, 0, head.Length);
        if (body != null) stream.Write(body, 0, body.Length);
    }
}
