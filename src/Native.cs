using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace AppShortcuts
{
    public class Link { public string Target = "", Args = "", WorkDir = ""; }
    public class InstalledApp
    {
        public string Name, Target;
        public override string ToString() { return Name; }
    }

    /// <summary>Everything that talks to the Windows shell.</summary>
    public static class Native
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr findData, uint flags);
            void GetIDList(out IntPtr pidl);
            void SetIDList(IntPtr pidl);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
            void GetHotkey(out short k);
            void SetHotkey(short k);
            void GetShowCmd(out int c);
            void SetShowCmd(int c);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder s, int max, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint reserved);
            void Resolve(IntPtr hwnd, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SIZE { public int W, H; }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        interface IShellItemImageFactory
        {
            void GetImage(SIZE size, int flags, out IntPtr bitmap);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFOHEADER
        {
            public int Size, Width, Height; public short Planes, BitCount;
            public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string name, IntPtr bind, [MarshalAs(UnmanagedType.LPStruct)] Guid iid, out IShellItemImageFactory item);
        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int ev, uint flags, IntPtr a, IntPtr b);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr h);
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        static extern int GetObject(IntPtr h, int size, out BITMAP b);
        [DllImport("gdi32.dll")]
        static extern int GetDIBits(IntPtr dc, IntPtr bmp, int start, int lines, IntPtr bits, ref BITMAPINFOHEADER info, int usage);
        [DllImport("user32.dll")]
        static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")]
        static extern int ReleaseDC(IntPtr h, IntPtr dc);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int what, string extension, string extra, StringBuilder result, ref int length);

        /// <summary>The program that opens web links, or null.</summary>
        public static string DefaultBrowser()
        {
            if (!Windows) return null;
            StringBuilder s = new StringBuilder(1024);
            int n = s.Capacity;
            return AssocQueryString(0x1000, 2, "https", "open", s, ref n) == 0 ? s.ToString() : null; // 0x1000: a protocol, 2: its program
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetFileAttributes(string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool DeleteFile(string file);

        /// <summary>True if Windows marked a file as downloaded from the internet.</summary>
        public static bool IsBlocked(string file) { return Windows && GetFileAttributes(file + ":Zone.Identifier") != -1; }
        public static void Unblock(string file)
        {
            if (IsBlocked(file) && !DeleteFile(file + ":Zone.Identifier")) throw new UserError("Windows would not let it be marked as safe:\n" + file);
        }

        static bool Windows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        public static void WriteLink(string link, string exe, string description)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(link));
            if (!Windows) { File.WriteAllText(link, exe); return; }
            IShellLinkW l = (IShellLinkW)new ShellLink();
            l.SetPath(exe);
            l.SetWorkingDirectory(Path.GetDirectoryName(exe));
            l.SetDescription(description);
            l.SetIconLocation(exe, 0);
            ((IPersistFile)l).Save(link, true);
            Marshal.FinalReleaseComObject(l);
        }

        public static Link ReadLink(string link)
        {
            IShellLinkW l = (IShellLinkW)new ShellLink();
            ((IPersistFile)l).Load(link, 0);
            Link r = new Link();
            StringBuilder b = new StringBuilder(4096);
            l.GetPath(b, b.Capacity, IntPtr.Zero, 0); r.Target = Environment.ExpandEnvironmentVariables(b.ToString());
            b.Length = 0; l.GetArguments(b, b.Capacity); r.Args = b.ToString();
            b.Length = 0; l.GetWorkingDirectory(b, b.Capacity); r.WorkDir = Environment.ExpandEnvironmentVariables(b.ToString());
            Marshal.FinalReleaseComObject(l);
            return r;
        }

        /// <summary>The picture Explorer shows for a file, folder or shell:AppsFolder item, with transparency.</summary>
        public static Bitmap ShellImage(string source, int size, bool iconOnly)
        {
            if (!Windows) { Bitmap p = new Bitmap(size, size); using (Graphics g = Graphics.FromImage(p)) g.Clear(Color.SteelBlue); return p; }
            IShellItemImageFactory f;
            SHCreateItemFromParsingName(source, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
            SIZE s; s.W = s.H = size;
            IntPtr h;
            f.GetImage(s, iconOnly ? 4 : 0, out h);
            IntPtr dc = GetDC(IntPtr.Zero);
            try
            {
                BITMAP info;
                GetObject(h, Marshal.SizeOf(typeof(BITMAP)), out info);
                BITMAPINFOHEADER bi = new BITMAPINFOHEADER();
                bi.Size = 40; bi.Width = info.Width; bi.Height = -info.Height; bi.Planes = 1; bi.BitCount = 32;
                Bitmap b = new Bitmap(info.Width, info.Height, PixelFormat.Format32bppPArgb);
                BitmapData d = b.LockBits(new Rectangle(0, 0, b.Width, b.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                GetDIBits(dc, h, 0, info.Height, d.Scan0, ref bi, 0);
                b.UnlockBits(d);
                return b;
            }
            finally { ReleaseDC(IntPtr.Zero, dc); DeleteObject(h); Marshal.FinalReleaseComObject(f); }
        }

        public static void RefreshIcons()
        {
            if (Windows) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>The name of the program that opens a type of file, or null if there is none.</summary>
        public static string OpensWith(string extension)
        {
            if (!Windows) return extension == ".txt" ? "Notepad" : null;
            StringBuilder b = new StringBuilder(1024);
            int n = b.Capacity;
            // 0x400: don't answer with the "How do you want to open this?" window. 4: the program's friendly name.
            return AssocQueryString(0x400, 4, extension, null, b, ref n) == 0 && b.Length > 0 ? b.ToString() : null;
        }

        /// <summary>Where an app from InstalledApps really is, or null if Windows doesn't say.</summary>
        public static string AppPath(string target)
        {
            const string start = "shell:AppsFolder\\";
            if (!Windows || !target.StartsWith(start, StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
                dynamic item = shell.NameSpace("shell:AppsFolder").ParseName(target.Substring(start.Length));
                foreach (string property in new[] { "System.Link.TargetParsingPath", "System.AppUserModel.PackageInstallPath" })
                {
                    string s = item.ExtendedProperty(property) as string;
                    if (!string.IsNullOrEmpty(s) && (File.Exists(s) || Directory.Exists(s))) return s;
                }
            }
            catch (Exception) { }
            return null;
        }

        /// <summary>Everything in the Start menu's "All apps", Store apps included.</summary>
        public static List<InstalledApp> InstalledApps()
        {
            List<InstalledApp> list = new List<InstalledApp>();
            if (!Windows) return list;
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", true));
            foreach (dynamic i in shell.NameSpace("shell:AppsFolder").Items())
            {
                InstalledApp a = new InstalledApp();
                a.Name = i.Name;
                a.Target = "shell:AppsFolder\\" + i.Path;
                list.Add(a);
            }
            list.Sort(delegate(InstalledApp a, InstalledApp b) { return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase); });
            return list;
        }
    }
}
