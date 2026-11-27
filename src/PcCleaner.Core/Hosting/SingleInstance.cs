using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace PcCleaner.Core.Hosting;

/// <summary>One window per user session: a named mutex marks the running window, a per-user pipe reaches it.</summary>
public static class SingleInstance
{
    /// <summary>
    /// True when this call created <paramref name="mutexName"/> and so owns it (<paramref name="mutex"/> is the owned
    /// handle, to release on exit). False, with a null <paramref name="mutex"/>, when it already exists or cannot be
    /// opened (its DACL denies this caller): both mean another instance is running.
    /// </summary>
    /// <remarks>
    /// The DACL grants the current user only <see cref="MutexRights.Synchronize"/> and <see cref="MutexRights.Modify"/>,
    /// set explicitly: an elevated token's default DACL leaves the user out, which would hide an elevated instance from
    /// the non-elevated installer's AppMutex check (it opens the mutex for SYNCHRONIZE).
    /// </remarks>
    public static bool TryAcquire(string mutexName, out Mutex? mutex)
    {
        mutex = null;
        Mutex candidate;
        bool createdNew;
        try
        {
            candidate = MutexAcl.Create(true, mutexName, out createdNew, CurrentUserSecurity());
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        if (!createdNew)
        {
            // Opened, not created: initiallyOwned did not take ownership, so there is nothing to release.
            candidate.Dispose();
            return false;
        }
        mutex = candidate;
        return true;
    }

    private static MutexSecurity CurrentUserSecurity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(identity.User!, MutexRights.Synchronize | MutexRights.Modify,
            AccessControlType.Allow));
        return security;
    }

    public static string PipeName(string userSid) => "PCCleaner.UI." + userSid;

    /// <summary>
    /// Asks the running window to come forward and open <paramref name="screen"/> (null: just come forward). False when
    /// no server accepted the connection within <paramref name="timeout"/> or the write failed.
    /// </summary>
    public static bool TrySend(string pipeName, string? screen, TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.Out);
            client.Connect((int)timeout.TotalMilliseconds);
            client.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { screen }) + "\n"));
            client.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Listens on <c>PCCleaner.UI.&lt;SID&gt;</c> for requests from later launches. Only <paramref name="userSid"/> may connect
/// (not <see cref="PipeOptions.CurrentUserOnly"/>: an elevated owner and a normal client have different tokens). Each
/// request reports its screen, or null when the screen is not allowed or the message is malformed; clients are served
/// one after another until <see cref="Dispose"/>.
/// </summary>
public sealed class InstancePipeServer : IDisposable
{
    private const int MaxRequestBytes = 256;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly string _pipeName;
    private readonly PipeSecurity _security;
    private readonly Action<string?> _onRequest;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    /// <exception cref="IOException">The pipe already exists (another process created it first).</exception>
    /// <exception cref="UnauthorizedAccessException">The pipe already exists (another process created it first).</exception>
    public InstancePipeServer(string pipeName, string userSid, Action<string?> onRequest)
    {
        _pipeName = pipeName;
        _onRequest = onRequest;
        _security = new PipeSecurity();
        _security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(userSid),
            PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize, AccessControlType.Allow));
        // The first instance is created here so a creation failure reaches the caller and clients can connect at once.
        var first = CreateStream();
        _loop = Task.Run(() => RunAsync(first, _cts.Token));
    }

    private NamedPipeServerStream CreateStream() =>
        NamedPipeServerStreamAcl.Create(_pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 0, 0, _security);

    private async Task RunAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                await stream.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var screen = await ReadScreenAsync(stream, ct).ConfigureAwait(false);
                try { _onRequest(screen); }
                catch (Exception) { /* a failing handler must not stop the listener */ }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception) { /* client vanished or misbehaved; serve the next one */ }
            finally
            {
                stream.Dispose();
            }

            if (ct.IsCancellationRequested) return;
            try
            {
                stream = CreateStream();
            }
            catch (Exception)
            {
                return; // the name was taken in the gap; later launches fall back to opening their own window
            }
        }
    }

    /// <summary>Reads at most <see cref="MaxRequestBytes"/> bytes, up to a newline or end of stream, within a short timeout.</summary>
    private static async Task<string?> ReadScreenAsync(NamedPipeServerStream stream, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ReadTimeout);
        var buffer = new byte[MaxRequestBytes];
        var length = 0;
        try
        {
            while (length < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token).ConfigureAwait(false);
                if (n == 0) break;
                length += n;
                if (Array.IndexOf(buffer, (byte)'\n', length - n, n) >= 0) break;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null; // a client that connects and never finishes gets no screen
        }
        return ParseScreen(buffer.AsMemory(0, length));
    }

    private static string? ParseScreen(ReadOnlyMemory<byte> message)
    {
        try
        {
            using var doc = JsonDocument.Parse(message);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("screen", out var s)
                && s.ValueKind == JsonValueKind.String)
            {
                var screen = s.GetString();
                return Screens.IsAllowed(screen) ? screen : null;
            }
        }
        catch (JsonException) { }
        return null;
    }

    public void Dispose()
    {
        if (_cts.IsCancellationRequested) return;
        _cts.Cancel();
        try
        {
            // Leave the source alive if the loop is somehow still running; it reads the token on its way out.
            if (_loop.Wait(TimeSpan.FromSeconds(2))) _cts.Dispose();
        }
        catch (AggregateException) { /* the loop swallows its own failures; nothing to report on shutdown */ }
    }
}
