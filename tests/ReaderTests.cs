using System;
using System.IO;
using System.Net;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Markup;
using System.Xml.Linq;
using System.IO.Compression;
using System.Collections.Generic;

static class ReaderTests
{
    static void Check(bool pass, string name)
    {
        if (!pass)
            throw new Exception("Failed: " + name);
    }
    static void CreatePng(string p)
    {
        var pixel = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { 55, 80, 115, 255 }, 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(pixel));
        using (var f = File.Create(p))
            encoder.Save(f);
    }
    static void CheckRememberedBrowser(Book book, string folder)
    {
        var loop = new TabletNetwork(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), "Test");
        var adapter = Guid.NewGuid();
        string first = TabletNetwork.Identity(adapter, "Home", loop.Address, IPAddress.Loopback);
        string away = TabletNetwork.Identity(adapter, "Guest", loop.Address, IPAddress.Loopback);
        Check(first != away && first == TabletNetwork.Identity(adapter, "Home", loop.Address, IPAddress.Loopback), "trusted profile identity");
        string file = Path.Combine(folder, "tablet-devices.txt");
        var cookies = new CookieContainer();
        string Request(TabletServer server, string action, int status, string auth = null, string origin = null)
        {
            var request = WebRequest.CreateHttp(server.Url + "device/" + action);
            request.Method = "POST";
            request.ContentLength = 0;
            request.Headers["Origin"] = origin ?? server.Url.TrimEnd('/');
            request.Headers["X-Reader-Device"] = "1";
            if (auth != null) request.Headers["Authorization"] = "Bearer " + auth;
            request.CookieContainer = cookies;
            request.Proxy = null;
            request.Timeout = 5000;
            HttpWebResponse response;
            try { response = (HttpWebResponse)request.GetResponse(); }
            catch (WebException ex) when (ex.Response != null) { response = (HttpWebResponse)ex.Response; }
            using (response)
            {
                Check((int)response.StatusCode == status, "device " + action);
                if (status == 200 && action == "remember")
                {
                    string set = response.Headers["Set-Cookie"];
                    Check(set != null && set.Contains("SameSite=Strict") && set.Contains("HttpOnly") &&
                        set.Contains("Max-Age=") && set.Contains("Path=/device/"), "remembered cookie lifetime and scope");
                }
                using var body = new StreamReader(response.GetResponseStream());
                return body.ReadToEnd();
            }
        }
        try
        {
            int port;
            string old;
            using (var server = new TabletServer(loop, book, 0, 0))
            {
                port = new Uri(server.Url).Port;
                old = server.QrUrl.Split('#')[1];
                Request(server, "remember", 204, old);
                server.Devices = new TabletDevices(folder, first);
                Request(server, "remember", 401);
                Request(server, "remember", 403, old, "http://example.invalid");
                Request(server, "resume", 204);
                Request(server, "remember", 200, old);
                Request(server, "remember", 200, old);
                Check(server.Devices.Count == 1, "same browser does not create duplicates");
                string secret = cookies.GetCookies(new Uri(server.Url + "device/resume"))["idw_device"].Value;
                Check(cookies.GetCookies(new Uri(server.Url + "book")).Count == 0, "credential restricted to device API");
                Check(!File.ReadAllText(file).Contains(secret) && !File.ReadAllText(file).Contains(old), "no raw credentials on disk");
            }
            using (var next = new TabletServer(loop, book, 0, port))
            {
                next.Devices = new TabletDevices(folder, away);
                Request(next, "resume", 204);
                next.Devices = new TabletDevices(folder, first);
                string current = Request(next, "resume", 200);
                Check(current != old && current == next.QrUrl.Split('#')[1], "new session after relaunch");
                Request(next, "forget", 200);
                Request(next, "resume", 204);
                Request(next, "remember", 200, current);
                next.Devices.Clear();
                Request(next, "resume", 204);
            }
            Console.WriteLine("Verified remembered browser, session rotation, network isolation and revocation");
        }
        finally { File.Delete(file); }
    }

    static void CheckTablet(Book book)
    {
        var local = new TabletNetwork(IPAddress.Parse("192.168.127.21"), IPAddress.Parse("255.255.255.0"), "Test");
        Check(local.Contains(IPAddress.Parse("192.168.127.8")) &&
              !local.Contains(IPAddress.Parse("192.168.126.8")) && !local.Contains(IPAddress.Loopback), "only selected subnet");
        var loop = new TabletNetwork(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), "Test");
        int pos = 0;
        using (var server = new TabletServer(loop, book, pos, 0))
        {
            byte[] Get(string path, int status, string token = null, string pin = null, string origin = null, int? page = null, long revision = 0)
            {
                var req = WebRequest.CreateHttp(server.Url + path);
                if (page.HasValue)
                {
                    req.Method = "POST";
                    req.ContentLength = 0;
                    req.Headers["X-Reader-Page"] = page.Value.ToString();
                    req.Headers["X-Reader-Revision"] = revision.ToString();
                }
                req.Proxy = null;
                req.Timeout = 6000;
                if (pin != null) req.Headers["X-Pair-Code"] = pin;
                if (token != null) req.Headers["Authorization"] = "Bearer " + token;
                if (origin != null) req.Headers["Origin"] = origin;
                HttpWebResponse response;
                try { response = (HttpWebResponse)req.GetResponse(); }
                catch (WebException e) when (e.Response != null) { response = (HttpWebResponse)e.Response; }
                using (response)
                using (var output = new MemoryStream())
                {
                    Check((int)response.StatusCode == status, "tablet status " + path);
                    Check(response.Headers["Cache-Control"] == "no-store", "tablet cache");
                    response.GetResponseStream().CopyTo(output);
                    return output.ToArray();
                }
            }
            string Text(byte[] bytes) => System.Text.Encoding.UTF8.GetString(bytes);
            var html = Text(Get("", 200));
            Check(html.Contains("平板") && !html.Contains(server.Pin) && !html.Contains(book.Location), "public pairing page");
            Get("book", 401);
            Get("page/0", 401, "invalid");
            Get("preview/0", 401);
            Get("pair", 401, pin: "wrong");
            var token = Text(Get("pair", 200, pin: server.Pin));
            Check(server.QrUrl == server.Url + "#" + token && token.Length == 22 && !html.Contains(token), "QR and manual access");
            Check(PairingQr.Draw(server.QrUrl).PixelWidth == 37, "offline QR");
            Get("book", 403, token, origin: "http://example.invalid");
            Get("preview/0", 403, token, origin: "http://example.invalid");
            string catalog = Text(Get("book", 200, token));
            Check(html.Contains("下载全部到 Safari") && html.Contains("downloadAll:true") &&
                  html.Contains("new URL('download.html',portableReader)") &&
                  html.Contains("if (!portable && !onlyChapter) return;"), "one-tap download with one full store");
            Check(html.Contains("↓ 存到文件") && html.Contains("IDW-Library.zip") &&
                html.Contains("files.html"), "native attachment download");
            Get("archive/prepare", 401);
            Get("archive/IDW-Library.zip", 401);
            Get("archive/IDW-Library.zip", 401, token);
            Check(TabletServer.ZipRange("bytes=4294967296-", 5000000000L, out long a, out long b) &&
                a == 4294967296L && b == 4999999999L, "64-bit range");
            Check(TabletServer.ZipRange("bytes=-62", 5000000000L, out a, out b) &&
                a == 4999999938L && b == 4999999999L, "ZIP suffix range");
            Check(!TabletServer.ZipRange("bytes=14-9", 15, out a, out b) &&
                !TabletServer.ZipRange("bytes=15-", 15, out a, out b) &&
                !TabletServer.ZipRange("bytes=1-2,3-4", 15, out a, out b), "invalid ranges");
            using (var pack = new MemoryStream())
            {
                LibraryZip.Write(pack, System.Text.Encoding.UTF8.GetBytes(catalog), 2, n => Get("page/" + n, 200, token), _ => { });
                pack.Position = 0;
                using (var z = new System.IO.Compression.ZipArchive(pack, System.IO.Compression.ZipArchiveMode.Read, true))
                    Check(z.Entries.Count == 3 && z.GetEntry("idw-library.json") != null &&
                          z.GetEntry("pages/0000002.jpg").Length > 0, "ZIP entries");
                Check(System.Text.Encoding.ASCII.GetString(pack.ToArray(), (int)pack.Length - 40, 8) == "IDWREAD1", "ZIP locator");
            }
            Check(catalog.Contains("\"edition\":\"") && catalog.Contains("\"sourceBytes\":") &&
                  html.Contains("indexedDB.open") && html.Contains("bookmarkKey()") && !html.Contains("/sync") &&
                  !html.Contains("/* Offline module */"), "offline catalog and client");
            Check(catalog.Contains(book.Parts[0].Title) && !catalog.Contains("IDWComicReader-Test-") &&
                  !catalog.Contains("archive.cbz") && !catalog.Contains("1.png"), "no source paths");
            pos = 1;
            server.Publish(pos);
            Check(Text(Get("position", 200, token)) == "1", "read current PC position");
            Get("sync", 401);
            Get("sync", 401, page: 0);
            Get("sync", 403, token, origin: "http://example.invalid", page: 2, revision: 1);
            Get("sync", 400, token, page: -1, revision: 1);
            Get("sync", 400, token, page: book.Count, revision: 1);
            Get("book", 400, token, page: 2, revision: 1);
            Check(Text(Get("sync", 200, token)) == "{\"page\":1,\"revision\":1}", "PC to tablet");
            Check(Text(Get("sync", 200, token, page: 5, revision: 1)) == "{\"page\":5,\"revision\":2}", "tablet to PC");
            Get("sync", 200, token, page: 5, revision: 2);
            Get("sync", 200, token, page: 0, revision: 2);
            Check(Text(Get("sync", 409, token, page: 3, revision: 2)) == "{\"page\":0,\"revision\":3}", "reject stale after rewind");
            server.Publish(4);
            Get("sync", 409, token, page: 2, revision: 3);
            Check(Text(Get("position", 200, token)) == "4", "desktop turn wins against stale browser");
            foreach (var path in new[] { "preview/-1", "preview/6", "preview/0?file=1", "page/-1", "page/6", "page/test.jpg", "page/0?file=1", "library.xml" })
                Get(path, 404, token);
            foreach (int index in new[] { 0, 4 })
            {
                var preview = Get("preview/" + index, 200, token);
                using (var stream = new MemoryStream(preview))
                    Check(PageRef.Decode(stream, 0).PixelWidth == 768, "fast preview of image or archive");
                var bytes = Get("page/" + index, 200, token);
                using (var stream = new MemoryStream(bytes))
                    Check(bytes[0] == 255 && bytes[1] == 216 && PageRef.Decode(stream, 0).PixelWidth == 1, "tablet JPEG from image or archive");
            }
            for (int i = 0; i < 5; i++) Get("pair", i < 4 ? 401 : 429, pin: "bad");
            Get("pair", 429, pin: server.Pin);
            Get("book", 200, token);
            server.Dispose();
            using (var next = new TabletServer(loop, book, pos, new Uri(server.Url).Port))
                Check(next.QrUrl != server.QrUrl, "stop, release port and renew key");
        }
        Console.WriteLine("Verified tablet pairing, subnet, origin, page bounds, folder/CBZ images and session renewal");
    }
    static void CheckJpeg(string tmp)
    {
        var bitmap = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr24, null, new byte[18], 9);
        var encoder = new JpegBitmapEncoder { QualityLevel = 85 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        byte[] original = stream.ToArray();
        var metadata = new byte[] { 255, 225, 0, 6, 69, 120, 105, 102, 255, 254, 0, 4, 65, 66 };
        var path = Path.Combine(tmp, "fast.jpg");
        try
        {
            File.WriteAllBytes(path, original.Take(2).Concat(metadata).Concat(original.Skip(2)).Concat(metadata).ToArray());
            var image = TabletJpeg.Read(new PageRef { PathName = path });
            var clean = TabletJpeg.StripMetadata((byte[])original.Clone());
            Check(image != null && image.SequenceEqual(clean), "JPEG metadata and trailing data removed");
            using var decoded = new MemoryStream(image);
            Check(PageRef.Decode(decoded, 0).PixelWidth == 3, "JPEG scan remains decodable");
            Check(TabletJpeg.Read(new PageRef { Entry = 1, PathName = path }) == null, "archive uses decoder");
            Check(TabletJpeg.Read(new PageRef { PdfIndex = 0, PathName = path }) == null, "PDF uses decoder");
            foreach (var broken in new[] { new byte[] { 255, 216, 255, 217 },
                new byte[] { 255, 216, 255, 224, 255, 255 }, original.Take(original.Length - 2).ToArray() })
                Check(TabletJpeg.StripMetadata(broken) == null, "reject damaged JPEG");
        }
        finally { File.Delete(path); }
    }
    static void TempBook()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "IDWComicReader-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            CheckJpeg(tmp);
            string sample = Path.Combine(tmp, "sample");
            Directory.CreateDirectory(sample);
            foreach (int n in new[] { 1, 10, 2 })
                CreatePng(Path.Combine(sample, n + ".png"));
            var b = Book.Scan(sample);
            Check(b.Count == 3 && b.Pages[1].Label == "2.png", "natural sorting");
            string zip = Path.Combine(tmp, "archive.cbz");
            ZipFile.CreateFromDirectory(sample, zip);
            var packed = Book.Scan(zip);
            Check(packed.Count == 3 && packed.Pages[1].Label == "2.png" && packed.Pages[1].Load().PixelWidth == 1, "archive without extraction");
            var guide = Guide.Load();
            var first = guide.Items[0];
            var second = guide.Items[1];
            string path = Path.Combine(tmp, Shelf.FileName);
            new XElement("library", new XAttribute("version", "1"),
                new XElement("bind", new XAttribute("id", first.Id), new XAttribute("path", "sample")),
                new XElement("bind", new XAttribute("id", second.Id), new XAttribute("path", "archive.cbz"))).Save(path);
            var subset = Book.Guided(path);
            Check(subset.Parts.Count == 2 && subset.Count == 6 && subset.Parts[1].Start == 3, "sparse library");
            Check(subset.Timeline.Items.Count > subset.Parts.Count, "unavailable entries remain visible");
            CheckTablet(subset);
            CheckRememberedBrowser(subset, tmp);
            Check(Shelf.Detect(sample) == path, "discover parent mapping");
            foreach (string unsafePath in new[] { @"..\outside", @"C:\outside", @"\\host\share", "\u002e\u002e/escape", "image.jpg:stream" })
            {
                bool rejected = false;
                try
                {
                    Shelf.Resolve(tmp, unsafePath);
                }
                catch (FormatException) { rejected = true; }
                Check(rejected, "book root boundary");
            }
        }
        finally
        {
            // Only these test fixtures are created and removed. Never delete library contents.
            foreach (var n in new[] { "sample/1.png", "sample/2.png", "sample/10.png", "archive.cbz", Shelf.FileName })
                File.Delete(Path.Combine(tmp, n));
            if (Directory.Exists(Path.Combine(tmp, "sample")))
                Directory.Delete(Path.Combine(tmp, "sample"));
            Directory.Delete(tmp);
        }
    }
    static void Order()
    {
        var g = Guide.Load();
        var rows = MapBand.Plan(g.Eras.SelectMany(e => e.Moments), i => true, false);
        var mapped = rows.Where(r => !r.Review).SelectMany(r => r.Branches.SelectMany(b => b)).OrderBy(i => i.Order);
        Check(mapped.SequenceEqual(g.Items), "all diagrams retain each node exactly once");
        var start = rows.Single(r => r.Items.Contains(g.ById["mtmte-01"]));
        Check(start.Branches.Count == 3 && start.Branches.All(b => b.Select(i => i.Series).Distinct().Count() == 1), "split by series");
        Check(g.Eras.Count > 0 && g.Items.Count == g.ById.Count, "unique IDs");
        var current = g.ById["mtmte-22"];
        Check(g.Neighbor(current, 1, false).Id == "dark-02", "follow into crossover");
        Check(g.Neighbor(g.ById["dark-02"], 1, false).Id == "dark-04", "same series");
        Check(g.Peers(current).Any(i => i.Id == "rid-22") && g.Peers(current).All(i => i.Series != current.Series), "contemporaries");
        Check(g.Neighbor(g.ById["mtmte-07"], 1, false).Id == "mtmte-annual", "annual in series");
        Check(g.Items[g.ById["dark-02"].Order + 1].Id == "dark-03", "guide sequencing");
        Check(g.Items[g.ById["mtmte-08"].Order + 1].Id == "rid-06", "interwoven series");
        Check(g.Eras.SelectMany(e => e.Moments).SelectMany(m => m.Reviews).All(i => g.ById[i.Id] == i), "review link identity");
        Console.WriteLine("Guide: {0} stages, {1} periods, {2} issues", g.Eras.Count, g.Eras.Sum(e => e.Moments.Count), g.Items.Count);
    }
    static void CheckLocal(string file, bool verifyPages)
    {
        var b = Task.Run(() => Book.Guided(file)).GetAwaiter().GetResult();
        Check(b.Count > 0, "library should contain pages");
        Console.WriteLine("Loaded: {0} parts, {1} pages, {2} PDF pages, {3} absent", b.Parts.Count, b.Count, b.Pages.Count(r => r.PdfIndex >= 0), b.Timeline.Items.Count - b.Parts.Count);
        var unreadable = b.Shelf.Paths.Keys.Where(id => !b.Timeline.ById.ContainsKey(id) || !b.Timeline.ById[id].Ready).ToList();
        Check(unreadable.Count == 0, "Unreadable bindings: " + string.Join(", ", unreadable));
        var index = 0;
        foreach (var part in b.Parts)
        {
            Check(part.Start == index && part.End >= index && part.Node.Part == part, "contiguous boundaries");
            index = part.End + 1;
        }
        Check(index == b.Count, "last page");
        using (var server = new TabletServer(new TabletNetwork(IPAddress.Loopback, IPAddress.Parse("255.0.0.0"), "test"), b, 0, 0))
        using (var client = new WebClient { Proxy = null })
        {
            client.Headers["Authorization"] = "Bearer " + server.QrUrl.Split('#')[1];
            Check(client.DownloadData(server.Url + "book").Length > 0, "local catalog");
            foreach (int page in new[] { b.Pages.FindIndex(p => p.PdfIndex >= 0), b.Pages.FindIndex(p => p.PdfIndex < 0) })
            {
                if (page < 0) continue;
                using (var preview = new MemoryStream(client.DownloadData(server.Url + "preview/" + page)))
                {
                    int previewWidth = PageRef.Decode(preview, 0).PixelWidth;
                    Check(previewWidth == 768, "tablet preview size " + previewWidth);
                }
                using (var data = new MemoryStream(client.DownloadData(server.Url + "page/" + page)))
                    Check(PageRef.Decode(data, 80).PixelWidth > 0, "tablet local page");
                Console.WriteLine("Verified tablet render from " + (b.Pages[page].PdfIndex >= 0 ? "PDF" : "image"));
            }
        }
        foreach (var id in new[] { "mtmte-22", "dark-02", "dark-03", "rid-22", "infestation-01", "infestation-02", "optimus-01" })
        {
            var item = b.Timeline.ById[id];
            if (!item.Ready)
            {
                Console.WriteLine("No local source: " + id);
                continue;
            }
            var s = item.Part;
            Check(Task.Run(() => b.Pages[s.Start].Load(80)).GetAwaiter().GetResult().PixelWidth > 0, id);
            Console.WriteLine("OK " + id + " / " + (s.End - s.Start + 1));
        }
        foreach (var p in b.Pages.Where(p => p.PathName.Length >= 260).Take(1))
            Check(p.Load(64).PixelWidth > 0, "long filename");
        Console.WriteLine("Longest path: {0}", b.Pages.Max(p => p.PathName.Length));
        if (verifyPages)
        {
            var errors = new System.Collections.Concurrent.ConcurrentQueue<int>();
            Parallel.For(0, b.Count, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
            {
                try
                {
                    if (b.Pages[i].Load(64).PixelWidth <= 0)
                        errors.Enqueue(i + 1);
                }
                catch (Exception) { errors.Enqueue(i + 1); }
            });
            Console.WriteLine("Verified {0} thumbnails, {1} errors", b.Count, errors.Count);
            Check(errors.IsEmpty, "Unreadable pages: " + string.Join(",", errors.OrderBy(n => n)));
        }
    }
    static void ScreenFit()
    {
        int checkedCount = 0;
        foreach (var monitor in new[] { (2560, 1369), (1920, 1080), (1366, 768), (3440, 1440), (1080, 1920), (3840, 2160), (1280, 1024), (680, 500) })
            foreach (double dpi in new[] { 1.0, 1.25, 1.5, 2 })
            {
                var w = monitor.Item1 / dpi;
                var h = monitor.Item2 / dpi;
                foreach (var spread in new[] { (850, 1300, 850, 1300), (1750, 2650, 1200, 1700), (2000, 1340, 0, 0), (700, 1300, 0, 0) })
                {
                    var a = SpreadLayout.Measure(w, h, spread.Item1, spread.Item2, spread.Item3, spread.Item4);
                    double right = a.Width * a.Fit, bottom = a.Height * a.Fit;
                    Check(right <= w + 1e-6 && bottom <= h + 1e-6, "uncropped");
                    Check(Math.Abs(right - w) < 1e-6 || Math.Abs(bottom - h) < 1e-6, "maximum size");
                    if (spread.Item3 > 0)
                    {
                        Check(a.Second.Right <= a.Width + 1e-6 && a.Second.Bottom <= a.Height + 1e-6, "second page fits");
                        Check(!a.First.IntersectsWith(a.Second), "no overlap");
                        Check(Math.Abs(a.Second.Width / a.Second.Height - (double)spread.Item3 / spread.Item4) < 1e-6, "aspect ratio");
                    }
                    checkedCount++;
                }
            }
        Check(SpreadLayout.Measure(1080, 1920, 850, 1300, 850, 1300).Stacked, "tall monitor");
        Check(!SpreadLayout.Measure(2560, 1369, 850, 1300, 850, 1300).Stacked, "landscape monitor");
        Console.WriteLine("Verified {0} viewport and page combinations", checkedCount);
    }
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("View.xaml"))
            {
                var w = (Window)XamlReader.Load(stream);
                Check(w.FindName("Atlas") != null && w.FindName("PeerButton") != null, "XAML controls");
                foreach (string name in new[] { "VerticalTree", "TransitMap" })
                    Check(w.FindName(name) != null, "diagram selector: " + name);
                var accent = Alloy.Get("Ice");
                foreach (bool light in new[] { false, true, false })
                {
                    Alloy.Apply(w, light);
                    Check((((SolidColorBrush)w.Background).Color.R > 128) == light, "dynamic window theme");
                    Check((accent.Color.B > 200) != light, "shared diagram brushes");
                    Check(Alloy.Get("Ice").Color == ((SolidColorBrush)w.Resources["Ice"]).Color, "matching colors");
                }
                Reader.VerifyReaderLayout(w);
                w.Close();
            }
            ScreenFit();
            Order();
            TempBook();
            if (args.Length > 0)
                CheckLocal(args[0], args.Contains("--verify-pages"));
            Console.WriteLine("All checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}

// Exercise the real XAML visual layout off screen using synthetic pages.
partial class Reader
{
    public Reader()
    {
    }
    Reader(string testSettings)
    {
        Store = testSettings;
    }

    public static void VerifyReaderLayout(Window window)
    {
        string temp = Path.Combine(Path.GetTempPath(), "IDWComicReader-Layout-" + Guid.NewGuid().ToString("N"));
        var r = new Reader(temp) { w = window };
        r.picture = r.Find<System.Windows.Controls.Image>("Picture");
        r.view = r.Find<System.Windows.Controls.ScrollViewer>("Viewport");
        r.board = r.Find<System.Windows.Controls.Grid>("Board");
        r.stage = r.Find<System.Windows.Controls.Grid>("Stage");
        var root = (FrameworkElement)window.Content;
        var bitmap = BitmapSource.Create(90, 140, 96, 96, PixelFormats.Bgra32, null, new byte[90 * 140 * 4], 90 * 4);
        bitmap.Freeze();
        if (r.dual || r.mode != 1) throw new Exception("Must launch with a single fit-width page");
        foreach (var size in new[] { new Size(2560, 1369), new Size(980, 700), new Size(1080, 1920), new Size(680, 500) })
        {
            foreach (bool bars in new[] { true, false })
            {
                r.Show("Head", bars);
                r.Show("Foot", bars);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                r.mode = 1;
                r.DisplayPages(bitmap, null);
                r.Resize();
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                if (Math.Abs(r.picture.ActualWidth - size.Width) > 1 || r.view.ScrollableWidth > 1 ||
                    Math.Abs(r.picture.ActualHeight - size.Width * 140 / 90) > 1)
                    throw new Exception("Fit width lost the page edges or aspect ratio: " + size);
                r.mode = 0;
                r.DisplayPages(bitmap, bitmap);
                r.Resize();
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                // Layout rounding at fractional Windows scaling aligns the stage to device pixels.
                var dpi = VisualTreeHelper.GetDpi(r.stage);
                if (r.view.ScrollableHeight > 1 || r.view.ScrollableWidth > 1 ||
                    Math.Abs(r.stage.ActualHeight - size.Height) * dpi.DpiScaleY > 0.501 ||
                    Math.Abs(r.stage.ActualWidth - size.Width) * dpi.DpiScaleX > 0.501)
                    throw new Exception("Reading pane must fit without scrolling: " + size + " stage " + r.stage.RenderSize + " / " + r.view.ScrollableHeight + " / " + r.view.ScrollableWidth);
                if (Math.Abs(r.picture.ActualHeight - size.Height) > 1 && Math.Abs(r.picture.ActualWidth - size.Width) > 1)
                    throw new Exception("Unused space on both axes");
            }
        }
        r.mode = 1;
        r.DisplayPages(bitmap, null);
        r.Resize();
        Console.WriteLine("Verified single-page fit width and full spreads with overlay controls visible and hidden");
        r.book = Book.Guided(null);
        r.part = -1;
        r.jump = r.Find<System.Windows.Controls.TextBox>("Jump");
        Directory.CreateDirectory(temp);
        File.WriteAllText(Path.Combine(temp, "diagram.txt"), "Family");
        r.SetupRoutes();
        r.SetupSurface();
        r.SetupTablet();
        r.OpenTablet();
        if (!r.tabletVisible || r.tablet != null || r.Btn("TabletToggle").IsEnabled)
            throw new Exception("Only share a populated book on explicit request");
        r.HandleKey(Key.Escape, ModifierKeys.None, false, false);
        if (r.tabletVisible) throw new Exception("Escape must dismiss the tablet panel");
        try
        {
            if (r.diagram != Diagram.Vertical || MapNames.Length != 2 || window.FindName("FamilyTree") != null)
                throw new Exception("Unsupported layout preference should fall back to the time tree");
            foreach (string row in new[] { "Top", "Edge", "Side", "Atlas" })
            {
                for (int i = 0; i < MapNames.Length; i++)
                {
                    var name = row == "Atlas" ? MapButtons[i] : row + MapNames[i];
                    var button = r.Btn(name);
                    button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    if ((int)r.diagram != i || r.chart == null || r.chart.Children.Count == 0)
                        throw new Exception("Diagram selection failed: " + name);
                    r.Show("Atlas", false);
                }
            }
            foreach (var size in new[] { new Size(680, 500), new Size(2560, 1369) })
            {
                root.Measure(size);
                root.Arrange(new Rect(size));
                r.Bars(true);
                r.Resize();
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                foreach (string id in MapNames)
                {
                    var b = r.Btn("Top" + id);
                    var p = b.TranslatePoint(new Point(), root);
                    if (b.ActualWidth < 43 || p.X < 0 || p.X + b.ActualWidth > size.Width)
                        throw new Exception("Clipped diagram button: " + id);
                }
                r.Bars(false);
                if (r.Find<FrameworkElement>("EdgeTools").Visibility == Visibility.Visible)
                    throw new Exception("Fit-width pages must have no gutter controls");
                r.SetMode(0);
                if (size.Width > 2000 && r.Find<FrameworkElement>("EdgeTools").Visibility != Visibility.Visible)
                    throw new Exception("Missing gutter controls beside the fitted page");
                r.SetMode(1);
            }
            Console.WriteLine("Verified both diagram buttons in four locations");
            void Verify(bool pass, string reason)
            {
                if (!pass) throw new Exception("Invalid control: " + reason);
            }
            bool Press(Key k, ModifierKeys mods = ModifierKeys.None, bool repeat = false, bool typing = false)
                => r.HandleKey(k, mods, repeat, typing);
            Verify(!Press(Key.F, typing: true) && !Press(Key.D9, typing: true) && !Press(Key.NumPad4, typing: true), "typing");
            Verify(!Press(Key.F1) && !Press(Key.F2) && !Press(Key.F11) && !Press(Key.F, ModifierKeys.Control), "reserved keys");
            Verify(Press(Key.F) && r.full && r.mode == 1 && window.WindowStyle == WindowStyle.None, "fullscreen");
            Verify(Press(Key.F, repeat: true) && r.full, "ignore repeat");
            Verify(Press(Key.F) && !r.full && r.mode == 1, "leave fullscreen at fit width");
            Verify(Press(Key.Enter, ModifierKeys.Control) && r.full && Press(Key.Escape) && !r.full, "fullscreen alternative");
            Verify(!r.dual && (string)r.Btn("Pair").Content == "单页", "single page at startup");
            Verify(Press(Key.P) && r.dual && r.mode == 0 && Press(Key.P, repeat: true) && r.dual && Press(Key.P) && !r.dual && r.mode == 1, "page mode remembers fit width");
            foreach (int i in Enumerable.Range(0, 10))
            foreach (var row in new[] { Key.D0, Key.NumPad0 })
            foreach (var modifier in new[] { ModifierKeys.None, ModifierKeys.Control })
                Verify(!Press((Key)((int)row + i), modifier), "no numeric shortcuts");
            Verify(Press(Key.O) && r.mode == 2 && Press(Key.X) && r.mode == 1 && Press(Key.R) && r.mode == 0, "letter view shortcuts");
            Verify(Press(Key.T) && r.atlasVisible && r.diagram == Diagram.Vertical, "time tree");
            Verify(Press(Key.M) && r.diagram == Diagram.Transit, "route map");
            Verify(Press(Key.F, ModifierKeys.Control) && !r.full, "search avoids fullscreen");
            Verify(Press(Key.Escape) && !r.atlasVisible, "leave atlas");
            Verify(Press(Key.H) && r.helpVisible, "help");
            foreach (var size in new[] { new Size(680, 460), new Size(1200, 820), new Size(940, 1260) })
            {
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
                var card = r.Find<Border>("HelpCard");
                var scroller = r.Find<ScrollViewer>("HelpScroll");
                Verify(card.ActualWidth <= size.Width && card.ActualHeight <= size.Height && scroller.ViewportHeight > 0, "help bounds");
            }
            Verify(Press(Key.Escape) && !r.helpVisible, "close help");
            Verify(ArrowFor(Key.A) == Key.Left && ArrowFor(Key.D) == Key.Right &&
                ArrowFor(Key.W) == Key.Up && ArrowFor(Key.S) == Key.Down, "WASD");
            foreach (var k in new[] { Key.W, Key.A, Key.S, Key.D })
                Verify(!Press(k, typing: true), "WASD text input");
            void ShiftTap(Key key)
            {
                Press(key, ModifierKeys.Shift);
                Press(key, ModifierKeys.Shift, repeat: true);
                r.ShiftUp(key, false);
            }
            Verify(!r.lensOn && LensWidths[r.lensSize] == 1 && LensZooms[r.lensZoom] == 2, "initial lens");
            ShiftTap(Key.LeftShift);
            Verify(r.lensOn && Press(Key.W, ModifierKeys.Control) && r.lensZoom == 7, "tap and zoom");
            Verify(Press(Key.S, ModifierKeys.Control) && r.lensZoom == 6, "zoom down");
            foreach (var k in new[] { Key.A, Key.D, Key.Left, Key.Right })
            {
                Press(Key.LeftShift, ModifierKeys.Shift);
                Verify(Press(k, ModifierKeys.Shift), "series chord");
                r.ShiftUp(Key.LeftShift, false);
                Verify(r.lensOn, "chord preserves lens");
            }
            ShiftTap(Key.RightShift);
            Verify(!r.lensOn, "second tap closes lens");
            Press(Key.LeftShift, ModifierKeys.Shift, typing: true);
            r.ShiftUp(Key.LeftShift, true);
            Verify(!r.lensOn, "Shift when typing");
            Verify(ReadLensWidth("150%") == FullPageWidth && ReadLensWidth("100%") == FullPageWidth, "full width migration");
            Verify(Press(Key.Q) && LensWidths[r.lensSize] == .85 && Press(Key.E) && LensWidths[r.lensSize] == 1, "width letter shortcuts");
            void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(r.Btn("LensMenu"));
            var widths = r.Find<System.Windows.Controls.Primitives.UniformGrid>("LensChoices");
            var zooms = r.Find<System.Windows.Controls.Primitives.UniformGrid>("ZoomChoices");
            Verify(r.helpVisible && widths.Children.Count == 10 && zooms.Children.Count == 10, "lens choices");
            for (int i = 0; i < 10; i++)
            {
                Click((Button)widths.Children[i]);
                Click((Button)zooms.Children[9 - i]);
                Verify(r.helpVisible && r.lensSize == i && r.lensZoom == 9 - i &&
                    r.Option("lens.txt") == WidthText(i) && r.Option("lens-zoom.txt") == ZoomText(9 - i), "lens settings");
            }
            Click(r.Btn("LensReset"));
            Click(r.Btn("LensSwitch"));
            Verify(!r.helpVisible && LensWidths[r.lensSize] == 1 && LensZooms[r.lensZoom] == 2 && r.lensOn, "lens reset");
            Verify(Press(Key.Escape) && !r.lensOn, "escape closes lens");
            int checks = 0;
            foreach (var size in new[] { new Size(680, 460), new Size(1920, 1080), new Size(3840, 2160), new Size(1080, 1920) })
            {
                var layout = SpreadLayout.Measure(size.Width, size.Height, 800, 1200, 950, 1250);
                var display = new Size(layout.Width * layout.Fit, layout.Height * layout.Fit);
                foreach (var source in new[] { layout.First, layout.Second })
                {
                    var page = ShownPage(source, layout, display);
                    foreach (var corner in new[] { page.TopLeft, page.TopRight, page.BottomLeft, page.BottomRight })
                    for (int i = 0; i < LensWidths.Length; i++)
                    for (int j = 0; j < LensZooms.Length; j++)
                    {
                        var lens = LensGeometry(size, page, corner, corner, i, j);
                        Verify(new Rect(size).Contains(lens.Frame), "lens bounds");
                        Verify(Math.Abs(lens.Sample.Width - LensWidths[i]) < 1e-6, "source width independent of zoom");
                        if (i == FullPageWidth)
                            Verify(lens.Sample.Left == 0 && lens.Sample.Right == 1, "no cropped edges");
                        Verify(new Rect(0, 0, 1, 1).Contains(lens.Sample), "single page source");
                        double x = (lens.Frame.Width - 4) / lens.Sample.Width / page.Width;
                        double y = (lens.Frame.Height - 4) / lens.Sample.Height / page.Height;
                        double expected = Math.Min(LensZooms[j], (size.Width - 4) / (page.Width * LensWidths[i]));
                        Verify(Math.Abs(x - expected) < 1e-6 && Math.Abs(y - x) < 1e-6 &&
                            Math.Abs(x - lens.ActualZoom) < 1e-6, "uniform magnification with fit limit");
                        checks++;
                    }
                }
            }
            var other = BitmapSource.Create(110, 140, 96, 96, PixelFormats.Bgra32, null, new byte[110 * 140 * 4], 110 * 4);
            r.DisplayPages(bitmap, other);
            r.Resize();
            root.UpdateLayout();
            var right = ShownPage(r.spread.Second, r.spread, r.picture.RenderSize);
            r.PaintLens(new Point(right.X + 5, right.Y + 5));
            var image = r.Find<Border>("LensImage");
            Verify((image.Background as ImageBrush)?.ImageSource == other, "sample only the second page");
            r.PaintLens(new Point(5, 5));
            Verify((image.Background as ImageBrush)?.ImageSource == bitmap, "sample only the first page");
            var full = LensGeometry(new Size(1920, 1080), new Rect(0, 0, 600, 900), new Point(), new Point(), FullPageWidth, 4);
            Verify(full.Frame.Width == 904 && full.Sample.Width == 1 && full.ActualZoom == 1.5, "1.5x with outside border");
            var tight = LensGeometry(new Size(680, 460), new Rect(0, 0, 600, 900), new Point(679, 459), new Point(599, 899), FullPageWidth, 9);
            Verify(tight.Frame.Width == 680 && tight.Sample.Width == 1 && tight.ActualZoom < 1.13, "narrow window keeps full width");

            ShiftTap(Key.LeftShift);
            Rect Crop() => ((ImageBrush)image.Background).Viewbox;
            Verify(Press(Key.S) && r.keyboardLens.HasValue, "start keyboard control without a mouse");
            double top = Crop().Top;
            Verify(Press(Key.Up) && Crop().Top < top, "arrow up");
            Verify(Press(Key.Down) && Math.Abs(Crop().Top - top) < 1e-6, "arrow down");
            for (int i = 0; i < 90; i++) Press(Key.W, repeat: true);
            Verify(Crop().Top == 0 && Crop().Width == 1 && r.lensOn, "W stops at page top");
            Verify(Press(Key.Down) && Crop().Top > 0, "reverse from top");
            r.keyboardSecond = true;
            for (int i = 0; i < 90; i++) Press(Key.S, repeat: true);
            Verify(Math.Abs(Crop().Bottom - 1) < 1e-6 && ((ImageBrush)image.Background).ImageSource == other, "S stops on second page");
            Verify(Press(Key.W) && Crop().Bottom < 1, "reverse from bottom");
            var anchor = r.keyboardLens;
            foreach (var key in new[] { Key.A, Key.Left, Key.D, Key.Right })
                Verify(Press(key) && r.keyboardLens == anchor, "horizontal keys stay on page-turn path");
            Verify(Press(Key.Escape) && !r.keyboardLens.HasValue && image.Background == null, "release keyboard lens");
            // A cached book lets us exercise real synchronous turns, including OS auto-repeat.
            r.book = new Book { Location = temp };
            r.track = r.Find<Grid>("Track");
            for (int i = 0; i < 120; i++) r.book.Pages.Add(new PageRef { PathName = i + ".png" });
            // A long chapter and two very short ones distinguish chapter distance from page count.
            int start = 0;
            foreach (int end in new[] { 24, 25, 69, 70, 119 })
            {
                r.book.Parts.Add(new Section { Title = $"Chapter {r.book.Parts.Count + 1}", Start = start, End = end });
                start = end + 1;
            }
            r.part = 0;
            r.mode = 0;
            void PrimePages()
            {
                for (int i = 0; i < r.book.Count; i++) r.cache[i] = bitmap;
            }
            // Home/End can also arrive from the numeric keypad with Num Lock off.
            foreach (var key in new[] { Key.End, Key.Home })
            foreach (bool pair in new[] { true, false })
            foreach (bool lens in new[] { false, true })
            {
                r.dual = pair;
                r.lensOn = lens;
                r.trail.Clear();
                PrimePages();
                r.Go(60);
                PrimePages();
                Verify(Press(key) && r.pos == 60, $"accidental {key}: started at page 61, ended at {r.pos + 1}");
                Verify(Press(key, repeat: true) && r.pos == 60 && r.trail.Count == 0, "held Home/End");
                Verify(!Press(key, typing: true) && !Press(key, ModifierKeys.Control, typing: true), "text editing");
                Verify(Press(key, ModifierKeys.Control, repeat: true) && r.pos == 60, "Ctrl pressed after held key");
                int end = key == Key.End ? r.book.Count - 1 : 0;
                Verify(Press(key, ModifierKeys.Control) && r.pos == end && r.trail.Count == 1, "deliberate boundary jump");
                Verify(Press(key, ModifierKeys.Control, repeat: true) && r.pos == end && r.trail.Count == 1, "no duplicate history");
                Verify(Press(key, ModifierKeys.Control) && r.trail.Count == 1, "already at boundary");
                PrimePages();
                Verify(r.pendingJump.HasValue && r.Find<Grid>("JumpPrompt").Visibility == Visibility.Visible, "prompt on large jump");
                Verify(Press(Key.D7) && Press(Key.A) && r.pos == end && r.pendingJump.HasValue, "no single key jump while prompting");
                Verify(Press(Key.Z, ModifierKeys.Control) && r.pos == 60 && r.trail.Count == 0 && !r.pendingJump.HasValue, "return to exact page");
            }
            r.lensOn = false;
            PrimePages();
            r.jump.Text = "27";
            Verify(r.SubmitPage(false) && r.pos == 26 && !r.pendingJump.HasValue, "34 pages inside one chapter");
            PrimePages();
            r.jump.Text = "71";
            Verify(r.SubmitPage(false) && r.pos == 70 && !r.pendingJump.HasValue, "44 pages to adjacent chapter");
            PrimePages();
            r.VisitPage(69);
            Verify(!r.pendingJump.HasValue && r.pos == 69, "adjacent chapter backwards");
            r.jump.Text = "72";
            Verify(!r.SubmitPage(false) && r.pos == 69, "two chapters require Ctrl+Enter");
            PrimePages();
            Verify(r.SubmitPage(true) && r.pos == 71 && r.pendingJump?.Origin == 69, "two chapters in just two pages");
            Verify(r.Txt("JumpDistance").Text.Contains("2 章") && r.Txt("JumpFrom").Text == "第 70 页" &&
                r.Txt("JumpTo").Text == "第 72 页", "chapter gap and one-based page labels");
            Verify(r.ReadPosition() == 69, "keep original bookmark while deciding");
            Click(r.Btn("KeepJump"));
            Verify(!r.pendingJump.HasValue && r.ReadPosition() == 71, "keep destination");
            PrimePages();
            Verify(!Press(Key.D7) && Press(Key.Z, ModifierKeys.Control) && r.pos == 69 && r.pendingJump.HasValue, "return across two chapters prompts");
            PrimePages();
            Click(r.Btn("UndoJump"));
            Verify(!r.pendingJump.HasValue && r.pos == 71 && r.trail.Peek() == 69, "undo return without a loop");
            PrimePages();
            r.VisitPage(9);
            Verify(Press(Key.Escape) && !r.pendingJump.HasValue && r.pos == 9, "escape stays at new page");
            Verify(!Press(Key.Z, ModifierKeys.Control, typing: true), "Ctrl+Z stays in edit box");

            // Use real guide IDs with an interleaved issue, but no personal library files.
            r.book.Timeline = Guide.Load();
            string[] ids = { "mtmte-37", "mtmte-38", "rid-33", "mtmte-39", "mtmte-40" };
            for (int i = 0; i < ids.Length; i++)
            {
                var issue = r.book.Timeline.ById[ids[i]];
                issue.Part = r.book.Parts[i];
                issue.Part.Node = issue;
            }
            r.part = 1;
            Verify(r.ChapterDistance(70) == 1 && !r.IsLargeJump(70), "same-series neighbors ignore interleaved issues");
            Verify(r.ChapterDistance(71) == 2 && r.IsLargeJump(71), "two issues in same series");
            r.part = 0;
            Verify(r.ChapterDistance(60) == 2, "different series use library order");
            foreach (var section in r.book.Parts) section.Node = null;
            r.book.Timeline = null;
            r.trail.Clear();
            PrimePages();
            r.Go(60);
            for (int i = 0; i < 15; i++) { PrimePages(); Press(Key.D); }
            Verify(r.pos == 75 && !r.pendingJump.HasValue, "consecutive turns never prompt");
            Console.WriteLine("Verified letter shortcuts, guarded jumps, return history and two-chapter threshold");
            foreach (bool pair in new[] { false, true })
            foreach (bool lens in new[] { false, true })
            foreach (var key in new[] { Key.D, Key.Right, Key.A, Key.Left, Key.S, Key.Down, Key.W, Key.Up })
            {
                r.dual = pair;
                r.lensOn = lens;
                r.previous.Clear();
                PrimePages();
                r.Go(60);
                int step = (pair ? 2 : 1) * (ArrowFor(key) == Key.Down || ArrowFor(key) == Key.Right ? 1 : -1);
                if (lens && (ArrowFor(key) == Key.Down || ArrowFor(key) == Key.Up)) step = 0;
                PrimePages();
                Verify(Press(key) && r.pos == 60 + step, $"initial press {key}");
                for (int i = 0; i < 20; i++)
                {
                    PrimePages();
                    Verify(Press(key, repeat: true), $"consume repeat {key}");
                }
                Verify(r.pos == 60 + step, $"auto-repeat {key} (pair={pair}, lens={lens}) started at 60, ended at {r.pos}");
                PrimePages();
                Verify(Press(key) && r.pos == 60 + step * 2, $"fresh press after release {key}");
            }
            r.lensOn = false;
            r.save.Stop();
            Console.WriteLine("Verified WASD and arrow repeats on single pages and spreads, with and without the lens");
            r.SetupPageMouse();
            void Wheel(int delta)
            {
                var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
                r.view.RaiseEvent(wheel);
                Verify(wheel.Handled && r.pos == 60, "wheel stays on current page");
            }
            void ReleasePage()
            {
                var up = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseLeftButtonUpEvent };
                r.view.RaiseEvent(up);
                Verify(up.Handled && !r.dragging && r.pos == 60, "release without turning");
            }
            foreach (bool pair in new[] { false, true })
            {
                r.dual = pair;
                r.mode = 0;
                PrimePages();
                r.Go(60);
                foreach (bool lens in new[] { false, true })
                {
                    r.lensOn = lens;
                    Wheel(-120);
                    Wheel(120);
                    ReleasePage();
                    r.dragging = true;
                    ReleasePage();
                }
            }
            int zoom = r.lensZoom;
            r.ScrollPage(120, true);
            Verify(r.lensZoom == zoom + 1 && r.pos == 60, "Ctrl+wheel zooms lens");
            r.lensOn = false;
            // Start from 1:1 on an image taller than the viewport, below the maximum zoom.
            var tall = BitmapSource.Create(760, 1300, 96, 96, PixelFormats.Bgra32, null, new byte[760 * 1300 * 4], 760 * 4);
            r.DisplayPages(tall, null);
            r.SetMode(2);
            r.ScrollPage(120, true);
            Verify(Math.Abs(r.scale - 1.15) < 1e-6 && r.pos == 60, "Ctrl+wheel zooms page");
            void LayoutPage()
            {
                var size = new Size(960, 660);
                root.Measure(size);
                root.Arrange(new Rect(size));
                root.UpdateLayout();
            }
            LayoutPage();
            r.view.ScrollToTop();
            LayoutPage();
            Verify(r.view.ScrollableHeight > 1, "tall test page");
            Wheel(120);
            LayoutPage();
            Verify(r.view.VerticalOffset == 0, "top boundary");
            Wheel(-120);
            LayoutPage();
            Verify(r.view.VerticalOffset > 0, "scroll inside page");
            r.view.ScrollToBottom();
            LayoutPage();
            Wheel(-120);
            LayoutPage();
            Verify(Math.Abs(r.view.VerticalOffset - r.view.ScrollableHeight) < 1, "bottom boundary");
            Console.WriteLine("Verified clicks, wheel boundaries, in-page scrolling and Ctrl+wheel zoom");
            string old = Path.Combine(temp, "页间书库.yj.xml"), current = Path.Combine(temp, Shelf.FileName);
            File.WriteAllText(old, "");
            Verify(Shelf.MappingAt(temp) == old, "existing library");
            File.WriteAllText(current, "");
            Verify(Shelf.MappingAt(temp) == current, "new library");
            File.Delete(old);
            File.Delete(current);
            r.timer.Stop();
            Console.WriteLine($"Verified WASD, Shift, fullscreen, help, settings and {checks} lens layouts");
        }
        finally
        {
            r.save.Stop();
            r.chromeTimer.Stop();
            if (r.book?.Location == temp) File.Delete(r.PositionFile());
            File.Delete(Path.Combine(temp, "mode.txt"));
            File.Delete(Path.Combine(temp, "recent.txt"));
            File.Delete(Path.Combine(temp, "diagram.txt"));
            File.Delete(Path.Combine(temp, "lens.txt"));
            File.Delete(Path.Combine(temp, "lens-zoom.txt"));
            if (Directory.Exists(temp))
                Directory.Delete(temp);
        }
    }
}
