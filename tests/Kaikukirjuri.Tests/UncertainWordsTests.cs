using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class UncertainWordsTests
{
    [Fact]
    public void Tokens_are_assembled_into_words_taking_the_lowest_letter_token()
    {
        var probabilities = UncertainWords.WordProbabilities(
            [("[_BEG_]", 0.01f), (" Mat", 0.4f), ("ti", 0.2f), (",", 0.01f), (" moi", 0.9f), (" -", 0.01f), ("[_TT_150]", 0.01f)]);

        Assert.Equal([0.2f, 0.9f, 1f], probabilities);
    }

    [Fact]
    public void Words_below_threshold_are_marked_around_letters_only()
    {
        var marked = UncertainWords.Mark(" Hei Matti, kuuluuko?",
            [(" Hei", 0.9f), (" Mat", 0.3f), ("ti", 0.4f), (",", 0.9f), (" kuul", 0.6f), ("uuko", 0.5f), ("?", 0.2f)]);

        Assert.Equal($" Hei {UncertainWords.Start}Matti{UncertainWords.End}, kuuluuko?", marked);
    }

    [Fact]
    public void Threshold_itself_counts_as_certain()
    {
        Assert.Equal(" moi", UncertainWords.Mark(" moi", [(" moi", UncertainWords.Threshold)]));
        Assert.NotEqual(" moi", UncertainWords.Mark(" moi", [(" moi", UncertainWords.Threshold - 0.01f)]));
    }

    [Fact]
    public void Word_count_mismatch_leaves_text_unmarked()
    {
        Assert.Equal(" Hei Matti", UncertainWords.Mark(" Hei Matti", [(" Hei", 0.1f)]));
    }

    [Fact]
    public void Clean_and_parts_strip_markers()
    {
        var marked = $"Hei {UncertainWords.Start}Matti{UncertainWords.End}.";

        Assert.Equal("Hei Matti.", UncertainWords.Clean(marked));
        Assert.Equal([("Hei ", false), ("Matti", true), (".", false)], UncertainWords.Parts(marked));
    }

    [Fact]
    public void View_parts_join_to_the_clean_text()
    {
        var marked = $"[00:00:01] Puhuja 1: {UncertainWords.Start}Hei{UncertainWords.End} {UncertainWords.Start}3,5{UncertainWords.End} %.\r\n";

        Assert.Equal(UncertainWords.Clean(marked), string.Concat(UncertainWords.Parts(marked).Select(p => p.Text)));
    }

    [Fact]
    public void Renamed_transcript_keeps_markers_for_view_and_cleans_for_file()
    {
        var marked = $"[00:00:01] Puhuja 1: {UncertainWords.Start}Hei{UncertainWords.End}\r\n";

        var renamed = TranscriptBuilder.RenameSpeakers(marked, new Dictionary<string, string> { ["Puhuja 1"] = "Matti" });

        Assert.Equal($"[00:00:01] Matti: {UncertainWords.Start}Hei{UncertainWords.End}\r\n", renamed);
        Assert.Equal("[00:00:01] Matti: Hei\r\n", UncertainWords.Clean(renamed));
    }

    [Fact]
    public void Marked_hallucination_is_still_removed()
    {
        var text = $"{UncertainWords.Start}Tekstitys{UncertainWords.End}: Joku";

        Assert.Empty(TranscriptBuilder.RemoveHallucinations([new Utterance(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Minä", text)]));
    }

    [Fact]
    public void GroupIntoWords_merges_sub_word_tokens_and_drops_special_and_blank_tokens()
    {
        var words = UncertainWords.GroupIntoWords([("[_BEG_]", 0), (" Mat", 1), ("ti", 2), (",", 3), (" ", 4), ("moi", 5), (" taas", 6)]);

        Assert.Equal([[1, 2, 3], [5], [6]], words.Select(w => w.Select(t => t.Value).ToArray()));
    }
}
