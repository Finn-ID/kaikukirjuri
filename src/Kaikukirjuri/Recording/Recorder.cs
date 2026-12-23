using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Records the chosen microphone and the chosen audio output (loopback) as separate 16 kHz mono tracks and
/// merges them on stop into one stereo WAV: left channel = microphone, right = speakers.
/// Silence is played to the audio output during the recording, because WASAPI loopback produces no data
/// when nothing is playing; otherwise the tracks would drift apart.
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
            DeleteTracks(microphonePath, speakerPath);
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

    /// <summary>The highest peak 0–1 of the microphone since the previous call; resets the peak.</summary>
    public float TakeMicrophoneLevel() => microphoneTrack.TakeLevel();

    /// <summary>The highest peak 0–1 of the speakers since the previous call; resets the peak.</summary>
    public float TakeSpeakerLevel() => speakerTrack.TakeLevel();

    public double MicrophoneSeconds => microphoneTrack.Written.TotalSeconds;
    public double SpeakerSeconds => speakerTrack.Written.TotalSeconds;
    public bool MicrophoneHeard => microphoneTrack.HeardSignal;
    public bool SpeakerHeard => speakerTrack.HeardSignal;

    /// <summary>The duration of the recorded audio without pauses.</summary>
    public TimeSpan Recorded => microphoneTrack.Written;

    public bool IsPaused => microphoneTrack.IsPaused;

    /// <summary>Suspends writing on both tracks at the same time, so that they stay in step. The playing of silence continues.</summary>
    public void Pause() => microphoneTrack.IsPaused = speakerTrack.IsPaused = true;

    public void Resume() => microphoneTrack.IsPaused = speakerTrack.IsPaused = false;

    /// <summary>Raised with a reason in Finnish when either track or the playing of silence is interrupted. The caller stops the recording.</summary>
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
        DeleteTracks(microphonePath, speakerPath);
        return targetWavPath;
    }

    /// <summary>
    /// Releases the devices and deletes the unmerged temporary tracks. If the last Stop failed,
    /// the tracks are left in the temporary folder, so that the recording is not lost.
    /// </summary>
    public void Dispose()
    {
        microphoneTrack.Dispose();
        speakerTrack.Dispose();
        silencePlayer.Dispose();
        if (!stopFailed)
            DeleteTracks(microphonePath, speakerPath);
    }

    /// <summary>
    /// Deletes the temporary tracks. Tracks that another program keeps open, such as a virus scanner, stay in the
    /// temporary folder, so that a recording that is already saved is not reported as lost because of them.
    /// </summary>
    internal static void DeleteTracks(string microphonePath, string speakerPath)
    {
        try
        {
            File.Delete(microphonePath);
            File.Delete(speakerPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"The temporary tracks could not be deleted: {e.GetType().Name}");
        }
    }

    /// <summary>
    /// Merges the two mono tracks into a stereo WAV. If that fails halfway, for example on a full disk, the unfinished
    /// file is deleted, so that nobody takes it for a whole recording.
    /// </summary>
    // shortcut: the tracks are aligned by counting samples, not by hardware timestamps; the clocks of different audio devices
    // can drift seconds in an hour. Change to QPC timestamps if the drift causes trouble in practice.
    internal static void MergeToStereo(string leftPath, string rightPath, string targetPath)
    {
        using var left = new WaveFileReader(leftPath);
        using var right = new WaveFileReader(rightPath);
        var stereo = new MultiplexingWaveProvider([left, right], 2);
        stereo.ConnectInputToOutput(0, 0);
        stereo.ConnectInputToOutput(1, 1);
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        try
        {
            WaveFileWriter.CreateWaveFile(targetPath, stereo);
        }
        catch
        {
            File.Delete(targetPath);
            throw;
        }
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
