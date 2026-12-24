using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AppShortcuts
{
    /// <summary>What a controller, a keyboard or a tap on the bottom bar can ask for.</summary>
    public enum Nav { None, Up, Down, Left, Right, Select, Back, X, Y, Start, PageUp, PageDown }

    /// <summary>Turns raw controller states into presses, with repeat for directions.</summary>
    public class Pad
    {
        const int StickOn = 16000, FirstRepeat = 400, NextRepeat = 90;
        static readonly int[] Masks = { 0x1000, 0x2000, 0x4000, 0x8000, 0x10 };
        static readonly Nav[] Buttons = { Nav.Select, Nav.Back, Nav.X, Nav.Y, Nav.Start };
        bool waiting = true;
        int before;
        Nav held;
        long repeatAt;

        /// <summary>Ignores everything until all buttons are let go: the press that opened this window is not for it.</summary>
        public void Reset() { waiting = true; held = Nav.None; before = 0; }

        static Nav Direction(int b, int x, int y)
        {
            if ((b & 1) != 0) return Nav.Up;
            if ((b & 2) != 0) return Nav.Down;
            if ((b & 4) != 0) return Nav.Left;
            if ((b & 8) != 0) return Nav.Right;
            if ((b & 0x100) != 0) return Nav.PageUp;
            if ((b & 0x200) != 0) return Nav.PageDown;
            if (Math.Max(Math.Abs(x), Math.Abs(y)) < StickOn) return Nav.None;
            if (Math.Abs(x) > Math.Abs(y)) return x > 0 ? Nav.Right : Nav.Left;
            return y > 0 ? Nav.Up : Nav.Down;
        }

        public Nav Feed(int buttons, int x, int y, long now)
        {
            Nav d = Direction(buttons, x, y);
            if (waiting)
            {
                if (buttons == 0 && d == Nav.None) waiting = false;
                return Nav.None;
            }
            int pressed = buttons & ~before;
            before = buttons;
            for (int i = 0; i < Masks.Length; i++)
                if ((pressed & Masks[i]) != 0) return Buttons[i];
            if (d != held)
            {
                held = d;
                repeatAt = now + FirstRepeat;
                return d;
            }
            if (d == Nav.None || now < repeatAt) return Nav.None;
            repeatAt = now + NextRepeat;
            return d;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct State { public int Packet; public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
        [DllImport("xinput1_4.dll")]
        static extern int XInputGetState(int index, out State s);

        readonly long[] retryAt = new long[4];
        bool missing;

        /// <summary>Reads every connected controller as if they were one.</summary>
        public Nav Poll(long now)
        {
            if (missing) return Nav.None;
            int buttons = 0, x = 0, y = 0;
            try
            {
                for (int i = 0; i < 4; i++)
                {
                    if (now < retryAt[i]) continue;
                    State s;
                    // Asking for a controller that isn't there is slow, so only look for new ones now and then.
                    if (XInputGetState(i, out s) != 0) { retryAt[i] = now + 2000; continue; }
                    buttons |= s.Buttons;
                    if (Math.Abs((int)s.LX) > Math.Abs(x)) x = s.LX;
                    if (Math.Abs((int)s.LY) > Math.Abs(y)) y = s.LY;
                }
            }
            catch (DllNotFoundException) { missing = true; return Nav.None; }
            catch (EntryPointNotFoundException) { missing = true; return Nav.None; }
            return Feed(buttons, x, y, now);
        }
    }

    public class Item
    {
        public string Title = "", Detail = "";
        public int Cells;           // 0: a row of its own. Otherwise how many grid columns it takes
        public int Lines = 1;       // how many lines Detail may take
        public bool Accent;
        public bool Header;         // only a title above other items
        public string Badge = "";   // in the corner of a tile
        public bool? Check;         // shows a check box
        public string Sign = "+";   // on a tile without a picture
        public Bitmap Picture;
        public Func<Bitmap> Load;   // makes Picture, on another thread, once the item is on screen
        public Action Go;
        public Rectangle Box;       // where it is, before scrolling

        public Item(string title, string detail, Action go) { Title = title; Detail = detail; Go = go; }
    }

    /// <summary>One screen: some text, then rows or tiles, then what the buttons do.</summary>
    public class Page
    {
        public string Title = "", Text = "";
        public List<Item> Items = new List<Item>();
        public int Selected, Scroll, Height;
        public int Columns;         // 0: as many tiles as fit
        public bool Busy;           // no input, moving bar
        public Action Back;         // instead of closing the page
        public Action Shown;        // each time it comes to the front
        public readonly Dictionary<Nav, KeyValuePair<string, Action>> Keys = new Dictionary<Nav, KeyValuePair<string, Action>>();

        public Item Current { get { return Selected >= 0 && Selected < Items.Count ? Items[Selected] : null; } }
        public Item Add(string title, string detail, Action go)
        {
            Item i = new Item(title, detail, go);
            Items.Add(i);
            return i;
        }
        public void Key(Nav n, string label, Action a) { Keys[n] = new KeyValuePair<string, Action>(label, a); }

        public virtual int TopHeight(float k, int width) { return Text == "" ? 0 : Draw.Height(Text, Draw.Font(17, k, false), width) + (int)(20 * k); }
        public virtual void DrawTop(Graphics g, Rectangle r, float k) { Draw.Text(g, Text, Draw.Font(17, k, false), r, Look.Dim, Draw.Wrap); }
        /// <summary>A character from a real keyboard. True if the page used it.</summary>
        public virtual bool Typed(char c) { return false; }
        public virtual bool Pressed(Nav n) { return false; }

        /// <summary>Places the items for a page this wide. k is the size of a design unit in pixels.</summary>
        public void Arrange(int width, float k)
        {
            int gap = (int)(12 * k), side = (int)(24 * k);
            int columns = Columns > 0 ? Columns : Math.Max(1, (width - 2 * side + gap) / ((int)(168 * k) + gap));
            bool grid = Items.Exists(delegate(Item i) { return i.Cells > 0; });
            int inner = Math.Min(width - 2 * side, (int)((grid && Columns == 0 ? 4000 : 960) * k));
            int left = (width - inner) / 2;
            float cell = (inner + gap) / (float)columns;
            int cellHeight = (int)((Columns > 0 ? 60 : 168) * k);
            int top = TopHeight(k, inner);
            int y = (int)(12 * k) + top, column = 0;
            Top = new Rectangle(left, (int)(12 * k), inner, top);
            foreach (Item i in Items)
            {
                if (column > 0 && (i.Cells == 0 || column + i.Cells > columns)) { column = 0; y += cellHeight + gap; }
                if (i.Cells == 0)
                {
                    int h = (int)((i.Header ? 34 : 72) * k);
                    if (i.Lines > 1 && i.Detail != "")
                        h = Math.Max(h, Draw.Height(i.Detail, Draw.Font(15, k, false), inner - (int)((i.Picture != null || i.Load != null ? 104 : i.Check.HasValue ? 92 : 40) * k)) + (int)(50 * k));
                    i.Box = new Rectangle(left, y, inner, h);
                    y += h + gap;
                }
                else
                {
                    i.Box = new Rectangle(left + (int)(column * cell), y, (int)(i.Cells * cell) - gap, cellHeight);
                    column += i.Cells;
                }
            }
            if (column > 0) y += cellHeight + gap;
            Height = y;
        }
        public Rectangle Top;

        /// <summary>The item that is reached by going one step in a direction.</summary>
        public int Next(Nav n)
        {
            if (Current == null) return Items.Count > 0 ? 0 : -1;
            Rectangle from = Current.Box;
            int best = Selected;
            long bestScore = long.MaxValue;
            for (int i = 0; i < Items.Count; i++)
            {
                if (Items[i].Header) continue;
                Rectangle to = Items[i].Box;
                bool sameRow = to.Top < from.Bottom && from.Top < to.Bottom;
                long along, across;
                if (n == Nav.Left || n == Nav.Right)
                {
                    if (!sameRow) continue;
                    along = n == Nav.Right ? to.Left - from.Left : from.Left - to.Left;
                    across = 0;
                }
                else
                {
                    if (sameRow) continue;
                    along = n == Nav.Down ? to.Top - from.Top : from.Top - to.Top;
                    // Straight below or above wins; otherwise the closest one sideways.
                    across = to.Left < from.Right && from.Left < to.Right && to.Width >= from.Width ? 0
                        : Math.Abs((to.Left + to.Right) - (from.Left + from.Right));
                }
                if (along <= 0) continue;
                long score = along * 100000 + across;
                if (score < bestScore) { bestScore = score; best = i; }
            }
            return best;
        }
    }

    /// <summary>Text entry that works with a controller, touch or a real keyboard.</summary>
    public class KeyboardPage : Page
    {
        static readonly string[] Letters = { "1234567890", "qwertyuiop", "asdfghjkl'", "zxcvbnm,.-" };
        static readonly string[] Symbols = { "1234567890", "!@#$%^&*()", "-_=+[]{}\\|", ";:\"<>/?~`'" };
        public string Value;
        public int Caret;
        bool shift, symbols, real;
        readonly Action<string> done;

        public KeyboardPage(string title, string value, Action<string> whenDone)
        {
            Title = title;
            Value = value ?? "";
            Caret = Value.Length;
            Columns = 10;
            done = whenDone;
            shift = Value.Length == 0;
            Key(Nav.X, "Delete", Backspace);
            Key(Nav.Y, "Space", delegate { Insert(" "); });
            Key(Nav.Start, "Done", Done);
            Build();
            Selected = 10;
        }

        void Done() { done(Value); }

        void Build()
        {
            int keep = Selected;
            Items.Clear();
            foreach (string row in symbols ? Symbols : Letters)
                foreach (char c in row)
                {
                    string s = (shift && !symbols ? char.ToUpperInvariant(c) : c).ToString();
                    Cell(s, 1, delegate { Insert(s); });
                }
            Cell("Shift", 2, delegate { shift = !shift; Build(); }).Accent = shift;
            Cell(symbols ? "abc" : "#+=", 2, delegate { symbols = !symbols; Build(); });
            Cell("Space", 4, delegate { Insert(" "); });
            Cell("Delete", 2, Backspace);
            Cell("\u25C4", 1, delegate { Move(-1); });
            Cell("\u25BA", 1, delegate { Move(1); });
            Cell("Paste", 2, delegate { try { Insert(Clipboard.GetText()); } catch (Exception) { } });
            Cell("Clear", 2, delegate { Value = ""; Caret = 0; shift = true; Build(); });
            Cell("Done", 4, Done).Accent = true;
            Selected = keep;
        }

        Item Cell(string title, int cells, Action go)
        {
            Item i = Add(title, "", go);
            i.Cells = cells;
            return i;
        }

        public void Insert(string s)
        {
            s = s.Replace("\r", "").Replace("\n", " ");
            Value = Value.Insert(Caret, s);
            Caret += s.Length;
            if (shift) { shift = false; Build(); }
        }
        public void Backspace()
        {
            if (Caret == 0) return;
            Value = Value.Remove(--Caret, 1);
        }
        void Move(int by) { Caret = Math.Max(0, Math.Min(Value.Length, Caret + by)); }

        public override bool Typed(char c)
        {
            if (c == '\b') Backspace();
            else if (c == 22) Insert(Clipboard.GetText()); // Ctrl+V
            else if (c >= 32 && c != 127) Insert(c.ToString());
            else return false;
            return real = true;
        }

        public override bool Pressed(Nav n)
        {
            if (n == Nav.PageUp || n == Nav.PageDown) { Move(n == Nav.PageUp ? -1 : 1); return true; }
            // After typing on a real keyboard, Enter means done and not "press the highlighted key".
            if (n == Nav.Select && real) { Done(); return true; }
            real = false;
            return false;
        }

        public override int TopHeight(float k, int width) { return (int)(84 * k); }
        public override void DrawTop(Graphics g, Rectangle r, float k)
        {
            r.Height -= (int)(20 * k);
            Draw.Box(g, r, Look.Panel, Look.Accent, 2 * k, 8 * k);
            Rectangle inner = Rectangle.Inflate(r, -(int)(16 * k), -(int)(8 * k));
            Font f = Draw.Font(22, k, false);
            int before = Draw.Width(Value.Substring(0, Caret), f);
            int shiftLeft = Math.Max(0, before - inner.Width + (int)(4 * k));
            GraphicsState old = g.Save();
            g.SetClip(inner, CombineMode.Intersect);
            Draw.Text(g, Value, f, new Rectangle(inner.Left - shiftLeft, inner.Top, Math.Max(inner.Width, Draw.Width(Value, f) + 50), inner.Height), Look.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            using (Brush b = new SolidBrush(Look.Text)) g.FillRectangle(b, inner.Left - shiftLeft + before, inner.Top + 4 * k, 2 * k, inner.Height - 8 * k);
            g.Restore(old);
        }
    }

    static class Draw
    {
        static readonly Dictionary<string, Font> fonts = new Dictionary<string, Font>();
        public const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl; // also breaks a long path, which has no spaces
        const TextFormatFlags Always = TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping;

        public static Font Font(float size, float k, bool bold)
        {
            string key = size + "|" + k + "|" + bold;
            Font f;
            if (!fonts.TryGetValue(key, out f))
                fonts[key] = f = new Font("Segoe UI", Math.Max(1, size * k), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            return f;
        }
        public static int Height(string s, Font f, int width) { return TextRenderer.MeasureText(s, f, new Size(width, 100000), Always | Wrap).Height; }
        public static int Width(string s, Font f) { return s == "" ? 0 : TextRenderer.MeasureText(s, f, new Size(1000000, 1000), Always | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width; }
        public static void Text(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags flags) { TextRenderer.DrawText(g, s, f, r, c, Always | flags); }

        public static void Box(Graphics g, Rectangle r, Color fill, Color line, float lineWidth, float radius)
        {
            float d = radius * 2;
            using (GraphicsPath p = new GraphicsPath())
            using (Brush b = new SolidBrush(fill))
            {
                p.AddArc(r.Left, r.Top, d, d, 180, 90);
                p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                p.CloseFigure();
                g.FillPath(b, p);
                if (lineWidth > 0)
                    using (Pen pen = new Pen(line, lineWidth)) g.DrawPath(pen, p);
            }
        }
    }

    /// <summary>Shows a stack of pages and sends every kind of input to the top one.</summary>
    public class PageView : Control
    {
        readonly List<Page> pages = new List<Page>();
        readonly Pad pad = new Pad();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        readonly List<KeyValuePair<Nav, Rectangle>> hints = new List<KeyValuePair<Nav, Rectangle>>();
        readonly Stack<Item> toLoad = new Stack<Item>();
        Thread loader;
        float k = 1;
        Rectangle content;
        Item touched;       // under the finger
        Point down;
        int downScroll, lastY;
        long lastMove;
        float speed;        // of a flick, in pixels per tick
        bool isDown, dragging;

        public string Corner = "";
        public Rectangle Content { get { return content; } }
        public new Page Top { get { return pages.Count == 0 ? null : pages[pages.Count - 1]; } }

        public PageView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Opaque
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            SetStyle(ControlStyles.StandardDoubleClick, false);
            timer.Interval = 15;
            timer.Tick += delegate { Tick(); };
        }

        /// <summary>Controllers send to every program at once, so only listen while this window is in front.</summary>
        public void Listen(bool on)
        {
            pad.Reset();
            speed = 0;
            timer.Enabled = on;
        }

        void Tick()
        {
            Nav n = pad.Poll(clock.ElapsedMilliseconds);
            if (n != Nav.None) Press(n);
            if (Top != null && Top.Busy) Invalidate();
            if (!isDown && Math.Abs(speed) >= 1) { ScrollTo(Top.Scroll - (int)speed); speed *= 0.94f; }
        }

        public void Push(Page p) { pages.Add(p); Come(); }
        public void Pop() { if (pages.Count > 1) { pages.RemoveAt(pages.Count - 1); Come(); } }
        public void PopTo(Page p)
        {
            while (pages.Count > 1 && Top != p) pages.RemoveAt(pages.Count - 1);
            Come();
        }
        void Come()
        {
            speed = 0;
            isDown = dragging = false;
            touched = null;
            if (Top.Shown != null) Top.Shown();
            Relayout();
            Reveal();
        }

        /// <summary>
        /// The size of a design unit. As big as Windows' own scaling, or bigger on a large screen since it is seen from
        /// arm's length, but never so big that the on-screen keyboard (670 units with the bars) doesn't fit.
        /// </summary>
        public static float Unit(int width, int height, float dpi)
        {
            return Math.Max(Math.Min(dpi, Math.Min(width / 640f, height / 670f)), Math.Min(height / 720f, width / 960f));
        }

        /// <summary>Call after changing the items of the top page.</summary>
        public void Relayout()
        {
            if (Top == null || Width == 0) return;
            float dpi;
            using (Graphics g = CreateGraphics()) dpi = g.DpiX / 96f;
            k = Unit(Width, Height, dpi);
            int header = (int)(72 * k), footer = (int)(68 * k);
            content = new Rectangle(0, header, Width, Math.Max(1, Height - header - footer));
            Top.Arrange(Width, k);
            ScrollTo(Top.Scroll);
            Invalidate();
        }
        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); Reveal(); }

        void ScrollTo(int y)
        {
            int to = Math.Max(0, Math.Min(y, Top.Height - content.Height));
            if (to != y) speed = 0;
            if (to == Top.Scroll) return;
            Top.Scroll = to;
            Invalidate();
        }

        /// <summary>Scrolls the selected item into view.</summary>
        public void Reveal()
        {
            Item i = Top == null ? null : Top.Current;
            if (i == null) return;
            int edge = (int)(12 * k);
            // Going up to the first item should also show the text above it.
            int above = Top.Items.FindLastIndex(delegate(Item o) { return o.Box.Top < i.Box.Top; });
            int top = above >= 0 && Top.Items[above].Header ? Top.Items[above].Box.Top : i.Box.Top;
            if (Top.Items[0].Box.Top == i.Box.Top && i.Box.Bottom + edge <= content.Height) ScrollTo(0);
            else if (top - edge < Top.Scroll) ScrollTo(top - edge);
            else if (i.Box.Bottom + edge > Top.Scroll + content.Height) ScrollTo(i.Box.Bottom + edge - content.Height);
        }

        public void Press(Nav n)
        {
            Page p = Top;
            if (p == null || p.Busy) return;
            speed = 0;
            if (!p.Pressed(n))
            {
                KeyValuePair<string, Action> key;
                if (p.Keys.TryGetValue(n, out key)) key.Value();
                else if (n == Nav.Back) { if (p.Back != null) p.Back(); else Pop(); }
                else if (n == Nav.Select) { if (p.Current != null && p.Current.Go != null) p.Current.Go(); }
                else if (n == Nav.PageUp || n == Nav.PageDown)
                {
                    // Move by a screenful, then on to the item that is now there.
                    int goal = p.Current == null ? 0 : p.Current.Box.Top + (n == Nav.PageUp ? -1 : 1) * content.Height * 3 / 4;
                    for (int i = 0; i < 200 && p.Current != null; i++)
                    {
                        int next = p.Next(n == Nav.PageUp ? Nav.Up : Nav.Down);
                        if (next == p.Selected) break;
                        p.Selected = next;
                        if (n == Nav.PageUp ? p.Current.Box.Top <= goal : p.Current.Box.Top >= goal) break;
                    }
                }
                else if (n >= Nav.Up && n <= Nav.Right) p.Selected = p.Next(n);
            }
            if (Top == p) { Relayout(); if (n != Nav.Select) Reveal(); }
        }

        protected override bool IsInputKey(Keys key) { return true; }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            Nav n = Nav.None;
            switch (e.KeyCode)
            {
                case Keys.Up: n = Nav.Up; break;
                case Keys.Down: n = Nav.Down; break;
                case Keys.Left: n = Nav.Left; break;
                case Keys.Right: n = Nav.Right; break;
                case Keys.Enter: n = Nav.Select; break;
                case Keys.Escape: n = Nav.Back; break;
                case Keys.PageUp: n = Nav.PageUp; break;
                case Keys.PageDown: n = Nav.PageDown; break;
                case Keys.S: if (e.Control) n = Nav.Start; break;
            }
            if (n == Nav.None || e.Alt) { base.OnKeyDown(e); return; }
            e.Handled = e.SuppressKeyPress = true;
            Press(n);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            Page p = Top;
            if (p == null || p.Busy) return;
            if (p.Typed(e.KeyChar)) { if (Top == p) Relayout(); }
            else if (char.ToLowerInvariant(e.KeyChar) == 'x' && p.Keys.ContainsKey(Nav.X)) Press(Nav.X);
            else if (char.ToLowerInvariant(e.KeyChar) == 'y' && p.Keys.ContainsKey(Nav.Y)) Press(Nav.Y);
            else if (e.KeyChar == ' ') Press(Nav.Select);
            e.Handled = true;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GestureConfig { public int Id, Want, Block; }
        [DllImport("user32.dll")]
        static extern bool SetGestureConfig(IntPtr h, int reserved, int count, ref GestureConfig c, int size);

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x011A) // WM_GESTURENOTIFY: no panning by Windows, so a finger arrives as plain mouse moves
            {
                GestureConfig c = new GestureConfig();
                c.Block = 1;
                SetGestureConfig(Handle, 0, 1, ref c, Marshal.SizeOf(typeof(GestureConfig)));
            }
            else if (m.Msg == 0x02CC) // WM_TABLET_QUERYSYSTEMGESTURESTATUS: no press-and-hold right click, no flicks
            {
                m.Result = (IntPtr)(0x1 | 0x10000);
                return;
            }
            base.WndProc(ref m);
        }

        Item At(Point p)
        {
            if (!content.Contains(p)) return null;
            p.Y += Top.Scroll - content.Top;
            return Top.Items.Find(delegate(Item i) { return !i.Header && i.Box.Contains(p); });
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button != MouseButtons.Left || Top == null || Top.Busy) return;
            // A touch on a moving list only stops it.
            touched = Math.Abs(speed) > 3 ? null : At(e.Location);
            speed = 0;
            isDown = true;
            dragging = false;
            down = e.Location;
            downScroll = Top.Scroll;
            lastY = e.Y;
            lastMove = clock.ElapsedMilliseconds;
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (!isDown) return;
            if (!dragging && Math.Max(Math.Abs(e.X - down.X), Math.Abs(e.Y - down.Y)) > 14 * k) { dragging = true; touched = null; Invalidate(); }
            if (!dragging || !content.Contains(down)) return;
            long now = clock.ElapsedMilliseconds;
            if (now > lastMove) speed = speed * 0.4f + 0.6f * (e.Y - lastY) * 15f / (now - lastMove);
            lastY = e.Y;
            lastMove = now;
            float keep = speed;
            ScrollTo(downScroll + down.Y - e.Y);
            speed = keep;
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!isDown) return;
            isDown = false;
            Item i = touched;
            touched = null;
            Invalidate();
            if (dragging) { if (clock.ElapsedMilliseconds - lastMove > 80) speed = 0; return; }
            speed = 0;
            if (i != null && At(e.Location) == i)
            {
                Top.Selected = Top.Items.IndexOf(i);
                Page p = Top;
                if (i.Go != null) i.Go();
                if (Top == p) Relayout();
                return;
            }
            foreach (KeyValuePair<Nav, Rectangle> h in hints)
                if (h.Value.Contains(e.Location) && h.Value.Contains(down)) { Press(h.Key); return; }
        }
        protected override void OnMouseWheel(MouseEventArgs e) { if (Top != null) ScrollTo(Top.Scroll - e.Delta); }

        /// <summary>Loads pictures one at a time, the newest request first. The shell needs a single-threaded apartment.</summary>
        void Want(Item i)
        {
            lock (toLoad)
            {
                toLoad.Push(i);
                Monitor.Pulse(toLoad);
            }
            if (loader != null) return;
            loader = new Thread(delegate()
            {
                while (true)
                {
                    Item next;
                    lock (toLoad)
                    {
                        while (toLoad.Count == 0) Monitor.Wait(toLoad);
                        next = toLoad.Pop();
                    }
                    Func<Bitmap> load = next.Load;
                    if (load == null) continue;
                    Bitmap b = null;
                    try { using (Bitmap full = load()) b = Icons.Square(full, 128); } catch (Exception) { }
                    try { BeginInvoke((MethodInvoker)delegate { next.Load = null; next.Picture = b; Invalidate(); }); } catch (InvalidOperationException) { return; }
                }
            });
            loader.IsBackground = true;
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Look.Back);
            if (Top == null) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBilinear;
            hints.Clear();
            g.SetClip(content);
            if (Top.Top.Height > 0)
            {
                Rectangle r = Top.Top;
                r.Y += content.Top - Top.Scroll;
                Top.DrawTop(g, r, k);
            }
            lock (toLoad) toLoad.Clear(); // only what is on screen now matters
            for (int n = Top.Items.Count - 1; n >= 0; n--)
            {
                Item i = Top.Items[n];
                Rectangle r = i.Box;
                r.Y += content.Top - Top.Scroll;
                if (r.IntersectsWith(content)) DrawItem(g, i, r, n == Top.Selected);
            }
            if (Top.Height > content.Height)
            {
                float h = Math.Max(40 * k, (float)content.Height * content.Height / Top.Height);
                float y = content.Top + (content.Height - h) * Top.Scroll / (Top.Height - content.Height);
                using (Brush b = new SolidBrush(Color.FromArgb(120, Look.Dim))) g.FillRectangle(b, Width - 8 * k, y, 4 * k, h);
            }
            if (Top.Busy)
            {
                float w = Width * 0.3f, x = (Width + w) * (clock.ElapsedMilliseconds % 1600) / 1600f - w;
                using (Brush b = new SolidBrush(Look.Focus)) g.FillRectangle(b, x, content.Top, w, 4 * k);
            }
            g.ResetClip();
            DrawHeader(g);
            DrawFooter(g);
        }

        void DrawHeader(Graphics g)
        {
            int side = (int)(24 * k), x = side;
            Rectangle bar = new Rectangle(0, 0, Width, content.Top);
            if (pages.Count > 1 && !Top.Busy)
            {
                Rectangle back = new Rectangle(side, (int)(12 * k), (int)(56 * k), (int)(48 * k));
                Draw.Box(g, back, Look.Panel, Look.Panel, 0, 8 * k);
                Draw.Text(g, "\u2039", Draw.Font(30, k, true), back, Look.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                hints.Add(new KeyValuePair<Nav, Rectangle>(Nav.Back, back));
                x = back.Right + (int)(16 * k);
            }
            Draw.Text(g, Top.Title, Draw.Font(26, k, true), new Rectangle(x, 0, Width - x - side - (int)(120 * k), bar.Height), Look.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            Draw.Text(g, Corner, Draw.Font(14, k, false), new Rectangle(0, 0, Width - side, bar.Height), Look.Dim, TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        }

        static readonly Nav[] Order = { Nav.Select, Nav.Back, Nav.X, Nav.Y, Nav.Start };

        void DrawFooter(Graphics g)
        {
            Rectangle bar = new Rectangle(0, content.Bottom, Width, Height - content.Bottom);
            using (Brush b = new SolidBrush(Look.Panel)) g.FillRectangle(b, bar);
            if (Top.Busy) return;
            int x = (int)(16 * k);
            Font f = Draw.Font(17, k, false);
            foreach (Nav n in Order)
            {
                KeyValuePair<string, Action> key;
                string label = Top.Keys.TryGetValue(n, out key) ? key.Key : n == Nav.Select && Top.Items.Count > 0 ? "Select" : n == Nav.Back ? "Back" : null;
                if (label == null) continue;
                int dot = (int)(30 * k), w = Draw.Width(label, f) + dot + (int)(32 * k);
                Rectangle all = new Rectangle(x, bar.Top + (int)(8 * k), w, bar.Height - (int)(16 * k));
                Rectangle circle = new Rectangle(all.Left + (int)(8 * k), all.Top + (all.Height - dot) / 2, dot, dot);
                Color c = n == Nav.Select ? Color.FromArgb(76, 175, 80) : n == Nav.Back ? Color.FromArgb(226, 74, 74) : n == Nav.X ? Color.FromArgb(66, 140, 245)
                    : n == Nav.Y ? Color.FromArgb(242, 190, 48) : Color.FromArgb(165, 172, 186);
                using (Brush b = new SolidBrush(c)) g.FillEllipse(b, circle);
                Color ink = Color.FromArgb(20, 22, 28);
                if (n == Nav.Start) // the three lines of the Menu button
                    using (Pen pen = new Pen(ink, 2 * k))
                        for (int l = -1; l <= 1; l++)
                        {
                            float y = circle.Top + dot / 2f + l * 5 * k;
                            g.DrawLine(pen, circle.Left + 9 * k, y, circle.Right - 9 * k, y);
                        }
                else Draw.Text(g, n == Nav.Select ? "A" : n == Nav.Back ? "B" : n.ToString(), Draw.Font(16, k, true), circle, ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                Draw.Text(g, label, f, new Rectangle(circle.Right + (int)(8 * k), all.Top, w, all.Height), Look.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                hints.Add(new KeyValuePair<Nav, Rectangle>(n, all));
                x += w + (int)(8 * k);
            }
        }

        void DrawItem(Graphics g, Item i, Rectangle r, bool selected)
        {
            if (i.Header)
            {
                Draw.Text(g, i.Title, Draw.Font(18, k, true), r, Look.Dim, TextFormatFlags.Bottom | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
                return;
            }
            if (i.Load != null) Want(i);
            Color fill = i == touched ? Look.Pressed : i.Accent ? Look.Accent : selected ? Look.Raised : Look.Panel;
            Draw.Box(g, r, fill, Look.Focus, selected ? 4 * k : 0, 8 * k);
            Color text = i.Accent && i != touched ? Look.OnAccent : Look.Text;
            Rectangle inner = Rectangle.Inflate(r, -(int)(16 * k), -(int)(10 * k));
            bool picture = i.Picture != null || i.Load != null;
            if (i.Cells > 0 && Top.Columns == 0)
            {
                int size = (int)(84 * k);
                Rectangle at = new Rectangle(r.Left + (r.Width - size) / 2, r.Top + (int)(14 * k), size, size);
                if (i.Picture != null) g.DrawImage(i.Picture, at);
                else if (!picture) Draw.Text(g, i.Sign, Draw.Font(64, k, false), at, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                Draw.Text(g, i.Title, Draw.Font(15, k, true), new Rectangle(r.Left + (int)(6 * k), at.Bottom + (int)(8 * k), r.Width - (int)(12 * k), r.Bottom - at.Bottom - (int)(12 * k)), text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                if (i.Badge != "")
                {
                    int dot = (int)(30 * k);
                    Rectangle b = new Rectangle(r.Right - dot - (int)(8 * k), r.Top + (int)(8 * k), dot, dot);
                    bool bad = i.Badge == "!";
                    using (Brush c = new SolidBrush(bad ? Color.FromArgb(242, 150, 48) : i.Badge == "\u2191" ? Look.Accent : Look.Pressed)) g.FillEllipse(c, b);
                    Draw.Text(g, i.Badge, Draw.Font(17, k, true), b, bad ? Color.FromArgb(20, 22, 28) : i.Badge == "\u2191" ? Look.OnAccent : Look.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
                return;
            }
            if (i.Cells > 0)
            {
                Draw.Text(g, i.Title, Draw.Font(i.Title.Length == 1 ? 24 : 17, k, false), r, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }
            if (i.Check.HasValue)
            {
                int size = (int)(34 * k);
                Rectangle at = new Rectangle(inner.Left, r.Top + (r.Height - size) / 2, size, size);
                Draw.Box(g, at, i.Check.Value ? Look.Accent : Look.Back, i.Check.Value ? Look.Focus : Look.Dim, 2 * k, 6 * k);
                if (i.Check.Value)
                    using (Pen pen = new Pen(Look.OnAccent, 4 * k))
                        g.DrawLines(pen, new[] { new PointF(at.Left + 8 * k, at.Top + 17 * k), new PointF(at.Left + 15 * k, at.Top + 24 * k), new PointF(at.Left + 27 * k, at.Top + 10 * k) });
                inner.X += size + (int)(18 * k);
                inner.Width -= size + (int)(18 * k);
            }
            if (picture)
            {
                int size = (int)(48 * k);
                if (i.Picture != null) g.DrawImage(i.Picture, new Rectangle(inner.Left, r.Top + (r.Height - size) / 2, size, size));
                inner.X += size + (int)(16 * k);
                inner.Width -= size + (int)(16 * k);
            }
            Font f = Draw.Font(19, k, true);
            if (i.Detail == "") { Draw.Text(g, i.Title, f, inner, text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine); return; }
            int line = (int)(26 * k);
            Draw.Text(g, i.Title, f, new Rectangle(inner.Left, inner.Top, inner.Width, line), text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            Draw.Text(g, i.Detail, Draw.Font(15, k, false), new Rectangle(inner.Left, inner.Top + line, inner.Width, inner.Height - line + (int)(6 * k)), i.Accent && i != touched ? Look.OnAccent : Look.Dim,
                i.Lines > 1 ? Draw.Wrap : TextFormatFlags.PathEllipsis | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing) { if (disposing) timer.Dispose(); base.Dispose(disposing); }
    }
}
