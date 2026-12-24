using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("App Shortcuts Editor")]
[assembly: AssemblyProduct("App Shortcuts Editor")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace AppShortcuts
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 5 && args[0] == "--tasks") return Tasks.RunElevated(args);
            try { SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Library lib = Library.Open();
                if (args.Length == 1 && args[0] == "--install")
                {
                    Native.WriteLink(Path.Combine(lib.StartMenu, Names.Editor + ".lnk"), typeof(Program).Assembly.Location, Names.Editor);
                    return 0;
                }
                Application.Run(new MainForm(lib, args.Length == 1 && args[0] == MainForm.Restarted));
                return 0;
            }
            catch (Exception e) { MessageBox.Show(e.Message, Names.Editor, MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
        }
    }

    public class Theme
    {
        public string Name, About;
        public Color Back, Panel, Raised, Pressed, Text, Dim, Accent, OnAccent, Focus;

        Theme(string name, string about, params int[] c)
        {
            Name = name; About = about;
            Back = Of(c[0]); Panel = Of(c[1]); Raised = Of(c[2]); Pressed = Of(c[3]); Text = Of(c[4]); Dim = Of(c[5]); Accent = Of(c[6]); OnAccent = Of(c[7]); Focus = Of(c[8]);
        }
        static Color Of(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static readonly Theme[] All = {
            new Theme("Midnight", "The usual dark blue-gray", 0x181A20, 0x262A34, 0x383E4E, 0x4E5870, 0xECEEF2, 0xACB4C4, 0x1E58B8, 0xFFFFFF, 0xFFFFFF),
            new Theme("Black", "True black, saves battery on OLED screens", 0x000000, 0x16181D, 0x2A2E38, 0x3E4454, 0xF2F4F8, 0xA8B0C0, 0x1E58B8, 0xFFFFFF, 0xFFFFFF),
            new Theme("Light", "Easier to read in sunlight", 0xE9EDF4, 0xFFFFFF, 0xD5DFF0, 0xBFCDE6, 0x1A1E28, 0x4A5468, 0x1E58B8, 0xFFFFFF, 0x141824),
            new Theme("Green", "Dark with console green", 0x0B1410, 0x15241B, 0x234030, 0x30583F, 0xECF5EF, 0xA3BBAB, 0x107C10, 0xFFFFFF, 0x7CE37C),
            new Theme("Ocean", "Deep blue and cyan", 0x0A1722, 0x12283A, 0x1D4058, 0x28546F, 0xE8F4FA, 0x9DBBCB, 0x0B6E8C, 0xFFFFFF, 0x6BE3FF),
            new Theme("Violet", "Dark purple, like the app's icon", 0x17122A, 0x261E42, 0x3B2F66, 0x504088, 0xF0ECFA, 0xB6ABD6, 0x6D3FD0, 0xFFFFFF, 0xC9A9FF),
            new Theme("Sunset", "Warm red and orange", 0x1F1216, 0x33202A, 0x52323A, 0x6E444A, 0xFAEEEA, 0xD0AFA8, 0xB8431A, 0xFFFFFF, 0xFFB86B),
            new Theme("High contrast", "The strongest colors, for the clearest text", 0x000000, 0x1A1A1A, 0x333333, 0x4D4D4D, 0xFFFFFF, 0xFFFFFF, 0x0050C8, 0xFFFFFF, 0xFFE600),
        };

        public static Theme Find(string name) { return Array.Find(All, delegate(Theme t) { return Names.Same(t.Name, name); }) ?? All[0]; }

        /// <summary>A small picture of a page in these colors.</summary>
        public Bitmap Sample()
        {
            Bitmap b = new Bitmap(128, 128);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                Draw.Box(g, new Rectangle(4, 4, 120, 120), Back, Dim, 3, 22);
                Draw.Box(g, new Rectangle(22, 22, 38, 38), Panel, Panel, 0, 9);
                Draw.Box(g, new Rectangle(68, 22, 38, 38), Raised, Focus, 5, 9);
                Draw.Box(g, new Rectangle(22, 72, 84, 34), Accent, Accent, 0, 9);
            }
            return b;
        }
    }

    /// <summary>The colors in use.</summary>
    static class Look
    {
        public static Theme Theme { get; private set; }
        public static Color Back, Panel, Raised, Pressed, Text, Dim, Accent, OnAccent, Focus;
        static Look() { Use(Theme.All[0]); }

        public static void Use(Theme t)
        {
            Theme = t;
            Back = t.Back; Panel = t.Panel; Raised = t.Raised; Pressed = t.Pressed; Text = t.Text; Dim = t.Dim; Accent = t.Accent; OnAccent = t.OnAccent; Focus = t.Focus;
        }
    }

    /// <summary>
    /// The whole program is one full-screen view with pages, because Xbox mode has no mouse and
    /// Windows' own dialogs can't be used with a controller.
    /// </summary>
    public class MainForm : Form
    {
        public const string Restarted = "--updated";
        const string ToWinhanced = "To see it in Winhanced: Settings > Libraries > Apps > Scan apps, then tick it.";

        readonly Library lib;
        public readonly PageView View = new PageView();
        readonly Page home = new Page();
        Item notice;            // about updates, on top of the home page
        Item appsNotice;        // the same for apps from GitHub
        List<GitHubApp> newerApps = new List<GitHubApp>();
        bool checking, updating;
        DateTime checkedAt;     // when it last looked for updates

        public MainForm(Library library, bool updated)
        {
            lib = library;
            Text = Names.Editor + "  " + Updater.Installed;
            Look.Use(Theme.Find(File.Exists(ThemeFile) ? File.ReadAllText(ThemeFile).Trim() : ""));
            BackColor = Look.Back;
            AutoScaleMode = AutoScaleMode.None;
            KeyPreview = true;
            try { Icon = Icon.ExtractAssociatedIcon(typeof(MainForm).Assembly.Location); } catch (Exception) { }
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(1100, area.Width), Math.Min(720, area.Height));
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Maximized;
            View.Dock = DockStyle.Fill;
            View.Corner = "Version " + Updater.Installed;
            Controls.Add(View);

            home.Title = "App Shortcuts";
            home.Shown = Home;
            home.Back = AskClose;
            home.Key(Nav.Back, "Close", AskClose);
            home.Key(Nav.X, "Check for updates", delegate { CheckForUpdate(true); });
            home.Key(Nav.Y, "New shortcut", New);
            home.Key(Nav.Start, "More", More);
            if (updated) Notice("Updated to version " + Updater.Installed, "Your shortcuts were kept. Select to hide this.", ClearNotice);
            View.Push(home);
            home.Selected = Math.Min(home.Items.Count - 1, notice == null ? 0 : 1);

            Shown += delegate
            {
                View.Focus();
                bool moved = false;
                InBackground(delegate { Updater.CleanUp(lib.EditorExe); lib.Refresh(); moved = lib.UseBrowser(Web.Browser(lib)); }, delegate { if (moved) lib.Arranged(); });
                CheckForUpdate(false);
            };
            Activated += delegate
            {
                View.Listen(true);
                if (View.Top == home) { Home(); View.Relayout(); } // a script may have ended meanwhile
                // A handheld sleeps rather than closing programs, so look again when it comes back.
                if (checkedAt != DateTime.MinValue && DateTime.UtcNow - checkedAt > TimeSpan.FromHours(1)) CheckForUpdate(false);
            };
            Deactivate += delegate { View.Listen(false); };
            // Closing halfway could leave no editor behind.
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (updating && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.KeyCode != Keys.F11) return;
                bool full = FormBorderStyle == FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                FormBorderStyle = full ? FormBorderStyle.Sizable : FormBorderStyle.None;
                if (!full) WindowState = FormWindowState.Maximized;
            };

            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e) { if (!updating && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                Entry x = FromFile(((string[])e.Data.GetData(DataFormats.FileDrop))[0]);
                View.PopTo(home);
                Edit(x, null);
            };
        }

        /// <summary>Runs work off the UI thread, then done(error or null) on it.</summary>
        void InBackground(Action work, Action<Exception> done)
        {
            System.ComponentModel.BackgroundWorker w = new System.ComponentModel.BackgroundWorker();
            w.DoWork += delegate { work(); };
            w.RunWorkerCompleted += delegate(object s, System.ComponentModel.RunWorkerCompletedEventArgs e) { if (!IsDisposed) done(e.Error); };
            w.RunWorkerAsync();
        }

        // ---- Home ----

        void Home()
        {
            Item was = home.Current;
            home.Items.Clear();
            if (notice != null) home.Items.Add(notice);
            if (appsNotice != null) home.Items.Add(appsNotice);
            Item add = home.Add("New shortcut", "", New);
            add.Cells = 1;
            Item get = home.Add("From GitHub", "", ShowGitHub);
            get.Cells = 1;
            get.Sign = "\u2193";
            Dictionary<string, Run> tasks = lib.Entries.Exists(delegate(Entry e) { return e.Mode == RunMode.AdminSilent; }) ? Tasks.Results() : null;
            Tiles(home, tasks, null, Actions);
            // Things come and go above, so stay on the same item and not on the same place.
            if (was != null)
            {
                int same = home.Items.FindIndex(delegate(Item i) { return i == was || (i.Cells > 0 && was.Cells > 0 && i.Title == was.Title); });
                home.Selected = same >= 0 ? same : Math.Max(0, Math.Min(home.Selected, home.Items.Count - 1));
                if (home.Current.Header) home.Selected++;
            }
        }

        /// <summary>The shortcuts in the order they are shown: pinned ones, then those without a group, then each group.</summary>
        void Tiles(Page p, Dictionary<string, Run> tasks, Entry except, Action<Entry> go)
        {
            foreach (Entry e in lib.Entries) if (e.Pinned && e != except) Tile(p, tasks, e, go);
            List<string> groups = Groups();
            groups.Insert(0, "");
            foreach (string g in groups)
            {
                List<Entry> inside = lib.Entries.FindAll(delegate(Entry e) { return !e.Pinned && e != except && Names.Same(e.Group, g); });
                if (inside.Count == 0) continue;
                if (g != "") p.Add(g, "", null).Header = true;
                foreach (Entry e in inside) Tile(p, tasks, e, go);
            }
        }

        void Tile(Page p, Dictionary<string, Run> tasks, Entry e, Action<Entry> go)
        {
            Item i = p.Add(e.Name, "", delegate { go(e); });
            i.Cells = 1;
            try { using (Bitmap b = Icons.ReadSaved(lib.IconOf(e))) i.Picture = Icons.Square(b, 168); }
            catch (Exception) { i.Picture = new Bitmap(1, 1); }
            Run r = Run.Of(lib, e, tasks);
            if ((r != null && r.Failed) || !File.Exists(lib.ExeOf(e)) || Gone(e)) i.Badge = "!";
            else if (NewerFor(e) != null) i.Badge = "\u2191";
            else if (e.Pinned) i.Badge = "\u2605";
        }

        /// <summary>The newer version of an app from GitHub that this shortcut opens, if there is one.</summary>
        GitHubApp NewerFor(Entry e)
        {
            if (newerApps.Count == 0) return null;
            GitHub hub = new GitHub(lib.Root);
            string mark = hub.MarkOf(e.Target);
            return mark == null ? null : newerApps.Find(delegate(GitHubApp a) { return Names.Same(hub.DirOf(a) + ".date", mark); });
        }

        static bool Gone(Entry e)
        {
            string t = Environment.ExpandEnvironmentVariables(e.Target.Trim().Trim('"'));
            return !Command.IsUri(t) && Path.IsPathRooted(t) && !File.Exists(t) && !Directory.Exists(t);
        }

        List<string> Groups()
        {
            List<string> l = new List<string>();
            foreach (Entry e in lib.Entries)
                if (e.Group != "" && !l.Exists(delegate(string s) { return Names.Same(s, e.Group); })) l.Add(e.Group);
            return l;
        }

        void SelectHome(string name)
        {
            home.Selected = Math.Max(0, home.Items.FindIndex(delegate(Item i) { return i.Cells > 0 && i.Title == name; }));
        }

        void Actions(Entry e)
        {
            Page p = new Page();
            p.Title = e.Name;
            string path = RealPath(e.Target);
            string site = Web.AddressOf(e);
            p.Text = "Opens: " + (site != null ? "Website, in " + (Web.TitleOf(e.Target) == "" ? Path.GetFileName(e.Target) : Web.TitleOf(e.Target)) + "\n" + site : Finder.Describe(e.Target, path)) + "\nRuns as: " + Modes[(int)e.Mode];
            p.Add("Open", "Try it, just as a launcher would", delegate { Try(e); });
            string mark = new GitHub(lib.Root).MarkOf(e.Target);
            if (mark != null)
            {
                GitHubApp newer = NewerFor(e);
                p.Add(newer != null ? "Update" : "Check for a new version", newer != null ? "New version from " + newer.Date.ToLocalTime().ToShortDateString() + ", " + Finder.Size(newer.Size) : "Looks on GitHub, where this app came from",
                    delegate { UpdateApp(e, mark); }).Accent = newer != null;
            }
            p.Add("Edit", "Name, icon, what it opens, administrator", delegate { View.PopTo(home); Edit(e, e); });
            p.Add("Fix it", "Doesn't open, or not the way it should? This finds out why", delegate { Fix(e); });
            if (Command.IsScript(e.Target))
            {
                Item last = p.Add("Last run", "", delegate { LastRun(e); });
                p.Shown = delegate
                {
                    Run r = Run.Of(lib, e, e.Mode == RunMode.AdminSilent ? Tasks.Results() : null);
                    last.Detail = r == null ? "Not run yet" : r.Summary;
                };
            }
            p.Add(e.Pinned ? "Unpin" : "Pin to the front", "", delegate { e.Pinned = !e.Pinned; Arranged(e); });
            p.Add("Move", "Change the order", delegate { MoveTile(e); });
            p.Add("Group", e.Group == "" ? "None" : e.Group, delegate { ChooseGroup(e); });
            if (site != null) Copy(p, "Copy the address", site);
            else Copy(p, Command.IsUri(path) ? "Copy the link it opens" : "Copy the path of what it opens", path);
            Copy(p, "Copy the path of this shortcut", lib.ExeOf(e));
            p.Add("Delete", "The program or script it opens is not touched", delegate
            {
                Ask("Delete \"" + e.Name + "\"?", "The program or script it opens is not touched.", "Delete", delegate
                {
                    View.PopTo(home);
                    try { lib.Delete(e); }
                    catch (Exception x) { Tell("Could not delete it", x.Message); return; }
                    View.PopTo(home);
                });
            });
            View.Push(p);
        }

        void Try(Entry e)
        {
            try { using (Process.Start(lib.ExeOf(e))) { } }
            catch (Exception x) { Tell("Could not open it", x.Message); }
        }

        // ---- Order ----

        void Arranged(Entry e)
        {
            lib.Arranged();
            View.PopTo(home);
            SelectHome(e.Name);
            View.Relayout();
            View.Reveal();
        }

        void MoveTile(Entry e)
        {
            Page p = new Page();
            p.Title = "Move " + e.Name;
            p.Text = "Choose the tile that it should go in front of.";
            Tiles(p, null, e, delegate(Entry to)
            {
                e.Group = to.Group;
                e.Pinned = to.Pinned;
                lib.Entries.Remove(e);
                lib.Entries.Insert(lib.Entries.IndexOf(to), e);
                Arranged(e);
            });
            p.Add("At the end", "", delegate { lib.Entries.Remove(e); lib.Entries.Add(e); Arranged(e); });
            if (p.Current.Header) p.Selected++;
            View.Push(p);
        }

        void ChooseGroup(Entry e)
        {
            Page p = new Page();
            p.Title = "Group for " + e.Name;
            p.Text = "Groups get a heading on the home page. Pinned shortcuts stay at the front.";
            Action<string> set = delegate(string g) { e.Group = g; Arranged(e); };
            p.Add("None", "", delegate { set(""); });
            foreach (string g in Groups()) p.Add(g + (Names.Same(g, e.Group) ? "  \u2713" : ""), "", delegate { set(g); });
            p.Add("New group", "", delegate { Type("Name of the group", "", delegate(string s) { if (s.Trim() != "") set(s.Trim()); }); }).Accent = true;
            View.Push(p);
        }

        // ---- What went wrong ----

        void LastRun(Entry e)
        {
            Run r = Run.Of(lib, e, Tasks.Results());
            Page p = new Page();
            p.Title = "Last run";
            string said = r == null ? null : r.Output;
            p.Text = r == null ? "This script has not run yet, or not since App Shortcuts can tell." : r.Summary
                + (said == "" ? "\nIt didn't say anything." : said != null ? "" : e.Mode == RunMode.Normal && e.Window != ScriptWindow.Hide ? "\nWhat it says is shown in its own window."
                    : "\nWindows doesn't pass on what administrator scripts say. To read it, set Script window to Stay open when finished.");
            p.Add("Run it now", "", delegate { Try(e); });
            if (!string.IsNullOrEmpty(said)) { Lines(p, "It said", said); }
            p.Key(Nav.Y, "Look again", delegate { View.Pop(); LastRun(e); });
            View.Push(p);
        }

        /// <summary>Long text in pieces, so that it can be scrolled with a controller. Pressing one copies it all.</summary>
        void Lines(Page p, string title, string text)
        {
            string[] lines = text.Split('\n');
            for (int n = 0; n < lines.Length; n += 12)
                p.Add(lines.Length <= 12 ? title : title + ", part " + (n / 12 + 1), string.Join("\n", lines, n, Math.Min(12, lines.Length - n)), delegate
                {
                    try { Clipboard.SetText(text); Tell("Copied", ""); } catch (Exception x) { Tell("Could not copy it", x.Message); }
                }).Lines = 1000;
        }

        void Fix(Entry e)
        {
            List<Problem> found = null;
            Background("Checking " + e.Name + "\u2026", "If something has moved, looking for it can take a minute.", delegate
            {
                found = Doctor.Check(lib, e, delegate(string name) { return Finder.Locate(name, lib.Root); });
            }, delegate(Exception error)
            {
                if (error != null) Tell("Could not check it", error.Message); else ShowProblems(e, found);
            });
        }

        public void ShowProblems(Entry e, List<Problem> found)
        {
            Page p = new Page();
            p.Shown = delegate
            {
                p.Items.Clear();
                List<Problem> fixes = found.FindAll(delegate(Problem x) { return x.Fix != null; });
                p.Title = found.Count == 0 ? "Nothing looks wrong" : found.Count == 1 ? "Found 1 problem" : "Found " + found.Count + " problems";
                p.Text = found.Count == 0 ? "If it still doesn't work, try one of these." : fixes.Count == 0 ? "This needs you:" : "Choose Fix it to repair " + (fixes.Count == 1 ? "it." : "them.");
                if (fixes.Count > 0) p.Add("Fix it", "Then try the shortcut again", delegate { Repair(e, fixes); }).Accent = true;
                foreach (Problem x in found)
                {
                    Action go = null;
                    if (x.Choices != null)
                        go = delegate
                        {
                            Page c = new Page();
                            c.Title = "Which one is it?";
                            foreach (string file in x.Choices)
                                c.Add(Path.GetFileName(file), Path.GetDirectoryName(file), delegate { x.Fix = delegate(Entry n) { n.Target = file; }; View.Pop(); }).Load = delegate { return Icons.Load(file); };
                            View.Push(c);
                        };
                    p.Add(x.Title, x.About + (x.Choices != null ? "\nSelect to choose." : ""), go).Lines = 1000;
                }
                if (Command.IsScript(e.Target) && e.Window != ScriptWindow.StayOpen)
                    p.Add("Show what the script does", "Keeps its window open, so you can read any error", delegate
                    {
                        Repair(e, new List<Problem>(new[] { new Problem("", "", delegate(Entry x) { x.Window = ScriptWindow.StayOpen; }) }));
                    });
                if (e.Mode == RunMode.Normal && !Command.IsUri(RealPath(e.Target)) && File.Exists(RealPath(e.Target)) && Web.AddressOf(e) == null)
                    p.Add("Run it as administrator", "Some programs only work that way. Do this only if you trust it", delegate
                    {
                        Repair(e, new List<Problem>(new[] { new Problem("", "", delegate(Entry x) { x.Mode = RunMode.AdminSilent; }) }));
                    });
                p.Add("Change it yourself", "Name, icon, what it opens, administrator", delegate { View.PopTo(home); Edit(e, e); });
                p.Add("Copy the details", "To ask someone for help", delegate
                {
                    try { Clipboard.SetText(Doctor.Details(lib, e, found)); Tell("Copied", "It has the paths and what the script said last. Read it before you send it to someone."); }
                    catch (Exception x) { Tell("Could not copy it", x.Message); }
                });
            };
            View.Push(p);
        }

        void Repair(Entry e, List<Problem> fixes)
        {
            Entry n = e.Copy();
            try
            {
                Wait("Fixing\u2026", "Windows may ask for permission. Choose Yes.", delegate
                {
                    foreach (Problem x in fixes) x.Fix(n);
                    Bitmap icon;
                    try { icon = Icons.ReadSaved(lib.IconOf(e)); } catch (Exception) { try { icon = Icons.Load(IconSource(n.Target)); } catch (Exception) { icon = Web.Letter(n.Name); } }
                    lib.Save(n, e, icon);
                });
            }
            catch (Exception x) { Tell("Could not fix it", x.Message); return; }
            View.PopTo(home);
            SelectHome(n.Name);
            Page p = new Page();
            p.Title = "Fixed";
            p.Text = "Try it now to be sure.";
            p.Add("Open it now", "", delegate { Try(n); });
            p.Add("Still not working", "Check again", delegate { View.PopTo(home); Fix(n); });
            p.Add("Done", "", delegate { View.Pop(); });
            View.Push(p);
        }

        void CheckAll()
        {
            List<KeyValuePair<Entry, List<Problem>>> bad = new List<KeyValuePair<Entry, List<Problem>>>();
            Entry[] all = lib.Entries.ToArray();
            Background("Checking your shortcuts\u2026", "", delegate
            {
                foreach (Entry e in all)
                {
                    List<Problem> l = Doctor.Check(lib, e, null);
                    if (l.Count > 0) bad.Add(new KeyValuePair<Entry, List<Problem>>(e, l));
                }
            }, delegate(Exception error)
            {
                if (error != null) { Tell("Could not check them", error.Message); return; }
                if (bad.Count == 0) { Tell("All good", "Nothing looks wrong with your shortcuts."); return; }
                Page p = new Page();
                p.Title = "These need a look";
                foreach (KeyValuePair<Entry, List<Problem>> b in bad) p.Add(b.Key.Name, b.Value[0].Title, delegate { View.PopTo(home); Fix(b.Key); });
                View.Push(p);
            });
        }

        // ---- Theme ----

        string ThemeFile { get { return Path.Combine(lib.Root, "theme.txt"); } }

        void ChooseTheme()
        {
            Page p = new Page();
            p.Title = "Theme";
            Action mark = delegate { foreach (Item i in p.Items) i.Title = i.Title.Replace("  \u2713", "") + (i.Title.Replace("  \u2713", "") == Look.Theme.Name ? "  \u2713" : ""); };
            foreach (Theme t in Theme.All)
                p.Add(t.Name, t.About, delegate
                {
                    Look.Use(t);
                    BackColor = Look.Back;
                    mark();
                    View.Invalidate();
                    try { File.WriteAllText(ThemeFile, t.Name); } catch (Exception x) { Tell("The theme could not be saved", x.Message); }
                }).Picture = t.Sample();
            mark();
            p.Selected = Array.IndexOf(Theme.All, Look.Theme);
            View.Push(p);
        }

        // ---- More ----

        void More()
        {
            Page p = new Page();
            p.Title = "More";
            Item theme = p.Add("Theme", "", ChooseTheme);
            p.Shown = delegate { theme.Detail = Look.Theme.Name; };
            BrowserItem(p);
            p.Add("Check all shortcuts", "Finds the ones that can't work and why", CheckAll);
            p.Add("Back up", "All shortcuts, icons and scripts in one file", BackUp);
            p.Add("Restore", "From a file made with Back up", RestoreBackup);
            p.Add("Winhanced", "How to add shortcuts there, and a report for automatic adding", ShowWinhanced);
            View.Push(p);
        }

        void BackUp()
        {
            PickFile("Where should the backup go?", null, delegate(string dir)
            {
                string name = "App Shortcuts backup " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip";
                try { Backup.Save(lib, Path.Combine(dir, name)); }
                catch (Exception x) { Tell("Could not save the backup", x.Message); return; }
                View.PopTo(home);
                Tell("Backed up", Path.Combine(dir, name) + "\n\nIt has your shortcuts, their icons and the scripts they run. Apps and games are not in it. Before you reset Windows, make sure it is on a USB stick, an SD card or online.");
            });
        }

        void RestoreBackup()
        {
            PickFile("Choose a backup", new[] { ".zip" }, delegate(string file)
            {
                Ask("Restore this backup?", Path.GetFileName(file) + "\n\nShortcuts you already have are kept as they are. Windows asks once for each one that runs as administrator. Only restore a backup you made yourself.", "Restore", delegate
                {
                    List<string> problems = new List<string>();
                    int done = 0;
                    try { Wait("Restoring\u2026", "", delegate { done = Backup.Restore(lib, file, problems); }); }
                    catch (Exception x) { Tell("Could not restore it", x.Message); return; }
                    View.PopTo(home);
                    Tell(done == 1 ? "Restored 1 shortcut" : "Restored " + done + " shortcuts", string.Join("\n", problems.ToArray()));
                });
            });
        }

        void AskClose() { Ask("Close App Shortcuts?", "", "Close", Close); }

        void Tell(string title, string text)
        {
            Page p = new Page();
            p.Title = title;
            p.Text = text;
            p.Add("OK", "", delegate { View.Pop(); });
            View.Push(p);
        }

        /// <summary>The safe answer is selected first.</summary>
        void Ask(string title, string text, string yes, Action go)
        {
            Page p = new Page();
            p.Title = title;
            p.Text = text;
            p.Add("Cancel", "", delegate { View.Pop(); });
            p.Add(yes, "", delegate { View.Pop(); go(); });
            View.Push(p);
        }

        /// <summary>Shows a moving bar while work that must stay on this thread is running.</summary>
        void Wait(string title, string text, Action work)
        {
            Page p = new Page();
            p.Title = title;
            p.Text = text;
            p.Busy = true;
            View.Push(p);
            View.Update();
            try { work(); }
            finally { if (View.Top == p) View.Pop(); }
        }

        // ---- New shortcut ----

        void New()
        {
            Page p = new Page();
            p.Title = "What should it open?";
            Action<string, string> use = delegate(string target, string name) { Start(name, target, "", RunMode.Normal); };
            p.Add("Find something to open", "Shows what is on this device and explains what each thing is", delegate { Find(use); }).Accent = true;
            p.Add("Installed app", "Anything in the Start menu, Store apps included", delegate { PickApp("Choose an app", delegate(InstalledApp a) { About(a.Name, a.Target, use); }); });
            p.Add("Script or program", "Look through your folders", delegate { PickFile("Choose a file", Programs, delegate(string f) { About(Path.GetFileName(f), f, use); }); });
            p.Add("Folder", "Opens in File Explorer", delegate { PickFile("Choose a folder", null, delegate(string f) { Start(FromFile(f)); }); });
            p.Add("Website", "Opens full screen, like an app", PickSite);
            p.Add("File Explorer", "", delegate { Start("File Explorer", "explorer.exe", "shell:MyComputerFolder", RunMode.Normal); });
            p.Add("Downloads", "", delegate { Start("Downloads", "%USERPROFILE%\\Downloads", "", RunMode.Normal); });
            p.Add("Task Manager", "", delegate { Start("Task Manager", "taskmgr.exe", "", RunMode.Normal); });
            p.Add("Windows Settings", "", delegate { Start("Windows Settings", "ms-settings:", "", RunMode.Normal); });
            p.Add("Command Prompt", "As administrator", delegate { Start("Command Prompt", "cmd.exe", "", RunMode.AdminSilent); });
            p.Add("Type a path or link", "Such as steam://rungameid/620", delegate { Type("Path or link", "", delegate(string s) { if (s.Trim() != "") Start("", s.Trim(), "", RunMode.Normal); }); });
            View.Push(p);
        }

        void PickSite()
        {
            Page p = new Page();
            p.Title = "Which website?";
            p.Add("Type an address", "Such as example.com", delegate
            {
                Type("Address", "", delegate(string s)
                {
                    string address = Web.Clean(s);
                    if (address == null) Tell("That is not a web address", "It should look like example.com"); else MakeSite(Web.NameOf(address), address);
                });
            }).Accent = true;
            for (int n = 0; n < Web.Names.Length; n++)
            {
                string name = Web.Names[n], address = Web.Addresses[n];
                p.Add(name, address, delegate { MakeSite(name, address); });
            }
            BrowserItem(p);
            View.Push(p);
        }

        void BrowserItem(Page p)
        {
            Item i = p.Add("Website browser", "", ChooseBrowser);
            Action was = p.Shown;
            p.Shown = delegate
            {
                if (was != null) was();
                string t = Web.TitleOf(Web.Browser(lib));
                i.Detail = t == "" ? "None that can show a website full screen" : Web.Chosen(lib) == "" ? t + ", follows your default browser" : t;
            };
        }

        void ChooseBrowser()
        {
            List<string> names = new List<string>(new[] { "My default browser" }), details = new List<string>(), all = Web.Browsers();
            string usual = Web.TitleOf(Native.DefaultBrowser()), now = Web.Chosen(lib);
            details.Add(usual != "" ? "Now " + usual + ". Changes along with Windows" : "It can't show a website full screen, so " + (all.Count > 0 ? Web.TitleOf(Web.Pick(all, "", null)) + " is used" : "websites open in it as usual"));
            foreach (string b in all) { names.Add(Web.TitleOf(b)); details.Add("Uses the sign-ins you have there"); }
            Choose("Open websites in", names.ToArray(), details.ToArray(), Math.Max(0, now == "" ? 0 : names.FindIndex(delegate(string s) { return Names.Same(s, now); })), delegate(int n)
            {
                bool moved = false;
                try
                {
                    Web.Choose(lib, n == 0 ? "" : names[n]);
                    Wait("Changing your websites\u2026", "", delegate { moved = lib.UseBrowser(Web.Browser(lib)); });
                    if (moved) lib.Arranged();
                }
                catch (Exception x) { Tell("Could not change it", x.Message); }
            });
        }

        void MakeSite(string name, string address)
        {
            Bitmap icon = null;
            Background("Getting its icon\u2026", address, delegate { icon = Web.Icon(address, name); }, delegate
            {
                View.PopTo(home);
                Edit(Web.Shortcut(name, address, Web.Browser(lib)), null, icon ?? Web.Letter(name));
            });
        }

        public static Entry FromFile(string file)
        {
            Entry e = new Entry();
            e.Target = file;
            e.Name = Directory.Exists(file) ? new DirectoryInfo(file).Name.TrimEnd('\\', ':') : Path.GetFileNameWithoutExtension(file);
            return e;
        }
        void Start(string name, string target, string args, RunMode mode)
        {
            Entry e = new Entry();
            e.Name = name; e.Target = target; e.Args = args; e.Mode = mode;
            Start(e);
        }
        void Start(Entry e) { View.PopTo(home); Edit(e, null); }

        // ---- Pickers ----

        void Type(string title, string value, Action<string> done)
        {
            View.Push(new KeyboardPage(title, value, delegate(string s) { View.Pop(); done(s); }));
        }

        void Choose(string title, string[] names, string[] details, int now, Action<int> done)
        {
            Page p = new Page();
            p.Title = title;
            for (int n = 0; n < names.Length; n++)
            {
                int each = n;
                Item i = p.Add(names[n] + (n == now ? "  \u2713" : ""), details[n], delegate { View.Pop(); done(each); });
                i.Lines = 4;
            }
            p.Selected = now;
            View.Push(p);
        }

        void PickApp(string title, Action<InstalledApp> done)
        {
            List<InstalledApp> apps = null;
            try { Wait(title, "Looking for apps\u2026", delegate { apps = Native.InstalledApps(); }); }
            catch (Exception x) { Tell("Could not list your apps", x.Message); return; }
            Page p = new Page();
            string filter = "";
            Action fill = delegate
            {
                p.Title = filter == "" ? title : "\"" + filter + "\"";
                p.Items.Clear();
                p.Selected = p.Scroll = 0;
                foreach (InstalledApp each in apps)
                {
                    InstalledApp a = each;
                    if (a.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                    p.Add(a.Name, "", delegate { done(a); }).Load = delegate { return Icons.Load(a.Target); };
                }
                p.Text = p.Items.Count == 0 ? "No app has that in its name." : "";
            };
            fill();
            p.Key(Nav.Y, "Search", delegate { Type("Search apps", filter, delegate(string s) { filter = s.Trim(); fill(); View.Relayout(); }); });
            View.Push(p);
        }

        static readonly string[] Programs = Kind.ExtensionsOf(Kind.Launches);
        static readonly string[] Images = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".ico", ".exe", ".lnk" };

        /// <summary>Picks a file with one of these extensions, or a folder if there are none.</summary>
        void PickFile(string title, string[] extensions, Action<string> done)
        {
            Page p = new Page();
            p.Title = title;
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Place(p, "Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), extensions, done);
            Place(p, "Downloads", Path.Combine(user, "Downloads"), extensions, done);
            Place(p, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), extensions, done);
            Place(p, "Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), extensions, done);
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.IsReady) Place(p, "Drive " + d.Name.TrimEnd('\\') + (d.VolumeLabel == "" ? "" : "  " + d.VolumeLabel), d.Name, extensions, done); }
                catch (Exception) { }
            View.Push(p);
        }

        void Place(Page p, string name, string dir, string[] extensions, Action<string> done)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            p.Add(name, dir, delegate { Browse(dir, extensions, done); }).Load = delegate { return Icons.Load(dir); };
        }

        /// <summary>What a folder shows: its folders, then the files of the wanted kinds. Hidden things are left out.</summary>
        public static List<string> Listing(string dir, string[] extensions, bool all)
        {
            List<string> list = new List<string>(), files = new List<string>();
            DirectoryInfo d = new DirectoryInfo(dir);
            foreach (DirectoryInfo i in d.GetDirectories())
                if ((i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0) list.Add(i.FullName);
            if (extensions != null)
                foreach (FileInfo i in d.GetFiles())
                    if ((i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0 && (all || Array.IndexOf(extensions, i.Extension.ToLowerInvariant()) >= 0)) files.Add(i.FullName);
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            files.Sort(StringComparer.CurrentCultureIgnoreCase);
            list.AddRange(files);
            return list;
        }

        void Browse(string dir, string[] extensions, Action<string> done)
        {
            Page p = new Page();
            p.Title = new DirectoryInfo(dir).Name;
            bool all = false;
            Action fill = delegate
            {
                p.Items.Clear();
                p.Selected = p.Scroll = 0;
                if (extensions == null) p.Add("Use this folder", dir, delegate { done(dir); }).Accent = true;
                foreach (string each in Listing(dir, extensions, all))
                {
                    string path = each;
                    bool folder = Directory.Exists(path);
                    p.Add(Path.GetFileName(path), Kind.Of(path).Name, delegate { if (folder) Browse(path, extensions, done); else done(path); })
                        .Load = delegate { return Icons.Load(path); };
                }
                p.Text = p.Items.Count > 0 ? "" : all ? "This folder is empty." : "There is nothing here that can be chosen.";
            };
            try { fill(); }
            catch (Exception x) { Tell("This folder can't be opened", x.Message); return; }
            if (extensions != null)
                p.Key(Nav.X, "Show all files", delegate
                {
                    all = !all;
                    p.Key(Nav.X, all ? "Show fewer files" : "Show all files", p.Keys[Nav.X].Value);
                    try { fill(); } catch (Exception x) { Tell("This folder can't be opened", x.Message); }
                });
            View.Push(p);
        }

        // ---- Find ----

        const int MostShown = 300;
        Finder finder;

        static readonly string[] Types = { "Everything you can launch", "Installed apps", "Programs", "Scripts", "Shortcuts and links", "Windows tools",
            "Documents", "Pictures", "Music and video", "Other files", "Everything that opens" };
        static readonly string[] TypeDetails = { "Apps, programs, scripts, shortcuts and Windows tools", "What is in your Start menu. Look here first", "Every program file, games and helpers included",
            "Lists of commands that change or start something", "They point to a program, a game or a web page", "Windows' own settings screens", "Open in a reader or editor",
            "Open in your photo app", "Play in your video or music app", "Anything else that a program on this device opens", "All of the above" };

        static bool InType(int type, Group g)
        {
            return type == 0 ? Kind.Launches(g) : type == Types.Length - 1 || (int)g == type - 1;
        }

        /// <summary>A growing list of everything on the device that opens. done gets the target and a name for it.</summary>
        void Find(Action<string, string> done)
        {
            if (finder == null || (finder.Done && DateTime.UtcNow - finder.Finished > TimeSpan.FromMinutes(10))) Rescan();
            Find(finder, done);
        }
        void Rescan()
        {
            if (finder != null) finder.Stop();
            finder = new Finder(lib.Root);
            finder.Start();
        }

        public void Find(Finder from, Action<string, string> done)
        {
            Page p = new Page();
            string query = "";
            int type = 0, read = 0, matches = 0;
            Action more = delegate
            {
                bool all = from.Done; // asked first, or the last few could be missed
                string[] words = query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (Found each in from.From(read))
                {
                    Found f = each;
                    read++;
                    if (!InType(type, f.Kind.Group) || !Finder.Matches(f, words)) continue;
                    if (++matches > MostShown) continue;
                    p.Add(f.Name, f.Kind.Name + (f.Kind == Kind.App ? "" : "  \u00B7  " + Path.GetDirectoryName(f.Target)), delegate { About(f.Name, f.Target, done); })
                        .Load = delegate { return Icons.Load(f.Target); };
                }
                p.Title = query == "" ? Types[type] : "\"" + query + "\" in " + Types[type].ToLowerInvariant();
                p.Text = (all ? matches == 0 ? "Nothing found. Try another word, or another type." : matches + " found." : "Still looking\u2026 " + matches + " found so far.")
                    + (matches > MostShown ? " These are the first " + MostShown + ". Search to narrow it down." : "");
            };
            Action again = delegate
            {
                p.Items.Clear();
                p.Selected = p.Scroll = read = matches = 0;
                more();
                View.Relayout();
            };
            Timer t = new Timer();
            t.Interval = 700;
            t.Tick += delegate
            {
                if (from.Done || IsDisposed) t.Stop();
                if (IsDisposed || View.Top != p) return; // Shown catches up
                more();
                View.Relayout();
            };
            p.Shown = more;
            p.Key(Nav.X, "Type", delegate
            {
                int[] count = new int[Types.Length];
                foreach (Found each in from.From(0))
                    for (int n = 0; n < count.Length; n++) if (InType(n, each.Kind.Group)) count[n]++;
                string[] details = new string[Types.Length];
                for (int n = 0; n < count.Length; n++) details[n] = TypeDetails[n] + "\n" + count[n] + (from.Done ? " found" : " found so far") + ExtensionList(n);
                Choose("What are you looking for?", Types, details, type, delegate(int n) { type = n; again(); });
            });
            p.Key(Nav.Y, "Search", delegate { Type("Search by name or type, such as tdp or ps1", query, delegate(string s) { query = s.Trim(); again(); }); });
            p.Key(Nav.Start, "Look again", delegate { Rescan(); from = finder; again(); t.Start(); });
            View.Push(p);
            if (!from.Done) t.Start();
        }

        static string ExtensionList(int type)
        {
            if (type < 2 || type > 8) return "";
            return ": " + string.Join(" ", Kind.ExtensionsOf(delegate(Group g) { return InType(type, g); }));
        }

        /// <summary>What something is and where, before it is used.</summary>
        void About(string name, string target, Action<string, string> use)
        {
            string path = RealPath(target);
            Page p = new Page();
            p.Title = name;
            p.Text = Finder.Describe(target, path);
            p.Add("Use this", "Make the shortcut open it", delegate { use(target, Command.IsUri(target) ? name : FromFile(target).Name); }).Accent = true;
            Copy(p, Command.IsUri(path) ? "Copy link" : Directory.Exists(path) ? "Copy folder path" : "Copy file path", path);
            p.Add("Open it now", "To see what it does", delegate
            {
                try
                {
                    Entry e = new Entry();
                    e.Target = target;
                    e.Window = ScriptWindow.Show;
                    Command c = Command.Resolve(e);
                    ProcessStartInfo i = new ProcessStartInfo(c.File, c.Args);
                    i.WorkingDirectory = c.WorkDir;
                    using (Process.Start(i)) { }
                }
                catch (Exception x) { Tell("Could not open it", x.Message); }
            });
            View.Push(p);
        }

        void Copy(Page p, string title, string text)
        {
            Item i = null;
            i = p.Add(title, text, delegate
            {
                try { Clipboard.SetText(text); i.Title = "Copied  \u2713"; }
                catch (Exception x) { Tell("Could not copy it", x.Message); }
            });
            i.Lines = 6;
        }

        /// <summary>The full path of a target, or the target itself if it is a link.</summary>
        static string RealPath(string target)
        {
            string s = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            if (Command.IsUri(s)) return Native.AppPath(s) ?? s;
            if (Path.IsPathRooted(s)) return s;
            try { return IconSource(s); } catch (Exception) { return s; }
        }

        // ---- GitHub ----

        void ShowGitHub()
        {
            GitHub hub = new GitHub(lib.Root);
            string account = hub.Account;
            List<GitHubApp> apps = null;
            List<string> without = new List<string>();
            Background("Asking GitHub\u2026", "github.com/" + account, delegate { apps = hub.List(account, without); }, delegate(Exception error)
            {
                Page p = GitHubPage(hub, account, apps ?? new List<GitHubApp>(), without);
                if (error != null) p.Text = error.Message;
                View.Push(p);
            });
        }

        public Page GitHubPage(GitHub hub, string account, List<GitHubApp> apps, List<string> without)
        {
            Page p = new Page();
            p.Title = "GitHub: " + account;
            p.Text = (apps.Count == 0 ? "No Windows apps found." : "Check the apps you want, then choose Download.")
                + (without.Count == 0 ? "" : "\nNothing for Windows in: " + string.Join(", ", without.ToArray()));
            List<Item> boxes = new List<Item>();
            foreach (GitHubApp a in apps)
            {
                string exe = GitHub.Program(hub.DirOf(a), a);
                bool shortcut = exe != null && ShortcutTo(exe) != null;
                Item i = null;
                i = p.Add(a.Name, (a.About == "" ? "" : a.About + "\n") + Finder.Size(a.Size) + "  \u00B7  " + a.Date.ToLocalTime().ToShortDateString()
                    + (exe == null ? "" : hub.Newer(a) ? "  \u00B7  Newer version available" : shortcut ? "  \u00B7  You have this" : "  \u00B7  Downloaded, no shortcut"),
                    delegate { i.Check = !i.Check; });
                i.Check = false;
                i.Lines = 5;
                boxes.Add(i);
            }
            Action download = delegate
            {
                List<GitHubApp> chosen = new List<GitHubApp>();
                for (int n = 0; n < boxes.Count; n++) if (boxes[n].Check == true) chosen.Add(apps[n]);
                if (chosen.Count == 0) Tell("Nothing is checked", "Check the box of each app you want first."); else UpdateApps(hub, chosen);
            };
            if (apps.Count > 0)
            {
                p.Add("Download", "Each one gets a shortcut here and in the Start menu", download).Accent = true;
                p.Key(Nav.Start, "Download", download);
            }
            p.Key(Nav.Y, "Look again", delegate { View.PopTo(home); ShowGitHub(); });
            p.Key(Nav.X, "Change account", delegate
            {
                Type("GitHub name", account, delegate(string s)
                {
                    string name = GitHub.CleanAccount(s);
                    if (name == null) { Tell("That is not a GitHub name", "It is the part after github.com/ on your profile page."); return; }
                    hub.Account = name;
                    View.PopTo(home);
                    ShowGitHub();
                });
            });
            return p;
        }

        Entry ShortcutTo(string exe) { return lib.Entries.Find(delegate(Entry e) { return Names.Same(e.Target, exe); }); }

        void Download(GitHub hub, List<GitHubApp> apps)
        {
            List<string> done = new List<string>(), failed = new List<string>();
            Action<int> next = null;
            next = delegate(int n)
            {
                if (n == apps.Count)
                {
                    newerApps = newerApps.FindAll(delegate(GitHubApp x) { return hub.Newer(x); });
                    Newer(hub);
                    View.PopTo(home);
                    if (done.Count > 0) SelectHome(done[done.Count - 1]);
                    Page p = new Page();
                    p.Title = failed.Count == 0 ? "Done" : done.Count == 0 ? "Nothing was downloaded" : "Some did not work";
                    p.Text = (done.Count == 0 ? "" : "Ready: " + string.Join(", ", done.ToArray()) + "\n" + ToWinhanced + "\n") + string.Join("\n", failed.ToArray());
                    Entry only = done.Count == 1 ? lib.Entries.Find(delegate(Entry e) { return e.Name == done[0]; }) : null;
                    if (only != null) p.Add("Open it now", "", delegate { Try(only); });
                    p.Add("OK", "", delegate { View.Pop(); });
                    View.Push(p);
                    return;
                }
                GitHubApp a = apps[n];
                string exe = null;
                Page wait = null;
                wait = Background("Downloading " + a.Name + "\u2026", apps.Count == 1 ? "" : (n + 1) + " of " + apps.Count, delegate
                {
                    exe = hub.Install(a, delegate(int percent) { BeginInvoke((MethodInvoker)delegate { wait.Title = "Downloading " + a.Name + "  " + percent + "%"; }); });
                }, delegate(Exception error)
                {
                    // The shortcut is made on this thread, like every other one.
                    try { if (error == null) done.Add(AddDownloaded(a, exe)); }
                    catch (Exception x) { error = x; }
                    if (error != null) failed.Add(a.Name + ": " + error.Message);
                    next(n + 1);
                });
            };
            next(0);
        }

        /// <summary>Updates one app from its own page.</summary>
        void UpdateApp(Entry e, string mark)
        {
            GitHub hub = new GitHub(lib.Root);
            GitHubApp known = NewerFor(e), latest = null;
            if (known != null) { UpdateApps(hub, new List<GitHubApp>(new[] { known })); return; }
            Background("Checking " + e.Name + "\u2026", "", delegate { latest = hub.Latest(mark); }, delegate(Exception error)
            {
                if (error != null) { Tell("Could not check", error.Message); return; }
                if (latest == null) { Tell("Nothing to download", "Its GitHub page has no download for Windows any more. The one you have is kept."); return; }
                List<GitHubApp> one = new List<GitHubApp>(new[] { latest });
                Page p = new Page();
                bool newer = hub.Newer(latest);
                p.Title = newer ? "New version of " + e.Name : "You have the newest version";
                p.Text = "On GitHub: " + latest.Date.ToLocalTime().ToString("g") + ", " + Finder.Size(latest.Size);
                if (newer) p.Add("Update now", "Your shortcut and its settings are kept", delegate { UpdateApps(hub, one); }).Accent = true;
                else p.Add("OK", "", delegate { View.Pop(); });
                if (!newer) p.Add("Download it again", "If the app is damaged", delegate { UpdateApps(hub, one); });
                View.Push(p);
            });
        }

        /// <summary>Downloads apps, after asking to close the ones that are open: Windows can't replace those.</summary>
        void UpdateApps(GitHub hub, List<GitHubApp> apps)
        {
            List<GitHubApp> open = apps.FindAll(delegate(GitHubApp a) { return hub.Running(a).Count > 0; });
            if (open.Count == 0) { Download(hub, apps); return; }
            string names = string.Join(", ", open.ConvertAll<string>(delegate(GitHubApp a) { return a.Name; }).ToArray());
            Ask(names + (open.Count == 1 ? " is open" : " are open"), "It has to close to be updated. Save anything you were doing in it first.", "Close and update", delegate
            {
                Background("Closing " + names + "\u2026", "", delegate { foreach (GitHubApp a in open) hub.Close(a); }, delegate { Download(hub, apps); });
            });
        }

        /// <summary>Gives a downloaded app a shortcut, or leaves the one it has as the user made it. Returns its name.</summary>
        public string AddDownloaded(GitHubApp a, string exe)
        {
            Entry e = ShortcutTo(exe);
            if (e != null) return e.Name;
            e = FromFile(exe);
            e.Name = a.Name;
            for (int n = 2; lib.Entries.Exists(delegate(Entry x) { return Names.Same(x.FileName, e.FileName); }); n++) e.Name = a.Name + " " + n;
            Bitmap icon;
            try { icon = Icons.Load(exe); } catch (Exception) { icon = SystemIcons.Application.ToBitmap(); }
            lib.Save(e, null, icon);
            return e.Name;
        }

        /// <summary>Shows a moving bar while work runs on another thread, then takes it away and calls done.</summary>
        Page Background(string title, string text, Action work, Action<Exception> done)
        {
            Page p = new Page();
            p.Title = title;
            p.Text = text;
            p.Busy = true;
            View.Push(p);
            InBackground(work, delegate(Exception error) { if (View.Top == p) View.Pop(); done(error); });
            return p;
        }

        // ---- Winhanced ----

        void ShowWinhanced()
        {
            Page p = new Page();
            p.Title = "Winhanced";
            p.Text = ToWinhanced + "\n\nWinhanced has no known way for another app to add to its list. The report below shows how it stores that list, so automatic adding can be built.";
            p.Add("Make a report", "Reads Winhanced's folders and changes nothing. You see it before you share it", delegate
            {
                string report = null;
                Background("Reading\u2026", "", delegate { report = Report.Make(); }, delegate(Exception error)
                {
                    if (error != null) { Tell("Could not make the report", error.Message); return; }
                    Page r = new Page();
                    r.Title = "Report";
                    r.Text = "Names of files and fields only. No values, sign-ins or game names from inside the files.";
                    r.Add("Save to the desktop", "Winhanced report.txt", delegate
                    {
                        try { File.WriteAllText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Winhanced report.txt"), report.Replace("\n", "\r\n")); Tell("Saved", "It is on your desktop: Winhanced report.txt"); }
                        catch (Exception x) { Tell("Could not save it", x.Message); }
                    }).Accent = true;
                    r.Add("Copy it", "", delegate { try { Clipboard.SetText(report); Tell("Copied", ""); } catch (Exception x) { Tell("Could not copy it", x.Message); } });
                    Lines(r, "Report", report);
                    View.Push(r);
                });
            });
            Copy(p, "Copy your shortcuts folder", lib.AppsDir);
            View.Push(p);
        }

        // ---- Edit ----

        static readonly string[] Modes = { "Normal", "Administrator, no prompt", "Administrator, ask every time" };
        static readonly string[] ModeDetails = {
            "Opens like a double-click in File Explorer.",
            "Windows asks once, when you save. After that, anything that can edit the script gets admin rights too, so use this only for scripts you trust.",
            "Windows shows its Yes/No admin prompt each time you open it." };
        static readonly string[] Windows = { "Show while running", "Hide", "Stay open when finished" };
        static readonly string[] WindowDetails = { "The script's window closes when it is done. Choose this if the script asks you something.", "Runs out of sight. A script that asks a question would wait forever.", "So you can read what it says." };

        public void Edit(Entry from, Entry old) { Edit(from, old, null); }
        void Edit(Entry from, Entry old, Bitmap given)
        {
            Entry e = from.Copy();
            Bitmap icon = given;    // what the shortcut will get
            bool custom = given != null;    // the user picked it, so a new target must not replace it
            bool changed = false;
            if (old != null)
                try { icon = Icons.ReadSaved(lib.IconOf(old)); custom = true; } catch (Exception) { }

            Page p = new Page();
            p.Title = old == null ? "New shortcut" : "Edit shortcut";
            Func<Exception> original = delegate
            {
                if (custom || e.Target == "") return null;
                try { icon = Icons.Load(IconSource(e.Target)); return null; }
                catch (Exception x) { return x; }
            };
            original();
            Action save = delegate { Save(e, old, icon); };
            Action<Action> set = delegate(Action a) { a(); changed = true; View.PopTo(p); };

            p.Shown = delegate
            {
                p.Items.Clear();
                p.Add("Name", e.Name == "" ? "Not set" : e.Name, delegate { Type("Name", e.Name, delegate(string s) { set(delegate { e.Name = s.Trim(); }); }); });
                Item i = p.Add("Icon", custom ? "Your choice" : "From what it opens", delegate
                {
                    PickIcon(
                        delegate(Bitmap b) { set(delegate { icon = b; custom = true; }); },
                        delegate
                        {
                            Exception x = null;
                            set(delegate { custom = false; x = original(); });
                            if (x != null) Tell("There is no icon to use", "Choose an image instead.\n\n" + x.Message);
                        });
                });
                i.Picture = icon ?? new Bitmap(1, 1);
                p.Add("Opens", e.Target == "" ? "Not set" : e.Target, delegate
                {
                    PickTarget(e.Target, delegate(string target, string name) { set(delegate { e.Target = target; if (e.Name == "") e.Name = name; original(); }); });
                });
                p.Add("Run as", Modes[(int)e.Mode], delegate { Choose("Run as", Modes, ModeDetails, (int)e.Mode, delegate(int n) { set(delegate { e.Mode = (RunMode)n; }); }); });
                p.Add("Script window", Windows[(int)e.Window], delegate { Choose("Script window", Windows, WindowDetails, (int)e.Window, delegate(int n) { set(delegate { e.Window = (ScriptWindow)n; }); }); });
                p.Add("Arguments", e.Args == "" ? "None" : e.Args, delegate { Type("Arguments", e.Args, delegate(string s) { set(delegate { e.Args = s; }); }); });
                p.Add("Start in", e.WorkDir == "" ? "Its own folder" : e.WorkDir, delegate
                {
                    Choose("Start in", new[] { "Its own folder", "Choose a folder" }, new[] { "Right for nearly everything", e.WorkDir }, e.WorkDir == "" ? 0 : 1, delegate(int n)
                    {
                        if (n == 0) set(delegate { e.WorkDir = ""; });
                        else PickFile("Choose a folder", null, delegate(string f) { set(delegate { e.WorkDir = f; }); });
                    });
                });
                p.Add("Save", "", save).Accent = true;
            };
            p.Key(Nav.Start, "Save", save);
            p.Back = delegate { if (changed || old == null) Ask("Leave without saving?", "", "Leave", delegate { View.PopTo(home); }); else View.Pop(); };
            View.Push(p);
        }

        /// <summary>Where Windows keeps the icon of a target.</summary>
        static string IconSource(string target)
        {
            string s = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            if (s.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                return "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
            if (Command.IsUri(s) || Path.IsPathRooted(s)) return s;
            Entry e = new Entry();
            e.Target = s;
            return Command.Resolve(e).File;
        }

        void PickTarget(string now, Action<string, string> done)
        {
            Page p = new Page();
            p.Title = "Opens";
            Action<string> file = delegate(string f) { Entry e = FromFile(f); done(e.Target, e.Name); };
            p.Add("Find something to open", "Shows what is on this device and explains what each thing is", delegate { Find(done); }).Accent = true;
            p.Add("Installed app", "Anything in the Start menu, Store apps included", delegate { PickApp("Choose an app", delegate(InstalledApp a) { About(a.Name, a.Target, done); }); });
            p.Add("Script or program", "Look through your folders", delegate { PickFile("Choose a file", Programs, delegate(string f) { About(Path.GetFileName(f), f, done); }); });
            p.Add("Folder", "Opens in File Explorer", delegate { PickFile("Choose a folder", null, file); });
            p.Add("Type a path or link", now, delegate { Type("Path or link", now, delegate(string s) { done(s.Trim(), ""); }); });
            View.Push(p);
        }

        void PickIcon(Action<Bitmap> done, Action original)
        {
            Page p = new Page();
            p.Title = "Icon";
            Action<string> load = delegate(string source)
            {
                Bitmap b;
                try { b = Icons.Load(source); }
                catch (Exception) { Tell("That image could not be read", "Try a .png file."); return; }
                done(b);
            };
            p.Add("Choose an image", "Or a program to borrow its icon", delegate { PickFile("Choose an image", Images, load); });
            p.Add("Borrow from an installed app", "", delegate { PickApp("Whose icon?", delegate(InstalledApp a) { load(a.Target); }); });
            p.Add("Use original", "The icon of what it opens", original);
            View.Push(p);
        }

        void Save(Entry e, Entry old, Bitmap icon)
        {
            try
            {
                Wait("Saving\u2026", e.Mode == RunMode.AdminSilent ? "Windows will ask for permission. Choose Yes." : "", delegate
                {
                    lib.Save(e, old, icon ?? SystemIcons.Application.ToBitmap());
                });
            }
            catch (Exception x) { Tell("Not saved yet", x.Message); return; }
            View.PopTo(home);
            SelectHome(e.Name);
            Page p = new Page();
            p.Title = "Saved";
            p.Text = ToWinhanced + (old == null ? "" : "\nIf you changed the name or icon, remove the old entry there first.");
            p.Add("Done", "", delegate { View.Pop(); });
            p.Add("Open it now", "To check that it works", delegate { Try(e); });
            p.Add("It didn't open", "Find out why and fix it", delegate { View.PopTo(home); Fix(e); });
            View.Push(p);
        }

        // ---- Updates ----

        void Notice(string title, string detail, Action go)
        {
            notice = new Item(title, detail, go);
            notice.Lines = 12;
            notice.Accent = true;
            if (View.Top != home) return;
            Home();
            View.Relayout();
            View.Reveal();
        }
        void ClearNotice()
        {
            notice = null;
            Home();
        }

        /// <summary>Checks the user didn't ask for stay silent unless there is something to install.</summary>
        void CheckForUpdate(bool asked)
        {
            if (updating || checking) return;
            Version latest = null;
            string notes = "";
            checkedAt = DateTime.UtcNow;
            checking = true;
            GitHub hub = new GitHub(lib.Root);
            List<GitHubApp> newer = null;
            string trouble = "";
            if (asked) { Notice("Checking for updates\u2026", "", null); ShowNotice(); }
            InBackground(delegate
            {
                try { newer = hub.Updates(); } catch (Exception x) { trouble = x.Message; }
                latest = Updater.Latest(Updater.Branch);
                if (latest <= Updater.Installed) return;
                try { notes = Updater.Notes(Updater.Branch, Updater.Installed); } catch (Exception) { } // nice to have
            }, delegate(Exception error)
            {
                checking = false;
                if (newer != null) ShowNewer(hub, newer);
                bool apps = newer != null && newer.Count == 0 && Directory.Exists(hub.Root) && Directory.GetFiles(hub.Root, "*.date").Length > 0;
                if (error == null && latest > Updater.Installed)
                    Notice("Update available: version " + latest, (notes == "" ? "" : notes + "\n") + "Your shortcuts are kept. Select to update now.", InstallUpdate);
                else if (asked && error != null) Notice("Could not check for updates", error.Message + "\nSelect to try again.", delegate { CheckForUpdate(true); });
                else if (asked) Notice("You have the latest version", "Version " + Updater.Installed + "." + (apps ? " Your GitHub apps are up to date too." : trouble != "" ? "\nYour GitHub apps could not be checked: " + trouble + "\n" : "") + " Select to hide this.", ClearNotice);
                else return;
                if (asked) ShowNotice();
            });
        }

        /// <summary>Puts a card on the home page, and an arrow on their tiles, if apps from GitHub have a newer version.</summary>
        public void ShowNewer(GitHub hub, List<GitHubApp> newer)
        {
            newerApps = newer;
            Newer(hub);
            if (View.Top != home) return;
            Home();
            View.Relayout();
            View.Reveal();
        }

        void Newer(GitHub hub)
        {
            List<GitHubApp> newer = newerApps;
            appsNotice = null;
            if (newer.Count == 0) return;
            string names = string.Join(", ", newer.ConvertAll<string>(delegate(GitHubApp a) { return a.Name; }).ToArray());
            appsNotice = new Item(newer.Count == 1 ? "New version of " + names : "New versions of " + names, "Select to download and install now.", delegate { UpdateApps(hub, newer); });
            appsNotice.Accent = true;
        }

        void ShowNotice()
        {
            if (View.Top != home) return;
            home.Selected = home.Scroll = 0;
            View.Relayout();
        }

        void InstallUpdate()
        {
            updating = true;
            AllowDrop = false;
            Page p = new Page();
            p.Title = "Updating";
            p.Text = "App Shortcuts restarts when it is done.";
            p.Busy = true;
            View.Push(p);
            InBackground(delegate
            {
                Updater.Install(Updater.Branch, lib.EditorExe, delegate(string step)
                {
                    BeginInvoke((MethodInvoker)delegate { p.Title = step; View.Invalidate(); });
                });
            }, delegate(Exception error)
            {
                updating = false;
                AllowDrop = true;
                if (error != null)
                {
                    Notice("The update did not install", error.Message + "\nSelect to try again.", InstallUpdate);
                    View.PopTo(home);
                    ShowNotice();
                    return;
                }
                using (Process.Start(lib.EditorExe, Restarted)) { }
                Close();
            });
        }
    }
}
