using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace TempCleaner;

// One elevated scan, one immutable plan, at most one approval. Only category IDs and
// indices within that scan travel from the UI to the worker. No user-supplied paths.
internal sealed class SystemSession : IDisposable
{
    private readonly NamedPipeServerStream pipe;
    private readonly Process? worker;
    private string[] entries = [];
    private const int MaxPreview = 256 * 1024 * 1024;
    private sealed record Category(TargetResult Result, PreviewFile[] Files, PreviewFile[] Folders);
    private sealed record Reply(Category[]? Preview = null, CleanupResult? Result = null,
        CleanupProgress? Progress = null, string? Failure = null);

    internal SystemSession(NamedPipeServerStream pipe, Process? worker = null)
    {
        this.pipe = pipe;
        this.worker = worker;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out uint pid);

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out uint pid);

    internal static Task<SystemSession> StartAsync(CancellationToken token)
    {
        var id = Guid.NewGuid();
        return ConnectAsync(id, new ProcessStartInfo(Environment.ProcessPath!, $"--system-scan {id:N} {Environment.ProcessId}")
        {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory
        }, token);
    }

    internal static async Task<SystemSession> ConnectAsync(Guid id, ProcessStartInfo start, CancellationToken token)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        var pipe = NamedPipeServerStreamAcl.Create("TempCleaner-" + id.ToString("N"), PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, acl);
        Process? child = null;
        try
        {
            child = Process.Start(start) ?? throw new IOException("Could not start system scan.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var connected = pipe.WaitForConnectionAsync(timeout.Token);
            var exited = child.WaitForExitAsync(timeout.Token);
            if (await Task.WhenAny(connected, exited) == exited && !token.IsCancellationRequested)
                throw new IOException("System scan could not connect. Use the same Windows account.");
            try { await connected; }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                throw new IOException("System scan connection timed out.");
            }
            await timeout.CancelAsync();
            if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) || pid != child.Id || child.HasExited)
                throw new IOException("System scan identity check failed.");
            return new(pipe, child);
        }
        catch
        {
            pipe.Dispose();
            child?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        pipe.Dispose();
        worker?.Dispose();
    }

    internal static int RunWorker(string[] args)
    {
        if (args.Length != 3 || !Guid.TryParseExact(args[1], "N", out var id) ||
            !int.TryParse(args[2], out int parentId) || parentId <= 0 || !CleanupCatalog.IsAdministrator()) return 1;
        return RunConnected(id, parentId, stream => ServeAsync(stream, CleanupCatalog.GetTargets(true), ProtectionPolicy.FilePath));
    }

    internal static int RunConnected(Guid id, int parentId, Func<Stream, Task> serve)
    {
        try
        {
            using var current = Process.GetCurrentProcess();
            using var parent = Process.GetProcessById(parentId);
            if (!string.Equals(parent.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase) ||
                parent.SessionId != current.SessionId) return 1;
            using var client = new NamedPipeClientStream(".", "TempCleaner-" + id.ToString("N"),
                PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
            client.Connect(5000);
            if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out uint pid) || pid != parentId || parent.HasExited)
                return 1;
            serve(client).GetAwaiter().GetResult();
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
            OperationCanceledException or TimeoutException or InvalidOperationException or ArgumentException or JsonException)
        {
            return 1;
        }
    }

    // Only the worker owns the file handles' identity snapshots. A disconnected
    // window cancels work, and an abandoned preview expires without deleting anything.
    internal static async Task ServeAsync(Stream stream, IReadOnlyList<CleanupTarget> catalog, string policyPath)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = lifetime.Token;
        string[] ids = await Read<string[]>(stream, 1024, token);
        var selected = catalog.Where(t => ids.Contains(t.Id)).ToArray();
        if (selected.Length == 0 || selected.Length != ids.Length) throw new IOException("Unknown system category.");
        lifetime.CancelAfter(TimeSpan.FromMinutes(30));
        var engine = new CleanupEngine();
        var progress = new Relay(stream);
        var decision = Read<int[]>(stream, 32 * 1024 * 1024, token);
        using var cancel = new CancellationTokenSource();
        var scan = Task.Run(() => engine.Analyze(selected, cancel.Token, progress));
        if (await Task.WhenAny(scan, decision) != scan)
        {
            cancel.Cancel();
            await scan;
            return;
        }
        var original = await scan;
        var preview = original.Targets.Select(t => new Category(t.Result(), t.Files.Select(f => f.Info).ToArray(),
            t.Folders.Select(f => f.Info).ToArray())).ToArray();
        Write(stream, new Reply(Preview: preview));
        var indices = await decision;
        lifetime.CancelAfter(TimeSpan.FromMinutes(30));
        token.ThrowIfCancellationRequested();
        var approved = SelectEntries(original, indices);
        if (!approved.CanClean || approved.ProtectedEntries(ProtectionPolicy.Load(policyPath), DateTime.UtcNow).Count != 0)
        {
            Write(stream, new Reply(Failure: "File protection changed. Scan again."));
            return;
        }
        var stop = stream.ReadAsync(new byte[1].AsMemory(), token).AsTask();
        var clean = Task.Run(() => engine.Clean(approved, cancel.Token, progress));
        if (await Task.WhenAny(stop, clean) == stop) cancel.Cancel();
        Write(stream, new Reply(Result: await clean));
        lifetime.Cancel();
    }

    internal static CleanupPlan SelectEntries(CleanupPlan original, int[] indices)
    {
        var selected = new HashSet<int>(indices);
        if (selected.Count != indices.Length || selected.Count == 0) throw new IOException("Invalid selection.");
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        int index = 0;
        foreach (var entry in original.Entries)
            if (!selected.Remove(index++)) excluded.Add(entry.Path);
        if (selected.Count != 0) throw new IOException("Unknown entry.");
        return original.ExcludingFiles(excluded);
    }

    internal async Task<CleanupPlan> AnalyzeAsync(CleanupTarget[] targets, IProgress<CleanupProgress> progress, CancellationToken token)
    {
        Write(pipe, targets.Select(t => t.Id).ToArray());
        var reply = await Receive(pipe, progress, token);
        var view = RestorePreview(targets, reply.Preview ?? throw new IOException("Missing preview."));
        entries = view.Entries.Select(e => e.Path).ToArray();
        return view;
    }

    internal async Task<CleanupResult> CleanAsync(CleanupPlan approved, IProgress<CleanupProgress> progress, CancellationToken token)
    {
        var keep = approved.Entries.Select(e => e.Path).ToHashSet(StringComparer.Ordinal);
        var indices = Enumerable.Range(0, entries.Length).Where(i => keep.Contains(entries[i])).ToArray();
        if (!approved.PreviewOnly || indices.Length != keep.Count) throw new IOException("Invalid preview.");
        token.ThrowIfCancellationRequested();
        Write(pipe, indices);
        using var registration = token.Register(() =>
        {
            try { pipe.WriteByte(1); }
            catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        });
        var reply = await Receive(pipe, progress, CancellationToken.None);
        return reply.Result ?? throw new IOException("Missing cleanup result.");
    }

    private static CleanupPlan RestorePreview(CleanupTarget[] targets, Category[] categories)
    {
        var plans = new List<TargetPlan>();
        foreach (var category in categories)
        {
            var r = category.Result;
            var t = new TargetPlan(targets.Single(item => item.Id == r.Id)) { Missing = r.Missing, Bytes = r.Bytes };
            t.Diagnostics = new CleanupDiagnostics(r);
            t.Files.AddRange(category.Files.Select(f => new CleanupEntry(f, null)));
            t.Folders.AddRange(category.Folders.Select(f => new CleanupEntry(f, null)));
            plans.Add(t);
        }
        return new(plans, previewOnly: true);
    }

    private sealed class Relay(Stream stream) : IProgress<CleanupProgress>
    {
        public void Report(CleanupProgress value) => Write(stream, new Reply(Progress: value));
    }

    private static async Task<Reply> Receive(Stream pipe, IProgress<CleanupProgress> progress, CancellationToken token)
    {
        while (true)
        {
            var message = await Read<Reply>(pipe, MaxPreview, token);
            if (message.Failure != null) throw new IOException(message.Failure);
            if (message.Progress == null) return message;
            progress.Report(message.Progress);
        }
    }

    private static void Write<T>(Stream stream, T value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > MaxPreview) throw new IOException("Scan is too large. Select fewer categories.");
        stream.Write(BitConverter.GetBytes(bytes.Length));
        stream.Write(bytes);
    }

    private static async Task<T> Read<T>(Stream stream, int limit, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        int size = BitConverter.ToInt32(header);
        if (size <= 0 || size > limit) throw new IOException("Invalid system scan response.");
        var buffer = new byte[size];
        await stream.ReadExactlyAsync(buffer, token);
        try { return JsonSerializer.Deserialize<T>(buffer) ?? throw new IOException("Empty system scan response."); }
        catch (JsonException ex) { throw new IOException("Invalid system scan response.", ex); }
    }
}
