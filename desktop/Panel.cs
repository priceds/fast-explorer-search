using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Diagnostics;

using System.Windows.Forms;


using System.Threading.Tasks;

namespace FastSearch;

internal sealed class SearchPanel : Form
{
    readonly TextBox input = new TextBox();
    readonly Button widen = new Button { AutoSize = true, FlatStyle = FlatStyle.System, Dock = DockStyle.Fill };
    readonly CheckBox fuzzy = new CheckBox();
    readonly Label location = new Label(), status = new Label();
    readonly ListView list = new ListView();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Timer poll = new Timer { Interval = 200 };
    readonly NativeResults native = new NativeResults();
    readonly ToolStripMenuItem useNative = new ToolStripMenuItem("Use Explorer's search box and results") { CheckOnClick = true, Checked = true };
    readonly ToolStripMenuItem redirect = new ToolStripMenuItem("Use Fast Search in Explorer") { CheckOnClick = true, Checked = true };
    readonly string testRoot;
    IntPtr explorer;
    bool registered, busy, quitting;
    Explorer.ForegroundHandler onForeground;
    IntPtr foregroundHook, shortcutOwner;
    IntPtr dismissedWindow;
    string dismissedText, seed;
    bool expanded;
    Rectangle anchor;
    readonly Panel header = new Panel();
    readonly Label brand = new Label();
    readonly TableLayoutPanel layout = new TableLayoutPanel();
    readonly IndexClient engine;
    string scope;
    bool checkDrives = true;

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool first;
        using (var instance = new System.Threading.Mutex(true, @"Local\FastWindowsSearch.Panel", out first))
        {
            if (!first && args.Length == 0)
                return;
            using (var panel = new SearchPanel(args.Length == 1 ? Path.GetFullPath(args[0]) : null))
            {
                panel.CreateHandle();
                if (args.Length == 1)
                    panel.OpenPanel(IntPtr.Zero);
                Application.Run();
            }
        }
    }
    SearchPanel(string folder)
    {
        testRoot = folder;
        engine = new IndexClient(this, folder);
        engine.Received += result =>
        {
            if (expanded)
                Render(result);
            else if (useNative.Checked && redirect.Checked)
                native.Receive(result.Id, result.Rows, result.Scanning);
        };
        engine.Failed += message =>
        {
            native.Reset();
            if (expanded)
                status.Text = message;
            else
                tray.ShowBalloonTip(3000, "Fast Search", message, ToolTipIcon.Warning);
        };
        Text = "Fast Search";
        Font = new Font("Segoe UI", 10);
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        KeyPreview = true;
        layout.ColumnCount = 2;
        layout.RowCount = 4;
        layout.Padding = new Padding(10);
        layout.Visible = false;
        header.Paint += (s, e) => { using (var pen = new Pen(Color.FromArgb(0, 108, 173), expanded ? 3 : 2)) e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1); };
        brand.TextAlign = ContentAlignment.MiddleCenter;
        brand.Font = new Font("Segoe UI", 9, FontStyle.Bold);
        brand.ForeColor = Color.FromArgb(0, 94, 157);
        header.Controls.Add(brand);
        header.Controls.Add(input);
        Controls.Add(header);
        brand.MouseDown += delegate
        {
            Expand();
            input.Focus();
        };
        header.MouseDown += delegate
        {
            Expand();
            input.Focus();
        };
        input.MouseDown += delegate
        {
            Expand();
        };
        Activated += delegate
        {
            BeginInvoke((Action)Expand);
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        foreach (int h in new[] { 32, 30, 0, 34 })
            layout.RowStyles.Add(new RowStyle(h == 0 ? SizeType.Percent : SizeType.Absolute, h == 0 ? 100 : h));
        location.Dock = status.Dock = DockStyle.Fill;
        location.AutoEllipsis = status.AutoEllipsis = true;
        location.ForeColor = Color.FromArgb(0, 93, 144);
        status.ForeColor = Color.DimGray;
        status.TextAlign = ContentAlignment.MiddleLeft;
        input.Font = new Font("Segoe UI", 11);
        input.BorderStyle = BorderStyle.None;
        input.BackColor = Color.FromArgb(248, 250, 252);
        input.MaxLength = 256;
        input.AccessibleName = "Search names";
        fuzzy.Text = "Fuzzy";
        fuzzy.AutoSize = true;
        fuzzy.Anchor = AnchorStyles.Left;
        list.Dock = DockStyle.Fill;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.MultiSelect = false;
        list.HideSelection = false;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.Columns.Add("Name", 240);
        list.Columns.Add("Folder", 330);
        list.Columns.Add("Match", 85);
        list.Resize += delegate
        {
            list.Columns[0].Width = (int)(list.Width * .37);
            list.Columns[1].Width = Math.Max(80, list.Width - list.Columns[0].Width - 116);
        };
        layout.Controls.Add(location, 0, 0);
        layout.Controls.Add(widen, 1, 0);
        widen.Click += delegate
        {
            if (scope.Length == 0)
                return;
            var drive = Path.GetPathRoot(scope);
            scope = String.Equals(drive, scope, StringComparison.OrdinalIgnoreCase) ? "" : drive;
            ShowScope();
            Query();
            input.Focus();
        };

        layout.Controls.Add(fuzzy, 0, 1);
        layout.Controls.Add(list, 0, 2);
        layout.Controls.Add(status, 0, 3);
        foreach (Control c in new Control[] { list, status })
            layout.SetColumnSpan(c, 2);
        Controls.Add(layout);
        input.TextChanged += delegate
        {
            Query();
        };
        fuzzy.CheckedChanged += delegate
        {
            Query();
            input.Focus();
        };
        list.DoubleClick += delegate
        {
            OpenItem(false);
        };
        KeyDown += OnKey;
        Deactivate += delegate
        {
            if (expanded && testRoot == null && !quitting)
                Dismiss(false);
        };
        FormClosing += (s, e) => { if (!quitting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(true); } };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Search This PC", null, delegate
        {
            OpenPanel(IntPtr.Zero);
        });
        menu.Items.Add(redirect);
        menu.Items.Add(useNative);
        useNative.CheckedChanged += delegate
        {
            poll.Interval = useNative.Checked ? 200 : 90;
            native.Reset();
            ReleaseSearchKeys();
            if (!expanded)
                Hide();
        };
        menu.Items.Add("Rebuild index", null, delegate
        {
            engine.Stop();
            native.Reset();
            if (expanded)
                Query();
        });
        menu.Items.Add("Exit Fast Search", null, delegate
        {
            Quit();
        });
        tray.ContextMenuStrip = menu;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        tray.Icon = Icon;
        tray.Text = "Fast Search  |  Ctrl+Shift+Space in Explorer";
        tray.DoubleClick += delegate
        {
            OpenPanel(IntPtr.Zero);
        };
        tray.Visible = testRoot == null;
        poll.Tick += delegate
        {
            TickExplorer();
        };
        if (testRoot == null)
        {
            onForeground = ForegroundChanged;
            foregroundHook = Explorer.SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0);
            redirect.CheckedChanged += delegate
            {
                ReleaseSearchKeys();
                if (!redirect.Checked && !expanded)
                    Hide();
            };
            poll.Start();
            tray.ShowBalloonTip(3000, "Fast Search is ready", "Type in Explorer and press Enter. Ctrl+Shift+Space opens the optional panel.", ToolTipIcon.Info);
        }
    }
    void ForegroundChanged(IntPtr hook, uint kind, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        if (quitting)
            return;
        if (hwnd != shortcutOwner)
            ReleaseSearchKeys();
        if (hwnd != Handle && !expanded && hwnd != explorer && Visible)
            Hide();
        if (hwnd != Handle && !busy && !expanded && !IsDisposed)
            BeginInvoke((Action)TickExplorer);
    }
    void ReleaseSearchKeys()
    {
        if (shortcutOwner == IntPtr.Zero)
            return;
        Explorer.UnregisterHotKey(Handle, 2);
        Explorer.UnregisterHotKey(Handle, 3);
        shortcutOwner = IntPtr.Zero;
    }
    // The same EDIT control stays at the Explorer field coordinates before and after activation.
    protected override bool ShowWithoutActivation
    {
        get
        {
            return true;
        }
    }
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;
            return cp;
        }
    }
    void Place(Rectangle box, bool open)
    {
        var area = Screen.FromRectangle(box).WorkingArea;
        int width = open ? Math.Max(box.Width, Math.Min(area.Width, 760)) : box.Width;
        int left = Math.Max(area.Left, Math.Min(box.Right - width, area.Right - width));
        int height = open ? Math.Min(440, Math.Max(area.Bottom - box.Bottom, box.Top - area.Top)) : 0;
        bool above = height > area.Bottom - box.Bottom;
        int y = above ? height : 0;
        var head = new Rectangle(box.Left - left, y, box.Width, box.Height);
        var body = new Rectangle(0, above ? 0 : box.Height, width, height);
        var region = new Region(head);
        if (open)
            region.Union(body);
        SuspendLayout();
        Bounds = new Rectangle(left, box.Top - y, width, box.Height + height);
        Region = region;
        header.Bounds = head;
        header.BackColor = Color.FromArgb(248, 250, 252);
        int badge = box.Width >= 210 ? 102 : 30;
        brand.Text = badge == 30 ? "⚡" : "Fast Search";
        brand.Bounds = new Rectangle(0, 0, badge, box.Height - 2);
        input.Bounds = new Rectangle(badge, (box.Height - input.PreferredHeight) / 2, Math.Max(40, box.Width - badge - 8), input.PreferredHeight);
        layout.Visible = open;
        if (open)
            layout.Bounds = body;
        ResumeLayout(true);
        header.Invalidate();
    }
    void ShowField(IntPtr w, Rectangle box, string parent, string term)
    {
        if (expanded || box.IsEmpty || parent == null)
            return;
        if (!Visible || explorer != w || scope != parent || anchor != box || seed != term)
        {
            explorer = w;
            scope = parent;
            anchor = box;
            seed = term;
            input.Text = term ?? "";
            Place(box, false);
            if (!Visible)
                Show();
        }
        // HWND_TOP without activation. Never keep the field above unrelated applications.
        Explorer.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x13);
        // Scope the ordinary Explorer shortcuts to the mounted search field.
        if (!useNative.Checked && w != IntPtr.Zero && foregroundHook != IntPtr.Zero && redirect.Checked &&
           w == Explorer.GetForegroundWindow() && w != shortcutOwner)
        {
            ReleaseSearchKeys();
            shortcutOwner = w;
            Explorer.RegisterHotKey(Handle, 2, 0x4002, 0x46);
            Explorer.RegisterHotKey(Handle, 3, 0x4002, 0x45);
        }
    }
    void Expand()
    {
        if (expanded || quitting || !Visible || anchor.IsEmpty)
            return;
        expanded = true;
        if (explorer != IntPtr.Zero)
        {
            try
            {
                string current = Explorer.Scope(explorer);
                if (current == null)
                {
                    Dismiss(true);
                    return;
                }
                scope = current;
            }
            catch (Exception) { Dismiss(true); return; }
        }
        ShowScope();
        Place(anchor, true);
        checkDrives = true;
        input.Focus();
        if (input.Text == seed)
            input.SelectAll();
        Query();
    }
    void Quit()
    {
        quitting = true;
        poll.Stop();
        if (foregroundHook != IntPtr.Zero)
            Explorer.UnhookWinEvent(foregroundHook);
        ReleaseSearchKeys();
        if (registered)
            Explorer.UnregisterHotKey(Handle, 1);
        tray.Dispose();
        engine.Dispose();
        Application.ExitThread();
    }
    void Dismiss(bool restore)
    {
        if (testRoot != null)
        {
            Quit();
            return;
        }
        if (!Visible)
            return;
        expanded = false;
        dismissedWindow = explorer;
        dismissedText = seed;
        Hide();
        engine.Pause();
        if (restore && explorer != IntPtr.Zero)
            Explorer.SetForegroundWindow(explorer);
    }
    async void TickExplorer()
    {
        var w = Explorer.GetForegroundWindow();
        if (!Visible || w != shortcutOwner)
            ReleaseSearchKeys();
        if (w == Handle || expanded || quitting)
            return;
        bool valid = Explorer.IsFolder(w);
        if (valid && !registered)
            registered = Explorer.RegisterHotKey(Handle, 1, 0x4006, 0x20);
        if (!valid && registered)
        {
            Explorer.UnregisterHotKey(Handle, 1);
            registered = false;
        }
        if (Visible && (w != explorer || !redirect.Checked))
            Hide();
        if (!valid || !redirect.Checked || busy)
            return;
        busy = true;
        try
        {
            if (useNative.Checked)
            {
                native.Poll(w, SubmitNative);
                return;
            }
            var scan = await Task.Run(() =>
            {
                var bounds = Explorer.FieldBounds(w);
                var field = Explorer.SearchField(w);
                return new
                {
                    bounds,
                    text = field == null ? null : field.Current.Value
                };
            });
            if (quitting || expanded || Explorer.GetForegroundWindow() != w || !redirect.Checked)
                return;
            if (scan.bounds.IsEmpty)
            {
                Hide();
                return;
            }
            string nativeQuery;
            var parent = Explorer.Resolve(w, out nativeQuery);
            if (parent == null)
            {
                Hide();
                return;
            }
            if (expanded || Explorer.GetForegroundWindow() != w)
                return;
            ShowField(w, scan.bounds, parent, nativeQuery);
            // Keyboard/accessibility focus that bypasses the visible mouse target.
            if (scan.text == null)
            {
                dismissedWindow = IntPtr.Zero;
                return;
            }
            if (w == dismissedWindow && scan.text == dismissedText)
                return;
            input.Text = scan.text;
            seed = scan.text;
            if (Explorer.ActivatePanel(w, Handle))
            {
                Expand();
                input.SelectionStart = input.TextLength;
                input.SelectionLength = 0;
            }
        }
        catch (Exception) { if (!expanded && !quitting && Explorer.GetForegroundWindow() != Handle) Hide(); }
        finally { busy = false; }
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312)
        {
            var w = Explorer.GetForegroundWindow();
            if (Explorer.IsFolder(w))
            {
                if (Visible && explorer == w && redirect.Checked)
                {
                    if (Explorer.ActivatePanel(w, Handle))
                    {
                        Expand();
                        input.SelectAll();
                    }
                }
                else if (m.WParam.ToInt32() == 1)
                    OpenPanel(w);
            }
        }
        base.WndProc(ref m);
    }
    void ShowScope()
    {
        location.Text = scope == "" ? "This PC   /   Local drives" : scope.Replace("&", "&&");
        widen.Visible = testRoot == null && scope != "";
        if (testRoot == null && scope != "")
        {
            var drive = Path.GetPathRoot(scope);
            widen.Text = String.Equals(scope, drive, StringComparison.OrdinalIgnoreCase) ? "This PC" : "All of " + drive;
        }
    }
    void OpenPanel(IntPtr w)
    {
        try
        {
            string nativeQuery = null;
            string next = testRoot ?? (w == IntPtr.Zero ? "" : Explorer.Resolve(w, out nativeQuery));
            if (next == null || (w != IntPtr.Zero && Explorer.GetForegroundWindow() != w))
                throw new InvalidOperationException("No verified Explorer folder");
            var area = Screen.FromHandle(w).WorkingArea;
            var box = w == IntPtr.Zero ? Rectangle.Empty : Explorer.FieldBounds(w);
            if (box.IsEmpty)
                box = new Rectangle(area.Left + Math.Max(0, (area.Width - 760) / 2), area.Top + area.Height / 6, Math.Min(area.Width, 760), 44);
            ShowField(w, box, next, nativeQuery);
            Explorer.ActivatePanel(w, Handle);
            Activate();
            Expand();
        }
        catch (Exception ex) { tray.ShowBalloonTip(2500, "Fast Search", ex.Message, ToolTipIcon.Info); }
    }
    int SubmitNative(string parent, string term) => engine.Search(parent, term, false, true);
    void Query()
    {
        if (!Visible || !expanded)
            return;
        list.Items.Clear();
        status.Text = "Searching…";
        try
        {
            engine.Search(scope, input.Text, fuzzy.Checked, checkDrives);
            checkDrives = false;
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
    void Render(SearchResult r)
    {

        var previous = list.SelectedItems.Count == 0 ? null : (string)list.SelectedItems[0].Tag;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var row in r.Rows)
        {
            string name = row.Name, parent = row.Parent, full = row.FullPath;
            var item = new ListViewItem(new[] { name + (row.Directory ? "  \\" : ""), parent, new[] { "Exact", "Prefix", "Contains", "Fuzzy", "Pattern" }[row.Rank] });
            item.Tag = full;
            list.Items.Add(item);
            if (full == previous)
                item.Selected = true;
        }

        list.EndUpdate();
        status.Text = (r.Scanning > 0 ? "Indexing  ·  " : "") + r.Count.ToString("N0") + " items  ·  " +
            (input.Text.Length == 0 ? "Type a name, *.pdf or ext:rs" : r.Rows.Length + " shown  ·  " + r.Ms + " ms  ·  ↓ select  ·  Enter open  ·  Ctrl+Enter reveal") +
            (r.Unwatched > 0 ? "  ·  Polling fallback" : "");
    }
    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Control && (e.KeyCode == Keys.F || e.KeyCode == Keys.E))
        {
            input.Focus();
            input.SelectAll();
        }
        else if (e.KeyCode == Keys.Escape)
            Dismiss(true);
        else if (e.KeyCode == Keys.Enter)
        {
            if (list.SelectedItems.Count > 0)
                OpenItem(e.Control);
            else if (list.Items.Count > 0)
            {
                list.Items[0].Selected = true;
                if (e.Control)
                    OpenItem(true);
            }
        }
        else if ((e.KeyCode == Keys.Down || e.KeyCode == Keys.Up) && list.Items.Count > 0)
        {
            int n = list.SelectedIndices.Count == 0 ? -1 : list.SelectedIndices[0];
            n = Math.Max(0, Math.Min(list.Items.Count - 1, n + (e.KeyCode == Keys.Down ? 1 : -1)));
            list.Items[n].Selected = true;
            list.Items[n].EnsureVisible();
        }
        else
            return;
        e.SuppressKeyPress = true;
    }
    void OpenItem(bool reveal)
    {
        if (list.SelectedItems.Count == 0)
            return;
        string path = (string)list.SelectedItems[0].Tag;
        try
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new IOException("Item is no longer accessible");
            if (reveal)
                Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "/select,\"" + path + "\"");
            else
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            Dismiss(false);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}
