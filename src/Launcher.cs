// Template for the small .exe made for each shortcut. Core.cs fills in the @@...@@ values.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle(@@NAME@@)]
[assembly: AssemblyProduct(@@NAME@@)]
[assembly: AssemblyDescription(@@NAME@@)]
[assembly: AssemblyCompany("App Shortcuts")]
[assembly: AssemblyVersion("1.0.0.0")]

static class Launcher
{
    const string Name = @@NAME@@;
    const string File = @@FILE@@;
    const string Args = @@ARGS@@;
    const string WorkDir = @@WORKDIR@@;
    const string TaskPath = @@TASK@@;
    const string Log = @@LOG@@;         // folder for how it went, or empty
    const string Capture = @@CAPTURE@@; // cmd.exe arguments that can take "> file"
    const bool Hidden = @@HIDDEN@@;
    const bool Elevate = @@ELEVATE@@;
    const bool Site = @@SITE@@;         // a website in a browser window of its own

    [DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);

    [STAThread]
    static int Main()
    {
        try
        {
            // Let the program we start come to the front, over the full-screen launcher.
            try { AllowSetForegroundWindow(-1); } catch (Exception) { }
            return TaskPath.Length > 0 ? RunTask() : RunDirect();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            if (e.NativeErrorCode == 1223) return 1223; // "No" at the admin prompt
            return Fail(e.Message);
        }
        catch (Exception e) { return Fail(e.Message); }
    }

    static int RunDirect()
    {
        ProcessStartInfo p = new ProcessStartInfo(File, Args);
        p.UseShellExecute = true;
        p.WorkingDirectory = WorkDir;
        if (Hidden) p.WindowStyle = ProcessWindowStyle.Hidden;
        if (Elevate) p.Verb = "runas";
        string output = "";
        if (Site)
        {
            List<IntPtr> before = Windows();
            using (Process.Start(p)) { }
            try { FillScreen(before); } catch (Exception) { } // the site is open, just in a normal window
            return 0;
        }
        if (Log.Length > 0)
            try
            {
                System.IO.Directory.CreateDirectory(Log);
                foreach (string f in System.IO.Directory.GetFiles(Log, "output-*.txt"))
                    try { System.IO.File.Delete(f); } catch (Exception) { } // something it started still has it open
                if (Capture.Length > 0)
                {
                    output = "output-" + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".txt";
                    p.FileName = System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe");
                    p.Arguments = Capture + " > \"" + System.IO.Path.Combine(Log, output) + "\" 2>&1\"";
                }
            }
            catch (Exception) { output = ""; p.FileName = File; p.Arguments = Args; }
        using (Process s = Process.Start(p))
        {
            if (Log.Length == 0 || s == null) return 0;
            string started = DateTime.Now.ToString("o") + "\r\n" + Process.GetCurrentProcess().Id + "\r\n" + output + "\r\n";
            Note(started);
            try { s.WaitForExit(); Note(started + s.ExitCode + "\r\n"); } catch (Exception) { }
        }
        return 0;
    }

    // A browser that is open already ignores --start-fullscreen, so wait for the new window and press F11 in it.
    static void FillScreen(List<IntPtr> before)
    {
        Stopwatch clock = Stopwatch.StartNew(), since = null;
        IntPtr last = IntPtr.Zero;
        int presses = 0;
        while (clock.ElapsedMilliseconds < 15000 && presses < 3)
        {
            Thread.Sleep(100);
            IntPtr window = IntPtr.Zero;
            foreach (IntPtr h in Windows())
            {
                if (before.Contains(h)) continue;
                if (IsFull(h)) return;
                if ((GetWindowLong(h, -16) & 0xC00000) == 0xC00000) window = h; // has a title bar, so it is not a hint or a menu
            }
            if (window == IntPtr.Zero) continue;
            if (window != last) { last = window; since = Stopwatch.StartNew(); }
            // Time for a browser that just started to do it by itself, and for the last press to work
            if (since.ElapsedMilliseconds < (before.Count > 0 && presses == 0 ? 500 : 2000)) continue;
            PostMessage(window, 0x100, (IntPtr)0x7A, (IntPtr)0x570001);
            PostMessage(window, 0x101, (IntPtr)0x7A, (IntPtr)unchecked((int)0xC0570001));
            presses++;
            since = Stopwatch.StartNew();
        }
    }

    static bool IsFull(IntPtr h)
    {
        Rect w;
        MonitorInfo m = new MonitorInfo();
        m.Size = Marshal.SizeOf(m);
        return GetWindowRect(h, out w) && GetMonitorInfo(MonitorFromWindow(h, 2), ref m) && (GetWindowLong(h, -16) & 0xC00000) != 0xC00000
            && w.L <= m.All.L + 2 && w.T <= m.All.T + 2 && w.R >= m.All.R - 2 && w.B >= m.All.B - 2;
    }

    /// <summary>The browser's windows, without those that belong to another window.</summary>
    static List<IntPtr> Windows()
    {
        List<int> ids = new List<int>();
        foreach (Process p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(File))) { ids.Add(p.Id); p.Dispose(); }
        List<IntPtr> found = new List<IntPtr>();
        EnumWindows(delegate(IntPtr h, IntPtr x)
        {
            int id;
            GetWindowThreadProcessId(h, out id);
            if (ids.Contains(id) && IsWindowVisible(h) && GetWindow(h, 4) == IntPtr.Zero) found.Add(h);
            return true;
        }, IntPtr.Zero);
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Rect All, Work; public int Flags; }
    delegate bool EachWindow(IntPtr h, IntPtr x);
    [DllImport("user32.dll")]
    static extern bool EnumWindows(EachWindow f, IntPtr x);
    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr h, int what);
    [DllImport("user32.dll")]
    static extern int GetWindowThreadProcessId(IntPtr h, out int process);
    [DllImport("user32.dll")]
    static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr h, int what);
    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("user32.dll")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo m);
    [DllImport("user32.dll")]
    static extern bool PostMessage(IntPtr h, int message, IntPtr w, IntPtr l);

    static void Note(string text)
    {
        try { System.IO.File.WriteAllText(System.IO.Path.Combine(Log, "last.txt"), text); } catch (Exception) { }
    }

    static int RunTask()
    {
        ProcessStartInfo p = new ProcessStartInfo(
            System.IO.Path.Combine(Environment.SystemDirectory, "schtasks.exe"),
            "/run /tn \"" + TaskPath + "\"");
        p.UseShellExecute = false;
        p.CreateNoWindow = true;
        using (Process s = Process.Start(p))
        {
            s.WaitForExit();
            if (s.ExitCode == 0) return 0;
        }
        return Fail("The admin task for this shortcut is missing or was refused. Open App Shortcuts Editor, edit this shortcut and save it again.");
    }

    static int Fail(string message)
    {
        MessageBox.Show("Could not start " + Name + ".\n\n" + message, Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        return 1;
    }
}
