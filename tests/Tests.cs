using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using AppShortcuts;

static class Tests
{
    static int failed;
    static readonly bool Win = Environment.OSVersion.Platform == PlatformID.Win32NT;

    static void Check(string what, bool ok, string detail)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (ok ? "" : "  -> " + detail));
        if (!ok) failed++;
    }
    static void Eq(string what, object want, object got) { Check(what, Equals(want, got), "wanted [" + want + "] got [" + got + "]"); }
    static void Refuses(string what, Action a)
    {
        try { a(); Check(what, false, "was accepted"); } catch (UserError) { Check(what, true, ""); }
    }
    static Entry E(string name, string target, string args, RunMode mode)
    {
        Entry e = new Entry(); e.Name = name; e.Target = target; e.Args = args; e.Mode = mode; return e;
    }
    static string WaitFor(string file)
    {
        for (int i = 0; i < 100; i++)
        {
            try { if (File.Exists(file)) { string s = File.ReadAllText(file).Trim().Trim('"'); if (s.Length > 0) return s; } } catch (IOException) { }
            Thread.Sleep(150);
        }
        return "(never ran)";
    }

    // Run without admin rights by the workflow: may start the task, must not be able to change it.
    static int Unelevated(string task, string report)
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        s.Connect();
        string r = "";
        bool admin = new System.Security.Principal.WindowsPrincipal(System.Security.Principal.WindowsIdentity.GetCurrent()).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        r += "admin=" + admin;
        try { s.GetFolder(Tasks.Folder).GetTask(task).Run(null); r += " run=yes"; } catch (Exception e) { r += " run=" + e.GetType().Name; }
        try { s.GetFolder(Tasks.Folder).DeleteTask(task, 0); r += " change=yes"; } catch (Exception) { r += " change=no"; }
        File.WriteAllText(report, r);
        return 0;
    }

    [STAThread]
    static int Main(string[] argv)
    {
        if (argv.Length == 3) return Unelevated(argv[1], argv[2]);
        string dir = Path.Combine(Path.GetTempPath(), "as tests " + Guid.NewGuid().ToString("N").Substring(0, 6));
        string scripts = Path.Combine(dir, "my [scripts] & Jo's");
        Directory.CreateDirectory(scripts);

        Eq("safe name strips", "AB C", Names.Safe(" A/B: C?. "));
        Eq("safe name device", "_con", Names.Safe("con"));
        Eq("safe name path escape", "", Names.Safe(".."));
        Check("uri", Command.IsUri("steam://run/1") && Command.IsUri("ms-settings:") && !Command.IsUri("C:\\x") && !Command.IsUri("a b:c"), "");
        Refuses("missing target", delegate { Command.Resolve(E("x", dir + "/nope.exe", "", RunMode.Normal)); });
        Refuses("admin folder", delegate { Command.Resolve(E("x", dir, "", RunMode.AdminSilent)); });
        Refuses("admin store app", delegate { Command.Resolve(E("x", "shell:AppsFolder\\a!b", "", RunMode.AdminPrompt)); });

        string bat = Path.Combine(scripts, "fix it.bat"), ps1 = Path.Combine(scripts, "tdp.ps1");
        // "net session" works only with admin rights. %CD% proves the working folder.
        File.WriteAllText(bat, "@echo off\r\nset A=user\r\nnet session >nul 2>&1 && set A=admin\r\n>\"%~dp0%~1.tmp\" echo \"%A%|%~2|%CD%\"\r\nmove \"%~dp0%~1.tmp\" \"%~dp0%~1.txt\" >nul\r\n");
        // Not $pwd: Windows PowerShell gets that wrong when the folder has [ ] in its name.
        File.WriteAllText(ps1, "param($o,$v)\r\n\"$v|$([Environment]::CurrentDirectory)\" | Out-File -Encoding ascii -LiteralPath \"$PSScriptRoot\\$o.txt\"\r\n");
        Command c = Command.Resolve(E("x", "\"" + bat + "\"", "a", RunMode.Normal));
        Check("bat quoting", c.Args == "/s /c \"\"" + bat + "\" a\"", c.Args);
        System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
        doc.LoadXml(Tasks.Xml(c, "S-1-1-0"));
        Check("task xml keeps &", doc.InnerText.Contains("scripts] & Jo's"), doc.InnerText);

        Library lib = new Library(Path.Combine(dir, "lib"), Path.Combine(dir, "menu"));
        Bitmap red = new Bitmap(300, 100);
        using (Graphics g = Graphics.FromImage(red)) g.Clear(Color.Red);
        Entry a = E("Tést \"Fix\" \u2605 @@FILE@@", bat, "one \"two words\"", RunMode.Normal);
        a.Window = ScriptWindow.Hide;
        lib.Save(a, null, red);
        Check("exe, icon and link exist", File.Exists(lib.ExeOf(a)) && File.Exists(lib.IconOf(a)) && File.Exists(lib.LinkOf(a)), lib.ExeOf(a));
        using (Bitmap i = Icons.ReadSaved(lib.IconOf(a)))
            Check("icon keeps shape", i.GetPixel(128, 128).ToArgb() == Color.Red.ToArgb() && i.GetPixel(128, 10).A == 0, i.GetPixel(128, 128).ToString());
        FileVersionInfo v = FileVersionInfo.GetVersionInfo(lib.ExeOf(a));
        if (Win) { Eq("title in exe", a.Name, v.FileDescription); Eq("product in exe", a.Name, v.ProductName); }
        Refuses("duplicate name", delegate { lib.Save(E(a.Name.ToUpper(), bat, "", RunMode.Normal), null, red); });
        Refuses("editor name", delegate { lib.Save(E(Names.Editor, bat, "", RunMode.Normal), null, red); });

        Library again = new Library(lib.Root, lib.StartMenu);
        Eq("reload", a.Name, again.Entries[0].Name);
        Entry renamed = E("Renamed", bat, a.Args, RunMode.Normal);
        string oldDir = lib.DirOf(a), oldLink = lib.LinkOf(a);
        lib.Save(renamed, a, red);
        Check("rename cleans up", !Directory.Exists(oldDir) && !File.Exists(oldLink) && lib.Entries.Count == 1 && File.Exists(lib.ExeOf(renamed)), "");
        Entry cased = E("RENAMED", bat, a.Args, RunMode.Normal);
        lib.Save(cased, renamed, red);
        Check("rename by case", File.Exists(lib.ExeOf(cased)) && lib.Entries.Count == 1, "");

        string changes = "Heading\r\n\r\n1.10.0\r\n- c\r\n1.9.0\r\n- b\r\n1.2.0\r\n- a";
        Eq("notes since", "\u2022 c\n\u2022 b", Updater.NotesSince(changes, new Version("1.2.0")));
        Eq("no notes", "", Updater.NotesSince(changes, new Version("1.10.0")));
        Check("this version has notes", Updater.NotesSince(File.ReadAllText("CHANGES.txt"), new Version("1.1.0")).Length > 0, "");

        // Calm Tasks shows this list to the owner, so a version can't ship without one.
        int build = int.Parse(File.ReadAllText("VERSION").Trim().Replace(".", "")), listed = 0;
        foreach (object one in (object[])((Dictionary<string, object>)GitHub.Json(File.ReadAllText(".calm/testrun.json")))["cases"])
            if ((int)((Dictionary<string, object>)one)["build"] == build) listed++;
        Check("this version has a public test list", listed > 0, "add cases for build " + build + " to .calm/testrun.json");

        Input(lib, dir);

        string branch = Environment.GetEnvironmentVariable("GITHUB_REF_NAME");
        if (Win && branch != null) Update(branch);
        if (Win) Online(Path.Combine(dir, "online"));
        if (Win) Touches(lib);
        if (Win) WindowsOnly(lib, dir, scripts, bat, ps1, red, cased);
        lib.Delete(lib.Entries[0]);
        Check("delete cleans up", Directory.GetFileSystemEntries(lib.AppsDir).Length == 0 && lib.Entries.Count == 0, "");
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void Go(PageView v, params Nav[] keys) { foreach (Nav n in keys) v.Press(n); }
    static void To(PageView v, string title)
    {
        v.Top.Selected = 0;
        for (int i = 0; i < 100 && v.Top.Current.Title != title; i++) v.Press(Nav.Down);
        Eq("can get to " + title, title, v.Top.Current.Title);
    }

    // Everything a person does with a controller, touch or keyboard, on the real window.
    static void Input(Library lib, string dir)
    {
        Pad pad = new Pad();
        Eq("press that opened the window is ignored", Nav.None, pad.Feed(0x1000, 0, 0, 0));
        pad.Feed(0, 0, 0, 10);
        Eq("A", Nav.Select, pad.Feed(0x1000, 0, 0, 20));
        Eq("holding A does not repeat", Nav.None, pad.Feed(0x1000, 0, 0, 5000));
        Eq("stick down", Nav.Down, pad.Feed(0, 3000, -30000, 5010));
        Eq("not yet", Nav.None, pad.Feed(0, 3000, -30000, 5300));
        Eq("repeats", Nav.Down, pad.Feed(0, 3000, -30000, 5420));
        Eq("faster", Nav.Down, pad.Feed(0, 3000, -30000, 5520));
        Eq("stick drift", Nav.None, pad.Feed(0, 7000, 7000, 5530));
        Eq("D-pad", Nav.Left, pad.Feed(4, 0, 0, 5540));

        Directory.CreateDirectory(Path.Combine(Path.Combine(dir, "pick"), "Zeta"));
        string pick = Path.Combine(dir, "pick");
        File.WriteAllText(Path.Combine(pick, "b.PS1"), ""); File.WriteAllText(Path.Combine(pick, "a.bat"), ""); File.WriteAllText(Path.Combine(pick, "c.dat"), "");
        Func<List<string>, string> names = delegate(List<string> l) { return string.Join(",", l.ConvertAll<string>(Path.GetFileName).ToArray()); };
        Eq("files", "Zeta,a.bat,b.PS1", names(MainForm.Listing(pick, new[] { ".bat", ".ps1" }, false)));
        Eq("all files", "Zeta,a.bat,b.PS1,c.dat", names(MainForm.Listing(pick, new[] { ".bat" }, true)));
        Eq("folders", "Zeta", names(MainForm.Listing(pick, null, false)));

        // Finding things
        string sub = Path.Combine(Path.Combine(pick, "Program Files"), "Game");
        Directory.CreateDirectory(sub);
        foreach (string n in new[] { "game.exe", "texture.png", "unins000.exe" }) File.WriteAllText(Path.Combine(sub, n), "");
        foreach (string n in new[] { "photo.PNG", "notes.txt", "x.zzqq" }) File.WriteAllText(Path.Combine(pick, n), "");
        File.WriteAllText(Path.Combine(pick, "steam.url"), "[InternetShortcut]\r\nURL=steam://rungameid/620\r\n");
        Directory.CreateDirectory(Path.Combine(pick, "skipped"));
        File.WriteAllText(Path.Combine(Path.Combine(pick, "skipped"), "no.exe"), "");
        Finder finder = new Finder(Path.Combine(pick, "skipped"));
        finder.Walk(pick);
        finder.Walk(pick);
        finder.Finish();
        List<string> found = finder.From(0).ConvertAll<string>(delegate(Found x) { return x.Name; });
        found.Sort(StringComparer.OrdinalIgnoreCase);
        Eq("found", "a.bat,b.PS1,game.exe,notes.txt,photo.PNG,steam.url,unins000.exe", string.Join(",", found.ToArray()));
        Func<string, string> search = delegate(string q)
        {
            return string.Join(",", finder.From(0).FindAll(delegate(Found x) { return Finder.Matches(x, q.Split(' ')); }).ConvertAll<string>(delegate(Found x) { return x.Name; }).ToArray());
        };
        Eq("search by type", "b.PS1", search("powershell"));
        Eq("search by extension", "b.PS1", search("ps1"));
        Eq("search by folder and name", "game.exe", search("GAME game.e"));
        Func<string, string> about = delegate(string file) { return Finder.Describe(file, file); };
        Check("explains a script", about(Path.Combine(pick, "b.PS1")).StartsWith("PowerShell script (.ps1)\n"), about(Path.Combine(pick, "b.PS1")));
        Check("explains a game link", about(Path.Combine(pick, "steam.url")).Contains("Points to: steam://rungameid/620"), about(Path.Combine(pick, "steam.url")));
        Check("warns of an uninstaller", about(Path.Combine(sub, "unins000.exe")).Contains("uninstaller"), "");
        Check("says when it is gone", about(Path.Combine(pick, "gone.bat")).Contains("no longer there"), "");
        Check("says what opens it", about(Path.Combine(pick, "notes.txt")).Contains("Opens with: "), about(Path.Combine(pick, "notes.txt")));
        Eq("size", "1.5 MB", Finder.Size(1024 * 1536));
        Eq("nothing opens it", null, Native.OpensWith(".zzqq"));
        Eq("hidden by default", ScriptWindow.Hide, new Entry().Window);

        MainForm f = new MainForm(lib, false);
        PageView v = f.View;
        v.Dock = System.Windows.Forms.DockStyle.None;
        v.Size = new Size(1280, 800);
        v.CreateControl();
        v.Relayout();
        Page home = v.Top;
        int had = lib.Entries.Count;
        Go(v, Nav.Y);
        Eq("Y: new shortcut", "What should it open?", v.Top.Title);
        To(v, "Type a path or link");
        Go(v, Nav.Select);
        KeyboardPage k = (KeyboardPage)v.Top;
        foreach (string key in new[] { "s", "t", "#+=", ";" }) Tap(v, key == "s" ? "S" : key);
        using (Bitmap b = new Bitmap(v.Width, v.Height))
        {
            v.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
            Rectangle key = k.Items[25].Box;
            Check("keys are drawn", b.GetPixel(key.Left + 12, v.Content.Top + key.Top + 12).ToArgb() != b.GetPixel(4, v.Content.Top + 20).ToArgb(), "");
        }
        Eq("tapped", "St;", k.Value);
        Go(v, Nav.X, Nav.X, Nav.X);
        Eq("X deletes", "", k.Value);
        Tap(v, "abc");
        k.Insert("steam://x");
        Go(v, Nav.PageUp); Tap(v, "n"); Go(v, Nav.Start);
        Eq("edit page", "New shortcut", v.Top.Title);
        To(v, "Opens");
        Eq("typed with caret", "steam://nx", v.Top.Current.Detail);
        To(v, "Name"); Go(v, Nav.Select);
        foreach (char c in "Pad test") v.Top.Typed(c);
        Go(v, Nav.Select);
        Eq("real keyboard: Enter is done", "Pad test", v.Top.Current.Detail);
        To(v, "Run as"); Go(v, Nav.Select, Nav.Down, Nav.Select);
        Eq("choice", "Administrator, no prompt", v.Top.Current.Detail);
        Go(v, Nav.Start);
        Eq("refused", "Not saved yet", v.Top.Title);
        Go(v, Nav.Back);
        Eq("back to the edits", "New shortcut", v.Top.Title);
        To(v, "Run as"); Go(v, Nav.Select, Nav.Up, Nav.Select, Nav.Start);
        Eq("saved", "Saved", v.Top.Title);
        Go(v, Nav.Back);
        Check("home, on the new one", v.Top == home && home.Current.Title == "Pad test" && lib.Entries.Count == had + 1, home.Current.Title);
        Go(v, Nav.Select); To(v, "Edit"); Go(v, Nav.Select);
        To(v, "Script window"); Go(v, Nav.Select, Nav.Down, Nav.Select, Nav.Back);
        Eq("asks before losing changes", "Leave without saving?", v.Top.Title);
        Go(v, Nav.Select);
        Eq("cancel is first", "Edit shortcut", v.Top.Title);
        Go(v, Nav.Back, Nav.Down, Nav.Select);
        Check("left", v.Top == home, v.Top.Title);
        Go(v, Nav.Select); To(v, "Delete"); Go(v, Nav.Select, Nav.Down, Nav.Select);
        Check("deleted", v.Top == home && lib.Entries.Count == had, v.Top.Title);

        foreach (Size s in new[] { new Size(1280, 720), new Size(1280, 800), new Size(1920, 1080), new Size(1920, 1200), new Size(2560, 1600) })
            foreach (float dpi in new[] { 1, 1.5f, 2, 3 })
            {
                float unit = PageView.Unit(s.Width, s.Height, dpi);
                Page keys = new KeyboardPage("", "", null);
                keys.Arrange(s.Width, unit);
                Check("keyboard fits " + s + " at " + dpi, keys.Height + 140 * unit <= s.Height, "" + keys.Height);
            }

        // GitHub: the shapes of the owner's real releases
        string releases = "[{\"draft\":false,\"assets\":[{\"name\":\"TrailerSaver-android.apk\",\"size\":9},{\"name\":\"version.json\",\"size\":1},{\"name\":\"TrailerSaver-windows.zip\",\"size\":123,"
            + "\"browser_download_url\":\"https://github.com/o/r/releases/download/latest/TrailerSaver-windows.zip\",\"digest\":\"sha256:ab\",\"updated_at\":\"2026-12-21T05:42:18Z\"}]}]";
        object repo = GitHub.Json("{\"name\":\"trailersaver\",\"description\":null}");
        GitHubApp app = GitHub.Pick(repo, GitHub.Json(releases));
        Eq("app name", "TrailerSaver", app.Name);
        Eq("app date", new DateTime(2026, 12, 21, 5, 42, 18), app.Date);
        Check("app download", app.Size == 123 && app.Sha256 == "ab" && app.About == "" && app.Url.EndsWith("windows.zip"), app.Url);
        Eq("Android only", null, GitHub.Pick(repo, GitHub.Json("[{\"assets\":[{\"name\":\"CalmTasks.apk\"},{\"name\":\"version.json\"}]}]")));
        Eq("no releases", null, GitHub.Pick(repo, GitHub.Json("[]")));
        Eq("plain exe", "SteamDrmCheck", GitHub.NameOf("SteamDrmCheck.exe", "steam-drm-check"));
        Eq("name with version", "Cool-Tool", GitHub.NameOf("Cool-Tool_v1.2.3_win-x64.zip", "r"));
        Eq("name of nothing", "r", GitHub.NameOf("windows.zip", "r"));
        Check("Windows first", GitHub.Score("a-win-x64.zip") > GitHub.Score("a.zip") && GitHub.Score("a-macos.zip") == 0 && GitHub.Score("a-win-arm64.zip") == 0
            && GitHub.Score("a-setup.exe") == 0 && GitHub.Score("charm-win.zip") > 0, "");
        Eq("account link", "some-one", GitHub.CleanAccount(" https://github.com/some-one/repo "));
        Eq("not an account", null, GitHub.CleanAccount("no spaces"));

        GitHub hub = new GitHub(dir);
        string make = Path.Combine(dir, "make"), zip = Path.Combine(dir, "download.zip");
        Directory.CreateDirectory(Path.Combine(make, "data"));
        File.WriteAllText(Path.Combine(make, "trailersaver.exe"), "one");
        File.WriteAllText(Path.Combine(make, "crashpad_handler.exe"), "a much bigger helper");
        File.WriteAllText(Path.Combine(Path.Combine(make, "data"), "x.dll"), "x");
        System.IO.Compression.ZipFile.CreateFromDirectory(make, zip);
        app.Size = new FileInfo(zip).Length;
        Refuses("damaged download", delegate { hub.Unpack(app, zip, Path.Combine(dir, "s1")); });
        app.Sha256 = "";
        string exe = hub.Unpack(app, zip, Path.Combine(dir, "s2"));
        Eq("the right program", "trailersaver.exe", Path.GetFileName(exe));
        Check("all files", File.Exists(Path.Combine(Path.Combine(hub.DirOf(app), "data"), "x.dll")), "");
        File.WriteAllText(Path.Combine(hub.DirOf(app), "settings.txt"), "mine");
        using (File.OpenRead(exe)) if (Win) Refuses("running", delegate { hub.Unpack(app, zip, Path.Combine(dir, "s3")); });
        hub.Unpack(app, zip, Path.Combine(dir, "s4"));
        Check("again, keeps the app's own files", File.Exists(Path.Combine(hub.DirOf(app), "settings.txt")), "");
        File.SetLastWriteTimeUtc(exe, app.Date.AddMinutes(-5));
        Check("up to date", !hub.Newer(app), "");
        app.Date = app.Date.AddDays(1);
        Check("newer one", hub.Newer(app), "");

        v.Push(f.GitHubPage(hub, "o", new List<GitHubApp>(new[] { app }), new List<string>(new[] { "calm-tasks" })));
        Check("newer shown", v.Top.Current.Detail.Contains("Newer version"), v.Top.Current.Detail);
        Go(v, Nav.Start);
        Eq("nothing checked", "Nothing is checked", v.Top.Title);
        Go(v, Nav.Back, Nav.Select);
        Eq("checked", (bool?)true, v.Top.Current.Check);
        v.PopTo(home);
        Eq("shortcut made", "TrailerSaver", f.AddDownloaded(app, exe));
        Eq("only once", "TrailerSaver", f.AddDownloaded(app, exe));
        Eq("one more", had + 1, lib.Entries.Count);
        lib.Delete(lib.Entries[lib.Entries.Count - 1]);

        // The report must never give away what is in Winhanced's files.
        string win = Path.Combine(dir, "Winhanced");
        Directory.CreateDirectory(win);
        File.WriteAllText(Path.Combine(win, "library.json"), "{\"apps\":[{\"name\":\"App Shortcuts Editor\",\"token\":\"SECRET\",\"on\":true}],\"someone@example.com\":{\"id\":5},\"76561198000000000\":1}");
        File.WriteAllText(Path.Combine(win, "library.db"), "SQLite\0CREATE TABLE Apps (Id INTEGER, Path TEXT DEFAULT 'SECRET')\0row SECRET");
        System.Text.StringBuilder told = new System.Text.StringBuilder();
        Report.Folder(told, win);
        string t2 = told.ToString();
        Check("report is useful", t2.Contains("apps: [1 x { name: text, token: text, on: yes/no }]") && t2.Contains("table Apps: Id INTEGER, Path TEXT") && t2.Contains("App Shortcuts is in here"), t2);
        Check("report keeps secrets", !t2.Contains("SECRET") && !t2.Contains("example.com") && !t2.Contains("7656"), t2);

        New(lib, dir, f);

        string used = null;
        f.Find(finder, delegate(string target, string name) { used = target + "|" + name; });
        Eq("launchable ones", "5 found.", v.Top.Text);
        Go(v, Nav.X); To(v, "Scripts"); Go(v, Nav.Select);
        Eq("only scripts", "2 found.", v.Top.Text);
        Go(v, Nav.Y); foreach (char c in "ps1") v.Top.Typed(c); Go(v, Nav.Select);
        Eq("searched", "1 found.", v.Top.Text);
        Go(v, Nav.Select);
        Eq("info", "b.PS1", v.Top.Title);
        Go(v, Nav.Down);
        Eq("path to copy", Path.Combine(pick, "b.PS1"), v.Top.Current.Detail);
        if (Win)
        {
            Go(v, Nav.Select);
            Eq("copied", Path.Combine(pick, "b.PS1"), System.Windows.Forms.Clipboard.GetText());
        }
        Go(v, Nav.Up, Nav.Select);
        Eq("used", Path.Combine(pick, "b.PS1") + "|b", used);
        v.PopTo(home);

        // Every item can be reached with directions alone.
        Page grid = new Page();
        for (int i = 0; i < 23; i++) { Item t = grid.Add("" + i, "", null); t.Cells = i == 0 || i == 12 ? 0 : 1; }
        foreach (Page p in new[] { grid, new KeyboardPage("", "", null) })
        {
            p.Arrange(1000, 1);
            List<int> seen = new List<int>(new[] { 0 });
            for (int i = 0; i < seen.Count; i++)
                foreach (Nav n in new[] { Nav.Up, Nav.Down, Nav.Left, Nav.Right })
                {
                    p.Selected = seen[i];
                    int to = p.Next(n);
                    if (!seen.Contains(to)) seen.Add(to);
                }
            Eq("all reachable", p.Items.Count, seen.Count);
        }
        f.Dispose();
    }

    // Websites, order, backup and the doctor.
    static void New(Library lib, string dir, MainForm f)
    {
        PageView v = f.View;
        Page home = v.Top;
        Eq("address", "https://example.com/", Web.Clean(" example.com "));
        Eq("address keeps quotes out", "https://example.com/?a=%22b%27", Web.Clean("https://example.com/?a=\"b'"));
        Check("not addresses", Web.Clean("hello") == null && Web.Clean("a b.com") == null && Web.Clean("file:///c:/x.y") == null && Web.Clean("") == null, "");
        Eq("site name", "Netflix", Web.NameOf("https://www.netflix.com/browse"));
        Eq("best icon first", "https://a.com/big.png https://b.com/t.png https://a.com/x/s.ico https://a.com/apple-touch-icon.png https://a.com/favicon.ico", string.Join(" ", Web.IconLinks(
            "<link rel=\"shortcut icon\" href='s.ico'><link rel=apple-touch-icon href=//b.com/t.png><link rel=icon sizes=192x192 href=\"/big.png\"><link rel=icon href=v.svg><link rel=stylesheet href=a.css>", "https://a.com/x/").ToArray()));
        Entry site = Web.Shortcut("S", "https://a.com/", "C:\\msedge.exe");
        Eq("site remembered", "https://a.com/", Web.AddressOf(site));
        string edge = Path.Combine(dir, "msedge.exe"), chrome = Path.Combine(dir, "chrome.exe");
        List<string> both = new List<string>(new[] { edge, chrome });
        Eq("default browser", chrome, Web.Pick(both, "", "C:\\x\\Chrome.exe".Replace('\\', Path.DirectorySeparatorChar)));
        Eq("chosen browser first", edge, Web.Pick(both, "Edge", chrome));
        Eq("chosen browser is gone", chrome, Web.Pick(both, "Brave", chrome));
        Eq("Firefox can't", edge, Web.Pick(both, "", Path.Combine(dir, "firefox.exe")));
        Eq("no browser", null, Web.Pick(new List<string>(), "", null));
        File.WriteAllText(edge, ""); File.WriteAllText(chrome, "");
        Entry web = Web.Shortcut("Web", "https://a.com/", edge);
        lib.Save(web, null, Web.Letter("Web"));
        Check("website moves to the browser", lib.UseBrowser(chrome) && web.Target == chrome && File.Exists(lib.ExeOf(web)) && !lib.UseBrowser(chrome), web.Target);
        lib.Arranged();
        Eq("and stays there", chrome, new Library(lib.Root, lib.StartMenu).Entries.Find(delegate(Entry e) { return e.Name == "Web"; }).Target);
        lib.Delete(web);

        string bats = Path.Combine(dir, "doctor");
        Directory.CreateDirectory(bats);
        Func<string, string, Entry> script = delegate(string name, string text)
        {
            string file = Path.Combine(bats, name + ".bat");
            File.WriteAllText(file, text);
            Entry e = E(name, file, "", RunMode.Normal);
            lib.Save(e, null, Web.Letter(name));
            return e;
        };
        int had = lib.Entries.Count;
        Entry one = script("One", "@echo hi\r\npause\r\n"), two = script("Two", "net stop thing\r\n"), three = script("Three", "echo fine\r\n");
        Func<Entry, string, List<Problem>> check = delegate(Entry e, string found) { return Doctor.Check(lib, e, delegate(string n) { return found == null ? new List<string>() : new List<string>(found.Split('|')); }); };
        Eq("healthy", 0, check(three, null).Count);
        List<Problem> l = check(one, null);
        Check("hidden question", l.Count == 1 && l[0].Title.Contains("waits for an answer"), l.Count.ToString());
        l = check(two, null);
        Check("needs admin", l.Count == 1 && l[0].Title.Contains("administrator"), l.Count.ToString());
        Entry c = two.Copy();
        l[0].Fix(c);
        Eq("admin fix", RunMode.AdminSilent, c.Mode);

        // A failed run, as the launcher writes it down
        Directory.CreateDirectory(lib.LogOf(three));
        File.WriteAllText(Path.Combine(lib.LogOf(three), "output-1.txt"), "Access is denied.\r\n");
        File.WriteAllLines(Path.Combine(lib.LogOf(three), "last.txt"), new[] { DateTime.Now.ToString("o"), "0", "output-1.txt", "5" });
        Run run = Run.Of(lib, three, null);
        Check("failed run", run.Failed && run.Code == 5 && run.Output == "Access is denied.", run.Summary);
        l = check(three, null);
        Check("denied last time", l.Count == 1 && l[0].Title.Contains("administrator"), l.Count.ToString());
        v.PopTo(home);
        Eq("warning on the tile", "!", home.Items.Find(delegate(Item i) { return i.Title == "Three"; }).Badge);
        File.WriteAllLines(Path.Combine(lib.LogOf(three), "last.txt"), new[] { DateTime.Now.ToString("o"), "0", "" });
        Check("stopped run", Run.Of(lib, three, null).Stopped, "");
        Directory.Delete(lib.LogOf(three), true);

        // Moved: found again, and repaired with the button
        string moved = Path.Combine(Path.Combine(dir, "pick"), "Three.bat");
        File.Move(three.Target, moved);
        l = check(three, null);
        Check("gone", l.Count == 1 && l[0].Fix == null && l[0].Choices == null, "");
        Eq("several found", 2, check(three, "a|b")[0].Choices.Count);
        l = check(three, moved);
        f.ShowProblems(three, l);
        Eq("fix is first", "Fix it", v.Top.Current.Title);
        Go(v, Nav.Select);
        Eq("fixed", "Fixed", v.Top.Title);
        three = lib.Entries.Find(delegate(Entry e) { return e.Name == "Three"; });
        Eq("points to the new place", moved, three.Target);
        v.PopTo(home);
        File.Delete(lib.ExeOf(three));
        l = check(three, null);
        Check("own file gone", l.Count == 1 && l[0].Title.Contains("own file"), "");
        f.ShowProblems(three, l); Go(v, Nav.Select); v.PopTo(home);
        Check("made again", File.Exists(lib.ExeOf(three)), "");
        three = lib.Entries.Find(delegate(Entry e) { return e.Name == "Three"; });

        // Themes: everything readable, and the choice is kept
        foreach (Theme t in Theme.All)
        {
            double worst = 99;
            foreach (Color on in new[] { t.Back, t.Panel, t.Raised, t.Pressed }) worst = Math.Min(worst, Contrast(t.Text, on));
            foreach (Color on in new[] { t.Back, t.Panel, t.Raised }) worst = Math.Min(worst, Contrast(t.Dim, on));
            worst = Math.Min(worst, Contrast(t.OnAccent, t.Accent));
            Check("readable: " + t.Name, worst >= 4.5, worst.ToString("0.0"));
            double ring = Math.Min(Math.Min(Contrast(t.Focus, t.Back), Contrast(t.Focus, t.Panel)), Math.Min(Contrast(t.Focus, t.Raised), Contrast(t.Focus, t.Accent)));
            Check("selection stands out: " + t.Name, ring >= 2.5, ring.ToString("0.0"));
        }
        Go(v, Nav.Start); To(v, "Theme"); Go(v, Nav.Select);
        Eq("current theme", "Midnight  \u2713", v.Top.Current.Title);
        To(v, "Light"); Go(v, Nav.Select);
        Eq("new theme", "Light  \u2713", v.Top.Current.Title);
        Eq("applied", Theme.Find("Light").Back.ToArgb(), f.BackColor.ToArgb());
        Go(v, Nav.Back);
        Eq("shown in the menu", "Light", v.Top.Items[0].Detail);
        v.PopTo(home);
        using (MainForm next = new MainForm(lib, false)) Eq("kept next time", Theme.Find("Light").Back.ToArgb(), next.BackColor.ToArgb());

        // Order and groups
        Func<string> order = delegate { return string.Join(",", home.Items.FindAll(delegate(Item i) { return Array.IndexOf(new[] { "One", "Two", "Three", "Tools" }, i.Title) >= 0; }).ConvertAll<string>(delegate(Item i) { return i.Title; }).ToArray()); };
        Eq("order", "One,Two,Three", order());
        Open(v, "Three"); To(v, "Pin to the front"); Go(v, Nav.Select);
        Check("pinned", v.Top == home && order() == "Three,One,Two", order());
        Open(v, "One"); To(v, "Group"); Go(v, Nav.Select); To(v, "New group"); Go(v, Nav.Select);
        foreach (char ch in "Tools") v.Top.Typed(ch);
        Go(v, Nav.Start);
        Check("grouped", v.Top == home && order() == "Three,Two,Tools,One" && home.Items.Find(delegate(Item i) { return i.Title == "Tools"; }).Header, order());
        Open(v, "Two"); To(v, "Move"); Go(v, Nav.Select);
        v.Top.Selected = v.Top.Items.FindIndex(delegate(Item i) { return i.Title == "One"; }); Go(v, Nav.Select);
        Eq("moved into the group", "Three,Tools,Two,One", order());
        Eq("kept", "Tools", new Library(lib.Root, lib.StartMenu).Entries.Find(delegate(Entry e) { return e.Name == "Two"; }).Group);
        home.Selected = 0;
        for (int i = 0; i < 20; i++) { Go(v, Nav.Down); Check("not on a heading", !home.Current.Header, home.Current.Title); if (home.Next(Nav.Down) == home.Selected) break; }

        // Backup to another "device", where one script is missing
        string zip = Path.Combine(dir, "backup.zip");
        Backup.Save(lib, zip);
        File.Delete(one.Target);
        Library other = new Library(Path.Combine(dir, "other"), Path.Combine(dir, "menu2"));
        List<string> problems = new List<string>();
        Eq("restored", lib.Entries.Count, Backup.Restore(other, zip, problems));
        Entry back = other.Entries.Find(delegate(Entry e) { return e.Name == "One"; });
        Check("script came along", back.Target.StartsWith(other.Root) && File.ReadAllText(back.Target).StartsWith("@echo hi") && back.Group == "Tools" && problems.Count == 0, back.Target);
        Eq("not twice", 0, Backup.Restore(other, zip, problems));
        Eq("says why", lib.Entries.Count, problems.Count);
        foreach (string n in new[] { "One", "Two", "Three" }) lib.Delete(lib.Entries.Find(delegate(Entry e) { return e.Name == n; }));
        Eq("all gone again", had, lib.Entries.Count);
        v.PopTo(home);

        // An app from GitHub says on its tile and its page that there is a newer version
        GitHub hub = new GitHub(lib.Root);
        string tool = Path.Combine(Path.Combine(hub.Root, "tool"), "Tool.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(tool));
        File.WriteAllText(tool, "x");
        Entry fromHub = E("Tool", tool, "", RunMode.Normal);
        lib.Save(fromHub, null, Web.Letter("Tool"));
        Eq("not from GitHub without its note", null, hub.MarkOf(tool));
        File.WriteAllLines(hub.Root + Path.DirectorySeparatorChar + "tool.date", new[] { "2026-01-01T00:00:00Z", "o/tool" });
        Check("from GitHub", hub.MarkOf(tool) != null && hub.MarkOf(two.Target) == null, "");
        v.PopTo(home); f.ShowNewer(hub, new List<GitHubApp>());
        Open(v, "Tool");
        Eq("can check", "Check for a new version", v.Top.Items[1].Title);
        v.PopTo(home);
        f.ShowNewer(hub, new List<GitHubApp>(new[] { new GitHubApp { Name = "Tool", Repo = "tool", FullName = "o/tool", Date = DateTime.UtcNow.AddDays(1) } }));
        Eq("arrow on the tile", "\u2191", home.Items.Find(delegate(Item i) { return i.Title == "Tool"; }).Badge);
        Open(v, "Tool");
        Check("can update", v.Top.Items[1].Title == "Update" && v.Top.Items[1].Accent, v.Top.Items[1].Title);
        v.PopTo(home);
        lib.Delete(fromHub);
        f.ShowNewer(new GitHub(dir), new List<GitHubApp>(new[] { new GitHubApp { Name = "TrailerSaver" } }));
        Eq("new version card", "New version of TrailerSaver", home.Items[0].Title);
        f.ShowNewer(new GitHub(dir), new List<GitHubApp>());
        Eq("card goes away", "New shortcut", home.Items[0].Title);
    }

    static double Contrast(Color a, Color b)
    {
        double x = Light(a), y = Light(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
    static double Light(Color c)
    {
        Func<int, double> part = delegate(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); };
        return 0.2126 * part(c.R) + 0.7152 * part(c.G) + 0.0722 * part(c.B);
    }

    static void Open(PageView v, string tile)
    {
        v.Top.Selected = v.Top.Items.FindIndex(delegate(Item i) { return i.Title == tile; });
        v.Press(Nav.Select);
    }

    static void Tap(PageView v, string title)
    {
        v.Top.Selected = v.Top.Items.FindIndex(delegate(Item i) { return i.Title == title; });
        v.Press(Nav.Select);
    }

    // Updates the copy that Install.cmd put in place, while it is running. Needs the branch to be on GitHub.
    static void Update(string branch)
    {
        string exe = Library.Open().EditorExe;
        // GitHub may serve the old file for up to five minutes after a push.
        for (int i = 0; i < 36 && Updater.Latest(branch) < Updater.Installed; i++) Thread.Sleep(10000);
        Eq("latest version", Updater.Installed, Updater.Latest(branch));
        Check("notes on GitHub", Updater.Notes(branch, new Version("0.0")).StartsWith("\u2022 "), "");
        DateTime before = File.GetLastWriteTimeUtc(exe);
        using (Process running = Process.Start(exe))
        {
            Thread.Sleep(3000);
            Check("editor stays open", !running.HasExited, "it closed");
            string steps = "";
            Updater.Install(branch, exe, delegate(string s) { steps += s; });
            Eq("update steps", "Downloading\u2026Installing\u2026", steps);
            Check("update replaced the running editor", File.GetLastWriteTimeUtc(exe) > before && File.Exists(exe + ".old"), "");
            running.Kill();
            running.WaitForExit();
        }
        Updater.CleanUp(exe);
        Check("old editor removed", !File.Exists(exe + ".old"), "");
        before = File.GetLastWriteTimeUtc(exe);
        bool threw = false;
        try { Updater.Install("no-such-branch", exe, delegate { }); } catch (Exception) { threw = true; }
        Check("failed download keeps the editor", threw && File.GetLastWriteTimeUtc(exe) == before, "");
        // Make the build itself fail by hiding the compiler from Install.cmd.
        string windir = Environment.GetEnvironmentVariable("WINDIR");
        threw = false;
        Environment.SetEnvironmentVariable("WINDIR", "C:\\nowhere");
        try { Updater.Install(branch, exe, delegate { }); } catch (Exception) { threw = true; }
        Environment.SetEnvironmentVariable("WINDIR", windir);
        Check("failed build puts the editor back", threw && File.GetLastWriteTimeUtc(exe) == before && !File.Exists(exe + ".old"), "");
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Touch
    {
        public int Type, Id, Frame, Flags; public IntPtr Device, Window;
        public int X, Y, HX, HY, RawX, RawY, RawHX, RawHY, Time, History, Data, KeyStates; public long Counter; public int Change, Padding;
        public int TouchFlags, Mask, L, T, R, B, RL, RT, RR, RB, Orientation, Pressure;
    }
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool InitializeTouchInjection(int max, int mode);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool InjectTouchInput(int count, ref Touch t);

    // The real thing, over the network, with this project's own GitHub account.
    static void Online(string dir)
    {
        GitHub hub = new GitHub(dir);
        List<string> without = new List<string>();
        List<GitHubApp> apps;
        try { apps = hub.List(hub.Account, without); }
        catch (UserError e) { Console.WriteLine("      GitHub: skipped, " + e.Message); return; } // shared machines run out of questions
        foreach (GitHubApp a in apps) Console.WriteLine("      GitHub: " + a.Name + ", " + a.File + ", " + Finder.Size(a.Size) + ", " + a.Date);
        Console.WriteLine("      GitHub: nothing for Windows in " + string.Join(", ", without.ToArray()));
        Check("GitHub has apps", apps.Count > 0, "");
        foreach (GitHubApp a in apps)
        {
            int last = 0;
            string exe = hub.Install(a, delegate(int n) { last = n; });
            Check("downloaded " + a.Name, File.Exists(exe) && last == 100 && !hub.Newer(a), exe + " " + last);
            Console.WriteLine("      GitHub: " + exe.Substring(dir.Length));
            // The same app as an old version that is open: it is noticed, closed and replaced.
            string mark = hub.MarkOf(exe);
            Check("knows where it came from", hub.Latest(mark).Url == a.Url && !hub.Updates().Exists(delegate(GitHubApp o) { return o.Repo == a.Repo; }), "");
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) continue;
            long size = new FileInfo(exe).Length;
            File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), exe, true);
            File.SetLastWriteTimeUtc(exe, new DateTime(2026, 1, 1));
            File.WriteAllLines(mark, new[] { "2026-01-01T00:00:00Z", a.FullName });
            GitHubApp newer = hub.Updates().Find(delegate(GitHubApp o) { return o.Repo == a.Repo; });
            Check("finds the new version", newer != null, "");
            using (Process old = Process.Start(new ProcessStartInfo(exe, "-n 60 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true }))
            {
                Thread.Sleep(500);
                Eq("sees that it is open", 1, hub.Running(newer).Count);
                hub.Close(newer);
                Check("closed it", old.HasExited && hub.Running(newer).Count == 0, "");
            }
            exe = hub.Install(newer, delegate(int n) { });
            Check("updated " + a.Name, new FileInfo(exe).Length == size && !hub.Newer(newer), exe);
        }
    }

    static void Pump(int ms)
    {
        for (int i = 0; i < ms / 10; i++) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(10); }
    }
    static void Finger(PageView v, int x, int y, int flags)
    {
        Point p = v.PointToScreen(new Point(x, y));
        Touch t = new Touch();
        t.Type = 2; t.Flags = flags; t.X = p.X; t.Y = p.Y; t.Mask = 7; t.Orientation = 90; t.Pressure = 32000;
        t.L = p.X - 2; t.R = p.X + 2; t.T = p.Y - 2; t.B = p.Y + 2;
        if (!InjectTouchInput(1, ref t)) Check("finger", false, "error " + Marshal.GetLastWin32Error());
        Pump(20);
    }

    // Real touches through Windows, on the real window.
    static void Touches(Library lib)
    {
        Stopwatch clock = Stopwatch.StartNew();
        Finder all = new Finder("");
        all.Start();
        while (!all.Done && clock.ElapsedMilliseconds < 15000) Thread.Sleep(100);
        bool complete = all.Done; // these machines have millions of files
        all.Stop();
        while (!all.Done) Thread.Sleep(100);
        List<Found> found = all.From(0), apps = found.FindAll(delegate(Found one) { return one.Kind == Kind.App; });
        int located = apps.FindAll(delegate(Found one) { return Native.AppPath(one.Target) != null; }).Count;
        Console.WriteLine("      this machine: " + found.Count + " found in " + clock.ElapsedMilliseconds + " ms, all of it: " + complete + ", " + apps.Count + " apps, " + located + " with a path");
        Check("finds what is on the machine", apps.Count > 0 && located > 0 && found.Exists(delegate(Found one) { return one.Kind.Group == Group.Program; }), "");
        Eq("no controller, no input", Nav.None, new Pad().Poll(0));
        MainForm f = new MainForm(lib, false);
        f.Show(); f.Activate(); Pump(500);
        PageView v = f.View;
        Check("full screen", f.Bounds.Contains(System.Windows.Forms.Screen.PrimaryScreen.Bounds), f.Bounds.ToString());
        if (!InitializeTouchInjection(1, 3)) { Check("touch injection", false, "error " + Marshal.GetLastWin32Error()); return; }
        const int Down = 0x10006, Move = 0x20006, Up = 0x40000;
        Rectangle r = v.Top.Items.Find(delegate(Item i) { return i.Title == "New shortcut"; }).Box;
        int x = r.Left + r.Width / 2, y = r.Top + r.Height / 2 + v.Content.Top;
        Finger(v, x, y, Down); Finger(v, x + 2, y + 1, Move); Finger(v, x + 2, y + 1, Up); Pump(300);
        Eq("tap opens", "What should it open?", v.Top.Title);
        Page p = v.Top;
        x = v.Width / 2; y = v.Content.Bottom - 40;
        Finger(v, x, y, Down);
        for (int i = 1; i <= 10; i++) Finger(v, x, y - i * 15, Move);
        Finger(v, x, y - 150, Up); Pump(600);
        Check("swipe scrolls and opens nothing", v.Top == p && p.Scroll > 60, v.Top.Title + " " + p.Scroll + " of " + p.Height + " in " + v.Content);
        Finger(v, 50, 36, Down);
        // A long press must not turn into a right click. Windows lifts a finger that isn't refreshed often enough.
        for (Stopwatch held = Stopwatch.StartNew(); held.ElapsedMilliseconds < 1500; ) Finger(v, 50, 36, Move);
        Finger(v, 50, 36, Up); Pump(300);
        Eq("tap goes back", "App Shortcuts", v.Top.Title);
        f.Close(); f.Dispose();
    }

    static void WindowsOnly(Library lib, string dir, string scripts, string bat, string ps1, Bitmap red, Entry normal)
    {
        Eq("link target", lib.ExeOf(normal), Native.ReadLink(lib.LinkOf(normal)).Target);
        using (Bitmap i = Icons.Load(lib.ExeOf(normal)))
            Check("Windows shows our icon", i.GetPixel(128, 128).R > 240 && i.GetPixel(128, 128).G < 15, i.GetPixel(128, 128).ToString());
        using (Bitmap i = Icons.Load(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")))
            Check("explorer icon has transparency", i.GetPixel(0, 0).A == 0 && i.GetPixel(128, 128).A > 200, i.GetPixel(128, 128).ToString());
        var apps = Native.InstalledApps();
        Check("installed apps listed", apps.Count > 5, apps.Count.ToString());
        using (Bitmap i = Icons.Load(apps[0].Target)) Eq("installed app icon", 256, i.Width);

        using (Process.Start(lib.ExeOf(normal))) { }
        Check("bat via launcher", WaitFor(Path.Combine(scripts, "one.txt")).EndsWith("|two words|" + scripts), WaitFor(Path.Combine(scripts, "one.txt")));
        Entry p = E("PS", ps1, "ps \"x y\"", RunMode.Normal);
        lib.Save(p, null, red);
        using (Process.Start(lib.ExeOf(p))) { }
        Eq("ps1 via launcher", "x y|" + scripts, WaitFor(Path.Combine(scripts, "ps.txt")));
        lib.Delete(p);

        // How a run went. The program it starts keeps running and must not hold anything up.
        string failing = Path.Combine(scripts, "fail.bat"), failing1 = Path.Combine(scripts, "fail.ps1");
        File.WriteAllText(failing, "@echo off\r\necho out %~1\r\necho err 1>&2\r\nstart \"\" /b ping -n 20 127.0.0.1\r\nexit /b 3\r\n");
        File.WriteAllText(failing1, "param($a)\r\nWrite-Output \"got $a\"\r\nthrow 'broken'\r\n");
        foreach (ScriptWindow w in new[] { ScriptWindow.Hide, ScriptWindow.Show })
        {
            Entry x = E("Fails " + w, failing, "\"a b\"", RunMode.Normal);
            x.Window = w;
            lib.Save(x, null, red);
            for (int again = 0; again < 2; again++)
            {
                using (Process q = Process.Start(lib.ExeOf(x))) Check("launcher ends with the script, " + w, q.WaitForExit(10000), "");
                Run r = Run.Of(lib, x, null);
                Check("exit code, " + w, r != null && r.Failed && r.Code == 3, r == null ? "none" : r.Summary);
                if (w == ScriptWindow.Hide) Check("what it said", r.Output.StartsWith("out a b\nerr"), r.Output);
            }
            foreach (Process q in Process.GetProcessesByName("ping")) q.Kill();
            Thread.Sleep(300);
            lib.Delete(x);
        }
        Entry y = E("Fails PS", failing1, "\"c d\"", RunMode.Normal);
        lib.Save(y, null, red);
        using (Process q = Process.Start(lib.ExeOf(y))) q.WaitForExit(20000);
        Run ry = Run.Of(lib, y, null);
        Check("PowerShell error", ry != null && ry.Code == 1 && ry.Output.StartsWith("got c d") && ry.Output.Contains("broken"), ry == null ? "none" : ry.Summary + ry.Output);
        Process.Start(new ProcessStartInfo("cmd.exe", "/c \"echo [ZoneTransfer]>\"" + failing1 + ":Zone.Identifier\"\"") { UseShellExecute = false }).WaitForExit();
        Check("from the internet", Native.IsBlocked(failing1), "");
        Native.Unblock(failing1);
        Check("unblocked", !Native.IsBlocked(failing1) && File.Exists(failing1), "");
        lib.Delete(y);

        // Stuck on a question nobody can see: it can still be fixed, and nothing stays behind
        string asks = Path.Combine(scripts, "asks.bat");
        File.WriteAllText(asks, "@echo off\r\necho Sure?\r\npause\r\n");
        Entry stuck = E("Stuck", asks, "", RunMode.Normal);
        lib.Save(stuck, null, red);
        Process launcher = Process.Start(lib.ExeOf(stuck));
        Check("waits", !launcher.WaitForExit(3000), "");
        Run rs = Run.Of(lib, stuck, null);
        Check("still running", rs.Running && rs.Output.StartsWith("Sure?"), rs.Summary + rs.Output);
        lib.Save(stuck.Copy(), stuck, red);
        stuck = lib.Entries[lib.Entries.Count - 1];
        Check("saved while running", File.Exists(lib.ExeOf(stuck)) && !launcher.HasExited, "");
        launcher.Kill(); launcher.WaitForExit();
        foreach (Process q in Process.GetProcessesByName("cmd")) if (q.MainWindowTitle.Contains("asks")) q.Kill();
        launcher = Process.Start(lib.ExeOf(stuck));
        launcher.WaitForExit(3000);
        List<Problem> why = Doctor.Check(lib, stuck, null);
        Check("knows it is stuck", why.Count == 1 && why[0].About.Contains("will be closed"), why.Count.ToString());
        Entry cured = stuck.Copy();
        why[0].Fix(cured);
        Check("closed", launcher.WaitForExit(5000) && cured.Window == ScriptWindow.Show, "");
        lib.Save(cured, stuck, red);
        lib.Delete(cured);

        Console.WriteLine("      default browser: " + Native.DefaultBrowser() + ", websites use " + Web.Browser(lib));
        Bitmap siteIcon = Web.Icon("https://github.com/", "GitHub");
        foreach (string browser in Web.Browsers())
        {
            string title = Web.TitleOf(browser), process = Path.GetFileNameWithoutExtension(browser);
            // Once with the browser closed and once with it open already, as it often is
            foreach (bool open in new[] { false, true })
            {
                List<IntPtr> before = new List<IntPtr>();
                if (open)
                {
                    using (Process.Start(browser, "--no-first-run --new-window about:blank")) { }
                    for (int i = 0; i < 40 && before.Count == 0; i++) { Thread.Sleep(250); before = WindowsOf(process); }
                    Check(title + " is open", before.Count > 0, "");
                    Thread.Sleep(1000);
                    before = WindowsOf(process);
                }
                Entry s = Web.Shortcut("Site", "https://github.com/", browser);
                lib.Save(s, null, siteIcon);
                using (Process.Start(lib.ExeOf(s))) { }
                bool full = false;
                Rectangle screen = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                string seen = "";
                for (int i = 0; i < 60 && !full; i++)
                {
                    Thread.Sleep(250);
                    seen = "";
                    foreach (IntPtr h in WindowsOf(process))
                    {
                        Rect at;
                        GetWindowRect(h, out at);
                        seen += at.L + "," + at.T + " to " + at.R + "," + at.B + (before.Contains(h) ? " (was open)  " : "  ");
                        if (!before.Contains(h) && i > 0 && at.L <= 0 && at.T <= 0 && at.R >= screen.Width && at.B >= screen.Height) full = true;
                    }
                }
                // and it must stay that way, not be switched back
                Thread.Sleep(4000);
                full = full && WindowsOf(process).Exists(delegate(IntPtr h) { Rect at; GetWindowRect(h, out at); return !before.Contains(h) && at.L <= 0 && at.T <= 0 && at.R >= screen.Width && at.B >= screen.Height; });
                Console.WriteLine("      " + title + ": " + seen);
                Check("website is full screen in " + title + (open ? ", already open" : ""), full, seen);
                foreach (Process q in Process.GetProcessesByName(process)) try { q.Kill(); } catch (Exception) { }
                Thread.Sleep(1000);
                lib.Delete(s);
            }
        }

        foreach (ScriptWindow w in new[] { ScriptWindow.Show, ScriptWindow.Hide })
        {
            Entry t = E("Admin " + w, bat, "adm" + w + " \"p q\"", RunMode.AdminSilent);
            t.Window = w;
            lib.Save(t, null, red);
            using (Process.Start(lib.ExeOf(t))) { }
            Eq("admin task, window " + w, "admin|p q|" + scripts, WaitFor(Path.Combine(scripts, "adm" + w + ".txt")));
            for (int i = 0; i < 50 && (!Tasks.Results().ContainsKey(t.FileName) || Tasks.Results()[t.FileName].Running); i++) Thread.Sleep(200);
            Check("knows how the admin task went", Tasks.Results()[t.FileName].Summary.EndsWith("no error reported"), Tasks.Results()[t.FileName].Summary);
            if (w == ScriptWindow.Show)
            {
                File.Delete(Path.Combine(scripts, "admShow.txt"));
                string report = Path.Combine(dir, "report.txt"), self = typeof(Tests).Assembly.Location;
                Process.Start(new ProcessStartInfo("runas.exe", "/trustlevel:0x20000 \"\\\"" + self + "\\\" --unelevated \\\"" + t.FileName + "\\\" \\\"" + report + "\\\"\"") { UseShellExecute = false }).WaitForExit();
                Eq("without admin: can start, can't change", "admin=False run=yes change=no", WaitFor(report));
                Eq("started without admin, ran as admin", "admin|p q|" + scripts, WaitFor(Path.Combine(scripts, "admShow.txt")));
            }
            Entry back = E("Plain " + w, bat, "", RunMode.Normal);
            lib.Save(back, t, red);
            Check("leaving admin removes the task", !TaskExists(t.FileName), "");
            lib.Delete(back);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int L, T, R, B; }
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr h, out Rect r);

    delegate bool EachWindow(IntPtr h, IntPtr x);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EachWindow f, IntPtr x);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr h, out int process);

    static List<IntPtr> WindowsOf(string process)
    {
        List<int> ids = new List<Process>(Process.GetProcessesByName(process)).ConvertAll<int>(delegate(Process p) { return p.Id; });
        List<IntPtr> l = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr x)
        {
            int id;
            GetWindowThreadProcessId(h, out id);
            if (ids.Contains(id) && IsWindowVisible(h)) l.Add(h);
            return true;
        }, IntPtr.Zero);
        return l;
    }

    static bool TaskExists(string name)
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        s.Connect();
        try { s.GetFolder(Tasks.Folder).GetTask(name); return true; } catch (Exception) { return false; }
    }
}
