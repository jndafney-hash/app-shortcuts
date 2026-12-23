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

    static class Look
    {
        public static readonly Color Back = Color.FromArgb(24, 26, 32), Panel = Color.FromArgb(38, 42, 52), Raised = Color.FromArgb(56, 62, 78),
            Pressed = Color.FromArgb(78, 88, 112), Text = Color.FromArgb(236, 238, 242), Dim = Color.FromArgb(172, 180, 196),
            Accent = Color.FromArgb(30, 88, 184), Focus = Color.FromArgb(255, 255, 255);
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
        bool checking, updating;
        DateTime checkedAt;     // when it last looked for updates

        public MainForm(Library library, bool updated)
        {
            lib = library;
            Text = Names.Editor + "  " + Updater.Installed;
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
            if (updated) Notice("Updated to version " + Updater.Installed, "Your shortcuts were kept. Select to hide this.", ClearNotice);
            View.Push(home);
            home.Selected = Math.Min(home.Items.Count - 1, notice == null ? 0 : 1);

            Shown += delegate
            {
                View.Focus();
                InBackground(delegate { Updater.CleanUp(lib.EditorExe); }, delegate { });
                CheckForUpdate(false);
            };
            Activated += delegate
            {
                View.Listen(true);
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
            Item add = home.Add("New shortcut", "", New);
            add.Cells = 1;
            foreach (Entry each in lib.Entries)
            {
                Entry e = each;
                Item i = home.Add(e.Name, "", delegate { Actions(e); });
                i.Cells = 1;
                try { using (Bitmap b = Icons.ReadSaved(lib.IconOf(e))) i.Picture = Icons.Square(b, 168); }
                catch (Exception) { i.Picture = new Bitmap(1, 1); }
            }
            // Things come and go above, so stay on the same item and not on the same place.
            if (was != null)
            {
                int same = home.Items.FindIndex(delegate(Item i) { return i == was || (i.Cells > 0 && was.Cells > 0 && i.Title == was.Title); });
                home.Selected = same >= 0 ? same : Math.Max(0, Math.Min(home.Selected, home.Items.Count - 1));
            }
        }

        void SelectHome(string name)
        {
            home.Selected = Math.Max(0, home.Items.FindIndex(delegate(Item i) { return i.Cells > 0 && i.Title == name; }));
        }

        void Actions(Entry e)
        {
            Page p = new Page();
            p.Title = e.Name;
            p.Add("Open", "Try it, just as a launcher would", delegate { Try(e); });
            p.Add("Edit", "Name, icon, what it opens, administrator", delegate { View.PopTo(home); Edit(e, e); });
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
            p.Add("Installed app", "Anything in the Start menu, Store apps included", delegate { PickApp("Choose an app", delegate(InstalledApp a) { Start(a.Name, a.Target, "", RunMode.Normal); }); });
            p.Add("Script or program", "Find a .bat, .ps1, .exe or other file", delegate { PickFile("Choose a file", Programs, delegate(string f) { Start(FromFile(f)); }); });
            p.Add("Folder", "Opens in File Explorer", delegate { PickFile("Choose a folder", null, delegate(string f) { Start(FromFile(f)); }); });
            p.Add("File Explorer", "", delegate { Start("File Explorer", "explorer.exe", "shell:MyComputerFolder", RunMode.Normal); });
            p.Add("Downloads", "", delegate { Start("Downloads", "%USERPROFILE%\\Downloads", "", RunMode.Normal); });
            p.Add("Task Manager", "", delegate { Start("Task Manager", "taskmgr.exe", "", RunMode.Normal); });
            p.Add("Windows Settings", "", delegate { Start("Windows Settings", "ms-settings:", "", RunMode.Normal); });
            p.Add("Command Prompt", "As administrator", delegate { Start("Command Prompt", "cmd.exe", "", RunMode.AdminSilent); });
            p.Add("Type a path or link", "Such as steam://rungameid/620", delegate { Type("Path or link", "", delegate(string s) { if (s.Trim() != "") Start("", s.Trim(), "", RunMode.Normal); }); });
            View.Push(p);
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

        static readonly string[] Programs = { ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".ahk", ".py", ".lnk", ".url", ".msc", ".reg" };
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
                    p.Add(Path.GetFileName(path), folder ? "Folder" : "", delegate { if (folder) Browse(path, extensions, done); else done(path); })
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

        // ---- Edit ----

        static readonly string[] Modes = { "Normal", "Administrator, no prompt", "Administrator, ask every time" };
        static readonly string[] ModeDetails = {
            "Opens like a double-click in File Explorer.",
            "Windows asks once, when you save. After that, anything that can edit the script gets admin rights too, so use this only for scripts you trust.",
            "Windows shows its Yes/No admin prompt each time you open it." };
        static readonly string[] Windows = { "Show while running", "Hide", "Stay open when finished" };
        static readonly string[] WindowDetails = { "The script's window closes when it is done.", "Nothing is shown.", "So you can read what it says." };

        public void Edit(Entry from, Entry old)
        {
            Entry e = new Entry();
            e.Name = from.Name; e.Target = from.Target; e.Args = from.Args; e.WorkDir = from.WorkDir; e.Mode = from.Mode; e.Window = from.Window;
            Bitmap icon = null;     // what the shortcut will get
            bool custom = false;    // the user picked it, so a new target must not replace it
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
            p.Add("Installed app", "Anything in the Start menu, Store apps included", delegate { PickApp("Choose an app", delegate(InstalledApp a) { done(a.Target, a.Name); }); });
            p.Add("Script or program", "Find a .bat, .ps1, .exe or other file", delegate { PickFile("Choose a file", Programs, file); });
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
            if (asked) { Notice("Checking for updates\u2026", "", null); ShowNotice(); }
            InBackground(delegate
            {
                latest = Updater.Latest(Updater.Branch);
                if (latest <= Updater.Installed) return;
                try { notes = Updater.Notes(Updater.Branch, Updater.Installed); } catch (Exception) { } // nice to have
            }, delegate(Exception error)
            {
                checking = false;
                if (error == null && latest > Updater.Installed)
                    Notice("Update available: version " + latest, (notes == "" ? "" : notes + "\n") + "Your shortcuts are kept. Select to update now.", InstallUpdate);
                else if (asked && error != null) Notice("Could not check for updates", error.Message + "\nSelect to try again.", delegate { CheckForUpdate(true); });
                else if (asked) Notice("You have the latest version", "Version " + Updater.Installed + ". Select to hide this.", ClearNotice);
                else return;
                if (asked) ShowNotice();
            });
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
