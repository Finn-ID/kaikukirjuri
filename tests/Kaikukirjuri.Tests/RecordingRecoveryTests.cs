using Kaikukirjuri.Recording;
using NAudio.Wave;

namespace Kaikukirjuri.Tests;

public class RecordingRecoveryTests
{
    [Fact]
    public void Tracks_of_a_crashed_recording_become_a_recording_and_are_deleted()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        var output = Directory.CreateTempSubdirectory().FullName;
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-mic.wav"));
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-spk.wav"));

        var track = Assert.Single(RecordingRecovery.FindInterrupted(temp));
        var recording = RecordingRecovery.Save(track, output);

        using var reader = new WaveFileReader(recording!);
        Assert.Equal(2, reader.WaveFormat.Channels);
        Assert.Equal(2, reader.TotalTime.TotalSeconds, 1);
        Assert.EndsWith(" palautettu nauhoitus.wav", recording);
        Assert.Empty(Directory.GetFiles(temp));
    }

    [Fact]
    public void Unreadable_tracks_are_kept_and_leave_no_recording()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        var output = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllBytes(Path.Combine(temp, "kaikukirjuri-1-mic.wav"), new byte[100]);
        File.WriteAllBytes(Path.Combine(temp, "kaikukirjuri-1-spk.wav"), new byte[100]);

        Assert.Null(RecordingRecovery.Save(Path.Combine(temp, "kaikukirjuri-1-mic.wav"), output));

        Assert.Equal(2, Directory.GetFiles(temp).Length);
        Assert.Empty(Directory.GetFiles(output));
    }

    [Fact]
    public void The_recording_counts_as_saved_when_a_track_cannot_be_deleted()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        var output = Directory.CreateTempSubdirectory().FullName;
        var microphoneTrack = Path.Combine(temp, "kaikukirjuri-1-mic.wav");
        WriteTrack(microphoneTrack);
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-spk.wav"));
        using var openElsewhere = new FileStream(microphoneTrack, FileMode.Open, FileAccess.Read, FileShare.Read);

        var recording = RecordingRecovery.Save(microphoneTrack, output);

        Assert.Equal([recording], Directory.GetFiles(output));
    }

    [Fact]
    public void A_merge_that_fails_halfway_leaves_no_recording()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        var left = Path.Combine(temp, "kaikukirjuri-1-mic.wav");
        var right = Path.Combine(temp, "kaikukirjuri-1-spk.wav");
        var target = Path.Combine(temp, "t nauhoitus.wav");
        WriteTrack(left);
        WriteTrack(right);
        using var unreadableEnd = new FileStream(right, FileMode.Open, FileAccess.Read, FileShare.Read);
        unreadableEnd.Lock(40000, 1000);

        Assert.ThrowsAny<IOException>(() => Recorder.MergeToStereo(left, right, target));

        Assert.False(File.Exists(target));
    }

    [Fact]
    public void Tracks_are_kept_when_the_output_folder_is_not_available()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-mic.wav"));
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-spk.wav"));

        Assert.Null(RecordingRecovery.Save(Path.Combine(temp, "kaikukirjuri-1-mic.wav"), @"Q:\ei-ole-olemassa"));

        Assert.Equal(2, Directory.GetFiles(temp).Length);
    }

    [Fact]
    public void A_microphone_track_without_its_speaker_track_is_not_listed()
    {
        var temp = Directory.CreateTempSubdirectory().FullName;
        WriteTrack(Path.Combine(temp, "kaikukirjuri-1-mic.wav"));

        Assert.Empty(RecordingRecovery.FindInterrupted(temp));
    }

    /// <summary>Writes two seconds the way a crash leaves a track: the header was last updated by a flush and the writer was never closed properly.</summary>
    private static void WriteTrack(string path)
    {
        using var file = new MemoryStream();
        using var writer = new WaveFileWriter(file, new WaveFormat(16000, 16, 1));
        writer.Write(new byte[64000], 0, 64000);
        writer.Flush();
        File.WriteAllBytes(path, file.ToArray());
    }
}
