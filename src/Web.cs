using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AppShortcuts
{
    /// <summary>Websites that open full screen in a window of their own, with the sign-ins the browser already has.</summary>
    public static class Web
    {
        public static readonly string[] Names = { "YouTube", "Xbox Cloud Gaming", "GeForce NOW", "Netflix", "Twitch", "Disney+", "Prime Video", "Crunchyroll", "Plex", "Spotify" };
        public static readonly string[] Addresses = { "https://www.youtube.com", "https://www.xbox.com/play", "https://play.geforcenow.com", "https://www.netflix.com", "https://www.twitch.tv",
            "https://www.disneyplus.com", "https://www.primevideo.com", "https://www.crunchyroll.com", "https://app.plex.tv", "https://open.spotify.com" };

        /// <summary>A full address from what someone typed, or null.</summary>
        public static string Clean(string s)
        {
            s = (s ?? "").Trim();
            if (s == "" || s.IndexOf(' ') >= 0) return null;
            if (s.IndexOf("://") < 0) s = "https://" + s;
            Uri u;
            if (!Uri.TryCreate(s, UriKind.Absolute, out u) || (u.Scheme != "https" && u.Scheme != "http") || (u.Host.IndexOf('.') < 0 && u.Host != "localhost")) return null;
            return u.AbsoluteUri.Replace("\"", "%22").Replace("'", "%27");
        }

        /// <summary>www.my-site.co.uk is called My-site.</summary>
        public static string NameOf(string address)
        {
            string h = Regex.Replace(new Uri(address).Host, @"^(www|app|play|open|m)\.", "");
            h = h.Split('.')[0];
            return h == "" ? "Website" : char.ToUpperInvariant(h[0]) + h.Substring(1);
        }

        // Browsers that can show a site full screen without their own buttons. Firefox can't.
        static readonly string[] Files = { "msedge.exe", "chrome.exe", "brave.exe", "vivaldi.exe" }, Titles = { "Edge", "Chrome", "Brave", "Vivaldi" };

        public static string TitleOf(string browser)
        {
            int n = browser == null ? -1 : Array.FindIndex(Files, delegate(string f) { return AppShortcuts.Names.Same(f, Path.GetFileName(browser)); });
            return n < 0 ? "" : Titles[n];
        }

        /// <summary>The browsers on this device that websites can open in.</summary>
        public static List<string> Browsers()
        {
            List<string> l = new List<string>();
            string usual = Native.DefaultBrowser();
            foreach (string exe in Files)
            {
                string found = usual != null && AppShortcuts.Names.Same(Path.GetFileName(usual), exe) && File.Exists(usual) ? usual : null;
                foreach (RegistryKey root in new[] { Registry.CurrentUser, Registry.LocalMachine })
                    try
                    {
                        using (RegistryKey k = root.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\App Paths\\" + exe))
                        {
                            string s = k == null ? null : k.GetValue("") as string;
                            if (found == null && s != null && File.Exists(s.Trim('"'))) found = s.Trim('"');
                        }
                    }
                    catch (Exception) { }
                if (found != null) l.Add(found);
            }
            return l;
        }

        /// <summary>The one to use: the chosen one ("" for the default browser), or else the first that works. Null if there is none.</summary>
        public static string Pick(List<string> browsers, string chosen, string usual)
        {
            foreach (string want in new[] { chosen, TitleOf(usual) })
                foreach (string b in browsers) if (!string.IsNullOrEmpty(want) && AppShortcuts.Names.Same(TitleOf(b), want)) return b;
            return browsers.Count > 0 ? browsers[0] : null;
        }

        static string Setting(Library lib) { return Path.Combine(lib.Root, "browser.txt"); }
        public static string Chosen(Library lib) { try { return File.ReadAllText(Setting(lib)).Trim(); } catch (IOException) { return ""; } }
        public static void Choose(Library lib, string title) { File.WriteAllText(Setting(lib), title); }
        public static string Browser(Library lib) { return Pick(Browsers(), Chosen(lib), Native.DefaultBrowser()); }

        public static Entry Shortcut(string name, string address, string browser)
        {
            Entry e = new Entry();
            e.Name = name;
            e.Target = browser ?? address;
            e.Args = browser == null ? "" : "--app=\"" + address + "\" --start-fullscreen";
            return e;
        }

        /// <summary>The address, if an entry is a website made here.</summary>
        public static string AddressOf(Entry e)
        {
            Match m = Regex.Match(e.Args, "^--app=\"([^\"]+)\"");
            return m.Success ? m.Groups[1].Value : null;
        }

        /// <summary>Addresses of a page's icons, the best first.</summary>
        public static List<string> IconLinks(string html, string page)
        {
            List<KeyValuePair<int, string>> found = new List<KeyValuePair<int, string>>();
            foreach (Match m in Regex.Matches(html, @"<link\b[^>]*>", RegexOptions.IgnoreCase))
            {
                string rel = Attribute(m.Value, "rel").ToLowerInvariant(), href = Attribute(m.Value, "href");
                if (rel.IndexOf("icon") < 0 || rel.IndexOf("mask") >= 0 || href == "" || href.StartsWith("data:") || Regex.IsMatch(href, @"\.svg(\?|$)", RegexOptions.IgnoreCase)) continue;
                Match size = Regex.Match(Attribute(m.Value, "sizes"), @"(\d+)x\d+", RegexOptions.IgnoreCase);
                int score = size.Success && size.Groups[1].Length < 6 ? int.Parse(size.Groups[1].Value) : rel.IndexOf("apple") >= 0 ? 180 : 32;
                Uri u;
                if (Uri.TryCreate(new Uri(page), WebUtility.HtmlDecode(href), out u) && u.Scheme.StartsWith("http")) found.Add(new KeyValuePair<int, string>(score, u.AbsoluteUri));
            }
            found.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return b.Key.CompareTo(a.Key); });
            List<string> l = found.ConvertAll<string>(delegate(KeyValuePair<int, string> p) { return p.Value; });
            foreach (string s in new[] { "/apple-touch-icon.png", "/favicon.ico" }) l.Add(new Uri(new Uri(page), s).AbsoluteUri);
            return l;
        }
        static string Attribute(string tag, string name)
        {
            Match m = Regex.Match(tag, @"\s" + name + @"\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            return m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value;
        }

        /// <summary>The site's own icon if it has a sharp one, else its first letter on a color.</summary>
        public static Bitmap Icon(string address, string name)
        {
            List<string> links = new List<string>();
            try { links = IconLinks(System.Text.Encoding.UTF8.GetString(Get(address, 3000000)), address); }
            catch (Exception) { try { links = IconLinks("", address); } catch (Exception) { } }
            for (int i = 0; i < links.Count && i < 5; i++)
                try
                {
                    byte[] data = Get(links[i], 3000000);
                    using (MemoryStream m = new MemoryStream(data))
                    {
                        bool ico = data.Length > 4 && data[0] == 0 && data[1] == 0 && data[2] == 1;
                        using (Image picture = ico ? (Image)new System.Drawing.Icon(m, 256, 256).ToBitmap() : Image.FromStream(m))
                            if (picture.Width >= 48) return Icons.Square(picture, 256);
                    }
                }
                catch (Exception) { }
            return Letter(name);
        }

        static byte[] Get(string address, int most)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            HttpWebRequest q = (HttpWebRequest)WebRequest.Create(address);
            q.Timeout = q.ReadWriteTimeout = 8000;
            q.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)"; // many sites turn unknown programs away
            q.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            using (WebResponse r = q.GetResponse())
            using (Stream s = r.GetResponseStream())
            using (MemoryStream m = new MemoryStream())
            {
                byte[] b = new byte[65536];
                int n;
                while (m.Length < most && (n = s.Read(b, 0, b.Length)) > 0) m.Write(b, 0, n);
                return m.ToArray();
            }
        }

        public static Bitmap Letter(string name)
        {
            Color[] colors = { Color.FromArgb(30, 88, 184), Color.FromArgb(178, 58, 72), Color.FromArgb(38, 128, 92), Color.FromArgb(120, 72, 180), Color.FromArgb(190, 104, 30), Color.FromArgb(28, 124, 140) };
            int sum = 0;
            foreach (char c in name) sum += c;
            Bitmap b = new Bitmap(256, 256);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
                Draw.Box(g, new Rectangle(0, 0, 255, 255), colors[sum % colors.Length], Color.White, 0, 56);
                using (Font f = new Font("Segoe UI", 150, FontStyle.Bold, GraphicsUnit.Pixel))
                using (StringFormat s = new StringFormat())
                {
                    s.Alignment = s.LineAlignment = StringAlignment.Center;
                    g.DrawString(name == "" ? "?" : name.Substring(0, 1).ToUpperInvariant(), f, Brushes.White, new RectangleF(0, 0, 256, 256), s);
                }
            }
            return b;
        }
    }
}
