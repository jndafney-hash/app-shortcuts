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
                Application.Run(new MainForm(lib, args.Length == 1 && args[0] == UpdateCard.Restarted));
                return 0;
            }
            catch (Exception e) { Look.Error(null, e); return 1; }
        }
    }

    /// <summary>Dark colours and finger-sized controls.</summary>
    static class Look
    {
        public static readonly Color Back = Color.FromArgb(24, 26, 32), Panel = Color.FromArgb(38, 42, 52),
            Text = Color.FromArgb(236, 238, 242), Dim = Color.FromArgb(165, 172, 186), Accent = Color.FromArgb(36, 104, 214);
        public static readonly Font Font = new Font("Segoe UI", 12f);

        public static void Form(Form f, string title, int w, int h)
        {
            f.Text = title;
            f.Font = Font;
            f.BackColor = Back;
            f.ForeColor = Text;
            f.AutoScaleMode = AutoScaleMode.None;
            f.Icon = SystemIcons.Application;
            try { f.Icon = Icon.ExtractAssociatedIcon(typeof(Look).Assembly.Location); } catch (Exception) { }
            float k;
            using (Graphics g = f.CreateGraphics()) k = g.DpiX / 96f;
            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            f.Size = new Size(Math.Min((int)(w * k), area.Width), Math.Min((int)(h * k), area.Height));
            f.StartPosition = FormStartPosition.CenterScreen;
        }

        public static Button Button(string text, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Color.FromArgb(70, 76, 92);
            b.BackColor = Panel;
            b.ForeColor = Text;
            b.Padding = new Padding(8, 5, 8, 5);
            b.Margin = new Padding(0, 0, 8, 8);
            b.Click += click;
            return b;
        }

        public static void Error(IWin32Window owner, Exception e)
        {
            MessageBox.Show(owner, e.Message, Names.Editor, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    /// <summary>The card at the top of the window: an update to install, its progress, or how it went.</summary>
    class UpdateCard : TableLayoutPanel
    {
        public const string Restarted = "--updated";
        readonly Label title = new Label(), text = new Label();
        readonly ProgressBar progress = new ProgressBar();
        readonly Button action;
        Action onAction;

        public UpdateCard()
        {
            Dock = DockStyle.Top;
            AutoSize = true;
            Visible = false;
            BackColor = Color.FromArgb(28, 58, 104);
            Padding = new Padding(16, 12, 8, 6);
            ColumnCount = 2;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            title.AutoSize = text.AutoSize = true;
            title.Font = new Font(Look.Font, FontStyle.Bold);
            title.UseMnemonic = text.UseMnemonic = false;
            title.Margin = new Padding(0);
            text.Margin = new Padding(0, 4, 8, 6);
            text.ForeColor = Color.FromArgb(208, 220, 240);
            progress.Style = ProgressBarStyle.Marquee;
            progress.Dock = DockStyle.Top;
            progress.Height = 8;
            progress.Margin = new Padding(0, 0, 8, 8);
            action = Look.Button("", delegate { onAction(); });
            action.BackColor = Look.Accent;
            action.Anchor = AnchorStyles.Right;
            Controls.Add(title, 0, 0);
            Controls.Add(text, 0, 1);
            Controls.Add(progress, 0, 2);
            Controls.Add(action, 1, 0);
            SetRowSpan(action, 3);
        }

        /// <summary>Without a button, the card shows that something is going on.</summary>
        public void Set(string heading, string body, string button, Action click)
        {
            title.Text = heading;
            text.Text = body;
            text.Visible = body != "";
            progress.Visible = button == null;
            action.Visible = button != null;
            action.Text = button ?? "";
            onAction = click;
            Visible = true;
        }
    }

    class MainForm : Form
    {
        readonly Library lib;
        readonly ListView list = new ListView();
        readonly ImageList images = new ImageList();
        readonly Button edit, test, remove, update;
        readonly FlowLayoutPanel bar = new FlowLayoutPanel();
        readonly UpdateCard card = new UpdateCard();
        bool updating;
        DateTime checkedAt;     // when it last looked for updates

        public MainForm(Library library, bool updated)
        {
            lib = library;
            Look.Form(this, Names.Editor, 980, 640);

            bar.Dock = DockStyle.Top;
            bar.AutoSize = true;
            bar.Padding = new Padding(12, 12, 4, 4);
            Button add = Look.Button("+ New shortcut", delegate { Edit(new Entry(), null); });
            add.BackColor = Look.Accent;
            Button quick = Look.Button("Quick add \u25BE", null);
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Font = Look.Font;
            Quick(menu, "File Explorer", "explorer.exe", "shell:MyComputerFolder", RunMode.Normal);
            Quick(menu, "Downloads", "%USERPROFILE%\\Downloads", "", RunMode.Normal);
            Quick(menu, "Task Manager", "taskmgr.exe", "", RunMode.Normal);
            Quick(menu, "Windows Settings", "ms-settings:", "", RunMode.Normal);
            Quick(menu, "Command Prompt (admin)", "cmd.exe", "", RunMode.AdminSilent);
            quick.Click += delegate { menu.Show(quick, new Point(0, quick.Height)); };
            edit = Look.Button("Edit", delegate { if (Current != null) Edit(Current, Current); });
            test = Look.Button("Test", delegate { Test(); });
            remove = Look.Button("Delete", delegate { Remove(); });
            bar.Controls.AddRange(new Control[] { add, quick, edit, test, remove });

            update = Look.Button("Check for updates", delegate { CheckForUpdate(true); });
            bar.Controls.Add(update);
            Text += "  " + Updater.Installed;
            Shown += delegate
            {
                InBackground(delegate { Updater.CleanUp(lib.EditorExe); }, delegate { });
                CheckForUpdate(false);
            };
            // A handheld sleeps rather than closing programs, so look again when it comes back.
            Activated += delegate { if (checkedAt != DateTime.MinValue && DateTime.UtcNow - checkedAt > TimeSpan.FromHours(1)) CheckForUpdate(false); };
            // Closing halfway could leave no editor behind.
            FormClosing += delegate(object s, FormClosingEventArgs e) { if (updating && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
            if (updated) card.Set("Updated to version " + Updater.Installed, "Your shortcuts were kept.", "OK", card.Hide);

            images.ImageSize = new Size(96, 96);
            images.ColorDepth = ColorDepth.Depth32Bit;
            list.Dock = DockStyle.Fill;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = Look.Back;
            list.ForeColor = Look.Text;
            list.LargeImageList = images;
            list.MultiSelect = false;
            list.HideSelection = false;
            list.SelectedIndexChanged += delegate { Buttons(); };
            list.ItemActivate += delegate { if (Current != null) Edit(Current, Current); };

            Label help = new Label();
            help.Dock = DockStyle.Bottom;
            help.AutoSize = false;
            help.Height = (int)(Look.Font.GetHeight() * 3.8f);
            help.Padding = new Padding(12, 6, 12, 6);
            help.BackColor = Look.Panel;
            help.ForeColor = Look.Dim;
            help.Text = "To show these in Winhanced: Settings > Libraries > Apps > Scan apps, then tick them.\n"
                + "Changed a name or icon? Remove the old entry there and scan again. You can also drop a file on this window.";

            Controls.Add(list);
            Controls.Add(help);
            Controls.Add(bar);
            Controls.Add(card);

            AllowDrop = true;
            DragEnter += delegate(object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate(object s, DragEventArgs e)
            {
                string file = ((string[])e.Data.GetData(DataFormats.FileDrop))[0];
                // Opening a dialog inside the drop would freeze the window it came from.
                BeginInvoke((MethodInvoker)delegate { Edit(FromFile(file), null); });
            };
            Reload(null);
        }

        Entry Current { get { return list.SelectedItems.Count == 0 ? null : (Entry)list.SelectedItems[0].Tag; } }

        /// <summary>Runs work off the UI thread, then done(error or null) on it.</summary>
        void InBackground(Action work, Action<Exception> done)
        {
            System.ComponentModel.BackgroundWorker w = new System.ComponentModel.BackgroundWorker();
            w.DoWork += delegate { work(); };
            w.RunWorkerCompleted += delegate(object s, System.ComponentModel.RunWorkerCompletedEventArgs e) { if (!IsDisposed) done(e.Error); };
            w.RunWorkerAsync();
        }

        /// <summary>Checks the user didn't ask for stay silent unless there is something to install.</summary>
        void CheckForUpdate(bool asked)
        {
            if (updating || !update.Enabled) return;
            Version latest = null;
            string notes = "";
            checkedAt = DateTime.UtcNow;
            update.Enabled = false;
            InBackground(delegate
            {
                latest = Updater.Latest(Updater.Branch);
                if (latest <= Updater.Installed) return;
                try { notes = Updater.Notes(Updater.Branch, Updater.Installed); } catch (Exception) { } // nice to have
            }, delegate(Exception error)
            {
                update.Enabled = true;
                if (error == null && latest > Updater.Installed)
                {
                    update.Visible = false;
                    card.Set("Update available: version " + latest, (notes == "" ? "" : notes + "\n") + "Your shortcuts are kept.", "Update now", InstallUpdate);
                }
                else if (asked && error != null) card.Set("Could not check for updates", error.Message, "Retry", delegate { card.Hide(); CheckForUpdate(true); });
                else if (asked) card.Set("You have the latest version", "Version " + Updater.Installed, "OK", card.Hide);
            });
        }

        void InstallUpdate()
        {
            Busy(true);
            InBackground(delegate
            {
                Updater.Install(Updater.Branch, lib.EditorExe, delegate(string step)
                {
                    BeginInvoke((MethodInvoker)delegate { if (updating) card.Set(step, "The editor restarts when it is done.", null, null); });
                });
            }, delegate(Exception error)
            {
                Busy(false);
                if (error != null) { card.Set("The update did not install", error.Message, "Retry", InstallUpdate); return; }
                using (Process.Start(lib.EditorExe, UpdateCard.Restarted)) { }
                Close();
            });
        }

        void Busy(bool on)
        {
            updating = on;
            bar.Enabled = list.Enabled = AllowDrop = !on;
        }

        void Buttons() { edit.Visible = test.Visible = remove.Visible = Current != null; }

        public static Entry FromFile(string file)
        {
            Entry e = new Entry();
            e.Target = file;
            e.Name = Directory.Exists(file) ? new DirectoryInfo(file).Name : Path.GetFileNameWithoutExtension(file);
            return e;
        }

        void Quick(ContextMenuStrip menu, string name, string target, string args, RunMode mode)
        {
            menu.Items.Add(name, null, delegate
            {
                Entry e = new Entry();
                e.Name = name.Replace(" (admin)", ""); e.Target = target; e.Args = args; e.Mode = mode;
                Edit(e, null);
            });
        }

        void Edit(Entry e, Entry old)
        {
            using (EditForm f = new EditForm(lib, e, old))
                if (f.ShowDialog(this) == DialogResult.OK) Reload(f.Result);
        }

        void Test()
        {
            try { using (Process.Start(lib.ExeOf(Current))) { } }
            catch (Exception e) { Look.Error(this, e); }
        }

        void Remove()
        {
            Entry e = Current;
            if (MessageBox.Show(this, "Delete the shortcut \"" + e.Name + "\"?\n\nThe program or script it opens is not touched.", Names.Editor,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try { lib.Delete(e); }
            catch (Exception x) { Look.Error(this, x); }
            Reload(null);
        }

        void Reload(Entry select)
        {
            list.Items.Clear();
            images.Images.Clear();
            foreach (Entry e in lib.Entries)
            {
                try { using (Bitmap b = Icons.ReadSaved(lib.IconOf(e))) images.Images.Add(Icons.Square(b, 96)); }
                catch (Exception) { images.Images.Add(new Bitmap(96, 96)); }
                ListViewItem i = new ListViewItem(e.Name, images.Images.Count - 1);
                i.Tag = e;
                i.Selected = e == select;
                list.Items.Add(i);
            }
            Buttons();
        }
    }

    class EditForm : Form
    {
        readonly Library lib;
        readonly Entry old;
        readonly TextBox name = new TextBox(), target = new TextBox(), args = new TextBox(), work = new TextBox();
        readonly ComboBox mode = new ComboBox(), window = new ComboBox();
        readonly PictureBox picture = new PictureBox();
        readonly Label hint = new Label();
        Bitmap icon;        // what the shortcut will get
        bool customIcon;    // the user picked it, so a new target must not replace it
        string iconFor;     // the target that icon was read from
        public Entry Result;

        public EditForm(Library library, Entry e, Entry existing)
        {
            lib = library;
            old = existing;
            Look.Form(this, old == null ? "New shortcut" : "Edit shortcut", 860, 640);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;

            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.AutoScroll = true;
            t.Padding = new Padding(16);
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            picture.Size = new Size(112, 112);
            picture.SizeMode = PictureBoxSizeMode.Zoom;
            picture.BackColor = Look.Panel;
            picture.Margin = new Padding(0, 0, 16, 8);
            FlowLayoutPanel iconRow = Row(picture,
                Look.Button("Choose image\u2026", delegate { PickIcon(); }),
                Look.Button("Use original", delegate { customIcon = false; iconFor = null; LoadIcon(true); }));

            Add(t, "Name", name);
            Add(t, "Icon", iconRow);
            Add(t, "Opens", target);
            Add(t, "", Row(
                Look.Button("File or script\u2026", delegate { PickFile(); }),
                Look.Button("Folder\u2026", delegate { PickFolder(); }),
                Look.Button("Installed app\u2026", delegate { PickApp(); })));
            Add(t, "Run as", mode);
            Add(t, "", hint);
            Add(t, "Script window", window);
            Add(t, "Arguments", args);
            Add(t, "Start in", work);

            mode.Items.AddRange(new object[] { "Normal", "Administrator, no prompt", "Administrator, ask every time" });
            window.Items.AddRange(new object[] { "Show while running", "Hide", "Stay open when finished" });
            hint.AutoSize = true;
            hint.ForeColor = Look.Dim;
            hint.Font = new Font("Segoe UI", 10f);
            mode.SelectedIndexChanged += delegate
            {
                hint.Text = mode.SelectedIndex == 1 ? "Windows asks once, when you save. After that, anything that can edit the script gets\nadmin rights too, so use this only for scripts you trust."
                    : mode.SelectedIndex == 2 ? "Windows shows its Yes/No admin prompt each time you open it."
                    : "Opens like a double-click in File Explorer.";
            };
            foreach (Control c in new Control[] { name, target, args, work, mode, window })
            {
                c.BackColor = Look.Panel;
                c.ForeColor = Look.Text;
            }
            mode.DropDownStyle = window.DropDownStyle = ComboBoxStyle.DropDownList;
            mode.FlatStyle = window.FlatStyle = FlatStyle.Flat;

            FlowLayoutPanel buttons = Row(
                Look.Button("Cancel", delegate { DialogResult = DialogResult.Cancel; }),
                Look.Button("Save", delegate { Save(); }));
            buttons.Controls[1].BackColor = Look.Accent;
            buttons.Dock = DockStyle.Bottom;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.Padding = new Padding(8, 10, 8, 2);
            Controls.Add(t);
            Controls.Add(buttons);

            name.Text = e.Name; target.Text = e.Target; args.Text = e.Args; work.Text = e.WorkDir;
            mode.SelectedIndex = (int)e.Mode;
            window.SelectedIndex = (int)e.Window;
            if (old != null)
                try { SetIcon(Icons.ReadSaved(lib.IconOf(old))); customIcon = true; } catch (Exception) { }
            if (icon == null) LoadIcon(false);
            target.Leave += delegate { LoadIcon(false); };
        }

        static FlowLayoutPanel Row(params Control[] c)
        {
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.AutoSize = true;
            p.Controls.AddRange(c);
            return p;
        }

        static void Add(TableLayoutPanel t, string label, Control c)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Margin = new Padding(0, 6, 16, 6);
            if (c is TextBox || c is ComboBox) c.Margin = new Padding(0, 3, 0, 9);
            c.Dock = DockStyle.Fill;
            t.Controls.Add(l);
            t.Controls.Add(c);
        }

        void SetIcon(Bitmap b) { icon = b; picture.Image = b; }

        /// <summary>Shows the target's own icon, unless the user picked one.</summary>
        void LoadIcon(bool complain)
        {
            string s = Environment.ExpandEnvironmentVariables(target.Text.Trim().Trim('"'));
            if (customIcon || s.Length == 0 || s == iconFor) return;
            try
            {
                iconFor = s;
                if (Command.IsUri(s))
                {
                    if (s.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                        s = "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
                }
                else if (!Path.IsPathRooted(s))
                {
                    Entry e = new Entry(); e.Target = s;
                    s = Command.Resolve(e).File;
                }
                SetIcon(Icons.Load(s));
            }
            catch (Exception x) { if (complain) Look.Error(this, new Exception("Could not read an icon from that. Use \"Choose image\" instead.\n\n" + x.Message)); }
        }

        void PickIcon()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Choose an image, or a program to borrow the icon from";
                d.Filter = "Images and programs|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp;*.ico;*.exe;*.lnk|All files|*.*";
                d.DereferenceLinks = false;
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { SetIcon(Icons.Load(d.FileName)); customIcon = true; }
                catch (Exception) { Look.Error(this, new Exception("That image could not be read. Try a .png file.")); }
            }
        }

        void SetTarget(string path, string suggestedName)
        {
            target.Text = path;
            if (name.Text.Trim().Length == 0) name.Text = suggestedName;
            LoadIcon(false);
        }

        void PickFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Choose a program, script or shortcut";
                d.Filter = "Programs, scripts and shortcuts|*.exe;*.bat;*.cmd;*.ps1;*.vbs;*.ahk;*.py;*.lnk;*.url;*.msc;*.reg|All files|*.*";
                d.DereferenceLinks = false;
                if (d.ShowDialog(this) == DialogResult.OK) SetTarget(d.FileName, Path.GetFileNameWithoutExtension(d.FileName));
            }
        }

        void PickFolder()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
                if (d.ShowDialog(this) == DialogResult.OK) SetTarget(d.SelectedPath, new DirectoryInfo(d.SelectedPath).Name);
        }

        void PickApp()
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                List<InstalledApp> apps = Native.InstalledApps();
                Cursor = Cursors.Default;
                using (AppPicker p = new AppPicker(apps))
                    if (p.ShowDialog(this) == DialogResult.OK) SetTarget(p.Chosen.Target, p.Chosen.Name);
            }
            catch (Exception e) { Cursor = Cursors.Default; Look.Error(this, e); }
        }

        void Save()
        {
            LoadIcon(false);
            Entry e = new Entry();
            e.Name = name.Text; e.Target = target.Text.Trim(); e.Args = args.Text; e.WorkDir = work.Text;
            e.Mode = (RunMode)mode.SelectedIndex;
            e.Window = (ScriptWindow)window.SelectedIndex;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (icon == null) SetIcon(SystemIcons.Application.ToBitmap());
                lib.Save(e, old, icon);
                Result = e;
                DialogResult = DialogResult.OK;
            }
            catch (Exception x) { Look.Error(this, x); }
            finally { Cursor = Cursors.Default; }
        }
    }

    class AppPicker : Form
    {
        readonly ListBox list = new ListBox();
        public InstalledApp Chosen { get { return (InstalledApp)list.SelectedItem; } }

        public AppPicker(List<InstalledApp> apps)
        {
            Look.Form(this, "Choose an installed app", 560, 620);
            TextBox filter = new TextBox();
            filter.Dock = DockStyle.Top;
            filter.BackColor = list.BackColor = Look.Panel;
            filter.ForeColor = list.ForeColor = Look.Text;
            list.Dock = DockStyle.Fill;
            list.IntegralHeight = false;
            list.BorderStyle = BorderStyle.None;
            list.ItemHeight = 30;
            Button ok = Look.Button("Choose", delegate { if (Chosen != null) DialogResult = DialogResult.OK; });
            ok.Dock = DockStyle.Bottom;
            ok.BackColor = Look.Accent;
            EventHandler fill = delegate
            {
                list.BeginUpdate();
                list.Items.Clear();
                foreach (InstalledApp a in apps)
                    if (a.Name.IndexOf(filter.Text.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0) list.Items.Add(a);
                list.EndUpdate();
            };
            filter.TextChanged += fill;
            list.DoubleClick += delegate { if (Chosen != null) DialogResult = DialogResult.OK; };
            Controls.Add(list);
            Controls.Add(ok);
            Controls.Add(filter);
            fill(null, null);
        }
    }
}
