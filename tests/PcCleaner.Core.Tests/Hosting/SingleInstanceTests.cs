using System.Diagnostics;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using PcCleaner.Core.Hosting;

namespace PcCleaner.Core.Tests.Hosting;

public class SingleInstanceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static string MutexName() => @"Local\PCCleanerTests." + Guid.NewGuid().ToString("N");
    private static string PipeName() => "PCCleanerTests." + Guid.NewGuid().ToString("N");

    private static string CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User!.Value;
    }

    /// <summary>Runs <paramref name="action"/> on a fresh thread and waits for it (mutex ownership is per thread).</summary>
    private static T OnThread<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { result = action(); }
            catch (Exception e) { error = e; }
        });
        t.Start();
        t.Join();
        if (error is not null) throw error;
        return result;
    }

    [Fact]
    public void TryAcquire_SecondCall_False()
    {
        var name = MutexName();
        using var acquired = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var firstResult = false;
        var holder = new Thread(() =>
        {
            firstResult = SingleInstance.TryAcquire(name, out var mutex);
            acquired.Set();
            release.Wait();
            mutex?.ReleaseMutex();
            mutex?.Dispose();
        });
        holder.Start();
        Assert.True(acquired.Wait(Wait));

        try
        {
            var second = OnThread(() =>
            {
                var ok = SingleInstance.TryAcquire(name, out var m);
                return (ok, m);
            });
            Assert.True(firstResult);
            Assert.False(second.ok);
            Assert.Null(second.m);
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    [Fact]
    public void TryAcquire_AccessDenied_CountsAsRunning()
    {
        var name = MutexName();
        var security = new MutexSecurity();
        security.AddAccessRule(new MutexAccessRule(new SecurityIdentifier("S-1-5-18"), MutexRights.FullControl,
            AccessControlType.Allow));
        using var locked = MutexAcl.Create(false, name, out var created, security);
        Assert.True(created);

        var ok = SingleInstance.TryAcquire(name, out var mutex);

        Assert.False(ok);
        Assert.Null(mutex);
    }

    [Fact]
    public void TryAcquire_DaclIsExplicitCurrentUserRule_SoANonElevatedInstallerCanSeeIt()
    {
        // An elevated token's default DACL omits the user; only an explicit DACL lets Inno's AppMutex (non-elevated
        // OpenMutex with SYNCHRONIZE) see an elevated window. A lone rule proves the token default was not used.
        var name = MutexName();
        Assert.True(SingleInstance.TryAcquire(name, out var mutex));
        try
        {
            using var reader = MutexAcl.OpenExisting(name, MutexRights.ReadPermissions);
            var rules = reader.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier));

            var rule = Assert.Single(rules.Cast<MutexAccessRule>());
            Assert.Equal(CurrentSid(), rule.IdentityReference.Value);
            Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
            Assert.Equal(MutexRights.Synchronize, rule.MutexRights & MutexRights.Synchronize);
        }
        finally
        {
            mutex!.ReleaseMutex();
            mutex.Dispose();
        }
    }

    [Fact]
    public void PipeName_IsPerUser() =>
        Assert.Equal("PCCleaner.UI.S-1-5-21-1-2-3-1001", SingleInstance.PipeName("S-1-5-21-1-2-3-1001"));

    [Fact]
    public async Task PipeRoundTrip_DeliversAllowedScreen()
    {
        var name = PipeName();
        var received = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new InstancePipeServer(name, CurrentSid(), s => received.TrySetResult(s));

        Assert.True(SingleInstance.TrySend(name, "gecmis", TimeSpan.FromSeconds(2)));

        Assert.Equal("gecmis", await received.Task.WaitAsync(Wait));
    }

    [Fact]
    public async Task PipeServer_KeepsAcceptingAfterEachClient()
    {
        var name = PipeName();
        var received = new List<string?>();
        var two = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new InstancePipeServer(name, CurrentSid(), s =>
        {
            lock (received)
            {
                received.Add(s);
                if (received.Count == 2) two.TrySetResult();
            }
        });

        Assert.True(SingleInstance.TrySend(name, "gecmis", TimeSpan.FromSeconds(2)));
        Assert.True(SingleInstance.TrySend(name, "uygulamalar", TimeSpan.FromSeconds(2)));

        await two.Task.WaitAsync(Wait);
        lock (received) Assert.Equal(["gecmis", "uygulamalar"], received);
    }

    [Fact]
    public async Task Pipe_DisallowedScreen_DeliveredAsNull()
    {
        var name = PipeName();
        var received = new List<string?>();
        var two = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var server = new InstancePipeServer(name, CurrentSid(), s =>
        {
            lock (received)
            {
                received.Add(s);
                if (received.Count == 2) two.TrySetResult();
            }
        });

        Assert.True(SingleInstance.TrySend(name, "ayarlar", TimeSpan.FromSeconds(2)));
        using (var raw = new NamedPipeClientStream(".", name, PipeDirection.Out))
        {
            raw.Connect(2000);
            raw.Write(Encoding.UTF8.GetBytes("{\"screen\":\"gec"));
        }

        await two.Task.WaitAsync(Wait);
        lock (received) Assert.Equal([null, null], received);
    }

    [Fact]
    public void PipeServer_AllowsOnlyGivenSid()
    {
        var name = PipeName();
        var sid = CurrentSid();
        using var server = new InstancePipeServer(name, sid, _ => { });

        using var raw = new NamedPipeClientStream(".", name, PipeDirection.Out);
        raw.Connect(2000);
        var rules = raw.GetAccessControl().GetAccessRules(true, false, typeof(SecurityIdentifier));

        var rule = Assert.Single(rules.Cast<PipeAccessRule>());
        Assert.Equal(sid, rule.IdentityReference.Value);
        Assert.Equal(AccessControlType.Allow, rule.AccessControlType);
    }

    [Fact]
    public void TrySend_NoServer_FalseWithinTimeout()
    {
        var sw = Stopwatch.StartNew();

        var ok = SingleInstance.TrySend(PipeName(), "gecmis", TimeSpan.FromSeconds(2));

        sw.Stop();
        Assert.False(ok);
        Assert.True(sw.Elapsed <= TimeSpan.FromSeconds(3), $"took {sw.Elapsed}");
    }

    [Fact]
    public async Task PipeServer_Dispose_StopsAccepting()
    {
        var name = PipeName();
        var server = new InstancePipeServer(name, CurrentSid(), _ => { });

        var dispose = Task.Run(server.Dispose);
        await dispose.WaitAsync(Wait);

        Assert.False(SingleInstance.TrySend(name, "gecmis", TimeSpan.FromMilliseconds(500)));
    }
}
