using System;
using System.IO;
using System.Text;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace FastSearch;

internal static class Explorer
{
    internal delegate void ForegroundHandler(IntPtr hook, uint kind, IntPtr hwnd, int objectId, int child, uint thread, uint time);
    [DllImport("user32.dll")] internal static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr dll, ForegroundHandler callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] internal static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr w);
    internal static Rectangle FieldBounds(IntPtr w)
    {
        if (!IsFolder(w) || IsIconic(w))
            return Rectangle.Empty;
        var root = AutomationElement.FromHandle(w);
        var box = root.FindFirst(TreeScope.Descendants, new PropertyCondition(
            AutomationElement.AutomationIdProperty, "FileExplorerSearchBox"));
        if (box == null || box.Current.IsOffscreen)
            return Rectangle.Empty;
        var b = box.Current.BoundingRectangle;
        RectangleEdges frame;
        if (b.IsEmpty || b.Width < 92 || b.Height < 20 || !GetWindowRect(w, out frame) ||
           b.Left < frame.Left || b.Right > frame.Right || b.Top < frame.Top || b.Bottom > frame.Bottom)
            return Rectangle.Empty;
        return Rectangle.FromLTRB((int)b.Left, (int)b.Top, (int)Math.Ceiling(b.Right), (int)Math.Ceiling(b.Bottom));
    }
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr w);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr w, out RectangleEdges r);
    [DllImport("user32.dll")] internal static extern bool RegisterHotKey(IntPtr w, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] internal static extern bool UnregisterHotKey(IntPtr w, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr w, StringBuilder b, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr w, StringBuilder b, int n);
    internal static string WindowTitle(IntPtr w)
    {
        var title = new StringBuilder(1024);
        GetWindowText(w, title, title.Capacity);
        return title.ToString();
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr w);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr w, out int pid);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint current, uint other, bool attach);
    internal static bool ActivatePanel(IntPtr owner, IntPtr panel)
    {
        if (GetForegroundWindow() == panel)
            return true;
        if (owner == IntPtr.Zero)
            return SetForegroundWindow(panel);
        if (GetForegroundWindow() != owner)
            return false;
        int pid;
        uint current = GetCurrentThreadId(), other = GetWindowThreadProcessId(owner, out pid);
        bool linked = AttachThreadInput(current, other, true);
        try
        {
            if (GetForegroundWindow() == owner)
                SetForegroundWindow(panel);
        }
        finally { if (linked) AttachThreadInput(current, other, false); }
        return GetForegroundWindow() == panel;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct RectangleEdges
    {
        public int Left, Top, Right, Bottom;
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid service, ref Guid iid, out IntPtr result);
    }
    [ComImport, Guid("00000114-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IOleWindow
    {
        void GetWindow(out IntPtr window);
    }

    internal static bool IsFolder(IntPtr w)
    {
        var name = new StringBuilder(64);
        GetClassName(w, name, 64);
        return name.ToString() == "CabinetWClass";
    }

    // Several ShellWindows can share one HWND on Windows 11.
    static bool Active(object item, IntPtr tab)
    {
        var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        var iid = typeof(IOleWindow).GUID;
        IntPtr p;
        if (((IServiceProvider)item).QueryService(ref service, ref iid, out p) != 0 || p == IntPtr.Zero)
            return false;
        try
        {
            IntPtr actual;
            ((IOleWindow)Marshal.GetObjectForIUnknown(p)).GetWindow(out actual);
            return actual == tab;
        }
        finally { Marshal.Release(p); }
    }

    internal static string Scope(IntPtr w)
    {
        string ignored;
        return Resolve(w, out ignored);
    }
    internal static IntPtr TabWindow(IntPtr w)
    {
        IntPtr tab = IntPtr.Zero;
        while ((tab = FindWindowEx(w, tab, "ShellTabWindowClass", null)) != IntPtr.Zero && !IsWindowVisible(tab))
        {
        }
        return tab;
    }
    internal static string Resolve(IntPtr w, out string nativeQuery)
    {
        nativeQuery = null;
        IntPtr tab = TabWindow(w);
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        dynamic windows = shell.Windows();
        try
        {
            string result = null;
            int matches = 0;
            for (int i = 0; i < windows.Count; i++)
            {
                dynamic item = windows.Item(i);
                if (item == null)
                    continue;
                try
                {
                    if ((long)item.HWND != w.ToInt64())
                        continue;
                    if (tab != IntPtr.Zero && !Active((object)item, tab))
                        continue;
                    matches++;
                    string path = item.Document.Folder.Self.Path;
                    if (String.Equals(path, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", StringComparison.OrdinalIgnoreCase))
                        result = "";
                    else if (path != null && path.Length >= 3 && path[1] == ':' && path[2] == '\\' && Directory.Exists(path))
                        result = path;
                    // Windows 11 exposes a completed This PC search as a virtual path.
                    // Do not infer all drives from an arbitrary search folder name.
                    else if (path != null && path.StartsWith("Search Results in This PC&", StringComparison.OrdinalIgnoreCase))
                    {
                        nativeQuery = path.Substring(path.IndexOf('&') + 1);
                        result = "";
                    }
                }
                catch (COMException)
                {
                    // Another Explorer tab can disappear during ShellWindows enumeration.
                }
                finally { Marshal.ReleaseComObject(item); }
            }
            return matches == 1 ? result : null;
        }
        finally { Marshal.ReleaseComObject(windows); Marshal.ReleaseComObject(shell); }
    }

    // Return the provider only after verifying the edit belongs to this Explorer search box.
    internal static ValuePattern SearchField(IntPtr w)
    {
        int pid;
        GetWindowThreadProcessId(w, out pid);
        var field = AutomationElement.FocusedElement;
        if (field == null || field.Current.ProcessId != pid || field.Current.ControlType != ControlType.Edit)
            return null;
        var node = field;
        bool search = false;
        for (int i = 0; i < 12 && node != null; i++, node = TreeWalker.RawViewWalker.GetParent(node))
        {
            var info = node.Current;
            if (info.AutomationId == "FileExplorerSearchBox" || info.AutomationId == "SearchBox" || info.AutomationId == "SearchTextBox" ||
               info.ClassName == "SearchBox" || info.ClassName == "SearchEditBox" || info.ClassName == "UniversalSearchBand")
                search = true;
            if (info.NativeWindowHandle == w.ToInt32())
            {
                object value;
                return search && field.TryGetCurrentPattern(ValuePattern.Pattern, out value) ? (ValuePattern)value : null;
            }
        }
        return null;
    }
}
