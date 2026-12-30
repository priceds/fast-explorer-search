using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows.Forms;

namespace FastSearch;

internal sealed record SearchHit(string Name, string Parent, bool Directory, int Rank)
{
    public string FullPath => Path.Combine(Parent, Name);
}

internal sealed record SearchResult(int Id, int Scanning, int Unwatched, long Count, long Ms, SearchHit[] Rows);

// Only the UI thread owns the worker lifetime. Output callbacks can outlive a rebuild.
internal sealed class IndexClient(Control dispatcher, string testRoot) : IDisposable
{
    private Process worker;
    private StreamWriter pipe;
    private string[] roots = [];
    private int sequence;

    public event Action<SearchResult> Received;
    public event Action<string> Failed;

    private static bool Online(DriveInfo drive)
    {
        try
        {
            return drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public int Search(string scope, string text, bool fuzzy, bool refreshDrives)
    {
        if (refreshDrives || worker is null || worker.HasExited)
        {
            string[] drives = testRoot != null ? [testRoot] :
                DriveInfo.GetDrives().Where(Online).Select(d => d.Name).ToArray();
            if (drives.Length == 0 || (scope.Length != 0 && testRoot == null &&
                !drives.Contains(Path.GetPathRoot(scope), StringComparer.OrdinalIgnoreCase)))
                throw new IOException("This location is outside the local index.");
            if (worker is null || worker.HasExited || !roots.SequenceEqual(drives))
                Start(drives);
        }

        if (sequence == int.MaxValue)
            sequence = 0;
        var id = ++sequence;
        pipe.WriteLine(JsonSerializer.Serialize(new object[] { id, scope, text, fuzzy }));
        return id;
    }

    public void Pause()
    {
        if (pipe is null)
            return;
        try
        {
            pipe.WriteLine("[0,\"\",\"\",false]");
        }
        catch (IOException) { Stop(); }
    }

    private void Start(string[] drives)
    {
        Stop();
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "fast-index.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var drive in drives)
            info.ArgumentList.Add(drive);

        var process = new Process { StartInfo = info };
        process.OutputDataReceived += (_, args) =>
        {
            try
            {
                dispatcher.BeginInvoke((Action)(() =>
                {
                    if (process != worker)
                        return;
                    if (args.Data == null)
                    {
                        Stop();
                        Failed?.Invoke("Search engine stopped. Enter another query to restart.");
                        return;
                    }
                    try
                    {
                        var result = JsonSerializer.Deserialize<SearchResult>(args.Data, JsonSerializerOptions.Web);
                        if (result?.Id == sequence && result.Rows != null)
                            Received?.Invoke(result);
                    }
                    catch (JsonException) { Failed?.Invoke("Invalid response from the search engine."); }
                }));
            }
            catch (InvalidOperationException) { /* The UI has closed. */ }
        };
        worker = process;
        try
        {
            process.Start();
            pipe = process.StandardInput;
            pipe.AutoFlush = true;
            roots = drives;
            process.BeginOutputReadLine();
        }
        catch { Stop(); throw; }
    }

    public void Stop()
    {
        var old = worker;
        worker = null;
        try
        {
            pipe?.Dispose();
        }
        catch (IOException) { /* Worker already disconnected. */ }
        pipe = null;
        old?.Dispose();
    }

    public void Dispose() => Stop();
}
