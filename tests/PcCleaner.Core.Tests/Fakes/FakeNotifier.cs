using PcCleaner.Core.Notifications;

namespace PcCleaner.Core.Tests.Fakes;

public sealed class FakeNotifier : INotifier
{
    public List<ToastMessage> Shown { get; } = [];
    public bool Result { get; set; } = true;

    public bool Show(ToastMessage m) { Shown.Add(m); return Result; }
}
