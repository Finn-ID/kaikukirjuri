using Kaikukirjuri.Recording;
using NAudio.Wave;

namespace Kaikukirjuri.Tests;

public class RecorderTests
{
    [SkippableFact, Trait("Category", "Integration")]
    public void Two_seconds_gives_stereo_16k_wav_with_equal_channels()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "ei äänilaitteita");
        var dir = Directory.CreateTempSubdirectory().FullName;

        using var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(2000);
        var path = recorder.Stop(Path.Combine(dir, "t nauhoitus.wav"));

        using var reader = new WaveFileReader(path);
        Assert.Equal(2, reader.WaveFormat.Channels);
        Assert.Equal(16000, reader.WaveFormat.SampleRate);
        Assert.InRange(reader.TotalTime.TotalSeconds, 1.5, 3.0);
        Assert.InRange(recorder.SpeakerSeconds, recorder.MicrophoneSeconds - 0.3, recorder.MicrophoneSeconds + 0.3);
        Assert.True(recorder.SpeakerSeconds > 1.5, $"kaiutinraita {recorder.SpeakerSeconds:F2} s");
        Assert.Equal([path], Directory.GetFiles(dir, "*.wav"));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Paused_time_is_left_out_of_both_tracks()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "ei äänilaitteita");
        var dir = Directory.CreateTempSubdirectory().FullName;

        using var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(1000);
        recorder.Pause();
        Assert.True(recorder.IsPaused);
        Thread.Sleep(1000);
        recorder.Resume();
        Thread.Sleep(1000);
        var path = recorder.Stop(Path.Combine(dir, "t nauhoitus.wav"));

        using var reader = new WaveFileReader(path);
        Assert.InRange(reader.TotalTime.TotalSeconds, 1.5, 2.5);
        Assert.InRange(recorder.Recorded.TotalSeconds, 1.5, 2.5);
        Assert.InRange(recorder.SpeakerSeconds, recorder.MicrophoneSeconds - 0.3, recorder.MicrophoneSeconds + 0.3);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Tracks_of_a_running_recording_can_be_recovered()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "no audio devices");
        var dir = Directory.CreateTempSubdirectory().FullName;
        var copy = Directory.CreateTempSubdirectory().FullName;

        using var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(2500);
        foreach (var track in Directory.GetFiles(dir))
            File.Copy(track, Path.Combine(copy, Path.GetFileName(track)));
        var recording = RecordingRecovery.Save(Assert.Single(RecordingRecovery.FindInterrupted(copy)), copy);

        using var reader = new WaveFileReader(recording!);
        Assert.InRange(reader.TotalTime.TotalSeconds, 1, 3);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Dispose_without_stop_removes_temporary_tracks()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "ei äänilaitteita");
        var dir = Directory.CreateTempSubdirectory().FullName;

        var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(300);
        recorder.Dispose();

        Assert.Empty(Directory.GetFiles(dir));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Dispose_after_failed_stop_keeps_temporary_tracks()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "ei äänilaitteita");
        var dir = Directory.CreateTempSubdirectory().FullName;

        var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(300);
        Assert.ThrowsAny<IOException>(() => recorder.Stop(@"Q:\ei-ole-olemassa\t nauhoitus.wav"));
        recorder.Dispose();

        Assert.Equal(2, Directory.GetFiles(dir, "*.wav").Length);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Stop_can_be_retried_with_another_path_when_target_is_unavailable()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "ei äänilaitteita");
        var dir = Directory.CreateTempSubdirectory().FullName;

        using var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(500);

        Assert.ThrowsAny<IOException>(() => recorder.Stop(@"Q:\ei-ole-olemassa\t nauhoitus.wav"));
        var path = recorder.Stop(Path.Combine(dir, "t nauhoitus.wav"));

        Assert.True(File.Exists(path));
        Assert.Equal([path], Directory.GetFiles(dir, "*.wav"));
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Tracks_are_kept_for_the_recovery_when_a_track_cannot_be_written()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "no audio devices");
        var dir = Directory.CreateTempSubdirectory().FullName;

        var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(2500);
        using (FailWritesToMicrophoneTrack(dir))
        {
            Thread.Sleep(1000);
            Assert.ThrowsAny<IOException>(() => recorder.Stop(Path.Combine(dir, "t nauhoitus.wav")));
            recorder.Dispose();
        }
        var recording = RecordingRecovery.Save(Assert.Single(RecordingRecovery.FindInterrupted(dir)), dir);

        using var reader = new WaveFileReader(recording!);
        Assert.InRange(reader.TotalTime.TotalSeconds, 3, 5);
    }

    [SkippableFact, Trait("Category", "Integration")]
    public void Stop_can_be_retried_when_a_track_cannot_be_written()
    {
        var microphone = AudioDevices.DefaultMicrophone();
        var output = AudioDevices.DefaultOutput();
        Skip.If(microphone is null || output is null, "no audio devices");
        var dir = Directory.CreateTempSubdirectory().FullName;
        var target = Path.Combine(dir, "t nauhoitus.wav");

        using var recorder = new Recorder(microphone!, output!, dir);
        recorder.Start();
        Thread.Sleep(2500);
        using (FailWritesToMicrophoneTrack(dir))
        {
            Thread.Sleep(1000);
            Assert.ThrowsAny<IOException>(() => recorder.Stop(target));
            recorder.Stop(target);
        }

        using var reader = new WaveFileReader(target);
        Assert.InRange(reader.TotalTime.TotalSeconds, 3, 5);
        Assert.Equal([target], Directory.GetFiles(dir));
    }

    /// <summary>Locks the rest of the microphone track until disposed, so that writing to it fails as on a full disk.</summary>
    private static FileStream FailWritesToMicrophoneTrack(string dir)
    {
        var track = new FileStream(Directory.GetFiles(dir, "*-mic.wav").Single(), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        track.Lock(track.Length, int.MaxValue);
        return track;
    }
}
