using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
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
    static void TempBook()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "Yejian-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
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
                foreach (string name in new[] { "VerticalTree", "FamilyTree", "TransitMap" })
                    Check(w.FindName(name) != null, "diagram selector: " + name);
                var accent = Alloy.Get("Ice");
                foreach (bool light in new[] { false, true, false })
                {
                    Alloy.Apply(w, light);
                    Check((((SolidColorBrush)w.Background).Color.R > 128) == light, "dynamic window theme");
                    Check((accent.Color.B > 200) != light, "shared diagram brushes");
                    Check(Alloy.Get("Ice").Color == ((SolidColorBrush)w.Resources["Ice"]).Color, "matching colors");
                }
                w.Close();
            }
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
