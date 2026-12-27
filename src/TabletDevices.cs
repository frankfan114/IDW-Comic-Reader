using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// The desktop stores only verifiers, scoped to one Windows network. Browser
// credentials never double as QR codes or as the short-lived API token.
sealed class TabletDevices
{
    const string Cookie = "idw_device=";
    const int Limit = 24;
    static readonly object Gate = new object();
    readonly string file, network;

    public TabletDevices(string folder, string network)
    {
        if (string.IsNullOrWhiteSpace(network)) throw new ArgumentException("需要可信网络");
        this.network = network;
        file = Path.Combine(folder, "tablet-devices.txt");
    }

    public static string Fingerprint(string value)
    {
        using (var digest = SHA256.Create())
            return BitConverter.ToString(digest.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
    }

    static string Credential(string cookie)
    {
        foreach (string field in (cookie ?? "").Split(';'))
        {
            string part = field.Trim();
            if (part.StartsWith(Cookie, StringComparison.Ordinal) && part.Length == Cookie.Length + 64)
                return part.Substring(Cookie.Length);
        }
        return null;
    }
    string Verifier(string credential) => Fingerprint(network + "|" + credential);
    List<string> Load()
    {
        if (!File.Exists(file)) return new List<string>();
        return File.ReadLines(file).Where(line => line.Length == 64).Take(Limit).ToList();
    }
    void Save(List<string> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(temp, entries, Encoding.ASCII);
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public int Count { get { lock (Gate) return Load().Count; } }
    public void Clear() { lock (Gate) Save(new List<string>()); }

    // Only the device endpoints can receive this cookie. No credential in a URL.
    public string Update(string action, string cookie)
    {
        lock (Gate)
        {
            var entries = Load();
            string key = Credential(cookie);
            bool known = key != null && entries.Contains(Verifier(key));
            if (action == "forget")
            {
                if (known) { entries.Remove(Verifier(key)); Save(entries); }
                return Cookie + "; Max-Age=0; HttpOnly; SameSite=Strict; Path=/device/";
            }
            if (!known)
            {
                if (action != "remember") return null;
                var bytes = new byte[32];
                using (var source = RandomNumberGenerator.Create()) source.GetBytes(bytes);
                key = BitConverter.ToString(bytes).Replace("-", "");
                entries.Insert(0, Verifier(key));
                Save(entries.Take(Limit).ToList());
            }
            return Cookie + key + "; Max-Age=31536000; HttpOnly; SameSite=Strict; Path=/device/";
        }
    }
}
