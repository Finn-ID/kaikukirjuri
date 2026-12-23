namespace Kaikukirjuri;

/// <summary>
/// The transcriptions and speaker separations that have not finished, oldest first. There can be several, because a new
/// recording can be sent to transcription while an earlier one is still being processed. The oldest is the one being
/// processed, so it is the one the cancel button stops.
/// </summary>
/// <example>
/// <code>
/// var token = runs.Start("Peruuta litterointi");
/// try { await Work(token); } finally { runs.Finish(token); }
/// </code>
/// </example>
public sealed class ActiveRuns
{
    /// <summary>Whether anything is running or waiting for its turn.</summary>
    public bool Any => runs.Count > 0;

    /// <summary>The cancel button text of the oldest run, or null when nothing runs.</summary>
    public string? CancelText => runs.Count > 0 ? runs[0].CancelText : null;

    /// <summary>Adds a run and returns its cancellation token.</summary>
    public CancellationToken Start(string cancelText)
    {
        var run = new Run(new CancellationTokenSource(), cancelText);
        runs.Add(run);
        return run.Cancellation.Token;
    }

    /// <summary>Removes the run that <see cref="Start"/> gave this token to.</summary>
    public void Finish(CancellationToken token)
    {
        var run = runs.Single(r => r.Cancellation.Token == token);
        runs.Remove(run);
        run.Cancellation.Dispose();
    }

    /// <summary>Cancels the run that is being processed; the ones waiting go on.</summary>
    public void CancelOldest() => runs.FirstOrDefault()?.Cancellation.Cancel();

    /// <summary>Cancels every run, for closing the app.</summary>
    public void CancelAll() => runs.ToList().ForEach(run => run.Cancellation.Cancel());

    private readonly List<Run> runs = [];

    private sealed record Run(CancellationTokenSource Cancellation, string CancelText);
}
