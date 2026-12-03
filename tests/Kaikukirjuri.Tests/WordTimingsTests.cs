using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class WordTimingsTests
{
    [Fact]
    public void Sub_word_tokens_are_merged_into_words_with_plain_token_times()
    {
        TokenTiming[] tokens =
        [
            Token("[_BEG_]", 0, 0),
            Token(" Mat", 30, 50),
            Token("ti", 50, 80),
            Token(",", 80, 85),
            Token(" moi", 90, 120),
            Token("[_TT_120]", 120, 120),
        ];

        var words = WordTimings.Build("Matti, moi", tokens, TimeSpan.Zero);

        Assert.Equal(
            [new TimedWord(Ms(300), Ms(850), "Matti,"), new TimedWord(Ms(900), Ms(1200), "moi")],
            words);
    }

    [Fact]
    public void Dtw_start_times_are_used_and_a_word_ends_where_the_next_begins()
    {
        TokenTiming[] tokens =
        [
            Token("[_BEG_]", 0, 0),
            Token(" Mat", 30, 50, dtw: 100),
            Token("ti", 50, 80, dtw: 130),
            Token(" moi", 90, 120, dtw: 160),
            Token(".", 120, 125, dtw: 200),
        ];

        var words = WordTimings.Build("Matti moi.", tokens, TimeSpan.Zero)!;

        Assert.Equal(("Matti", Ms(1000), Ms(1600)), (words[0].Text, words[0].Start, words[0].End));
        Assert.Equal(("moi.", Ms(1600), Ms(2000)), (words[1].Text, words[1].Start, words[1].End));
    }

    [Fact]
    public void A_token_without_dtw_time_makes_the_whole_segment_use_plain_times()
    {
        TokenTiming[] tokens = [Token(" Hei", 10, 30, dtw: 500), Token(" Matti", 40, 90)];

        var words = WordTimings.Build("Hei Matti", tokens, TimeSpan.Zero)!;

        Assert.Equal([Ms(100), Ms(400)], words.Select(w => w.Start));
    }

    [Fact]
    public void Times_are_shifted_by_the_chunk_offset_and_uncertainty_marks_stay_in_the_word_text()
    {
        var marked = $"Hei {UncertainWords.Start}Matti{UncertainWords.End}.";
        TokenTiming[] tokens = [Token(" Hei", 10, 30), Token(" Matti", 40, 90), Token(".", 90, 95)];

        var words = WordTimings.Build(marked, tokens, TimeSpan.FromSeconds(60))!;

        Assert.Equal(Ms(60_400), words[1].Start);
        Assert.Equal($"{UncertainWords.Start}Matti{UncertainWords.End}.", words[1].Text);
    }

    [Fact]
    public void A_pause_after_a_word_is_not_counted_as_speech()
    {
        TokenTiming[] tokens = [Token(" Hei", 0, 20, dtw: 0), Token(" moi", 300, 320, dtw: 900)];

        var words = WordTimings.Build("Hei moi", tokens, TimeSpan.Zero)!;

        Assert.Equal(Ms(800), words[0].End - words[0].Start);
    }

    [Fact]
    public void Tokens_that_do_not_match_the_text_give_no_words()
    {
        TokenTiming[] tokens = [Token(" Hei", 0, 20), Token(" Matti", 20, 40)];

        Assert.Null(WordTimings.Build("Hei Matti sanoi", tokens, TimeSpan.Zero));
        Assert.Null(WordTimings.Build("", [], TimeSpan.Zero));
    }

    private static TokenTiming Token(string text, int startCentiseconds, int endCentiseconds, int? dtw = null) =>
        new(text, Ms(startCentiseconds * 10), Ms(endCentiseconds * 10), dtw is { } d ? Ms(d * 10) : null);

    private static TimeSpan Ms(int milliseconds) => TimeSpan.FromMilliseconds(milliseconds);
}
