namespace TabbedWindow.Settings;

/// <summary>
/// Runs saves and refreshes one after the other, in the order in which they were started.
/// It also numbers the edits, so that an answer from before the latest edit can be recognized.
/// Use it from the UI thread only.
/// </summary>
internal sealed class EditQueue
{
    private Task _last = Task.CompletedTask;

    public int LatestEdit { get; private set; }

    public int StartEdit() => ++LatestEdit;

    public Task RunAsync(Func<Task> action) => _last = RunAfterAsync(_last, action);

    private static async Task RunAfterAsync(Task previous, Func<Task> action)
    {
        // A failed step must not stop the steps after it. Its own caller gets the error.
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        await action();
    }
}
