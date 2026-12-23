using Kaikukirjuri.Recording;
using Kaikukirjuri.Transcription;
using NAudio.Wave;

namespace Kaikukirjuri.Tests;

/// <summary>
/// The whole chain with real audio devices: the podcast is played to the audio output, Recorder records the loopback
/// and the microphone, and TranscriptionJob transcribes the result. Plays sound from the speakers, so it is run only
/// on request: KAIKUKIRJURI_PLAY_AUDIO=1.
/// </summary>
public class EndToEndTests(ITestOutputHelper output)
{
    [Fact, Trait("Category", "Integration")]
    public async Task Played_podcast_is_transcribed_as_other_speaker()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("KAIKUKIRJURI_PLAY_AUDIO") != "1", "aseta KAIKUKIRJURI_PLAY_AUDIO=1");
        Assert.SkipWhen(!ModelStore.AllPresent(), "mallit puuttuvat");
        var microphone = AudioDevices.DefaultMicrophone();
        var speakers = AudioDevices.DefaultOutput();
        Assert.SkipWhen(microphone is null || speakers is null, "ei äänilaitteita");

        var dir = Directory.CreateTempSubdirectory().FullName;
        var startedAt = new DateTime(2026, 10, 20, 15, 0, 0);
        using var player = new WasapiPlayerBuilder().WithDevice(speakers!).Build();
        player.Init(new RawSourceWaveStream(new MemoryStream(ToPcm16(TestAudio.PodcastSamples(20))), new WaveFormat(16000, 16, 1)));

        using var recorder = new Recorder(microphone!, speakers!, dir);
        recorder.Start();
        player.Play();
        Thread.Sleep(21000);
        player.Stop();
        output.WriteLine($"tasot: mikrofoni {recorder.TakeMicrophoneLevel():F2}, kaiuttimet {recorder.TakeSpeakerLevel():F2}");
        var wav = recorder.Stop(Path.Combine(dir, $"{OutputFiles.BaseName(startedAt)} nauhoitus.wav"));

        var (text, _) = await TranscriptionJob.RunAsync(wav, startedAt, new TranscriptionOptions(null, dir), new Progress<string>(output.WriteLine), CancellationToken.None);
        output.WriteLine(text);

        Assert.Contains("metsäpalo", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("] Puhuja ", text);
    }

    private static byte[] ToPcm16(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
            BitConverter.TryWriteBytes(bytes.AsSpan(i * 2), (short)(Math.Clamp(samples[i], -1f, 1f) * short.MaxValue));
        return bytes;
    }
}
