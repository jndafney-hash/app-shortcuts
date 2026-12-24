using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Xml.Serialization;

namespace AppShortcuts
{
    public enum RunMode { Normal, AdminSilent, AdminPrompt }
    public enum ScriptWindow { Show, Hide, StayOpen }

    public class UserError : Exception { public UserError(string m) : base(m) { } }

    public class Entry
    {
        public string Name = "";
        public string Target = "";
        public string Args = "";
        public string WorkDir = "";
        public RunMode Mode;
        public ScriptWindow Window = ScriptWindow.Hide; // saved shortcuts always have their own value

        public string Group = "";   // heading on the home page
        public bool Pinned;         // comes first

        public string FileName { get { return Names.Safe(Name); } }
        public Entry Copy() { return (Entry)MemberwiseClone(); }
    }

    public static class Names
    {
        public const string Editor = "App Shortcuts Editor";

        /// <summary>The display name with everything Windows forbids in a file name removed.</summary>
        public static string Safe(string name)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in name ?? "")
                if (c >= 32 && "<>:\"/\\|?*".IndexOf(c) < 0) b.Append(c);
            string s = b.ToString().Trim();
            if (s.Length > 60) s = s.Substring(0, 60);
            s = s.TrimEnd('.', ' ');
            string stem = s.Split('.')[0].Trim().ToUpperInvariant();
            bool device = stem == "CON" || stem == "PRN" || stem == "AUX" || stem == "NUL"
                || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3]));
            return device ? "_" + s : s;
        }

        public static bool Same(string a, string b)
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The exact command that an entry comes down to.</summary>
    public class Command
    {
        public string File, Args = "", WorkDir = "";
        public bool Hidden;
        public bool Script;         // ends when the work is done, so how it went can be told
        public string Capture = ""; // for a hidden script: cmd.exe arguments to which "> file" can be added

        public static bool IsScript(string target)
        {
            string t = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
            if (IsUri(t)) return false;
            return Array.IndexOf(new[] { ".bat", ".cmd", ".ps1", ".vbs", ".js", ".wsf" }, Path.GetExtension(t).ToLowerInvariant()) >= 0;
        }

        public static bool IsUri(string t)
        {
            // Two or more letters before the colon, so that C:\ is not a URI.
            int i = t.IndexOf(':');
            if (i < 2) return false;
            for (int k = 0; k < i; k++)
                if (!char.IsLetterOrDigit(t[k]) && "+-.".IndexOf(t[k]) < 0) return false;
            return true;
        }

        public static Command Resolve(Entry e)
        {
            string t = Environment.ExpandEnvironmentVariables((e.Target ?? "").Trim().Trim('"').Trim());
            string args = (e.Args ?? "").Trim();
            string work = Environment.ExpandEnvironmentVariables((e.WorkDir ?? "").Trim().Trim('"'));
            bool admin = e.Mode != RunMode.Normal;
            string sys = Environment.SystemDirectory;
            Command c = new Command();
            if (t.Length == 0) throw new UserError("Choose what this shortcut should open.");
            if (work.Length > 0 && !Directory.Exists(work)) throw new UserError("The \"Start in\" folder does not exist:\n" + work);

            if (IsUri(t))
            {
                if (admin) throw new UserError("Store apps and links can't be started as administrator. Choose the program's .exe file instead, or set \"Run as\" to Normal.");
                bool shell = t.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
                c.File = shell ? Explorer() : t;
                c.Args = shell ? "\"" + t + "\"" : "";
                return c;
            }

            if (Directory.Exists(t))
            {
                if (admin) throw new UserError("Windows does not let File Explorer run as administrator. Set \"Run as\" to Normal.");
                c.File = Explorer();
                // A trailing backslash would escape the closing quote (C:\ is the usual case).
                c.Args = "\"" + (t.EndsWith("\\") ? t + "\\" : t) + "\"";
                return c;
            }

            if (!Path.IsPathRooted(t))
            {
                // Bare names such as taskmgr.exe
                foreach (string dir in new[] { sys, Environment.GetFolderPath(Environment.SpecialFolder.Windows) })
                    if (File_Exists(Path.Combine(dir, t))) { t = Path.Combine(dir, t); break; }
            }
            if (!Path.IsPathRooted(t) || !File_Exists(t)) throw new UserError("This file or folder does not exist:\n" + t);

            string ext = Path.GetExtension(t).ToLowerInvariant();
            if (ext == ".lnk" && admin)
            {
                // Task Scheduler can't start a .lnk, so use what it points to.
                Link l = Native.ReadLink(t);
                if (string.IsNullOrEmpty(l.Target) || !File_Exists(l.Target))
                    throw new UserError("This shortcut doesn't point to a normal program, so it can't run as administrator. Choose the program's .exe file instead.");
                Entry inner = new Entry();
                inner.Name = e.Name; inner.Target = l.Target; inner.Mode = e.Mode; inner.Window = e.Window;
                inner.Args = (l.Args + " " + args).Trim();
                inner.WorkDir = work.Length > 0 ? work : (Directory.Exists(l.WorkDir) ? l.WorkDir : "");
                return Resolve(inner);
            }
            if (admin && Names.Same(t, Explorer()))
                throw new UserError("Windows does not let File Explorer run as administrator. Set \"Run as\" to Normal.");

            c.WorkDir = work.Length > 0 ? work : Path.GetDirectoryName(t);
            c.File = t;
            c.Args = args;
            string tail = args.Length > 0 ? " " + args : "";
            bool stay = e.Window == ScriptWindow.StayOpen;
            c.Script = IsScript(t);
            if (ext == ".bat" || ext == ".cmd")
            {
                c.File = Path.Combine(sys, "cmd.exe");
                c.Args = (stay ? "/s /k " : "/s /c ") + "\"\"" + t + "\"" + tail + "\"";
                c.Hidden = e.Window == ScriptWindow.Hide;
                if (c.Hidden) c.Capture = "/s /c \"\"" + t + "\"" + tail;
            }
            else if (ext == ".ps1")
            {
                c.File = Path.Combine(Path.Combine(sys, "WindowsPowerShell\\v1.0"), "powershell.exe");
                c.Args = "-NoProfile -ExecutionPolicy Bypass " + (stay ? "-NoExit " : "") + "-File \"" + t + "\"" + tail;
                c.Hidden = e.Window == ScriptWindow.Hide;
                // Going through cmd would change what these mean.
                if (c.Hidden && args.IndexOfAny("%&|<>^".ToCharArray()) < 0) c.Capture = "/s /c \"\"" + c.File + "\" " + c.Args;
            }
            else if (ext == ".vbs" || ext == ".js" || ext == ".wsf")
            {
                c.File = Path.Combine(sys, "wscript.exe");
                c.Args = "\"" + t + "\"" + tail;
            }
            else if (admin && ext == ".msc")
            {
                c.File = Path.Combine(sys, "mmc.exe");
                c.Args = "\"" + t + "\"" + tail;
            }
            else if (admin && ext == ".reg")
            {
                c.File = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");
                c.Args = "\"" + t + "\"";
            }
            else if (admin && ext != ".exe" && ext != ".com")
            {
                // Anything else (.ahk, .py, ...) opens with its usual program, which inherits admin.
                c.File = Path.Combine(sys, "cmd.exe");
                c.Args = "/s /c \"start \"\" \"" + t + "\"" + tail + "\"";
                c.Hidden = true;
            }
            return c;
        }

        static bool File_Exists(string p) { return System.IO.File.Exists(p); }
        static string Explorer() { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"); }
    }

    public static class Icons
    {
        static readonly int[] Sizes = { 256, 128, 64, 48, 32, 16 };

        /// <summary>Fits a picture into a transparent square without stretching it.</summary>
        public static Bitmap Square(Image src, int size)
        {
            Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            float k = Math.Min((float)size / src.Width, (float)size / src.Height);
            float w = src.Width * k, h = src.Height * k;
            using (Graphics g = Graphics.FromImage(b))
            using (ImageAttributes wrap = new ImageAttributes())
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                wrap.SetWrapMode(WrapMode.TileFlipXY);
                PointF[] to = { new PointF((size - w) / 2, (size - h) / 2), new PointF((size + w) / 2, (size - h) / 2), new PointF((size - w) / 2, (size + h) / 2) };
                g.DrawImage(src, to, new RectangleF(0, 0, src.Width, src.Height), GraphicsUnit.Pixel, wrap);
            }
            return b;
        }

        /// <summary>Old programs have only a small icon, which Windows returns in the middle of an empty square. Zoom in on it.</summary>
        public static Bitmap Trim(Bitmap b)
        {
            int x0 = b.Width, y0 = b.Height, x1 = -1, y1 = -1;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                    if (b.GetPixel(x, y).A > 8)
                    {
                        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                        y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                    }
            if (x1 < 0 || Math.Max(x1 - x0, y1 - y0) + 1 > b.Width / 2) return b;
            return b.Clone(new Rectangle(x0, y0, x1 - x0 + 1, y1 - y0 + 1), PixelFormat.Format32bppArgb);
        }

        /// <summary>Loads a picture, or the icon that Windows shows for a program, folder or app.</summary>
        public static Bitmap Load(string source)
        {
            string ext = Command.IsUri(source) ? "" : Path.GetExtension(source).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg" || ext == ".bmp" || ext == ".gif")
            {
                using (MemoryStream m = new MemoryStream(File.ReadAllBytes(source)))
                using (Image i = Image.FromStream(m))
                    return Square(i, 256);
            }
            using (Bitmap raw = Native.ShellImage(source, 256, ext != ".webp"))
            using (Bitmap cut = Trim(raw))
                return Square(cut, 256);
        }

        public static void Save(Bitmap src, string path)
        {
            List<byte[]> data = new List<byte[]>();
            foreach (int s in Sizes)
                using (Bitmap b = Square(src, s)) data.Add(s == 256 ? Png(b) : Dib(b));
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)Sizes.Length);
                int offset = 6 + 16 * Sizes.Length;
                for (int i = 0; i < Sizes.Length; i++)
                {
                    byte dim = (byte)(Sizes[i] % 256); // 0 means 256
                    w.Write(dim); w.Write(dim); w.Write((short)0);
                    w.Write((short)1); w.Write((short)32);
                    w.Write(data[i].Length); w.Write(offset);
                    offset += data[i].Length;
                }
                foreach (byte[] d in data) w.Write(d);
            }
        }

        /// <summary>Reads back the 256 px picture from an .ico that Save wrote.</summary>
        public static Bitmap ReadSaved(string path)
        {
            byte[] f = File.ReadAllBytes(path);
            using (MemoryStream m = new MemoryStream(f, BitConverter.ToInt32(f, 18), BitConverter.ToInt32(f, 14)))
            using (Image i = Image.FromStream(m))
                return Square(i, 256);
        }

        static byte[] Png(Bitmap b)
        {
            using (MemoryStream m = new MemoryStream()) { b.Save(m, ImageFormat.Png); return m.ToArray(); }
        }

        static byte[] Dib(Bitmap b)
        {
            int n = b.Width, maskRow = (n + 31) / 32 * 4;
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(m))
            {
                w.Write(40); w.Write(n); w.Write(n * 2);
                w.Write((short)1); w.Write((short)32);
                w.Write(0); w.Write(n * n * 4 + maskRow * n);
                w.Write(0); w.Write(0); w.Write(0); w.Write(0);
                for (int y = n - 1; y >= 0; y--)
                    for (int x = 0; x < n; x++) w.Write(b.GetPixel(x, y).ToArgb());
                w.Write(new byte[maskRow * n]);
                return m.ToArray();
            }
        }
    }

    public class Library
    {
        public readonly string Root, StartMenu;
        public List<Entry> Entries = new List<Entry>();

        public Library(string root, string startMenu)
        {
            Root = root; StartMenu = startMenu;
            Directory.CreateDirectory(AppsDir);
            if (File.Exists(DataFile))
                using (StreamReader r = new StreamReader(DataFile))
                    Entries = (List<Entry>)new XmlSerializer(typeof(List<Entry>)).Deserialize(r);
        }

        public static Library Open()
        {
            return new Library(
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "AppShortcuts"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "App Shortcuts"));
        }

        string DataFile { get { return Path.Combine(Root, "shortcuts.xml"); } }
        public string EditorExe { get { return Path.Combine(Root, Names.Editor + ".exe"); } }
        public string AppsDir { get { return Path.Combine(Root, "Apps"); } }
        // The folder carries the name too, since Winhanced may name a program after its folder.
        public string DirOf(Entry e) { return Path.Combine(AppsDir, e.FileName); }
        public string ExeOf(Entry e) { return Path.Combine(DirOf(e), e.FileName + ".exe"); }
        public string IconOf(Entry e) { return Path.Combine(DirOf(e), "icon.ico"); }
        public string LinkOf(Entry e) { return Path.Combine(StartMenu, e.FileName + ".lnk"); }

        /// <summary>Where the launcher of a script writes down how it went.</summary>
        public string LogOf(Entry e) { return Path.Combine(Path.Combine(Root, "Logs"), e.FileName); }

        /// <summary>
        /// Launchers made by an older version can't tell how a script went or keep a website full screen, so make them again. The admin tasks stay as they are.
        /// </summary>
        public void Refresh()
        {
            if (Directory.Exists(Old))
                foreach (string f in Directory.GetFiles(Old)) try { File.Delete(f); } catch (Exception) { } // still running
            string mark = Path.Combine(Root, "launchers.txt");
            if (File.Exists(mark) && File.ReadAllText(mark) == "3") return;
            foreach (Entry e in Entries.ToArray())
            {
                if (e.Mode == RunMode.AdminSilent || (!Command.IsScript(e.Target) && Web.AddressOf(e) == null) || !File.Exists(ExeOf(e)) || !File.Exists(IconOf(e))) continue;
                string tmp = Path.Combine(Path.GetTempPath(), "AppShortcuts-" + Guid.NewGuid().ToString("N") + ".exe");
                try { Compile(e, Command.Resolve(e), IconOf(e), tmp); Remove(ExeOf(e)); File.Copy(tmp, ExeOf(e), true); }
                catch (Exception) { } // it keeps working as it did
                finally { try { File.Delete(tmp); } catch (Exception) { } }
            }
            File.WriteAllText(mark, "3");
        }

        /// <summary>Makes the websites open in this browser. True if any did not yet: then call Arranged.</summary>
        public bool UseBrowser(string browser)
        {
            bool changed = false;
            foreach (Entry e in Entries.ToArray())
            {
                if (browser == null || e.Mode != RunMode.Normal || Web.AddressOf(e) == null || Names.Same(e.Target, browser) || !File.Exists(IconOf(e))) continue;
                Entry n = e.Copy();
                n.Target = browser;
                string tmp = Path.Combine(Path.GetTempPath(), "AppShortcuts-" + Guid.NewGuid().ToString("N") + ".exe");
                try { Compile(n, Command.Resolve(n), IconOf(e), tmp); Remove(ExeOf(e)); File.Copy(tmp, ExeOf(e), true); e.Target = browser; changed = true; }
                catch (Exception) { } // it keeps opening in the browser it had
                finally { try { File.Delete(tmp); } catch (Exception) { } }
            }
            return changed;
        }

        /// <summary>Call after changing the order, the groups or the pins.</summary>
        public void Arranged() { Store(); }

        /// <summary>Creates an entry, or replaces old with it. Nothing on disk changes until the risky steps are done.</summary>
        public void Save(Entry e, Entry old, Bitmap icon)
        {
            e.Name = (e.Name ?? "").Trim();
            if (e.FileName.Length == 0) throw new UserError("Give the shortcut a name.");
            if (Names.Same(e.FileName, Names.Editor)) throw new UserError("That name is used by this editor. Choose another.");
            foreach (Entry x in Entries)
                if (x != old && Names.Same(x.FileName, e.FileName))
                    throw new UserError("You already have a shortcut called \"" + x.Name + "\".");
            Command c = Command.Resolve(e);

            string stage = Path.Combine(Path.GetTempPath(), "AppShortcuts-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string exe = Path.Combine(stage, e.FileName + ".exe"), ico = Path.Combine(stage, "icon.ico");
                Icons.Save(icon, ico);
                Compile(e, c, ico, exe);

                bool wasTask = old != null && old.Mode == RunMode.AdminSilent, isTask = e.Mode == RunMode.AdminSilent;
                string drop = wasTask && !(isTask && Names.Same(old.FileName, e.FileName)) ? old.FileName : null;
                if (isTask || drop != null) Tasks.Apply(drop, isTask ? e.FileName : null, c);

                if (old != null) DeleteFiles(old);
                Directory.CreateDirectory(DirOf(e));
                File.Copy(exe, ExeOf(e), true);
                File.Copy(ico, IconOf(e), true);
                Native.WriteLink(LinkOf(e), ExeOf(e), e.Name);
            }
            finally { try { Directory.Delete(stage, true); } catch (IOException) { } }

            int i = old == null ? -1 : Entries.IndexOf(old);
            if (i >= 0) Entries[i] = e; else Entries.Add(e);
            Store();
            Native.RefreshIcons();
        }

        public void Delete(Entry e)
        {
            if (e.Mode == RunMode.AdminSilent) Tasks.Apply(e.FileName, null, null);
            DeleteFiles(e);
            Entries.Remove(e);
            Store();
        }

        void DeleteFiles(Entry e)
        {
            File.Delete(LinkOfIfAny(e));
            if (!Directory.Exists(DirOf(e))) return;
            Remove(ExeOf(e));
            File.Delete(IconOf(e));
            if (Directory.GetFileSystemEntries(DirOf(e)).Length == 0) Directory.Delete(DirOf(e));
            try { if (Directory.Exists(LogOf(e))) Directory.Delete(LogOf(e), true); } catch (Exception) { } // still running
        }

        string Old { get { return Path.Combine(Root, "Old"); } }

        /// <summary>Windows won't delete a launcher whose script is still running, but does let it be moved out of the way.</summary>
        void Remove(string file)
        {
            try { File.Delete(file); return; }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
            Directory.CreateDirectory(Old);
            File.Move(file, Path.Combine(Old, Guid.NewGuid().ToString("N") + ".exe"));
        }

        string LinkOfIfAny(Entry e)
        {
            Directory.CreateDirectory(StartMenu);
            return LinkOf(e);
        }

        void Store()
        {
            string tmp = DataFile + ".new";
            using (StreamWriter w = new StreamWriter(tmp, false, Encoding.UTF8))
                new XmlSerializer(typeof(List<Entry>)).Serialize(w, Entries);
            if (File.Exists(DataFile)) File.Replace(tmp, DataFile, null); else File.Move(tmp, DataFile);
        }

        public static string Literal(string s)
        {
            StringBuilder b = new StringBuilder("\"");
            foreach (char c in s ?? "")
                if (c >= 32 && c < 127 && c != '"' && c != '\\' && c != '@') b.Append(c);
                else b.Append("\\u").Append(((int)c).ToString("x4"));
            return b.Append('"').ToString();
        }

        void Compile(Entry e, Command c, string ico, string exe)
        {
            string src;
            using (StreamReader r = new StreamReader(typeof(Library).Assembly.GetManifestResourceStream("Launcher.cs")))
                src = r.ReadToEnd();
            // Values can't contain a raw @, so one can never be mistaken for a later placeholder.
            src = src.Replace("@@NAME@@", Literal(e.Name))
                .Replace("@@FILE@@", Literal(c.File))
                .Replace("@@ARGS@@", Literal(c.Args))
                .Replace("@@WORKDIR@@", Literal(c.WorkDir))
                .Replace("@@TASK@@", Literal(e.Mode == RunMode.AdminSilent ? Tasks.Folder + "\\" + e.FileName : ""))
                .Replace("@@LOG@@", Literal(c.Script && e.Mode != RunMode.AdminSilent ? LogOf(e) : ""))
                .Replace("@@CAPTURE@@", Literal(e.Mode == RunMode.Normal ? c.Capture : ""))
                .Replace("@@HIDDEN@@", c.Hidden ? "true" : "false")
                .Replace("@@SITE@@", e.Mode == RunMode.Normal && Web.AddressOf(e) != null ? "true" : "false")
                .Replace("@@ELEVATE@@", e.Mode == RunMode.AdminPrompt ? "true" : "false");
            CompilerParameters p = new CompilerParameters(new[] { "System.dll", "System.Windows.Forms.dll" }, exe);
            p.GenerateExecutable = true;
            p.CompilerOptions = "/target:winexe /optimize \"/win32icon:" + ico + "\"";
            using (CodeDomProvider cs = CodeDomProvider.CreateProvider("CSharp"))
            {
                CompilerResults res = cs.CompileAssemblyFromSource(p, src);
                if (res.Errors.HasErrors)
                    foreach (CompilerError x in res.Errors)
                        if (!x.IsWarning) throw new Exception("Could not build the shortcut: " + x.ErrorText);
            }
            if (!File.Exists(exe)) throw new Exception("The shortcut was built but then removed. Your antivirus may have blocked it.");
        }
    }

    /// <summary>
    /// "Administrator, no prompt" uses a scheduled task that runs with full rights on demand.
    /// The task holds the whole command itself and only administrators can change it, so the
    /// unprotected launcher .exe can start it but can't alter what it runs.
    /// </summary>
    public static class Tasks
    {
        public const string Folder = "\\AppShortcuts";

        static bool IsAdmin
        {
            get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        }

        /// <summary>Removes and/or registers a task, showing one admin prompt if needed.</summary>
        public static void Apply(string remove, string add, Command c)
        {
            string xml = add == null ? "" : Xml(c, WindowsIdentity.GetCurrent().User.Value);
            string sid = WindowsIdentity.GetCurrent().User.Value;
            string[] a = { remove ?? "", add ?? "", xml, sid };
            if (IsAdmin) { Execute(a); return; }

            string line = "--tasks";
            foreach (string s in a) line += " " + (s.Length == 0 ? "-" : Convert.ToBase64String(Encoding.UTF8.GetBytes(s)));
            System.Diagnostics.ProcessStartInfo p = new System.Diagnostics.ProcessStartInfo(typeof(Tasks).Assembly.Location, line);
            p.UseShellExecute = true;
            p.Verb = "runas";
            try
            {
                using (System.Diagnostics.Process r = System.Diagnostics.Process.Start(p))
                {
                    r.WaitForExit();
                    if (r.ExitCode != 0) throw new UserError("Windows refused to set up the admin task, so nothing was changed.");
                }
            }
            catch (System.ComponentModel.Win32Exception x)
            {
                if (x.NativeErrorCode == 1223) throw new UserError("You chose No at the admin prompt, so nothing was changed.");
                throw;
            }
        }

        /// <summary>The elevated half of Apply. Runs in a second copy of this program.</summary>
        public static int RunElevated(string[] argv)
        {
            try
            {
                string[] a = new string[4];
                for (int i = 0; i < 4; i++) a[i] = argv[i + 1] == "-" ? "" : Encoding.UTF8.GetString(Convert.FromBase64String(argv[i + 1]));
                Execute(a);
                return 0;
            }
            catch (Exception e)
            {
                System.Windows.Forms.MessageBox.Show(e.Message, Names.Editor);
                return 1;
            }
        }

        static void Execute(string[] a)
        {
            dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            service.Connect();
            dynamic folder;
            try { folder = service.GetFolder(Folder); }
            catch (Exception) { folder = service.GetFolder("\\").CreateFolder(Folder.Substring(1)); }
            if (a[1].Length > 0)
            {
                // Administrators and SYSTEM: everything. This user: read and start only.
                string sddl = "D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FRFX;;;" + a[3] + ")";
                folder.RegisterTask(a[1], a[2], 6 /* create or update */, null, null, 3 /* interactive token */, sddl);
            }
            if (a[0].Length > 0)
                try { folder.DeleteTask(a[0], 0); }
                catch (FileNotFoundException) { }
        }

        /// <summary>How each task's last run went. Empty if there are none.</summary>
        public static Dictionary<string, Run> Results()
        {
            Dictionary<string, Run> all = new Dictionary<string, Run>(StringComparer.OrdinalIgnoreCase);
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return all;
            try
            {
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                service.Connect();
                foreach (dynamic t in service.GetFolder(Folder).GetTasks(1))
                {
                    Run r = new Run();
                    r.Code = (int)t.LastTaskResult;
                    r.Start = (DateTime)t.LastRunTime;
                    r.Running = (int)t.State == 4;
                    if (r.Start.Year > 2000 && r.Code != 267011) all[(string)t.Name] = r; // 267011: has not run
                }
            }
            catch (Exception) { }
            return all;
        }

        public static bool Exists(string name)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return true;
            try
            {
                dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                service.Connect();
                service.GetFolder(Folder).GetTask(name);
                return true;
            }
            catch (Exception) { return false; }
        }

        public static string Xml(Command c, string sid)
        {
            string file = c.File, args = c.Args;
            if (c.Hidden)
            {
                // A task can't hide a console window by itself; conhost can. It breaks nested quotes,
                // though, so the real command travels inside an encoded PowerShell one.
                // Start-Process would treat [ and ] in a path as wildcards, so start it through .NET.
                string ps = "$p = New-Object Diagnostics.ProcessStartInfo " + Quote(file) + ", " + Quote(args)
                    + "; $p.WorkingDirectory = " + Quote(c.WorkDir)
                    + "; $p.WindowStyle = 'Hidden'; $r = [Diagnostics.Process]::Start($p); $r.WaitForExit(); exit $r.ExitCode";
                args = "--headless " + Path.Combine(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell\\v1.0"), "powershell.exe")
                    + " -NoProfile -EncodedCommand " + Convert.ToBase64String(Encoding.Unicode.GetBytes(ps));
                file = Path.Combine(Environment.SystemDirectory, "conhost.exe");
            }
            return "<?xml version=\"1.0\"?><Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">"
                + "<Principals><Principal id=\"Author\"><UserId>" + sid + "</UserId><LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>"
                + "<Settings><MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>"
                // By default Windows won't start tasks on battery.
                + "<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>"
                + "<AllowStartOnDemand>true</AllowStartOnDemand><Enabled>true</Enabled><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Priority>5</Priority></Settings>"
                + "<Actions Context=\"Author\"><Exec><Command>" + Esc(file) + "</Command>"
                + (args.Length > 0 ? "<Arguments>" + Esc(args) + "</Arguments>" : "")
                + (c.WorkDir.Length > 0 ? "<WorkingDirectory>" + Esc(c.WorkDir) + "</WorkingDirectory>" : "")
                + "</Exec></Actions></Task>";
        }

        static string Quote(string s)
        {
            // PowerShell also ends a string at the curly single quotes.
            StringBuilder b = new StringBuilder("'");
            foreach (char c in s) { b.Append(c); if (c == '\'' || (c >= '\u2018' && c <= '\u201B')) b.Append(c); }
            return b.Append('\'').ToString();
        }

        static string Esc(string s) { return System.Security.SecurityElement.Escape(s); }
    }
}
