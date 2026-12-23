using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace AppShortcuts
{
    /// <summary>The first five are things that start something. The rest open in another program.</summary>
    public enum Group { App, Program, Script, Shortcut, Tool, Document, Picture, Media, Other }

    /// <summary>What a type of file is, in words for someone who doesn't know file types.</summary>
    public class Kind
    {
        public Group Group;
        public string Name, About;
        public string[] Extensions;
        public bool NeedsProgram;   // opens in another program, which may not be installed

        Kind(Group g, string name, bool needs, string about, params string[] ext) { Group = g; Name = name; NeedsProgram = needs; About = about; Extensions = ext; }

        public static readonly Kind
            App = new Kind(Group.App, "Installed app", false, "An app from your Start menu. The safest choice when there is one."),
            Folder = new Kind(Group.Other, "Folder", false, "Opens in File Explorer."),
            Link = new Kind(Group.Shortcut, "Link", false, "Opens a web page, a game or a part of Windows.");
        static readonly Kind Unknown = new Kind(Group.Other, "File", true, "Opens in the program that Windows uses for this type.");

        static readonly Kind[] All = {
            new Kind(Group.Program, "Program", false, "Starts a program or game. Some are only helpers that a bigger program needs.", ".exe", ".com"),
            new Kind(Group.Program, "Installer", false, "Installs a program. Not the program itself.", ".msi", ".msix", ".appx", ".msixbundle", ".appxbundle"),
            new Kind(Group.Script, "Batch script", false, "A list of Windows commands that run one after another.", ".bat", ".cmd"),
            new Kind(Group.Script, "PowerShell script", false, "A list of PowerShell commands. Often needs administrator to change settings.", ".ps1"),
            new Kind(Group.Script, "VBScript", false, "An older kind of Windows script.", ".vbs"),
            new Kind(Group.Script, "AutoHotkey script", true, "Hotkeys and automation. Needs AutoHotkey.", ".ahk"),
            new Kind(Group.Script, "Python script", true, "Needs Python.", ".py", ".pyw"),
            new Kind(Group.Script, "Registry file", false, "Changes Windows settings when it is opened.", ".reg"),
            new Kind(Group.Shortcut, "Shortcut", false, "Points to a program, file or folder somewhere else.", ".lnk"),
            new Kind(Group.Shortcut, "Internet or game shortcut", false, "Opens a web page, or a game in Steam or another launcher.", ".url"),
            new Kind(Group.Tool, "Windows tool", false, "One of Windows' own settings screens.", ".msc", ".cpl"),
            new Kind(Group.Document, "PDF", true, "A document to read.", ".pdf"),
            new Kind(Group.Document, "Text file", true, "Plain text, such as notes or instructions.", ".txt", ".md", ".log", ".rtf"),
            new Kind(Group.Document, "Office document", true, "A document, spreadsheet or presentation.", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".ppt", ".pptx", ".odt", ".ods"),
            new Kind(Group.Document, "Web page file", true, "A page saved on this device. Opens in your browser.", ".html", ".htm"),
            new Kind(Group.Document, "Book or comic", true, "Needs a reader app.", ".epub", ".cbz", ".cbr", ".mobi"),
            new Kind(Group.Picture, "Picture", true, "Opens in your photo app. Also works as an icon.", ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".heic", ".ico", ".svg"),
            new Kind(Group.Media, "Video", true, "Plays in your video app.", ".mp4", ".mkv", ".avi", ".mov", ".webm", ".wmv", ".m4v"),
            new Kind(Group.Media, "Music or sound", true, "Plays in your music app.", ".mp3", ".flac", ".wav", ".m4a", ".ogg", ".opus", ".wma", ".m3u", ".m3u8"),
            new Kind(Group.Other, "Compressed folder", true, "Holds other files. Extract it first to use what is inside.", ".zip", ".7z", ".rar"),
            new Kind(Group.Other, "Disc image", true, "A copy of a disc, or a game for an emulator.", ".iso", ".img", ".chd", ".cue"),
        };
        static readonly Dictionary<string, Kind> byExtension = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        static Kind() { foreach (Kind k in All) foreach (string e in k.Extensions) byExtension[e] = k; }

        /// <summary>Null if the type is not one that this list explains.</summary>
        public static Kind Known(string extension)
        {
            Kind k;
            return byExtension.TryGetValue(extension, out k) ? k : null;
        }

        /// <summary>What a target is: a path, a link or an installed app.</summary>
        public static Kind Of(string target)
        {
            if (Command.IsUri(target)) return target.StartsWith("shell:AppsFolder", StringComparison.OrdinalIgnoreCase) ? App : Link;
            if (Directory.Exists(target)) return Folder;
            return Known(Path.GetExtension(target)) ?? Unknown;
        }

        public static string[] ExtensionsOf(Predicate<Group> want)
        {
            List<string> l = new List<string>();
            foreach (Kind k in All) if (want(k.Group)) l.AddRange(k.Extensions);
            return l.ToArray();
        }

        public static bool Launches(Group g) { return g <= Group.Tool; }

        /// <summary>A warning for programs that are easily mistaken for the real one. Empty if there is nothing to say.</summary>
        public static string Hint(string file)
        {
            string n = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (!Names.Same(Path.GetExtension(file), ".exe")) return "";
            if (n.StartsWith("unins") || n.StartsWith("uninst")) return "Careful: this looks like an uninstaller. Opening it can remove a program.";
            if (n.Contains("redist") || n.Contains("crash") || n.Contains("helper") || n.Contains("report")) return "This looks like a helper for another program, probably not what you want.";
            if (n.Contains("setup") || n.Contains("install")) return "This looks like an installer, not the program itself.";
            return "";
        }
    }

    public class Found { public string Name, Target; public Kind Kind; }

    /// <summary>Looks through the device for things that can be opened, on its own thread. The list only grows, so it can be read while it does.</summary>
    public class Finder
    {
        // Games and programs bring thousands of pictures and texts of their own. In these folders only what can be launched counts.
        static readonly string[] ProgramFolders = { "Program Files", "Program Files (x86)", "steamapps", "XboxGames", "Epic Games", "GOG Games" };
        const int Most = 150000; // files that don't launch anything

        readonly List<Found> list = new List<Found>();
        readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, bool> opens = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        readonly string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        readonly string skip;
        int others;
        volatile bool done, stop;
        public void Stop() { stop = true; }
        public bool Done { get { return done; } }
        public DateTime Finished;

        /// <summary>skip: a folder to leave out.</summary>
        public Finder(string skip) { this.skip = skip; }

        public void Start()
        {
            Thread t = new Thread(delegate()
            {
                try { foreach (InstalledApp a in Native.InstalledApps()) Add(a.Name, a.Target, Kind.App); } catch (Exception) { }
                foreach (string root in Roots()) Walk(root);
                Finish();
            });
            t.IsBackground = true;
            t.Priority = ThreadPriority.BelowNormal;
            t.SetApartmentState(ApartmentState.STA); // the list of apps comes from the shell
            t.Start();
        }
        public void Finish() { Finished = DateTime.UtcNow; done = true; }

        /// <summary>The user's own folders come first, then the rest of each drive.</summary>
        static List<string> Roots()
        {
            List<string> l = new List<string>();
            string user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            l.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            l.Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory));
            l.Add(Path.Combine(user, "Downloads"));
            l.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            l.Add(user);
            foreach (DriveInfo d in DriveInfo.GetDrives())
                try { if (d.IsReady && (d.DriveType == DriveType.Fixed || d.DriveType == DriveType.Removable)) l.Add(d.Name); }
                catch (Exception) { }
            return l;
        }

        /// <summary>Every file with this name, looking for a minute at most.</summary>
        public static List<string> Locate(string name, string skip)
        {
            Finder f = new Finder(skip);
            using (new Timer(delegate { f.Stop(); }, null, 60000, Timeout.Infinite))
                foreach (string root in Roots()) f.Walk(root);
            return f.list.FindAll(delegate(Found x) { return Names.Same(x.Name, name); }).ConvertAll<string>(delegate(Found x) { return x.Target; });
        }

        public void Walk(string root)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
            // Nearest folders first: what people look for is rarely deep down.
            Queue<KeyValuePair<DirectoryInfo, bool>> todo = new Queue<KeyValuePair<DirectoryInfo, bool>>();
            todo.Enqueue(new KeyValuePair<DirectoryInfo, bool>(new DirectoryInfo(root), false));
            while (todo.Count > 0 && !stop)
            {
                KeyValuePair<DirectoryInfo, bool> next = todo.Dequeue();
                DirectoryInfo dir = next.Key;
                if (!seen.Add(dir.FullName.TrimEnd('\\', '/'))) continue;
                bool program = next.Value || Array.Exists(ProgramFolders, delegate(string s) { return Names.Same(s, dir.Name); });
                try
                {
                    foreach (FileSystemInfo i in dir.EnumerateFileSystemInfos())
                    {
                        if ((i.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                        DirectoryInfo d = i as DirectoryInfo;
                        if (d == null) { AddFile(i, program); continue; }
                        if (Names.Same(d.FullName, windows) || Names.Same(d.FullName, skip) || d.Name[0] == '$' || d.Name == ".git" || d.Name == "node_modules") continue;
                        // Links to other folders could go round in circles. OneDrive marks its ordinary folders the same way.
                        if ((d.Attributes & FileAttributes.ReparsePoint) != 0 && d.FullName.IndexOf("OneDrive", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        todo.Enqueue(new KeyValuePair<DirectoryInfo, bool>(d, program));
                    }
                }
                catch (Exception) { } // not allowed in, or the card was taken out
            }
        }

        void AddFile(FileSystemInfo f, bool program)
        {
            string ext = f.Extension;
            Kind k = Kind.Known(ext);
            if (k == null || !Kind.Launches(k.Group))
            {
                if (program || others >= Most || ext.Length < 2) return;
                bool can;
                if (!opens.TryGetValue(ext, out can)) opens[ext] = can = k != null || Native.OpensWith(ext) != null;
                if (!can) return;
                others++;
            }
            Add(f.Name, f.FullName, k ?? Kind.Of(f.FullName));
        }

        void Add(string name, string target, Kind k)
        {
            Found f = new Found();
            f.Name = name; f.Target = target; f.Kind = k;
            lock (list) list.Add(f);
        }

        /// <summary>What was found from this position on.</summary>
        public List<Found> From(int index) { lock (list) return list.GetRange(index, list.Count - index); }

        /// <summary>Every word has to be in the name, the kind or the folder it is in. "ps1" and "script" work too.</summary>
        public static bool Matches(Found f, string[] words)
        {
            if (words.Length == 0) return true;
            string folder = f.Kind == Kind.App ? "" : Path.GetFileName(Path.GetDirectoryName(f.Target) ?? "");
            foreach (string w in words)
                if (f.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0 && f.Kind.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0
                    && folder.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        /// <summary>What there is to know about a file, folder, app or link, in plain words. path is where it really is.</summary>
        public static string Describe(string target, string path)
        {
            Kind k = Kind.Of(target);
            bool file = File.Exists(path);
            string ext = k == Kind.App || k == Kind.Link ? "" : Path.GetExtension(path);
            List<string> l = new List<string>();
            l.Add(k.Name + (file && ext != "" && k != Kind.App ? " (" + ext.ToLowerInvariant() + ")" : ""));
            l.Add(k.About);
            if (!Command.IsUri(path) && !file && !Directory.Exists(path)) { l.Add("It is no longer there."); return string.Join("\n", l.ToArray()); }
            if (!file) return string.Join("\n", l.ToArray());
            string hint = Kind.Hint(path);
            if (hint != "") l.Add(hint);
            if (k.NeedsProgram)
            {
                string with = Native.OpensWith(ext);
                l.Add(with == null ? "Nothing on this device opens this type yet." : "Opens with: " + with);
            }
            try
            {
                if (Names.Same(ext, ".exe"))
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                    string s = ((v.FileDescription ?? "").Trim() + "  \u00B7  " + (v.CompanyName ?? "").Trim()).Trim(' ', '\u00B7');
                    if (s != "") l.Add(s);
                }
                else if (Names.Same(ext, ".lnk"))
                {
                    string to = Native.ReadLink(path).Target;
                    if (to != "") l.Add("Points to: " + to);
                }
                else if (Names.Same(ext, ".url"))
                    foreach (string line in File.ReadAllLines(path))
                        if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) { l.Add("Points to: " + line.Substring(4)); break; }
                FileInfo f = new FileInfo(path);
                l.Add(Size(f.Length) + "  \u00B7  changed " + f.LastWriteTime.ToShortDateString());
            }
            catch (Exception) { } // nice to have
            return string.Join("\n", l.ToArray());
        }

        public static string Size(long bytes)
        {
            if (bytes < 1024) return bytes + " bytes";
            double n = bytes / 1024.0;
            string[] units = { "KB", "MB", "GB" };
            int u = 0;
            while (n >= 1000 && u < 2) { n /= 1024; u++; }
            return n.ToString(n < 10 ? "0.#" : "0") + " " + units[u];
        }
    }
}
