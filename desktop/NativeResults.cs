using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace FastSearch;

internal sealed class NativeResults
{
    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Provider
    {
        void QueryService(ref Guid service, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out Browser browser);
    }
    // Unused slots preserve the exact IShellBrowser vtable order up to QueryActiveShellView.
    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Browser
    {
        void GetWindow(out IntPtr w); void Help(); void InsertMenus(); void SetMenu(); void RemoveMenus(); void SetStatus(); void Modeless();
        void Translate(); void Browse(); void Stream(); void GetControl(); void ControlMessage();
        void QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }
    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface FolderView
    {
        void Mode(); void SetMode(); void GetFolder(ref Guid iid, out IntPtr folder);
    }
    [ComImport, Guid("96e5ae6d-6ae1-4b1c-900c-c6480eaa8828"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Results
    {
        void AddItem(IntPtr item); void AddIDList(IntPtr pidl, out IntPtr added); void RemoveItem(IntPtr item); void RemoveIDList(IntPtr pidl); void RemoveAll();
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);
    const string ResultsId = "::{2965E715-EB66-4719-B53F-1672673BBEFA}";
    const string ComputerId = "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}";
    const string Prefix = "Search Results in ";
    class Origin
    {
        public string scope, name, previous, initialTerm;
    }
    readonly Dictionary<IntPtr, Origin> origins = new Dictionary<IntPtr, Origin>();
    IntPtr destination;
    string searchPath, submittedTerm;
    bool navigated;
    SearchHit[] pending;
    readonly HashSet<string> shown = new HashSet<string>(StringComparer.Ordinal);
    int generation;
    public void Reset()
    {
        origins.Clear();
        ResetQuery();
    }
    void ResetQuery()
    {
        destination = IntPtr.Zero;
        searchPath = null;
        submittedTerm = null;
        pending = null;
        generation = 0;
        navigated = false;
        shown.Clear();
    }
    public void Receive(int id, SearchHit[] rows, int scanning)
    {
        if (id != generation || destination == IntPtr.Zero)
            return;
        if (rows.Length != 0 || scanning == 0)
            pending = rows;
    }
    static bool Supported(string term)
    {
        return term.Length > 0 && term.Length <= 256 && !term.Contains(":") && !term.Contains("\"");
    }
    // An in-place search filters the current Shell items without navigating.
    // Its committed query appears in the active tab's title, not its folder path.
    void PollResults(IntPtr window, IntPtr handle, Browser browser, Origin origin, string name, Func<string, string, int> submit)
    {
        if (origin.initialTerm == null || origin.scope == null || origin.previous == null)
            return;
        string title = Explorer.WindowTitle(window);
        const string suffix = " - File Explorer";
        if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            title = title.Substring(0, title.Length - suffix.Length);
        string marker = " - " + name;
        string term;
        if (title.Equals(name, StringComparison.OrdinalIgnoreCase))
            term = origin.initialTerm;
        else if (title.EndsWith(marker, StringComparison.OrdinalIgnoreCase))
            term = title.Substring(0, title.Length - marker.Length).Trim();
        else
            return;
        if (!Supported(term) || Explorer.TabWindow(window) != handle || Explorer.GetForegroundWindow() != window)
            return;
        if (destination != handle || submittedTerm != term)
        {
            int request = submit(origin.scope, term);
            generation = request;
            pending = null;
            destination = handle;
            searchPath = origin.previous;
            submittedTerm = term;
            navigated = true;
            // Remove stale items even when the new keyword has no matches.
            Fill(browser, Array.Empty<SearchHit>());
        }
        if (pending != null)
        {
            Fill(browser, pending);
            pending = null;
        }
    }
    static Browser GetBrowser(object tab)
    {
        var service = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        var iid = typeof(Browser).GUID;
        Browser browser;
        ((Provider)tab).QueryService(ref service, ref iid, out browser);
        return browser;
    }
    void Fill(Browser browser, SearchHit[] rows)
    {
        // Directory notifications outside the query must not reset selection or scroll.
        var paths = new List<string>();
        foreach (var row in rows)
            paths.Add(row.FullPath);
        if (shown.SetEquals(paths))
            return;
        object view;
        browser.QueryActiveShellView(out view);
        IntPtr folder;
        var iid = typeof(Results).GUID;
        ((FolderView)view).GetFolder(ref iid, out folder);
        try
        {
            var results = (Results)Marshal.GetObjectForIUnknown(folder);
            iid = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
            if (!shown.IsSubsetOf(paths))
            {
                results.RemoveAll();
                shown.Clear();
            }
            foreach (string path in paths)
            {
                if (shown.Contains(path))
                    continue;
                IntPtr item;
                try
                {
                    SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out item);
                    try
                    {
                        results.AddItem(item);
                        shown.Add(path);
                    }
                    finally { Marshal.Release(item); }
                }
                catch (COMException) { }
                catch (IOException) { }
            }
        }
        finally { Marshal.Release(folder); }
    }
    public void Poll(IntPtr window, Func<string, string, int> submit)
    {
        var active = Explorer.TabWindow(window);
        if (active == IntPtr.Zero)
            return;
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
        dynamic windows = shell.Windows();
        try
        {
            for (int i = 0; i < windows.Count; i++)
            {
                dynamic tab = windows.Item(i);
                if (tab == null)
                    continue;
                try
                {
                    if ((long)tab.HWND != window.ToInt64())
                        continue;
                    var browser = GetBrowser((object)tab);
                    IntPtr handle;
                    browser.GetWindow(out handle);
                    if (handle != active)
                        continue;
                    string path = tab.Document.Folder.Self.Path;
                    if (String.IsNullOrEmpty(path))
                        return;
                    Origin origin;
                    if (path.Equals(ResultsId, StringComparison.OrdinalIgnoreCase))
                    {
                        if (origins.TryGetValue(handle, out origin))
                            PollResults(window, handle, browser, origin, (string)tab.Document.Folder.Self.Name, submit);
                        return;
                    }
                    if (!origins.TryGetValue(handle, out origin))
                    {
                        if (origins.Count > 128)
                            origins.Clear();
                        origins[handle] = origin = new Origin();
                    }
                    if (!path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        if (handle == destination)
                            ResetQuery();
                        origin.previous = null;
                        origin.initialTerm = null;
                        origin.scope = path.Equals(ComputerId, StringComparison.OrdinalIgnoreCase) ? "" :
                            (path.Length >= 3 && path[1] == ':' && path[2] == '\\' ? path : null);
                        origin.name = origin.scope == null ? null : (string)tab.Document.Folder.Self.Name;
                        return;
                    }
                    string heading = Prefix + "This PC&";
                    string parent = "";
                    if (!path.StartsWith(heading, StringComparison.OrdinalIgnoreCase))
                    {
                        if (origin.scope == null)
                            return;
                        parent = origin.scope;
                        heading = Prefix + origin.name + "&";
                        if (!path.StartsWith(heading, StringComparison.OrdinalIgnoreCase))
                        {
                            heading = Prefix + "Results Folder&";
                            if (!path.StartsWith(heading, StringComparison.OrdinalIgnoreCase))
                                return;
                        }
                    }
                    string term = path.Substring(heading.Length).Trim();
                    if (!Supported(term))
                        return;
                    if (destination != handle || searchPath != path)
                    {
                        if (origin.previous == path)
                            return; // Back must not redirect forever.
                        ResetQuery();
                        generation = submit(parent, term);
                        submittedTerm = term;
                        destination = handle;
                        searchPath = path;
                        origin.scope = parent;
                    }
                    if (!navigated && pending != null && pending.Length > 0 && Explorer.GetForegroundWindow() == window &&
                        Explorer.TabWindow(window) == handle && (string)tab.Document.Folder.Self.Path == path)
                    {
                        tab.Navigate2("shell:" + ResultsId);
                        navigated = true;
                        origin.previous = path;
                        origin.initialTerm = term;
                    }
                    return;
                }
                catch (COMException) { /* Navigation can invalidate a ShellWindows entry. */ }
                finally { Marshal.ReleaseComObject(tab); }
            }
        }
        finally { Marshal.ReleaseComObject(windows); Marshal.ReleaseComObject(shell); }
    }
}
