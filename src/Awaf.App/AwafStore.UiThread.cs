using System.Runtime.CompilerServices;
using AwAUI.Platform;
using AwAUI.Threading;
using AwAUI.UI;

namespace Awaf.App;

public sealed partial class AwafStore
{
    /// <summary>
    /// Returns control to the UI dispatcher after a background await. Without this, continuations after
    /// <c>Task.Run</c> run on the thread pool in production (no SynchronizationContext); state writes are only
    /// queued, so reading reactive state immediately afterwards would observe stale values (for example a fresh
    /// selection paired with the previous empty listing, leaving the preview stuck on "正在准备预览…").
    /// </summary>
    UiThreadAwaitable SwitchToUiThread() => new(_uiRoot?.Host?.Dispatcher);

    async Task<T> RunOnUiAsync<T>(Func<T> work, CancellationToken ct = default)
    {
        T result = await Task.Run(work, ct).ConfigureAwait(false);
        await SwitchToUiThread();
        return result;
    }

    async Task<T> AwaitOnUiAsync<T>(Task<T> task)
    {
        T result = await task.ConfigureAwait(false);
        await SwitchToUiThread();
        return result;
    }

    async Task AwaitOnUiAsync(Task task)
    {
        await task.ConfigureAwait(false);
        await SwitchToUiThread();
    }

    readonly struct UiThreadAwaitable
    {
        readonly IDispatcher? _dispatcher;
        public UiThreadAwaitable(IDispatcher? dispatcher) => _dispatcher = dispatcher;
        public UiThreadAwaiter GetAwaiter() => new(_dispatcher);
    }

    readonly struct UiThreadAwaiter : INotifyCompletion
    {
        readonly IDispatcher? _dispatcher;
        public UiThreadAwaiter(IDispatcher? dispatcher) => _dispatcher = dispatcher;
        public bool IsCompleted => _dispatcher is null || _dispatcher.CheckAccess();
        public void OnCompleted(Action continuation) => _dispatcher!.Post(continuation);
        public void GetResult() { }
    }
}
