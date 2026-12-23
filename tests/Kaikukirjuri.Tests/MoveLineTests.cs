using System.Text;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class MoveLineTests : IDisposable
{
    [Fact]
    public void Only_the_speaker_of_the_chosen_line_changes()
    {
        var moved = TranscriptBuilder.MoveLine(Transcript, 3, "Puhuja 1");

        Assert.Equal(Heading + "[00:00:05] Minä: Terve\r\n[00:00:09] Puhuja 1: Moi\r\n[00:00:12] Puhuja 1: Kiitos\r\n", moved);
    }

    [Fact]
    public void The_doubtful_mark_of_a_moved_line_is_dropped_and_other_marks_stay()
    {
        var text = $"{Heading}[00:00:05] Puhuja 1: Hei {UncertainWords.Start}Matti{UncertainWords.End}.{UncertainSpeakers.Mark}\r\n[00:00:09] Puhuja 2: Moi{UncertainSpeakers.Mark}\r\n";

        var moved = TranscriptBuilder.MoveLine(text, 2, "Puhuja 2");

        Assert.Equal($"{Heading}[00:00:05] Puhuja 2: Hei {UncertainWords.Start}Matti{UncertainWords.End}.\r\n[00:00:09] Puhuja 2: Moi{UncertainSpeakers.Mark}\r\n", moved);
    }

    [Fact]
    public void A_line_can_move_to_a_new_name_with_surrounding_spaces_trimmed()
    {
        var moved = TranscriptBuilder.MoveLine(Transcript, 2, "  Matti Meikäläinen ");

        Assert.Contains("[00:00:05] Matti Meikäläinen: Terve\r\n", moved);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(99)]
    public void An_index_that_is_not_a_speaker_line_leaves_the_text_unchanged(int lineIndex) =>
        Assert.Equal(Transcript, TranscriptBuilder.MoveLine(Transcript, lineIndex, "Puhuja 1"));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("Puhuja: 3")]
    [InlineData("Puhuja\r\n3")]
    public void A_speaker_name_that_would_break_the_line_format_is_refused(string speaker) =>
        Assert.Throws<ArgumentException>(() => TranscriptBuilder.MoveLine(Transcript, 3, speaker));

    [Fact]
    public void The_moved_speaker_is_found_again_when_the_transcript_is_read()
    {
        var moved = TranscriptBuilder.MoveLine(Transcript, 3, "Puhuja 3");

        Assert.Equal(["Minä", "Puhuja 3", "Puhuja 1"], TranscriptBuilder.Speakers(moved));
    }

    [Fact]
    public void A_mark_character_already_in_the_text_of_a_line_is_dropped_before_the_line_is_formatted()
    {
        var lines = TranscriptBuilder.FormatLines([new Utterance(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(8), "Puhuja 1", $"Hei{UncertainSpeakers.Mark} maailma", Confidence: 0.4)]);

        Assert.Equal("[00:00:05] Puhuja 1: Hei maailma\r\n", lines);
        Assert.False(UncertainSpeakers.IsMarked(lines));
    }

    [Fact]
    public void A_new_speaker_gets_the_smallest_free_number()
    {
        Assert.Equal("Puhuja 1", TranscriptBuilder.NextSpeaker(["Minä"]));
        Assert.Equal("Puhuja 2", TranscriptBuilder.NextSpeaker(["Minä", "Puhuja 1", "Puhuja 3"]));
        Assert.Equal("Puhuja 3", TranscriptBuilder.NextSpeaker(["Puhuja 2", "Puhuja 1"]));
    }

    [Fact]
    public void The_label_of_a_speaker_line_is_its_time_and_name_with_the_colon()
    {
        Assert.Equal("[00:00:05] Puhuja 1:".Length, TranscriptBuilder.LabelLength("[00:00:05] Puhuja 1: Terve"));
        Assert.Equal(0, TranscriptBuilder.LabelLength("Kaikukirjuri – nauhoitus"));
    }

    [Fact]
    public void A_moved_line_is_saved_over_the_file_without_marks_and_with_a_byte_order_mark()
    {
        var path = Path.Combine(folder, "siirto.txt");
        var shown = $"{Heading}[00:00:05] Puhuja 1: Hei{UncertainSpeakers.Mark}\r\n";
        File.WriteAllText(path, UncertainWords.Clean(shown));
        var moved = TranscriptBuilder.MoveLine(shown, 2, "Puhuja 2");

        var backup = TranscriptFile.Write(path, moved, shown);

        Assert.Null(backup);
        Assert.Equal($"{Heading}[00:00:05] Puhuja 2: Hei\r\n", File.ReadAllText(path));
        Assert.Equal([0xEF, 0xBB, 0xBF], File.ReadAllBytes(path).Take(3));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void A_file_the_user_edited_elsewhere_is_kept_as_a_backup_before_it_is_replaced()
    {
        var path = Path.Combine(folder, "2026-12-03 10-00 litterointi.txt");
        File.WriteAllText(path, Transcript.Replace("Terve", "Terve, korjattu Notepadissa"));

        var backup = TranscriptFile.Write(path, TranscriptBuilder.MoveLine(Transcript, 3, "Puhuja 1"), Transcript);

        Assert.Equal(Path.Combine(folder, "2026-12-03 10-00 litterointi (ennen erottelua).txt"), backup);
        Assert.Contains("Terve, korjattu Notepadissa", File.ReadAllText(backup!));
        Assert.DoesNotContain("korjattu", File.ReadAllText(path));
        Assert.Contains("[00:00:09] Puhuja 1: Moi", File.ReadAllText(path));
    }

    [Fact]
    public void An_earlier_backup_is_not_overwritten_by_the_next_one()
    {
        var path = Path.Combine(folder, "x litterointi.txt");
        File.WriteAllText(path, "ensimmäinen muokkaus");
        var first = TranscriptFile.Write(path, Transcript, Transcript);
        File.WriteAllText(path, "toinen muokkaus");

        var second = TranscriptFile.Write(path, Transcript, Transcript);

        Assert.EndsWith("x litterointi (ennen erottelua).txt", first);
        Assert.EndsWith("x litterointi (ennen erottelua) (2).txt", second);
        Assert.Equal("ensimmäinen muokkaus", File.ReadAllText(first!));
        Assert.Equal("toinen muokkaus", File.ReadAllText(second!));
    }

    [Fact]
    public void A_file_that_still_holds_what_the_app_wrote_is_replaced_without_a_backup()
    {
        var path = Path.Combine(folder, "x litterointi.txt");
        var shown = $"{Heading}[00:00:05] Puhuja 1: Hei {UncertainWords.Start}Matti{UncertainWords.End}.{UncertainSpeakers.Mark}\r\n";
        TranscriptFile.Write(path, shown, "");

        var backup = TranscriptFile.Write(path, TranscriptBuilder.MoveLine(shown, 2, "Puhuja 2"), shown);

        Assert.Null(backup);
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void A_deleted_transcript_file_is_written_again()
    {
        var path = Path.Combine(folder, "uusi.txt");

        TranscriptFile.Write(path, "teksti", "vanha");

        Assert.Equal("teksti", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public void A_file_that_cannot_be_replaced_stays_as_it_was_and_no_temporary_file_is_left()
    {
        var path = Path.Combine(folder, "lukittu.txt");
        File.WriteAllText(path, "vanha");
        using var lockedFile = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);

        Assert.ThrowsAny<IOException>(() => TranscriptFile.Write(path, "uusi", "vanha"));

        lockedFile.Dispose();
        Assert.Equal("vanha", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(folder, "*.tmp"));
    }

    [Fact]
    public void An_unsaved_text_is_saved_over_its_own_file_or_next_to_it_when_that_one_is_locked()
    {
        var path = Path.Combine(folder, "x litterointi.txt");
        File.WriteAllText(path, "vanha");
        string? SaveAgain(string? file) => TranscriptFile.SaveAgain(file, "uusi", "vanha", Path.Combine(folder, "x nauhoitus.wav"), new TranscriptionOptions(null, folder));

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Equal(Path.Combine(folder, "x litterointi (2).txt"), SaveAgain(path));
        Assert.Equal("vanha", File.ReadAllText(path));

        Assert.Equal(path, SaveAgain(path));
        Assert.Equal("uusi", File.ReadAllText(path));
        Assert.Equal(Path.Combine(folder, "x litterointi (3).txt"), SaveAgain(null));
    }

    [Fact]
    public void An_unsaved_text_that_still_cannot_be_saved_gives_no_path()
    {
        var file = Path.Combine(folder, "a.wav");
        File.WriteAllText(file, "");

        Assert.Null(TranscriptFile.SaveAgain(null, "uusi", "", file, new TranscriptionOptions(null, Path.Combine(file, "kansio"))));
        Assert.Equal([file], Directory.GetFiles(folder));
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kaikukirjuri-move-" + Guid.NewGuid().ToString("N"))).FullName;

    private const string Heading = "Kaikukirjuri – nauhoitus 3.12.2026 klo 10:00, kesto 1 min\r\n\r\n";
    private const string Transcript = Heading + "[00:00:05] Minä: Terve\r\n[00:00:09] Puhuja 2: Moi\r\n[00:00:12] Puhuja 1: Kiitos\r\n";
}
