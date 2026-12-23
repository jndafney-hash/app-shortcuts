using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AppShortcuts
{
    /// <summary>
    /// Describes how Winhanced keeps its list of apps, so that this app can learn to add to it. Winhanced also keeps
    /// store sign-ins there, so this only has names of files and fields, never what is in them. Changes nothing.
    /// </summary>
    public static class Report
    {
        const int MostText = 40000;

        public static string Make()
        {
            List<string> dirs = new List<string>();
            foreach (Environment.SpecialFolder f in new[] { Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
                Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
                AddFrom(dirs, Environment.GetFolderPath(f));
            AddFrom(dirs, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages"));
            StringBuilder b = new StringBuilder("App Shortcuts " + Updater.Installed + ": how Winhanced stores its apps\n");
            try
            {
                foreach (string name in Registry.ClassesRoot.GetSubKeyNames())
                    if (name.IndexOf("winhanced", StringComparison.OrdinalIgnoreCase) >= 0) b.Append("link type: " + name + "\n");
            }
            catch (Exception) { }
            if (dirs.Count == 0) b.Append("No Winhanced folder found.\n");
            foreach (string d in dirs) Folder(b, d);
            return b.Length > MostText ? b.ToString(0, MostText) + "\n(cut short)" : b.ToString();
        }

        static void AddFrom(List<string> dirs, string parent)
        {
            try { if (parent != "") dirs.AddRange(Directory.GetDirectories(parent, "*winhanced*")); } catch (Exception) { }
        }

        public static void Folder(StringBuilder b, string root)
        {
            b.Append("\n== " + Safe(Path.GetFileName(root)) + "\n");
            Queue<string> todo = new Queue<string>();
            todo.Enqueue(root);
            for (int n = 0; todo.Count > 0 && n < 300; n++)
            {
                string dir = todo.Dequeue();
                try
                {
                    int shown = 0;
                    foreach (string f in Directory.GetFiles(dir))
                    {
                        if (++shown > 25) { b.Append("  (more files)\n"); break; }
                        FileInfo i = new FileInfo(f);
                        b.Append(Relative(root, f) + "  " + Finder.Size(i.Length));
                        string ext = i.Extension.ToLowerInvariant();
                        if (i.Length < 20000000 && Array.IndexOf(new[] { ".json", ".db", ".sqlite", ".sqlite3", ".xml", ".ini", ".config", ".dat", ".litedb" }, ext) >= 0) Inside(b, f, ext);
                        b.Append("\n");
                    }
                    if (dir.Substring(root.Length).Split(Path.DirectorySeparatorChar).Length <= 5)
                        foreach (string d in Directory.GetDirectories(dir)) todo.Enqueue(d);
                }
                catch (Exception e) { b.Append(Relative(root, dir) + "  " + e.GetType().Name + "\n"); }
            }
        }

        static void Inside(StringBuilder b, string file, string ext)
        {
            string s;
            try
            {
                // Winhanced may be running and have it open.
                using (StreamReader r = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8))
                    s = r.ReadToEnd();
            }
            catch (Exception) { b.Append("  (can't be read)"); return; }
            if (s.IndexOf("AppShortcuts", StringComparison.OrdinalIgnoreCase) >= 0 || s.IndexOf("App Shortcuts", StringComparison.OrdinalIgnoreCase) >= 0) b.Append("  <-- App Shortcuts is in here");
            if (ext == ".json")
                try { b.Append("\n    " + Shape(GitHub.Json(s), 0)); } catch (Exception) { b.Append("  (not plain JSON)"); }
            else
                foreach (Match m in Regex.Matches(s, @"CREATE TABLE\s+[""'\[`]?(\w+)[""'\]`]?\s*\(([^\0]{1,3000}?)\)(?=[\0-\x1f\x80-\uffff]|$|CREATE)"))
                    b.Append("\n    table " + Safe(m.Groups[1].Value) + ": " + Columns(m.Groups[2].Value));
        }

        /// <summary>Column names and types, without default values.</summary>
        static string Columns(string s)
        {
            List<string> l = new List<string>();
            foreach (string part in s.Split(','))
            {
                Match m = Regex.Match(part, @"^\s*[""'\[`]?(\w+)[""'\]`]?\s*(\w*)");
                if (m.Success) l.Add((Safe(m.Groups[1].Value) + " " + Safe(m.Groups[2].Value)).Trim());
            }
            return string.Join(", ", l.ToArray());
        }

        /// <summary>The fields of some JSON and the types of their values, never the values.</summary>
        public static string Shape(object o, int depth)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d != null)
            {
                if (depth > 5) return "{...}";
                List<string> l = new List<string>();
                foreach (KeyValuePair<string, object> p in d)
                {
                    if (l.Count == 40) { l.Add("..."); break; }
                    string s = Safe(p.Key) + ": " + Shape(p.Value, depth + 1);
                    if (!l.Contains(s)) l.Add(s);
                }
                return "{ " + string.Join(", ", l.ToArray()) + " }";
            }
            object[] a = o as object[];
            if (a != null) return "[" + a.Length + (a.Length > 0 ? " x " + Shape(a[0], depth + 1) : "") + "]";
            return o == null ? "null" : o is string ? "text" : o is bool ? "yes/no" : "number";
        }

        static string Relative(string root, string path)
        {
            string s = path.Substring(root.Length).TrimStart('\\', '/');
            string[] parts = s.Split('\\', '/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Safe(parts[i]);
            return string.Join("\\", parts);
        }

        /// <summary>A name that is plainly a name. Anything that could be an account, an address or a key is left out.</summary>
        public static string Safe(string name)
        {
            string user = Environment.UserName;
            if (user.Length > 2) name = Regex.Replace(name, Regex.Escape(user), "(user)", RegexOptions.IgnoreCase);
            return name.Length > 48 || !Regex.IsMatch(name, @"^[\w .()\[\]$+-]*$") || Regex.IsMatch(name, @"\d{5,}|[0-9a-fA-F-]{16,}") ? "(id)" : name;
        }
    }
}
