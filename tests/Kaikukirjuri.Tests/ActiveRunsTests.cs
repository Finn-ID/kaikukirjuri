namespace Kaikukirjuri.Tests;

public class ActiveRunsTests
{
    [Fact]
    public void Cancel_stops_the_run_in_progress_and_not_the_one_waiting()
    {
        var runs = new ActiveRuns();
        var first = runs.Start("first");
        var second = runs.Start("second");

        runs.CancelOldest();

        Assert.True(first.IsCancellationRequested);
        Assert.False(second.IsCancellationRequested);
    }

    [Fact]
    public void A_waiting_run_can_be_cancelled_after_the_first_has_finished()
    {
        var runs = new ActiveRuns();
        var first = runs.Start("first");
        var second = runs.Start("second");

        runs.Finish(first);
        Assert.Equal("second", runs.CancelText);
        runs.CancelOldest();

        Assert.True(second.IsCancellationRequested);
        runs.Finish(second);
        Assert.False(runs.Any);
    }

    [Fact]
    public void Closing_cancels_every_run()
    {
        var runs = new ActiveRuns();
        var tokens = new[] { runs.Start("first"), runs.Start("second") };

        runs.CancelAll();

        Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
    }
}
