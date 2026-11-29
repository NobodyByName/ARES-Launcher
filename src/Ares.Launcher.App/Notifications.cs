namespace Ares.Launcher.App;

public enum ToastKind { Info, Ok, Error }

/// <summary>One notification. <see cref="Leaving"/> is set while it fades out.</summary>
public sealed class Toast(long id, string text, ToastKind kind)
{
    public long Id { get; } = id;
    public string Text { get; } = text;
    public ToastKind Kind { get; } = kind;
    public bool Leaving { get; set; }
}

/// <summary>Notifications shown at the top of the window, newest first; each closes itself after a while.</summary>
public sealed class Notifications
{
    private static readonly TimeSpan s_fade = TimeSpan.FromMilliseconds(250);
    private readonly Lock _lock = new();
    private readonly List<Toast> _toasts = [];
    private long _next;

    /// <summary>Raised from any thread when the list changes.</summary>
    public event Action? Changed;

    public IReadOnlyList<Toast> Current
    {
        get
        {
            lock (_lock)
            {
                return [.. _toasts];
            }
        }
    }

    public void Show(string text, ToastKind kind = ToastKind.Info)
    {
        Toast toast;
        lock (_lock)
        {
            toast = new Toast(++_next, text, kind);
            _toasts.Insert(0, toast);
        }

        Changed?.Invoke();
        _ = CloseLaterAsync(toast, kind == ToastKind.Error ? TimeSpan.FromSeconds(10) : TimeSpan.FromSeconds(5));
    }

    /// <summary>Fades the notification out, then removes it.</summary>
    public async Task CloseAsync(long id)
    {
        lock (_lock)
        {
            Toast? toast = _toasts.FirstOrDefault(t => t.Id == id);
            if (toast is null || toast.Leaving)
            {
                return;
            }

            toast.Leaving = true;
        }

        Changed?.Invoke();
        await Task.Delay(s_fade);
        lock (_lock)
        {
            _toasts.RemoveAll(t => t.Id == id);
        }

        Changed?.Invoke();
    }

    private async Task CloseLaterAsync(Toast toast, TimeSpan after)
    {
        await Task.Delay(after);
        await CloseAsync(toast.Id);
    }
}
