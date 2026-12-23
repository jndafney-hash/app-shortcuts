using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace AppShortcuts
{
    /// <summary>How the last run of a script went. Its launcher writes this down; for "no prompt" ones Task Scheduler knows.</summary>
    public class Run
    {
        public DateTime Start;
        public bool Running, Stopped;   // Stopped: it was ended before it could finish
        public int Code, Process;               // Process: the launcher
        public string Output;                   // null if it is not known

        public bool Failed { get { return !Running && (Stopped || Code != 0); } }

        /// <summary>Null if it has not run yet, or isn't a script.</summary>
        public static Run Of(Library lib, Entry e, Dictionary<string, Run> tasks)
        {
            if (!Command.IsScript(e.Target)) return null;
            Run r;
            if (e.Mode == RunMode.AdminSilent) return tasks != null && tasks.TryGetValue(e.FileName, out r) ? r : null;
            try { return Read(lib.LogOf(e), e.FileName); } catch (Exception) { return null; }
        }

        /// <summary>last.txt: when it started, the launcher's process, the output file, and once it is over also the exit code.</summary>
        public static Run Read(string dir, string process)
        {
            string file = Path.Combine(dir, "last.txt");
            if (!File.Exists(file)) return null;
            string[] l = File.ReadAllLines(file);
            Run r = new Run();
            r.Start = DateTime.Parse(l[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            if (l.Length > 3) r.Code = int.Parse(l[3], CultureInfo.InvariantCulture);
            else
            {
                r.Process = int.Parse(l[1]);
                try { using (Process p = System.Diagnostics.Process.GetProcessById(r.Process)) r.Running = Names.Same(p.ProcessName, process); } catch (Exception) { }
                r.Stopped = !r.Running;
            }
            if (l[2] != "") r.Output = Tail(Path.Combine(dir, Path.GetFileName(l[2])));
            return r;
        }

        /// <summary>Ends a script that is stuck, with everything it started.</summary>
        public void End()
        {
            if (!Running || Process == 0) return;
            ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), "/f /t /pid " + Process);
            p.UseShellExecute = false;
            p.CreateNoWindow = true;
            using (Process k = System.Diagnostics.Process.Start(p)) k.WaitForExit(10000);
        }

        static string Tail(string file)
        {
            const int most = 20000;
            if (!File.Exists(file)) return "";
            using (FileStream f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                bool cut = f.Length > most;
                if (cut) f.Seek(-most, SeekOrigin.End);
                Encoding e = Encoding.Default;
                try { e = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage); } catch (Exception) { } // what consoles write
                using (StreamReader s = new StreamReader(f, e)) return (cut ? "\u2026" : "") + s.ReadToEnd().Replace("\r\n", "\n").Trim();
            }
        }

        public string Summary
        {
            get
            {
                string when = (Start.Date == DateTime.Today ? "Today" : Start.ToShortDateString()) + " " + Start.ToShortTimeString() + "  \u00B7  ";
                if (Running) return when + "Still running";
                if (Stopped) return when + "Stopped before it was done";
                return when + (Code == 0 ? "Finished, no error reported" : "Ended with error " + Code);
            }
        }
    }
}
