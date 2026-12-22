using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Nauhoittaa valitun mikrofonin ja valitun äänilähdön (loopback) erillisinä 16 kHz:n monoraitoina ja
/// yhdistää ne pysäytettäessä yhdeksi stereo-WAV:ksi: vasen kanava = mikrofoni, oikea = kaiuttimet.
/// Äänilähdölle toistetaan nauhoituksen ajan hiljaisuutta, koska WASAPI-loopback ei tuota dataa,
/// kun mikään ei soi; muuten raidat ajautuisivat erilleen.
/// </summary>
/// <example>
/// <code>
/// using var recorder = new Recorder(microphone, output, Path.GetTempPath());
/// recorder.Start();
/// // ...
/// var wav = recorder.Stop(@"C:\Users\x\Kaikukirjuri\2026-10-20 14-30 nauhoitus.wav");
/// </code>
/// </example>
public sealed class Recorder : IDisposable
{
    public Recorder(MMDevice microphone, MMDevice output, string tempFolder)
    {
        var stamp = Guid.NewGuid().ToString("N");
        microphonePath = Path.Combine(tempFolder, $"kaikukirjuri-{stamp}{MicrophoneSuffix}");
        speakerPath = Path.Combine(tempFolder, $"kaikukirjuri-{stamp}{SpeakerSuffix}");
        TrackRecorder? mic = null;
        TrackRecorder? spk = null;
        try
        {
            mic = new TrackRecorder(new WasapiRecorderBuilder().WithDevice(microphone).WithFormat(TrackFormat).Build(), microphonePath);
            spk = new TrackRecorder(new WasapiRecorderBuilder().WithDevice(output).WithLoopbackCapture().WithFormat(TrackFormat).Build(), speakerPath);
            silencePlayer = new WasapiPlayerBuilder().WithDevice(output).Build();
            silencePlayer.Init(new SilenceProvider(TrackFormat));
        }
        catch
        {
            mic?.Dispose();
            spk?.Dispose();
            DeleteTemporaryTracks();
            throw;
        }
        microphoneTrack = mic;
        speakerTrack = spk;
        microphoneTrack.Faulted += e => Faulted?.Invoke(MicrophoneFault(e.Message));
        speakerTrack.Faulted += e => Faulted?.Invoke($"Äänilähtö: {e.Message}");
        silencePlayer.PlaybackStopped += (_, e) =>
        {
            if (e.Exception is not null) Faulted?.Invoke($"Äänilähdön toisto pysähtyi: {e.Exception.Message}");
        };
    }

    public DateTime StartedAt { get; private set; }

    /// <summary>Mikrofonin suurin huippu 0–1 edellisestä kutsusta lähtien; nollaa huipun.</summary>
    public float TakeMicrophoneLevel() => microphoneTrack.TakeLevel();

    /// <summary>Kaiuttimien suurin huippu 0–1 edellisestä kutsusta lähtien; nollaa huipun.</summary>
    public float TakeSpeakerLevel() => speakerTrack.TakeLevel();

    public double MicrophoneSeconds => microphoneTrack.Written.TotalSeconds;
    public double SpeakerSeconds => speakerTrack.Written.TotalSeconds;
    public bool MicrophoneHeard => microphoneTrack.HeardSignal;
    public bool SpeakerHeard => speakerTrack.HeardSignal;

    /// <summary>Nauhoitetun äänen kesto ilman taukoja.</summary>
    public TimeSpan Recorded => microphoneTrack.Written;

    public bool IsPaused => microphoneTrack.IsPaused;

    /// <summary>Keskeyttää kirjoituksen molemmilta raidoilta yhtä aikaa, jotta ne pysyvät tahdissa. Hiljaisuuden toisto jatkuu.</summary>
    public void Pause() => microphoneTrack.IsPaused = speakerTrack.IsPaused = true;

    public void Resume() => microphoneTrack.IsPaused = speakerTrack.IsPaused = false;

    /// <summary>Laukeaa suomenkielisellä syyllä, kun jompikumpi raita tai hiljaisuuden toisto keskeytyy. Kutsuja pysäyttää nauhoituksen.</summary>
    public event Action<string>? Faulted;

    /// <summary>The <see cref="Faulted"/> reason for a failure of the microphone track.</summary>
    public static string MicrophoneFault(string message) => MicrophoneFaultPrefix + message;

    /// <summary>Whether a <see cref="Faulted"/> reason concerns the microphone track.</summary>
    public static bool IsMicrophoneFault(string reason) => reason.StartsWith(MicrophoneFaultPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Starts both tracks. The microphone goes first, because an idle one can take a second to wake up, and tracks that
    /// start at different times stay out of step for the whole recording.
    /// </summary>
    public void Start()
    {
        silencePlayer.Play();
        microphoneTrack.Start();
        speakerTrack.Start();
        StartedAt = DateTime.Now;
    }

    /// <summary>
    /// Stops the tracks, writes the stereo WAV to the given path, deletes the temporary tracks and returns the path.
    /// When a track cannot be closed (for example on a full disk) or the target cannot be written, the temporary tracks
    /// are kept and Stop can be called again with another path.
    /// </summary>
    public string Stop(string targetWavPath)
    {
        stopFailed = true;
        try
        {
            microphoneTrack.Stop();
        }
        finally
        {
            try
            {
                speakerTrack.Stop();
            }
            finally
            {
                silencePlayer.Stop();
            }
        }
        MergeToStereo(microphonePath, speakerPath, targetWavPath);
        stopFailed = false;
        DeleteTemporaryTracks();
        return targetWavPath;
    }

    /// <summary>
    /// Vapauttaa laitteet ja poistaa yhdistämättömät väliaikaisraidat. Jos viimeisin Stop epäonnistui,
    /// raidat jätetään väliaikaiskansioon, jotta nauhoitus ei katoa.
    /// </summary>
    public void Dispose()
    {
        microphoneTrack.Dispose();
        speakerTrack.Dispose();
        silencePlayer.Dispose();
        if (!stopFailed)
            DeleteTemporaryTracks();
    }

    private void DeleteTemporaryTracks()
    {
        File.Delete(microphonePath);
        File.Delete(speakerPath);
    }

    // shortcut: raidat kohdistetaan näytteitä laskemalla, ei laitteistoaikaleimoilla; eri äänilaitteiden kellot
    // voivat ajautua sekunteja tunnissa. Päivitetään QPC-aikaleimoihin, jos ajautuminen haittaa käytössä.
    internal static void MergeToStereo(string leftPath, string rightPath, string targetPath)
    {
        using var left = new WaveFileReader(leftPath);
        using var right = new WaveFileReader(rightPath);
        var stereo = new MultiplexingWaveProvider([left, right], 2);
        stereo.ConnectInputToOutput(0, 0);
        stereo.ConnectInputToOutput(1, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        WaveFileWriter.CreateWaveFile(targetPath, stereo);
    }

    private readonly TrackRecorder microphoneTrack;
    private readonly TrackRecorder speakerTrack;
    private readonly WasapiPlayer silencePlayer;
    private readonly string microphonePath;
    private readonly string speakerPath;
    private bool stopFailed;

    internal const string MicrophoneSuffix = "-mic.wav";
    internal const string SpeakerSuffix = "-spk.wav";
    private const string MicrophoneFaultPrefix = "Mikrofoni: ";

    private static readonly WaveFormat TrackFormat = new(16000, 16, 1);
}
