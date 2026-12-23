using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;

namespace AppShortcuts
{
    /// <summary>
    /// Updates the editor from GitHub. The VERSION file on the main branch is the switch:
    /// raising it there offers the update to every installed copy.
    /// </summary>
    public static class Updater
    {
        public const string Repo = "jndafney-hash/app-shortcuts";
        public const string Branch = "main";

        public static Version Installed
        {
            get
            {
                using (StreamReader r = new StreamReader(typeof(Updater).Assembly.GetManifestResourceStream("VERSION")))
                    return new Version(r.ReadToEnd().Trim());
            }
        }

        public static WebClient Client()
        {
            // Programs built by the in-box compiler may default to TLS versions that GitHub refuses.
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; // TLS 1.2
            WebClient w = new WebClient();
            w.Headers.Add("User-Agent", "AppShortcutsEditor");
            return w;
        }

        public static Version Latest(string branch)
        {
            using (WebClient w = Client())
                return new Version(w.DownloadString("https://raw.githubusercontent.com/" + Repo + "/" + branch + "/VERSION").Trim());
        }

        /// <summary>What changed since the given version, from CHANGES.txt on the branch.</summary>
        public static string Notes(string branch, Version since)
        {
            using (WebClient w = Client())
            {
                w.Encoding = System.Text.Encoding.UTF8;
                return NotesSince(w.DownloadString("https://raw.githubusercontent.com/" + Repo + "/" + branch + "/CHANGES.txt"), since);
            }
        }

        /// <summary>The "- " lines under every version heading newer than since.</summary>
        public static string NotesSince(string changes, Version since)
        {
            string notes = "";
            bool newer = false;
            foreach (string raw in changes.Split('\n'))
            {
                string line = raw.Trim();
                Version v;
                if (Version.TryParse(line, out v)) newer = v > since;
                else if (newer && line.StartsWith("- ")) notes += (notes == "" ? "" : "\n") + "\u2022 " + line.Substring(2);
            }
            return notes;
        }

        /// <summary>
        /// Downloads, builds and installs the branch over exe, which may be running. On failure the old exe stays.
        /// step is told what is happening, on the calling thread.
        /// </summary>
        public static void Install(string branch, string exe, Action<string> step)
        {
            step("Downloading\u2026");
            string dir = Path.Combine(Path.GetTempPath(), "AppShortcutsUpdate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string zip = Path.Combine(dir, "update.zip"), src = Path.Combine(dir, "src");
                using (WebClient w = Client())
                    w.DownloadFile("https://codeload.github.com/" + Repo + "/zip/refs/heads/" + branch, zip);
                ZipFile.ExtractToDirectory(zip, src);
                string[] top = Directory.GetDirectories(src);
                string install = top.Length == 1 ? Path.Combine(top[0], "Install.cmd") : "";
                if (!File.Exists(install)) throw new UserError("The downloaded update is not complete. Try again later.");

                step("Installing\u2026");
                // Windows won't overwrite a running program but does let it be renamed.
                CleanUp(exe);
                string old = OldName(exe);
                bool had = File.Exists(exe);
                if (had) File.Move(exe, old);
                try
                {
                    ProcessStartInfo p = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/s /c \"\"" + install + "\" /quiet\"");
                    p.UseShellExecute = false;
                    p.CreateNoWindow = true;
                    p.RedirectStandardOutput = true;
                    using (Process r = Process.Start(p))
                    {
                        string output = r.StandardOutput.ReadToEnd();
                        r.WaitForExit();
                        if (r.ExitCode != 0 || !File.Exists(exe)) throw new Exception("The update could not be built, so the old version was kept.\n\n" + output);
                    }
                }
                catch (Exception)
                {
                    if (had) { File.Delete(exe); File.Move(old, exe); }
                    throw;
                }
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        static string OldName(string exe) { return exe + ".old"; }

        /// <summary>Removes what the last update replaced. It is locked until that copy has closed.</summary>
        public static void CleanUp(string exe)
        {
            string old = OldName(exe);
            for (int i = 0; File.Exists(old); i++)
                try { File.Delete(old); }
                catch (Exception) { if (i == 10) throw; System.Threading.Thread.Sleep(200); }
        }
    }
}
