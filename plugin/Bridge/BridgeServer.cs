using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace C3dMcpBridge;

/// <summary>
/// Localhost-only, newline-delimited JSON protocol.
///   request : {"id":"..","token":"..","method":"list_layers","params":{...}}
///   response: {"id":"..","ok":true,"result":{...}}  or  {"id":"..","ok":false,"error":".."}
/// The port is chosen by the OS and, together with a random per-session token, written to
/// %LOCALAPPDATA%\C3dMcpBridge\bridge.json. The MCP server reads that file on every call, so no
/// configuration is needed and other local users/processes without access to the file cannot call in.
/// </summary>
internal static class BridgeServer
{
    // How long a request may WAIT for Civil 3D's main thread (busy with a command, dialog or regen). Once a handler
    // has started it is never abandoned, so this is not a limit on how long an edit or the permission dialog may take.
    private static readonly TimeSpan QueueTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PingWait = TimeSpan.FromSeconds(2);
    private const int MaxRequestChars = 4 * 1024 * 1024;                       // 4 MB per request line (large edit batches)
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);   // a started request line must finish in 30 s
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(5);    // idle connections cannot hold a slot indefinitely
    private const int MaxConnections = 16;
    private static int _connections;

    private static TcpListener? _listener;
    private static CancellationTokenSource? _cts;
    private static string _token = "";

    public static int Port => _listener?.LocalEndpoint is IPEndPoint ep ? ep.Port : 0;
    public static Guid SessionId { get; private set; }

    private static string BridgeFile => Path.Combine(BridgeInfo.DataFolder, "bridge.json");

    public static void Start()
    {
        if (_listener != null) return;

        _token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        SessionId = Guid.NewGuid();
        var started = new TcpListener(IPAddress.Loopback, 0);   // 127.0.0.1 only, never 0.0.0.0
        started.Start();   // throws before _listener is set, so a later Start() can try again
        _listener = started;
        _cts = new CancellationTokenSource();

        // Every instance announces itself in bridge-<pid>.json. Only one is the MCP target (bridge.json): a second
        // Civil 3D started while another is running does NOT take over silently; MCPSTATUS in it switches explicitly.
        WriteInstanceFile();
        var owner = TargetInstance();
        if (owner == null || owner.Value.pid == Environment.ProcessId) WriteBridgeFile();

        var ct = _cts.Token;
        _ = Task.Run(() => AcceptLoop(started, ct));

        // Keep this instance reachable for as long as Civil 3D is open, without MCPSTATUS: see Watch().
        _watchdog = new System.Threading.Timer(_ => Watch(), null, WatchInterval, WatchInterval);
    }

    // ---- Self-healing target registration -------------------------------------------------------------------------
    // bridge.json can go missing or go stale while this Civil 3D is still running: an earlier Civil 3D that crashed or
    // hung on exit (its acad.exe still alive, its listener gone), a fast restart racing the old process's hand-over, or
    // the data folder being cleaned. Before this watchdog, each of those left MCP clients with "Civil 3D is not
    // reachable" until MCPSTATUS was typed. Every few seconds, on a timer thread (file and socket work only, never the
    // AutoCAD API), the instance claims the target when nobody healthy holds it. It never takes over from another live
    // instance that still answers, so a second Civil 3D stays idle until MCPSTATUS is run in it, as before.
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(3);
    private const int ProbeTimeoutMs = 1000;
    private const int FailedProbesBeforeTakeover = 2;   // ~6 s of a silent target before this instance takes over
    private static System.Threading.Timer? _watchdog;
    private static int _watching;
    private static int _failedProbes;

    /// <summary>When the watchdog last (re)claimed bridge.json for this instance; null if it never had to.</summary>
    public static DateTime? LastAutoClaimUtc { get; private set; }

    private static void Watch()
    {
        if (_listener == null || Interlocked.Exchange(ref _watching, 1) == 1) return;
        try
        {
            if (!File.Exists(InstanceFile(Environment.ProcessId))) WriteInstanceFile();
            if (BridgeFileIsMine()) { _failedProbes = 0; return; }

            var target = File.Exists(BridgeFile) ? ReadTarget(BridgeFile) : null;
            bool claim;
            if (target == null || !Alive(target.Value.pid)) claim = true;        // missing, unreadable or dead owner
            else if (Answers(target.Value.port)) { _failedProbes = 0; claim = false; }   // healthy instance: leave it
            else claim = ++_failedProbes >= FailedProbesBeforeTakeover;          // live process, dead listener

            if (claim)
            {
                WriteBridgeFile();
                _failedProbes = 0;
                LastAutoClaimUtc = DateTime.UtcNow;
            }
        }
        catch { /* best effort; the next tick tries again */ }
        finally { Interlocked.Exchange(ref _watching, 0); }
    }

    private static (int pid, int port)? ReadTarget(string file)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(file));
            var r = d.RootElement;
            return (r.GetProperty("pid").GetInt32(), r.TryGetProperty("port", out var p) ? p.GetInt32() : 0);
        }
        catch { return null; }
    }

    /// <summary>Does something accept connections on 127.0.0.1:port? The bridge treats an empty connection as idle.</summary>
    private static bool Answers(int port)
    {
        if (port is < 1 or > 65535) return false;
        try
        {
            using var probe = new TcpClient();
            var connect = probe.ConnectAsync(IPAddress.Loopback, port);
            return connect.Wait(ProbeTimeoutMs) && probe.Connected;
        }
        catch { return false; }
    }

    /// <summary>False when another running Civil 3D instance is the MCP target.</summary>
    public static bool IsTarget => BridgeFileIsMine();
    private static readonly DateTime StartedUtc = DateTime.UtcNow;
    private static string InstanceFile(int pid) => Path.Combine(BridgeInfo.DataFolder, $"bridge-{pid}.json");

    private static string ConnectionJson() => JsonSerializer.Serialize(new
    {
        port = Port,
        token = _token,
        session_id = SessionId,
        pid = Environment.ProcessId,
        startedUtc = StartedUtc
    });

    /// <summary>Publishes this Civil 3D instance as the target for MCP clients.</summary>
    public static void WriteBridgeFile()
    {
        if (_listener == null) return;
        WriteAtomically(BridgeFile, ConnectionJson());
    }

    private static void WriteInstanceFile()
    {
        if (_listener == null) return;   // the watchdog may tick once more while Stop() runs
        WriteAtomically(InstanceFile(Environment.ProcessId), ConnectionJson());
    }

    /// <summary>The MCP server reads bridge.json on every call: never let it see a half-written file.</summary>
    private static void WriteAtomically(string file, string text)
    {
        Directory.CreateDirectory(BridgeInfo.DataFolder);
        string temp = file + "." + Environment.ProcessId + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
        try
        {
            File.WriteAllText(temp, text);
#if NETFRAMEWORK
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
#else
            File.Move(temp, file, overwrite: true);
#endif
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* best effort */ }
        }
    }

    private static bool Alive(int pid)
    {
        try
        {
            using var pr = System.Diagnostics.Process.GetProcessById(pid);
            if (pr.HasExited) return false;
            // Guard against Windows PID reuse after a crash: only treat another AutoCAD / Civil 3D process as alive.
            return string.Equals(pr.ProcessName, "acad", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private static (int pid, string session)? ReadInfo(string file)
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(file));
            var r = d.RootElement;
            return (r.GetProperty("pid").GetInt32(), r.TryGetProperty("session_id", out var s) ? s.ToString() : "");
        }
        catch { return null; }
    }

    /// <summary>The instance named in bridge.json, if that process is still running.</summary>
    private static (int pid, string session)? TargetInstance()
    {
        if (!File.Exists(BridgeFile)) return null;
        var info = ReadInfo(BridgeFile);
        return info != null && Alive(info.Value.pid) ? info : null;
    }

    /// <summary>Other running Civil 3D instances with the bridge loaded (stale files of closed ones are removed).</summary>
    public static List<object> OtherInstances()
    {
        var list = new List<object>();
        try
        {
            var target = TargetInstance();
            foreach (var f in Directory.GetFiles(BridgeInfo.DataFolder, "bridge-*.json"))
            {
                var info = ReadInfo(f);
                if (info == null || !Alive(info.Value.pid)) { try { File.Delete(f); } catch { } continue; }
                if (info.Value.pid == Environment.ProcessId) continue;
                list.Add(new { pid = info.Value.pid, session_id = info.Value.session, isTarget = target?.pid == info.Value.pid });
            }
        }
        catch { /* best effort */ }
        return list;
    }

    private static bool BridgeFileIsMine()
    {
        try
        {
            using var d = JsonDocument.Parse(File.ReadAllText(BridgeFile));
            return d.RootElement.TryGetProperty("pid", out var p) && p.GetInt32() == Environment.ProcessId;
        }
        catch { return false; }
    }

    public static void Stop()
    {
        try { _watchdog?.Dispose(); } catch { /* shutting down */ }
        _watchdog = null;
        var listener = _listener;
        _listener = null;   // first: the accept loop reads this to tell a shutdown from a failed accept
        try { _cts?.Cancel(); } catch { /* shutting down */ }
        try { listener?.Stop(); } catch { /* shutting down */ }
        // _cts is not disposed: connection handlers still hold its token until they notice the cancellation.
        try { File.Delete(InstanceFile(Environment.ProcessId)); } catch { /* best effort */ }
        try
        {
            if (File.Exists(BridgeFile) && BridgeFileIsMine())
            {
                File.Delete(BridgeFile);
                // hand the target to another running instance, if there is one
                foreach (var f in Directory.GetFiles(BridgeInfo.DataFolder, "bridge-*.json"))
                    if (ReadInfo(f) is { } info && Alive(info.pid)) { WriteAtomically(BridgeFile, File.ReadAllText(f)); break; }
            }
        }
        catch { /* best effort */ }
    }

    public static string Describe() => _listener == null
        ? "Civil 3D MCP bridge: not running."
        : $"Civil 3D MCP bridge v{BridgeInfo.Version} listening on 127.0.0.1:{Port} (" +
          $"UI context: {(MainThread.HasUiContext ? "yes" : "NO")}; editing: {(WriteGate.Granted ? "allowed for the active drawing" : "not allowed yet")}). " +
          (_acceptError is string failing ? $"WARNING: the listener is failing to accept connections: {failing}. " : "") +
          (IsTarget ? $"This instance is the MCP target. Connection details: {BridgeFile}" +
                      (LastAutoClaimUtc is DateTime t ? $" (re-registered automatically at {t.ToLocalTime():HH:mm:ss})." : "")
                    : $"Another Civil 3D instance (pid {TargetInstance()?.pid}) is the MCP target; run MCPSTATUS here to make this one the target.");

    /// <summary>Why the last accept failed (shown by MCPSTATUS); null while the listener is healthy.</summary>
    private static volatile string? _acceptError;

    private static async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
                failures = 0;
                _acceptError = null;
            }
            catch (Exception ex)
            {
                // Shutdown: the token is cancelled, or Stop() cleared and stopped the listener.
                if (ct.IsCancellationRequested || !ReferenceEquals(_listener, listener)) break;
                // Anything else is one failed accept, not the end of the bridge: Windows reports a client that reset
                // its connection before it was accepted (WSAECONNRESET) on the listening socket. Leaving the loop here
                // would keep bridge.json advertising a port nobody serves until Civil 3D is restarted.
                failures = Math.Min(failures + 1, 1000);
                _acceptError = $"{ex.GetType().Name}: {ex.Message} ({failures} in a row)";
                try { await Task.Delay(Math.Min(2000, 50 * failures), ct); }
                catch { break; }
                continue;
            }
            if (Interlocked.Increment(ref _connections) > MaxConnections)
            {
                Interlocked.Decrement(ref _connections);
                client.Dispose();
                continue;
            }
            _ = Task.Run(async () =>
            {
                try { await HandleClient(client, ct); }
                finally { Interlocked.Decrement(ref _connections); }
            });
        }
    }

    private static async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var utf8 = new UTF8Encoding(false);
                using var stream = client.GetStream();
                using var writer = new StreamWriter(stream, utf8) { AutoFlush = true, NewLine = "\n" };
                using var reader = new StreamReader(stream, utf8);
                var lines = new LineReader(reader);

                string? line;
                while (!ct.IsCancellationRequested && (line = await lines.ReadLineAsync(ct)) != null)
                {
                    if (line.Length == 0) continue;
                    var outcome = new RequestOutcome();
                    await writer.WriteLineAsync(await ProcessAsync(line, outcome));
                    // A caller without the session token gets one answer, not a connection slot to keep.
                    if (outcome.Close) break;
                }
            }
            catch { /* client went away, sent too much or too slowly; nothing to report */ }
        }
    }

    /// <summary>
    /// Reads request lines in blocks (not character by character), refusing a line over MaxRequestChars, a line that
    /// takes longer than ReadTimeout to arrive, and a connection idle for longer than IdleTimeout.
    /// </summary>
    private sealed class LineReader(StreamReader reader)
    {
        private readonly char[] _block = new char[16 * 1024];
        private int _start, _end;   // unread part of _block

        public async Task<string?> ReadLineAsync(CancellationToken ct)
        {
            var line = new StringBuilder();
            using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timer.CancelAfter(IdleTimeout);
            bool started = false;
            while (true)
            {
                if (_start == _end)
                {
                    _start = 0;
                    _end = await reader.ReadAsync(_block.AsMemory(), timer.Token);
                    if (_end == 0) return null;   // Only dispatch complete newline-delimited requests.
                }
                if (!started) { started = true; timer.CancelAfter(ReadTimeout); }   // replaces the idle timer

                int newline = Array.IndexOf(_block, '\n', _start, _end - _start);
                int stop = newline < 0 ? _end : newline;
                line.Append(_block, _start, stop - _start);
                _start = newline < 0 ? _end : newline + 1;
                if (line.Length > MaxRequestChars) throw new InvalidDataException("request too large");
                if (newline >= 0) return line.ToString().TrimEnd('\r');
            }
        }
    }

    /// <summary>What HandleClient must do after sending the reply.</summary>
    private sealed class RequestOutcome
    {
        public bool Close;
    }

    private static async Task<string> ProcessAsync(string line, RequestOutcome outcome)
    {
        string? reqId = null;
        string method;
        JsonElement args;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { outcome.Close = true; return Error(reqId, "invalid JSON request"); }
            if (root.TryGetProperty("id", out var idEl)) reqId = idEl.ToString();

            string supplied = root.TryGetProperty("token", out var t) && t.ValueKind == JsonValueKind.String
                ? t.GetString() ?? "" : "";
            if (!CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(supplied), Encoding.UTF8.GetBytes(_token)))
            {
                outcome.Close = true;
                return Error(reqId, "unauthorized");
            }

            method = root.TryGetProperty("method", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString() ?? "" : "";
            // Clone: the element must outlive 'doc' while the handler is queued on the main thread.
            args = root.TryGetProperty("params", out var p) ? p.Clone() : default;
        }
        catch (JsonException)
        {
            outcome.Close = true;
            return Error(reqId, "invalid JSON request");
        }

        if (!Registry.TryGet(method, out var action))
            return Error(reqId, $"unknown method '{method}'. Call list_actions for the available ones.");

        try
        {
            if (method == "get_edit_status")
                return Success(reqId, action.Run(args));  // Request status remains available while Civil 3D is busy.
            if (action.Kind == "write")
            {
                var target = DrawingTarget.Read(args);
                var requestId = DrawingTarget.ReadId(args, "request_id");
                var result = await EditRequests.RunAsync(requestId, target, args, () =>
                    MainThread.RunAsync(() => action.Run(args), QueueTimeout));
                return Success(reqId, result);
            }

            if (method == "ping" && !Has(args, "target"))
            {
                // A connection check must answer even while Civil 3D's main thread is held (the MCP permission
                // dialog, a command, a long regen): after a short wait, answer with what is known off that thread.
                try { return Success(reqId, await MainThread.RunAsync(() => action.Run(args), PingWait)); }
                catch (TimeoutException) { return Success(reqId, DrawingRead.PingBusy()); }
            }

            var readTarget = Has(args, "target") ? DrawingTarget.Read(args) : (DrawingTarget?)null;
            var read = await MainThread.RunAsync(() =>
            {
                var doc = readTarget?.RequireActive() ?? AcApp.DocumentManager.MdiActiveDocument;
                var target = DrawingTarget.Describe(doc);
                return (Result: action.Run(args), Target: target);
            }, QueueTimeout);
            return Success(reqId, read.Result, read.Target);
        }
        catch (TimeoutException ex)
        {
            return Error(reqId, ex.Message);
        }
        catch (Exception ex)
        {
            return Error(reqId, ErrorText(ex));
        }
    }

    private static string Success(string? id, object result, object? target = null) =>
        JsonSerializer.Serialize(new { id, ok = true, result, target }, Json.Out);

    private static string Error(string? id, string message) =>
        JsonSerializer.Serialize(new { id, ok = false, error = message });
}
