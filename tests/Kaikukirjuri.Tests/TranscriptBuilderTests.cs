using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class TranscriptBuilderTests
{
    [Fact]
    public void LineStart_reads_the_timestamp_of_an_utterance_line_only()
    {
        Assert.Equal(new TimeSpan(1, 2, 3), TranscriptBuilder.LineStart("[01:02:03] Puhuja 1: Terve"));
        Assert.Null(TranscriptBuilder.LineStart("Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30, kesto 1 min"));
        Assert.Null(TranscriptBuilder.LineStart(""));
    }

    [Fact]
    public void AssignSpeakers_picks_largest_overlap()
    {
        var result = TranscriptBuilder.AssignSpeakers([U(0, 10, "", "a")], [S(0, 3, 0), S(3, 10, 1)]);
        Assert.Equal("Puhuja 2", result[0].Speaker);
    }

    [Fact]
    public void AssignSpeakers_without_overlap_uses_nearest()
    {
        var result = TranscriptBuilder.AssignSpeakers([U(20, 21, "", "a")], [S(0, 3, 0), S(18, 19, 1)]);
        Assert.Equal("Puhuja 2", result[0].Speaker);
    }

    [Fact]
    public void AssignSpeakers_without_spans_uses_Others()
        => Assert.Equal("Muut", TranscriptBuilder.AssignSpeakers([U(0, 1, "", "a")], []).Single().Speaker);

    [Fact]
    public void RemoveEcho_drops_overlapping_duplicate()
    {
        var result = TranscriptBuilder.RemoveEcho([U(0, 3, "Minä", "Kuuluuko hyvin?")], [U(0.2, 3.1, "Puhuja 1", "kuuluuko hyvin")]);
        Assert.Empty(result);
    }

    [Fact]
    public void RemoveEcho_keeps_different_text_and_non_overlapping()
    {
        Utterance[] mic = [U(0, 3, "Minä", "Terve kaikille"), U(10, 12, "Minä", "Kuuluuko hyvin?")];
        var result = TranscriptBuilder.RemoveEcho(mic, [U(0, 3, "Puhuja 1", "Aloitetaanko nyt"), U(20, 22, "Puhuja 1", "Kuuluuko hyvin?")]);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void RemoveEcho_keeps_short_reply_contained_in_longer_sentence()
    {
        var result = TranscriptBuilder.RemoveEcho([U(1, 2, "Minä", "Joo.")], [U(0, 4, "Puhuja 1", "Joo, mennään sitten eteenpäin.")]);
        Assert.Single(result);
    }

    [Fact]
    public void RemoveEcho_drops_short_identical_text()
    {
        var result = TranscriptBuilder.RemoveEcho([U(1, 2, "Minä", "Kiitos.")], [U(0.8, 2.2, "Puhuja 1", "Kiitos")]);
        Assert.Empty(result);
    }

    [Fact]
    public void Merge_sorts_and_joins_consecutive_same_speaker()
    {
        var result = TranscriptBuilder.Merge([U(5, 6, "Minä", "Joo."), U(6, 7, "Minä", "Selvä.")], [U(0, 4, "Puhuja 1", "Hei.")]);
        Assert.Equal(["Puhuja 1", "Minä"], result.Select(u => u.Speaker));
        Assert.Equal("Joo. Selvä.", result[1].Text);
        Assert.Equal(TimeSpan.FromSeconds(7), result[1].End);
    }

    [Fact]
    public void Format_matches_spec()
    {
        var text = TranscriptBuilder.Format([U(5, 8, "Minä", "Terve, kuuluuko hyvin?")], new DateTime(2026, 10, 20, 14, 30, 0), TimeSpan.FromMinutes(47));
        Assert.Equal("Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30, kesto 47 min\r\n\r\n[00:00:05] Minä: Terve, kuuluuko hyvin?\r\n", text);
    }

    [Fact]
    public void RenameSpeakers_refuses_a_name_that_would_break_the_line_format() =>
        Assert.Throws<ArgumentException>(() => TranscriptBuilder.RenameSpeakers("[00:00:05] Puhuja 1: a", new Dictionary<string, string> { ["Puhuja 1"] = "Matti: CEO" }));

    [Fact]
    public void RenameSpeakers_replaces_labels_at_line_starts_only()
    {
        const string text = "Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30, kesto 4 min\r\n\r\n[00:00:05] Minä: Puhuja 1 sanoi jotain.\r\n[00:00:08] Puhuja 1: Joo.\r\n[00:00:12] Puhuja 12: Ei.\r\n";

        var renamed = TranscriptBuilder.RenameSpeakers(text, new Dictionary<string, string> { ["Minä"] = "Liisa", ["Puhuja 1"] = "Matti" });

        Assert.Equal("Kaikukirjuri – nauhoitus 20.10.2026 klo 14:30, kesto 4 min\r\n\r\n[00:00:05] Liisa: Puhuja 1 sanoi jotain.\r\n[00:00:08] Matti: Joo.\r\n[00:00:12] Puhuja 12: Ei.\r\n", renamed);
    }

    [Fact]
    public void Speakers_lists_labels_in_order_of_appearance()
    {
        const string text = "otsikko\r\n\r\n[00:00:05] Puhuja 2: a\r\n[00:00:08] Minä: b\r\n[00:00:12] Puhuja 2: c\r\n[00:00:13] Puhuja 1: d\r\n";

        Assert.Equal(["Puhuja 2", "Minä", "Puhuja 1"], TranscriptBuilder.Speakers(text));
    }

    [Fact]
    public void AssignSpeakers_with_room_label_gives_room_names_and_room_fallback()
    {
        var named = TranscriptBuilder.AssignSpeakers([U(0, 2, "Huone", "a"), U(5, 7, "Huone", "b")], [S(0, 2, 0), S(5, 7, 1)], "Huone", "Huone");
        var unnamed = TranscriptBuilder.AssignSpeakers([U(0, 2, "Huone", "a")], [], "Huone", "Huone");

        Assert.Equal(["Huone 1", "Huone 2"], named.Select(u => u.Speaker));
        Assert.Equal("Huone", unnamed.Single().Speaker);
    }

    [Fact]
    public void Room_and_remote_speakers_can_be_renamed()
    {
        const string text = "otsikko\r\n\r\n[00:00:05] Huone 1: a\r\n[00:00:08] Puhuja 1: b\r\n";

        Assert.Equal(["Huone 1", "Puhuja 1"], TranscriptBuilder.Speakers(text));
        Assert.Contains("[00:00:05] Matti: a", TranscriptBuilder.RenameSpeakers(text, new Dictionary<string, string> { ["Huone 1"] = "Matti" }));
    }

    [Theory]
    [InlineData("Kiitos kun katsoit!")]
    [InlineData("Kiitos katsomisesta.")]
    [InlineData("Tekstitys: Jari Pitkänen")]
    [InlineData("Suomenkieliset tekstit")]
    [InlineData("Kiitos kun katsoitte! Tilaa kanava.")]
    public void RemoveHallucinations_drops_segments_made_of_known_phrases(string text)
        => Assert.Empty(TranscriptBuilder.RemoveHallucinations([U(0, 2, "Puhuja 1", text)]));

    [Theory]
    [InlineData("Kiitos.")]
    [InlineData("Kiitos kun katsoit tämän läpi, se auttoi.")]
    [InlineData("Tilaa kanava ja jatketaan sitten budjettiin.")]
    public void RemoveHallucinations_keeps_real_speech(string text)
        => Assert.Single(TranscriptBuilder.RemoveHallucinations([U(0, 2, "Puhuja 1", text)]));

    [Fact]
    public void CollapseRepeats_keeps_one_of_four_or_more_identical_clauses()
        => Assert.Equal("Hei. Mennään eteenpäin.", TranscriptBuilder.CollapseRepeats("Hei. Mennään eteenpäin. Mennään eteenpäin, mennään eteenpäin, mennään eteenpäin."));

    [Fact]
    public void CollapseRepeats_leaves_real_threefold_repetition_and_single_words_untouched()
    {
        Assert.Equal("Ihan hyvä, ihan hyvä, ihan hyvä.", TranscriptBuilder.CollapseRepeats("Ihan hyvä, ihan hyvä, ihan hyvä."));
        Assert.Equal("Joo. Joo. Joo. Joo.", TranscriptBuilder.CollapseRepeats("Joo. Joo. Joo. Joo."));
        Assert.Equal("Ihan hyvä. Ihan hyvä.", TranscriptBuilder.CollapseRepeats("Ihan hyvä. Ihan hyvä."));
    }

    [Fact]
    public void CollapseRepeats_covers_consecutive_segments_of_the_same_speaker_after_merge()
    {
        var merged = TranscriptBuilder.Merge([], [U(0, 2, "Puhuja 1", "Se on selvä."), U(2, 4, "Puhuja 1", "Se on selvä."), U(4, 6, "Puhuja 1", "Se on selvä."), U(6, 8, "Puhuja 1", "Se on selvä.")]);

        Assert.Equal("Se on selvä.", TranscriptBuilder.CollapseRepeats(merged).Single().Text);
    }

    [Fact]
    public void Format_with_title_and_participants()
    {
        var text = TranscriptBuilder.Format([U(5, 8, "Minä", "Terve.")], new DateTime(2026, 10, 30, 10, 0, 0), TimeSpan.FromMinutes(47), " Viikkopalaveri ", "Matti , ,Liisa");

        Assert.Equal("Viikkopalaveri – nauhoitus 30.10.2026 klo 10:00, kesto 47 min\r\nOsallistujat: Matti, Liisa\r\n\r\n[00:00:05] Minä: Terve.\r\n", text);
    }

    [Fact]
    public void Format_with_blank_title_and_participants_is_unchanged()
        => Assert.Equal(
            TranscriptBuilder.Format([], new DateTime(2026, 10, 30, 10, 0, 0), TimeSpan.FromMinutes(1)),
            TranscriptBuilder.Format([], new DateTime(2026, 10, 30, 10, 0, 0), TimeSpan.FromMinutes(1), "  ", " , "));

    private static Utterance U(double start, double end, string speaker, string text)
        => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), speaker, text);

    private static SpeakerSpan S(double start, double end, int speaker)
        => new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end), speaker);
}
