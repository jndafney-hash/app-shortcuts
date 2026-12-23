// Template for the small .exe made for each shortcut. Core.cs fills in the @@...@@ values.
using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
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
    const bool Hidden = @@HIDDEN@@;
    const bool Elevate = @@ELEVATE@@;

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
        using (Process.Start(p)) { }
        return 0;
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
