using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace AppShortcuts
{
    /// <summary>Something that can stop a shortcut from working. Fix changes a copy of the entry, which is then saved again.</summary>
    public class Problem
    {
        public string Title, About;
        public Action<Entry> Fix;       // null if only the user can fix it
        public List<string> Choices;    // for something that moved: where it may be now. Fix is made by the choice
        public Problem(string title, string about, Action<Entry> fix) { Title = title; About = about; Fix = fix; }
    }

    /// <summary>Finds out why a shortcut doesn't work.</summary>
    public static class Doctor
    {
        // What makes a script stop and wait for someone, which nobody can answer in a hidden window.
        static readonly Regex Asks = new Regex(@"^\s*@?\s*(pause|choice)\b|\bset\s+/p\b|\bRead-Host\b|\bGet-Credential\b|\bOut-GridView\b|RawUI\.ReadKey|&\s*pause\b", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        // What Windows only lets administrators do.
        static readonly Regex Admin = new Regex(@"#Requires\s+-RunAsAdministrator|\bryzenadj\b|\b(bcdedit|pnputil|dism)\b|\bnet(\.exe)?\s+(stop|start)\s|\bsc(\.exe)?\s+(stop|start|config|create|delete)\b"
            + @"|\breg(\.exe)?\s+(add|delete|import)\s+""?(HKLM|HKEY_LOCAL_MACHINE)|\bnetsh\s+(interface|advfirewall|int)\b|\b(Set|New|Remove)-Item(Property)?\b[^\r\n]*\bHKLM:"
            + @"|\b(Start|Stop|Restart|Set|New)-Service\b|\b(Enable|Disable|Restart)-(NetAdapter|PnpDevice)\b|\b(New|Set|Remove)-NetFirewallRule\b", RegexOptions.IgnoreCase);
        static readonly Regex Denied = new Regex(@"access (to .* )?is denied|requires elevation|run as administrator|administrat\w+ (rights|privileges)|PermissionDenied|0x80070005|System error 5\b", RegexOptions.IgnoreCase);

        /// <summary>search finds files with a name anywhere on the device. It may take a while, or be null to skip that.</summary>
        public static List<Problem> Check(Library lib, Entry e, Func<string, List<string>> search)
        {
            List<Problem> l = new List<Problem>();
            string t = Environment.ExpandEnvironmentVariables(e.Target.Trim().Trim('"'));
            string work = Environment.ExpandEnvironmentVariables(e.WorkDir.Trim().Trim('"'));
            if (work != "" && !Directory.Exists(work))
                l.Add(new Problem("Its \"Start in\" folder is gone", work + "\nIt will start in its own folder instead.", delegate(Entry x) { x.WorkDir = ""; }));

            if (Command.IsUri(t)) CheckApp(l, e, t, search != null);
            else
            {
                Entry plain = e.Copy();
                plain.WorkDir = "";
                string error = null;
                try { Command.Resolve(plain); } catch (UserError x) { error = x.Message; }
                bool rooted = Path.IsPathRooted(t);
                if (rooted && !File.Exists(t) && !Directory.Exists(t)) l.Add(Missing(lib, t, "What it opens is gone", search, delegate(Entry x, string found) { x.Target = found; }));
                else if (error != null) l.Add(new Problem("It can't open this way", error, e.Mode != RunMode.Normal && Works(plain) ? delegate(Entry x) { x.Mode = RunMode.Normal; } : (Action<Entry>)null));
                else if (File.Exists(t)) CheckFile(l, lib, e, t, search);
            }

            if (!File.Exists(lib.ExeOf(e)))
                l.Add(new Problem("The shortcut's own file is gone", "An antivirus may have removed it. It will be made again. If this keeps happening, allow this folder in your antivirus:\n" + lib.AppsDir, delegate { }));
            else if (!File.Exists(lib.LinkOf(e)))
                l.Add(new Problem("It is missing from the Start menu", "Winhanced finds it there. It will be put back.", delegate { }));
            if (e.Mode == RunMode.AdminSilent && !Tasks.Exists(e.FileName))
                l.Add(new Problem("Its administrator permission is gone", "Windows will ask you once to give it back. Choose Yes.", delegate { }));
            if (SmartAppControl())
                l.Add(new Problem("Smart App Control is on", "This part of Windows blocks programs made on your own device, shortcuts included. You can see it in Windows Security > App & browser control. Turning it off can't always be undone, so that is your choice.", null));
            return l;
        }

        static bool Works(Entry e)
        {
            Entry n = e.Copy();
            n.Mode = RunMode.Normal;
            try { Command.Resolve(n); return true; } catch (UserError) { return false; }
        }

        static void CheckApp(List<Problem> l, Entry e, string t, bool thorough)
        {
            if (e.Mode != RunMode.Normal)
            {
                // Only a normal program can get administrator rights, and most apps are one underneath.
                string exe = Native.AppPath(t);
                bool can = exe != null && File.Exists(exe) && Names.Same(Path.GetExtension(exe), ".exe");
                l.Add(new Problem("Apps like this can't run as administrator", can ? "It will open the app's program file directly instead:\n" + exe : "It will run normally instead.",
                    delegate(Entry x) { if (can) x.Target = exe; else x.Mode = RunMode.Normal; }));
            }
            if (!thorough || !t.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase)) return;
            List<InstalledApp> apps = Native.InstalledApps();
            if (apps.Count == 0 || apps.Exists(delegate(InstalledApp a) { return Names.Same(a.Target, t); })) return;
            InstalledApp now = apps.Find(delegate(InstalledApp a) { return Names.Same(a.Name, e.Name) || Names.Same(a.Target.Split('!')[0], t.Split('!')[0]); });
            if (now != null) l.Add(new Problem("The app has moved", "It will open \"" + now.Name + "\" where it is now.", delegate(Entry x) { x.Target = now.Target; }));
            else l.Add(new Problem("The app is no longer installed", "Install it again, or choose something else to open.", null));
        }

        static void CheckFile(List<Problem> l, Library lib, Entry e, string t, Func<string, List<string>> search)
        {
            string ext = Path.GetExtension(t);
            Kind k = Kind.Of(t);
            if (k.NeedsProgram && Native.OpensWith(ext) == null)
                l.Add(new Problem("Nothing on this device opens " + ext.ToLowerInvariant() + " files", k.About + " Install it first, then try again.", null));
            if (Names.Same(ext, ".lnk"))
                try
                {
                    string to = Native.ReadLink(t).Target;
                    if (to != "" && !File.Exists(to) && !Directory.Exists(to)) l.Add(Missing(lib, to, "The shortcut it opens points to something that is gone", search, delegate(Entry x, string found) { x.Target = found; }));
                }
                catch (Exception) { }
            if (Native.IsBlocked(t))
                l.Add(new Problem("Windows holds it back because it came from the internet", "Windows may show a warning instead of opening it. The fix marks it as safe, so only do this if you trust where it came from.", delegate { Native.Unblock(t); }));
            if (!Command.IsScript(t)) return;

            string text = "";
            try { using (StreamReader r = new StreamReader(t)) { char[] b = new char[300000]; text = new string(b, 0, r.ReadBlock(b, 0, b.Length)); } } catch (Exception) { }
            Run run = Run.Of(lib, e, Tasks.Results());
            bool stuck = run != null && run.Running && run.Process != 0;
            string said = run == null ? "" : run.Output ?? "";
            if (e.Window == ScriptWindow.Hide && Asks.IsMatch(text))
                l.Add(new Problem("The script waits for an answer that you can't see", "It asks something or waits for a key, but its window is hidden. The window will be shown." + (stuck ? " The one that is waiting now will be closed." : ""),
                    delegate(Entry x) { if (stuck) run.End(); x.Window = ScriptWindow.Show; }));
            // A script that asks for administrator itself is fine as it is.
            bool asksItself = Regex.IsMatch(text, @"-Verb\s+['""]?runas|""runas""", RegexOptions.IgnoreCase);
            if (e.Mode == RunMode.Normal && (Denied.IsMatch(said) || (Admin.IsMatch(text) && !asksItself)))
                l.Add(new Problem("The script probably needs administrator", (Denied.IsMatch(said) ? "Windows refused something it tried last time." : "It does things that only administrators may do.")
                    + " It will run as administrator, and Windows asks you once. Only do this if you trust the script.", delegate(Entry x) { x.Mode = RunMode.AdminSilent; }));
            else if (run != null && run.Failed)
                l.Add(new Problem("The script stopped with an error last time", run.Summary + (said == "" ? "" : "\n" + (said.Length > 600 ? "\u2026" + said.Substring(said.Length - 600) : said))
                    + "\nThis is something inside the script itself.", null));
        }

        static Problem Missing(Library lib, string t, string title, Func<string, List<string>> search, Action<Entry, string> use)
        {
            if (t.StartsWith(new GitHub(lib.Root).Root, StringComparison.OrdinalIgnoreCase)) return new Problem(title, t + "\nDownload it again with From GitHub.", null);
            List<string> found = search == null ? new List<string>() : search(Path.GetFileName(t));
            if (found.Count == 0) return new Problem(title, t + (search == null ? "" : "\nNothing with that name was found. Choose what it should open."), null);
            Problem p = new Problem(title, t + "\n" + (found.Count == 1 ? "It is now here, and the shortcut will use that:\n" + found[0] : found.Count + " files with that name were found. Choose the right one."), null);
            if (found.Count == 1) p.Fix = delegate(Entry x) { use(x, found[0]); };
            else p.Choices = found;
            return p;
        }

        static bool SmartAppControl()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey("SYSTEM\\CurrentControlSet\\Control\\CI\\Policy"))
                    return k != null && Convert.ToInt32(k.GetValue("VerifiedAndReputablePolicyState", 0)) == 1;
            }
            catch (Exception) { return false; }
        }

        /// <summary>For asking someone for help. Has the paths, since those are often what is wrong.</summary>
        public static string Details(Library lib, Entry e, List<Problem> problems)
        {
            StringBuilder b = new StringBuilder("App Shortcuts " + Updater.Installed + ", " + Environment.OSVersion.VersionString + "\n");
            b.Append("Name: " + e.Name + "\nOpens: " + e.Target + "\nArguments: " + e.Args + "\nStart in: " + e.WorkDir + "\nRun as: " + e.Mode + "\nWindow: " + e.Window + "\n");
            Run r = Run.Of(lib, e, Tasks.Results());
            b.Append("Last run: " + (r == null ? "not known" : r.Summary) + "\n");
            foreach (Problem p in problems) b.Append("Found: " + p.Title + ". " + p.About + "\n");
            if (r != null && !string.IsNullOrEmpty(r.Output)) b.Append("It said:\n" + r.Output + "\n");
            return b.ToString();
        }
    }
}
