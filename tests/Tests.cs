using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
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

        string branch = Environment.GetEnvironmentVariable("GITHUB_REF_NAME");
        if (Win && branch != null) Update(branch);
        if (Win) WindowsOnly(lib, dir, scripts, bat, ps1, red, cased);
        lib.Delete(lib.Entries[0]);
        Check("delete cleans up", Directory.GetFileSystemEntries(lib.AppsDir).Length == 0 && lib.Entries.Count == 0, "");
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        return failed == 0 ? 0 : 1;
    }

    // Updates the copy that Install.cmd put in place, while it is running. Needs the branch to be on GitHub.
    static void Update(string branch)
    {
        string exe = Library.Open().EditorExe;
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

        foreach (ScriptWindow w in new[] { ScriptWindow.Show, ScriptWindow.Hide })
        {
            Entry t = E("Admin " + w, bat, "adm" + w + " \"p q\"", RunMode.AdminSilent);
            t.Window = w;
            lib.Save(t, null, red);
            using (Process.Start(lib.ExeOf(t))) { }
            Eq("admin task, window " + w, "admin|p q|" + scripts, WaitFor(Path.Combine(scripts, "adm" + w + ".txt")));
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

    static bool TaskExists(string name)
    {
        dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service"));
        s.Connect();
        try { s.GetFolder(Tasks.Folder).GetTask(name); return true; } catch (Exception) { return false; }
    }
}
