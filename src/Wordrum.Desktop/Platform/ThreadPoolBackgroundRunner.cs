using Wordrum.Core.Platform;

namespace Wordrum.Desktop.Platform;

/// <summary>Runs work on the thread pool. Desktop has real threads, so <see cref="IWorkContext.YieldAsync"/> costs nothing.</summary>
public sealed class ThreadPoolBackgroundRunner : IBackgroundRunner
{
    public Task<T> RunAsync<T>(Func<IWorkContext, ValueTask<T>> work, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(async () => await work(new WorkContext(progress, cancellationToken)), cancellationToken);

    private sealed class WorkContext(IProgress<double>? progress, CancellationToken cancellationToken) : IWorkContext
    {
        public CancellationToken CancellationToken { get; } = cancellationToken;

        public void ReportProgress(double fraction) => progress?.Report(Math.Clamp(fraction, 0, 1));

        public ValueTask YieldAsync()
        {
            CancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask;
        }
    }
}
