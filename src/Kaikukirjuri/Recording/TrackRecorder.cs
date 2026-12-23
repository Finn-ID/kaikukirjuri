using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Writes one WASAPI source (microphone or loopback) to a WAV file and keeps track of the audio level.
/// The source is assumed to deliver 16-bit PCM; the sample rate and channel count come from the source.
/// Buffers marked with WASAPI's Silent flag are written as zeros, because their content must not be interpreted as audio.
/// </summary>
public sealed class TrackRecorder : IDisposable
{
    public TrackRecorder(WasapiRecorder capture, string wavPath)
    {
        this.capture = capture;
        writer = new WaveFileWriter(wavPath, capture.WaveFormat);
        capture.DataAvailable += OnDataAvailable;
        capture.RecordingStopped += (_, e) => { if (e.Exception is not null) Faulted?.Invoke(e.Exception); };
    }

    /// <summary>The highest peak value 0–1 since the previous call; resets the peak. 0 during a pause and in silence.</summary>
    public float TakeLevel() => level.Take();

    /// <summary>
    /// Whether signal at speech level has come from the track: the peak of some written buffer has reached the same
    /// limit (-40 dBFS) below which the transcription skips spans.
    /// </summary>
    public bool HeardSignal { get; private set; }

    /// <summary>The duration of the audio written so far.</summary>
    public TimeSpan Written => TimeSpan.FromSeconds((double)bytesWritten / capture.WaveFormat.AverageBytesPerSecond);

    /// <summary>During a pause the buffers are not written and the level is not measured; the capture goes on, so that resuming is immediate.</summary>
    public bool IsPaused { get; set; }

    /// <summary>Raised when the device is disconnected or writing fails (e.g. disk full). The saved part is kept.</summary>
    public event Action<Exception>? Faulted;

    public void Start() => capture.StartRecording();

    public void Stop()
    {
        capture.StopRecording();
        CloseFile();
    }

    public void Dispose()
    {
        capture.Dispose();
        CloseFile();
    }

    /// <summary>
    /// Closes the file once. A close that fails still releases the file, and its last flushed header stays valid, so
    /// later calls do nothing instead of failing on a closed file.
    /// </summary>
    private void CloseFile()
    {
        lock (writer)
        {
            if (closed) return;
            closed = true;
            writer.Dispose();
        }
    }

    private void OnDataAvailable(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        if (buffer.IsEmpty) return; // NAudio raises the event with a zero-length buffer after every data packet
        if (IsPaused)
        {
            level.Take();
            return;
        }
        var silent = flags.HasFlag(AudioClientBufferFlags.Silent);
        var peak = silent ? 0 : level.Add(buffer);
        if (peak >= Transcription.Transcriber.MinSpeechPeak) HeardSignal = true;
        try
        {
            lock (writer)
            {
                writer.Write(silent ? new byte[buffer.Length] : buffer);
                FlushEverySecond(buffer.Length);
            }
            bytesWritten += buffer.Length;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            capture.DataAvailable -= OnDataAvailable;
            if (ex is IOException) Faulted?.Invoke(ex);
        }
    }

    /// <summary>
    /// Updates the WAV header about once a second of audio. Without it the header is written only when the track is closed,
    /// so a crash would leave a file that no reader opens.
    /// </summary>
    private void FlushEverySecond(int bytes)
    {
        bytesSinceFlush += bytes;
        if (bytesSinceFlush < capture.WaveFormat.AverageBytesPerSecond) return;
        writer.Flush();
        bytesSinceFlush = 0;
    }

    private readonly PeakMeter level = new();
    private readonly WasapiRecorder capture;
    private readonly WaveFileWriter writer;
    private long bytesWritten;
    private int bytesSinceFlush;
    private bool closed;
}
