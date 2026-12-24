using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AppShortcuts
{
    /// <summary>A repository with a Windows download.</summary>
    public class GitHubApp
    {
        public string Repo = "", FullName = "", Name = "", About = "", File = "", Url = "", Sha256 = "";
        public long Size;
        public DateTime Date;   // of the download, UTC
    }

    class NotFound : UserError { public NotFound(string s) : base(s) { } }

    /// <summary>Lists and downloads the Windows apps in someone's public GitHub repositories. Needs no sign-in.</summary>
    public class GitHub
    {
        const int MostRepos = 40; // GitHub allows 60 questions an hour without signing in, one per repository
        public readonly string Root;
        public GitHub(string libraryRoot) { Root = Path.Combine(libraryRoot, "GitHub"); }

        string AccountFile { get { return Path.Combine(Root, "account.txt"); } }
        public string Account
        {
            get { return File.Exists(AccountFile) ? File.ReadAllText(AccountFile).Trim() : Updater.Repo.Split('/')[0]; }
            set { Directory.CreateDirectory(Root); File.WriteAllText(AccountFile, value); }
        }

        /// <summary>The account name from a name, an @name or a link to a profile. Null if it can't be one.</summary>
        public static string CleanAccount(string s)
        {
            Match m = Regex.Match((s ?? "").Trim(), @"^(?:(?:https?://)?(?:www\.)?github\.com/|@)?([A-Za-z0-9](?:[A-Za-z0-9-]{0,38}))(?:/.*)?$", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value : null;
        }

        static object Get(string path)
        {
            try
            {
                using (WebClient w = Updater.Client())
                {
                    w.Encoding = System.Text.Encoding.UTF8;
                    w.Headers.Add("Accept", "application/vnd.github+json");
                    return Json(w.DownloadString("https://api.github.com/" + path));
                }
            }
            catch (WebException e)
            {
                HttpWebResponse r = e.Response as HttpWebResponse;
                if (r != null && r.StatusCode == HttpStatusCode.NotFound) throw new NotFound("GitHub has no account with that name.");
                if (r != null && ((int)r.StatusCode == 403 || (int)r.StatusCode == 429)) throw new UserError("GitHub only answers so many questions an hour. Try again later.");
                throw;
            }
        }
        public static object Json(string s)
        {
            JavaScriptSerializer j = new JavaScriptSerializer();
            j.MaxJsonLength = int.MaxValue;
            return j.DeserializeObject(s);
        }
        static object Value(object o, string key)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>;
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }
        static string Text(object o, string key) { return Convert.ToString(Value(o, key), CultureInfo.InvariantCulture); }

        /// <summary>The apps that can be downloaded, and the names of the repositories that have none for Windows.</summary>
        public List<GitHubApp> List(string account, List<string> without)
        {
            List<GitHubApp> apps = new List<GitHubApp>();
            int n = 0;
            foreach (object repo in (IEnumerable)Get("users/" + account + "/repos?per_page=100&sort=pushed"))
            {
                string full = Text(repo, "full_name");
                if (Names.Same(full, Updater.Repo)) continue; // this app
                if (++n > MostRepos) break;
                GitHubApp a = Pick(repo, Get("repos/" + full + "/releases?per_page=10"));
                if (a != null) apps.Add(a); else without.Add(Text(repo, "name"));
            }
            return apps;
        }

        /// <summary>The downloaded apps that have a newer version. Asks GitHub only about those.</summary>
        public List<GitHubApp> Updates()
        {
            List<GitHubApp> newer = new List<GitHubApp>();
            if (!Directory.Exists(Root)) return newer;
            foreach (string mark in Directory.GetFiles(Root, "*.date"))
            {
                GitHubApp a = Latest(mark); // no answer from GitHub is an error, not "nothing new"
                if (a != null && Newer(a)) newer.Add(a);
            }
            return newer;
        }

        /// <summary>What GitHub has now for a downloaded app, or null if there is no Windows download any more.</summary>
        public GitHubApp Latest(string mark)
        {
            string name = Path.GetFileNameWithoutExtension(mark);
            string[] l = File.ReadAllLines(mark);
            Dictionary<string, object> repo = new Dictionary<string, object>();
            repo["name"] = name;
            repo["full_name"] = l.Length > 1 && l[1] != "" ? l[1] : Account + "/" + name; // 1.4 didn't write it down
            try { return Pick(repo, Get("repos/" + repo["full_name"] + "/releases?per_page=10")); }
            catch (NotFound) { return null; }
        }

        /// <summary>The note about a downloaded app that this program is part of. Null if it didn't come from here.</summary>
        public string MarkOf(string program)
        {
            string start = Root + Path.DirectorySeparatorChar;
            if (!program.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return null;
            string mark = start + program.Substring(start.Length).Split('\\', '/')[0] + ".date";
            return File.Exists(mark) ? mark : null;
        }

        /// <summary>An app's programs that are running now.</summary>
        public List<Process> Running(GitHubApp a)
        {
            List<Process> l = new List<Process>();
            if (!Directory.Exists(DirOf(a))) return l;
            foreach (string f in Directory.GetFiles(DirOf(a), "*.exe", SearchOption.AllDirectories))
                foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(f)))
                    try { if (Names.Same(p.MainModule.FileName, f)) l.Add(p); } catch (Exception) { } // ended, or not ours to see
            return l;
        }

        /// <summary>Asks an app to close, and ends it if it doesn't.</summary>
        public void Close(GitHubApp a)
        {
            List<Process> l = Running(a);
            foreach (Process p in l) try { p.CloseMainWindow(); } catch (Exception) { }
            Stopwatch clock = Stopwatch.StartNew();
            foreach (Process p in l)
                try
                {
                    if (p.WaitForExit((int)Math.Max(0, 5000 - clock.ElapsedMilliseconds))) continue;
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch (Exception) { } // Install says so if it is still open
        }

        /// <summary>The best Windows download of the newest release that has one, or null.</summary>
        public static GitHubApp Pick(object repo, object releases)
        {
            foreach (object release in (IEnumerable)releases)
            {
                if (Equals(Value(release, "draft"), true)) continue;
                object best = null;
                int bestScore = 0;
                foreach (object asset in (IEnumerable)Value(release, "assets"))
                {
                    int score = Score(Text(asset, "name"));
                    if (score > bestScore) { best = asset; bestScore = score; }
                }
                if (best == null) continue;
                GitHubApp a = new GitHubApp();
                a.Repo = Text(repo, "name");
                a.FullName = Text(repo, "full_name");
                a.About = Text(repo, "description");
                a.File = Text(best, "name");
                a.Name = NameOf(a.File, a.Repo);
                a.Url = Text(best, "browser_download_url");
                a.Size = Convert.ToInt64(Value(best, "size"));
                string digest = Text(best, "digest");
                if (digest.StartsWith("sha256:")) a.Sha256 = digest.Substring(7);
                DateTime.TryParse(Text(best, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out a.Date);
                return a;
            }
            return null;
        }

        /// <summary>How likely a file is to be the app for this Windows device. 0: it isn't.</summary>
        public static int Score(string file)
        {
            string n = file.ToLowerInvariant(), ext = Path.GetExtension(n);
            if (ext != ".exe" && ext != ".zip") return 0;
            // An installer decides for itself where the program goes, so there would be nothing to make a shortcut to.
            foreach (string no in new[] { "linux", "macos", "darwin", "osx", "android", "ios", "arm", "source", "symbols", "debug", "setup", "install" })
                if (Regex.IsMatch(n, "(^|[^a-z])" + no) || (no.Length > 4 && n.Contains(no))) return 0;
            int score = ext == ".exe" ? 3 : 2;
            if (Regex.IsMatch(n, "(^|[^a-z])win")) score += 4;
            if (n.Contains("64")) score += 2;
            return score;
        }

        /// <summary>TrailerSaver-windows-x64-1.2.zip is called TrailerSaver.</summary>
        public static string NameOf(string file, string repo)
        {
            string s = Regex.Replace(Path.GetFileNameWithoutExtension(file), @"[-_. ]+(windows|win(32|64)?|x64|x86_64|x86|amd64|portable|release|latest|v?\d[\d.]*)(?=$|[-_. ])", "", RegexOptions.IgnoreCase);
            s = s.Replace('_', ' ').Trim(' ', '-', '.');
            return s == "" || Regex.IsMatch(s, "^(windows|win(32|64)?|app|release)$", RegexOptions.IgnoreCase) ? repo : s;
        }

        public string DirOf(GitHubApp a) { return Path.Combine(Root, Names.Safe(a.Repo)); }

        /// <summary>The program in an app's folder, or null.</summary>
        public static string Program(string dir, GitHubApp a)
        {
            if (!Directory.Exists(dir)) return null;
            string best = null;
            long bestScore = 0;
            foreach (string f in Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories))
            {
                string n = Plain(Path.GetFileNameWithoutExtension(f));
                long score = 1 + Math.Min(new FileInfo(f).Length / 1024, 900000);
                if (n == Plain(a.Name) || n == Plain(a.Repo)) score += 4000000;
                if (Kind.Hint(f) == "") score += 2000000;
                score -= 1000000L * f.Substring(dir.Length).Split('\\', '/').Length; // helpers sit deeper
                if (best == null || score > bestScore) { best = f; bestScore = score; }
            }
            return best;
        }
        static string Plain(string s) { return Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", ""); }

        /// <summary>True if GitHub has something newer. The app may have updated itself, so its own date counts too.</summary>
        public bool Newer(GitHubApp a)
        {
            string exe = Program(DirOf(a), a);
            if (exe == null) return false;
            DateTime have = File.GetLastWriteTimeUtc(exe), got;
            if (File.Exists(Mark(a)) && DateTime.TryParse(File.ReadAllLines(Mark(a))[0], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out got) && got > have) have = got;
            return a.Date > have.AddHours(1); // a build is a little older than its upload
        }
        string Mark(GitHubApp a) { return DirOf(a) + ".date"; }

        /// <summary>Downloads an app into its folder and returns its program. Files that the app made itself are kept.</summary>
        public string Install(GitHubApp a, Action<int> percent)
        {
            if (!a.Url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) throw new UserError("That download is not on GitHub.");
            string stage = Path.Combine(Path.GetTempPath(), "AppShortcutsGet-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                string file = Path.Combine(stage, "download");
                using (WebClient w = Updater.Client())
                using (Stream from = w.OpenRead(a.Url))
                using (Stream to = File.Create(file))
                {
                    byte[] buffer = new byte[81920];
                    long done = 0;
                    int n, last = -1;
                    while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        to.Write(buffer, 0, n);
                        done += n;
                        int now = (int)Math.Min(100, done * 100 / Math.Max(1, a.Size));
                        if (now != last) percent(last = now);
                    }
                }
                return Unpack(a, file, stage);
            }
            finally { try { Directory.Delete(stage, true); } catch (Exception) { } }
        }

        public string Unpack(GitHubApp a, string file, string stage)
        {
            if (new FileInfo(file).Length != a.Size) throw new UserError("The download is not complete. Try again.");
            if (a.Sha256 != "")
                using (SHA256 h = SHA256.Create())
                using (Stream s = File.OpenRead(file))
                    if (!Names.Same(BitConverter.ToString(h.ComputeHash(s)).Replace("-", ""), a.Sha256)) throw new UserError("The download is damaged. Try again.");
            string fresh = Path.Combine(stage, "files");
            Directory.CreateDirectory(fresh);
            if (Names.Same(Path.GetExtension(a.File), ".zip")) ZipFile.ExtractToDirectory(file, fresh);
            else File.Move(file, Path.Combine(fresh, Path.GetFileName(a.File)));
            if (Program(fresh, a) == null) throw new UserError("There is no Windows program in this download.");

            string dir = DirOf(a);
            // Find out before changing anything: Windows won't replace a program that is running.
            if (Directory.Exists(dir))
                foreach (string f in Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories))
                    try { using (File.Open(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } }
                    catch (IOException) { throw new UserError("Close it first, then try again."); }
            foreach (string f in Directory.GetFiles(fresh, "*", SearchOption.AllDirectories))
            {
                string to = Path.Combine(dir, f.Substring(fresh.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Copy(f, to, true);
            }
            File.WriteAllLines(Mark(a), new[] { a.Date.ToString("o", CultureInfo.InvariantCulture), a.FullName });
            return Program(dir, a);
        }
    }
}
