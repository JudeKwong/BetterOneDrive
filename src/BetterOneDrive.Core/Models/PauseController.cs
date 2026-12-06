namespace BetterOneDrive.Core.Models;

public sealed class PauseController
{
    private TaskCompletionSource<bool> _resume = CreateCompleted();

    public bool IsPaused { get; private set; }

    public void Pause()
    {
        if (IsPaused) return;
        IsPaused = true;
        _resume = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;
        _resume.TrySetResult(true);
    }

    public Task WaitIfPausedAsync(CancellationToken cancellationToken)
        => IsPaused ? _resume.Task.WaitAsync(cancellationToken) : Task.CompletedTask;

    private static TaskCompletionSource<bool> CreateCompleted()
    {
        var source = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult(true);
        return source;
    }
}
