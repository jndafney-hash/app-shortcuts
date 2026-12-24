using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Xml.Serialization;

namespace AppShortcuts
{
    /// <summary>All shortcuts, their icons and the scripts they run, in one zip file.</summary>
    public static class Backup
    {
        public static void Save(Library lib, string file)
        {
            string tmp = file + ".new";
            File.Delete(tmp);
            using (ZipArchive z = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                using (Stream s = z.CreateEntry("shortcuts.xml").Open()) new XmlSerializer(typeof(List<Entry>)).Serialize(s, lib.Entries);
                Write(z, "profile.txt", Profile);
                Write(z, "account.txt", new GitHub(lib.Root).Account);
                Write(z, "theme.txt", Look.Theme.Name);
                for (int i = 0; i < lib.Entries.Count; i++)
                {
                    Entry e = lib.Entries[i];
                    if (File.Exists(lib.IconOf(e))) z.CreateEntryFromFile(lib.IconOf(e), "icons/" + i + ".ico");
                    string t = Expand(e.Target);
                    Kind k = Kind.Of(t);
                    if (k.Group == Group.Script && File.Exists(t) && new FileInfo(t).Length < 5000000) z.CreateEntryFromFile(t, "scripts/" + i + "/" + Path.GetFileName(t));
                }
            }
            File.Delete(file);
            File.Move(tmp, file);
        }

        static string Profile { get { return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile); } }
        static string Expand(string s) { return Environment.ExpandEnvironmentVariables(s.Trim().Trim('"')); }
        static void Write(ZipArchive z, string name, string text) { using (StreamWriter w = new StreamWriter(z.CreateEntry(name).Open())) w.Write(text); }
        static string Read(ZipArchive z, string name)
        {
            ZipArchiveEntry e = z.GetEntry(name);
            if (e == null) return "";
            using (StreamReader r = new StreamReader(e.Open())) return r.ReadToEnd();
        }

        /// <summary>Adds what isn't there yet. problems gets a line for each one that could not be added.</summary>
        public static int Restore(Library lib, string file, List<string> problems)
        {
            int done = 0;
            using (ZipArchive z = ZipFile.OpenRead(file))
            {
                ZipArchiveEntry x = z.GetEntry("shortcuts.xml");
                if (x == null) throw new UserError("This is not a backup made by App Shortcuts.");
                List<Entry> entries;
                using (Stream s = x.Open()) entries = (List<Entry>)new XmlSerializer(typeof(List<Entry>)).Deserialize(s);
                string profile = Read(z, "profile.txt"), account = GitHub.CleanAccount(Read(z, "account.txt"));
                GitHub hub = new GitHub(lib.Root);
                if (account != null && account != hub.Account) hub.Account = account;
                string theme = Path.Combine(lib.Root, "theme.txt");
                if (!File.Exists(theme)) { File.WriteAllText(theme, Read(z, "theme.txt")); Look.Use(Theme.Find(File.ReadAllText(theme))); }
                for (int i = 0; i < entries.Count; i++)
                {
                    Entry e = entries[i];
                    if (lib.Entries.Exists(delegate(Entry o) { return Names.Same(o.FileName, e.FileName); })) { problems.Add(e.Name + ": you already have one with this name."); continue; }
                    try
                    {
                        // The user folder may have another name on this device.
                        e.Target = Moved(e.Target, profile);
                        e.WorkDir = Moved(e.WorkDir, profile);
                        if (Web.AddressOf(e) != null) e.Target = Web.Browser(lib) ?? e.Target;
                        string t = Expand(e.Target);
                        if (!Command.IsUri(t) && Path.IsPathRooted(t) && !File.Exists(t))
                            foreach (ZipArchiveEntry s in z.Entries)
                                if (s.FullName.StartsWith("scripts/" + i + "/"))
                                {
                                    string dir = Path.Combine(Path.Combine(lib.Root, "Scripts"), e.FileName);
                                    Directory.CreateDirectory(dir);
                                    e.Target = Path.Combine(dir, Path.GetFileName(s.Name));
                                    if (!File.Exists(e.Target)) s.ExtractToFile(e.Target);
                                }
                        if (e.WorkDir != "" && !Directory.Exists(Expand(e.WorkDir))) e.WorkDir = "";
                        if (e.Target.StartsWith(hub.Root, StringComparison.OrdinalIgnoreCase) && !File.Exists(e.Target)) throw new UserError("download it again with From GitHub.");
                        using (Bitmap icon = IconFrom(z.GetEntry("icons/" + i + ".ico"), e.Name)) lib.Save(e, null, icon);
                        done++;
                    }
                    catch (Exception p) { problems.Add(e.Name + ": " + p.Message.Replace("\n", " ")); }
                }
            }
            return done;
        }

        static string Moved(string s, string profile)
        {
            return profile != "" && s.StartsWith(profile + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? Profile + s.Substring(profile.Length) : s;
        }

        static Bitmap IconFrom(ZipArchiveEntry e, string name)
        {
            if (e == null) return Web.Letter(name);
            string tmp = Path.GetTempFileName();
            try { e.ExtractToFile(tmp, true); return Icons.ReadSaved(tmp); }
            finally { File.Delete(tmp); }
        }
    }
}
