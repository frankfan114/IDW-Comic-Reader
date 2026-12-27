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
    public static IEnumerable<TabletNetwork> Available()
    {
        var adapters = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                   (n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 || n.NetworkInterfaceType == NetworkInterfaceType.Ethernet))
            .OrderByDescending(n => n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            .ThenByDescending(n => n.GetIPProperties().GatewayAddresses.Count);
        foreach (var adapter in adapters)
            foreach (var addr in adapter.GetIPProperties().UnicastAddresses)
                if (Private(addr.Address) && addr.IPv4Mask != null && !addr.IPv4Mask.Equals(IPAddress.Any))
                    yield return new TabletNetwork(addr.Address, addr.IPv4Mask, adapter.Name);
    }
}

// Book content is read-only. Only the shared page index can change.
// Bind to a single adapter without reserving a system-wide HTTP namespace.
sealed class TabletServer : IDisposable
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

    public TabletServer(TabletNetwork network, Book book, int position, int port = DefaultPort,
        Func<TabletServer, int, long, bool> changePage = null)
    {
        this.network = network;
        this.position = position;
        this.changePage = changePage;
        pages = book.Pages.ToArray();
        using (var htmlFile = Assembly.GetExecutingAssembly().GetManifestResourceStream("Tablet.html"))
        using (var input = new StreamReader(htmlFile))
            html = Encoding.UTF8.GetBytes(input.ReadToEnd());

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
        catalog = Encoding.UTF8.GetBytes(json.Serialize(new { id, name = book.Name, count = pages.Length, parts }));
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
                if (request.Length != 3 || (request[0] != "GET" && !(request[0] == "POST" && request[1] == "/sync")) || request[2] != "HTTP/1.1")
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
                if (path == "/sync" && request[0] == "POST") Move(stream, headers);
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
                        image = preview ? null : TabletJpeg.Read(pages[page]);
                        if (image == null)
                        {
                            var jpeg = new JpegBitmapEncoder { QualityLevel = preview ? 78 : 93 };
                            jpeg.Frames.Add(BitmapFrame.Create(pages[page].Load(preview ? 768 : 0)));
                            using (var data = new MemoryStream()) { jpeg.Save(data); image = data.ToArray(); }
                        }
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
    static void Reply(Stream stream, string status, string type = "text/plain", byte[] body = null)
    {
        string headers = "HTTP/1.1 " + status + "\r\nContent-Type: " + type + "\r\nContent-Length: " +
            (body?.Length ?? 0) + "\r\nConnection: close\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n" +
            "X-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\n" +
            "Content-Security-Policy: default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; " +
            "img-src blob: data:; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\n\r\n";
        byte[] head = Encoding.ASCII.GetBytes(headers);
        stream.Write(head, 0, head.Length);
        if (body != null) stream.Write(body, 0, body.Length);
    }
}
