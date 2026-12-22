using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Kaikukirjuri.Transcription;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Kaikukirjuri.Tests;

/// <summary>
/// Testiääntä integraatiotesteille: suomenkielinen podcast-jakso (kolme puhujaa) ja hiljaisuutta.
/// Jakso ladataan kerran %TEMP%\kaikukirjuri-tests-kansioon. Mallit ladataan vain, jos
/// ympäristömuuttuja KAIKUKIRJURI_DOWNLOAD_MODELS=1 on asetettu.
/// </summary>
internal static class TestAudio
{
    public static float[] PodcastSamples(int seconds)
    {
        var path = Path.Combine(CacheFolder, "metsapalot.mp3");
        Download(PodcastUrl, path);
        return ReadMono16k(path, seconds);
    }

    public static float[] Silence(int seconds) => new float[SampleRate * seconds];

    /// <summary>Kirjoittaa kaksi näytetaulukkoa 16 kHz:n 16-bittiseksi stereo-WAV:ksi (vasen, oikea).</summary>
    public static void WriteStereo(string path, float[] left, float[] right)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(SampleRate, 16, 2));
        for (var i = 0; i < Math.Max(left.Length, right.Length); i++)
        {
            writer.WriteSample(i < left.Length ? left[i] : 0f);
            writer.WriteSample(i < right.Length ? right[i] : 0f);
        }
    }

    /// <summary>440 Hz:n siniääni annetulla näytetaajuudella.</summary>
    public static float[] Tone(int seconds, int sampleRate) =>
        [.. Enumerable.Range(0, sampleRate * seconds).Select(i => 0.3f * MathF.Sin(2 * MathF.PI * 440 * i / sampleRate))];

    /// <summary>Kirjoittaa näytteet 16-bittiseksi mono-WAV:ksi annetulla näytetaajuudella.</summary>
    public static void WriteMono(string path, float[] samples, int sampleRate)
    {
        using var writer = new WaveFileWriter(path, new WaveFormat(sampleRate, 16, 1));
        writer.WriteSamples(samples, 0, samples.Length);
    }

    /// <summary>
    /// Kirjoittaa mononäytteet 44,1 kHz:n stereo-MP3:ksi Windowsin omalla kooderilla,
    /// koska Media Foundationin MP3-kooderi ei hyväksy kaikkia näytetaajuuksia.
    /// </summary>
    public static void WriteMp3(string path, float[] samples, int sampleRate)
    {
        MediaFoundationApi.Startup();
        var source = new RawSourceWaveStream(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), 0, samples.Length * sizeof(float),
            WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        var stereo = new MonoToStereoSampleProvider(new WdlResamplingSampleProvider(source.ToSampleProvider(), 44100));
        MediaFoundationEncoder.EncodeToMp3(stereo.ToWaveProvider16(), path, 128000);
    }

    [ModuleInitializer]
    internal static void DownloadModelsIfRequested()
    {
        if (Environment.GetEnvironmentVariable("KAIKUKIRJURI_DOWNLOAD_MODELS") != "1")
            return;
        ModelStore.EnsureDownloadedAsync(new Progress<(string, double)>(), CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Downloads the file under a temporary name and renames it when complete, so that test classes and test runs that
    /// go on at the same time never read a half-written file.
    /// </summary>
    private static void Download(string url, string path)
    {
        lock (DownloadLock)
        {
            if (File.Exists(path)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var partial = $"{path}.{Guid.NewGuid():N}.part";
            try
            {
                using (var http = new HttpClient())
                using (var source = http.GetStreamAsync(url).GetAwaiter().GetResult())
                using (var target = File.Create(partial))
                    source.CopyTo(target);
                File.Move(partial, path);
            }
            catch (Exception e) when (!File.Exists(path))
            {
                throw new Xunit.SkipException($"Testiäänitettä ei saatu ladattua: {e.Message}");
            }
            catch (IOException)
            {
                // Another test run finished the same download first; its file is used.
            }
            finally
            {
                File.Delete(partial);
            }
        }
    }

    private static float[] ReadMono16k(string path, int seconds)
    {
        using var reader = new MediaFoundationReader(path);
        var resampled = new WdlResamplingSampleProvider(reader.ToSampleProvider().ToMono(), SampleRate);
        var samples = new float[SampleRate * seconds];
        var read = 0;
        while (read < samples.Length)
        {
            var n = resampled.Read(samples.AsSpan(read));
            if (n == 0) break;
            read += n;
        }
        return samples[..read];
    }

    private const int SampleRate = 16000;
    private static readonly Lock DownloadLock = new();
    private const string PodcastUrl = "https://media.transistor.fm/a1017be8/6870cf2e.mp3";
    private static readonly string CacheFolder = Path.Combine(Path.GetTempPath(), "kaikukirjuri-tests");
}
