using Microsoft.UI.Dispatching;

namespace Erapkey.WinUI.Helpers;

/// <summary>Runs code on the UI thread from the pipe servers' threads and waits for its result.</summary>
public static class DispatcherQueueExtensions
{
    public static Task<T> InvokeAsync<T>(this DispatcherQueue queue, Func<T> function, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.Register(() => result.TrySetCanceled(cancellationToken));
        var queued = queue.TryEnqueue(() =>
        {
            registration.Dispose();
            if (result.Task.IsCompleted)
                return;
            try
            {
                result.TrySetResult(function());
            }
            catch (Exception ex)
            {
                result.TrySetException(ex);
            }
        });
        if (!queued)
        {
            registration.Dispose();
            result.TrySetException(new InvalidOperationException("The application is shutting down."));
        }
        return result.Task;
    }

    public static Task InvokeAsync(this DispatcherQueue queue, Action action, CancellationToken cancellationToken = default) =>
        queue.InvokeAsync(() =>
        {
            action();
            return true;
        }, cancellationToken);

    /// <summary>Runs an asynchronous function on the UI thread and returns its result.</summary>
    public static Task<T> InvokeTaskAsync<T>(this DispatcherQueue queue, Func<Task<T>> function, CancellationToken cancellationToken = default) =>
        queue.InvokeAsync<Task<T>>(function, cancellationToken).Unwrap();
}
