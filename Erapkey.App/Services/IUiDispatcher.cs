using System;
using System.Threading;
using System.Threading.Tasks;

namespace Erapkey.App.Services
{
    /// <summary>Runs code on the UI thread, from any thread.</summary>
    public interface IUiDispatcher
    {
        Task InvokeAsync(Action callback, CancellationToken cancellationToken = default);

        Task<T> InvokeAsync<T>(Func<T> callback, CancellationToken cancellationToken = default);

        /// <summary>Queues <paramref name="callback"/> and returns at once.</summary>
        void Post(Action callback);
    }
}
