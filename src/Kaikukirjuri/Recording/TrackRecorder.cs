using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Kaikukirjuri.Recording;

/// <summary>
/// Kirjoittaa yhden WASAPI-lähteen (mikrofoni tai loopback) WAV-tiedostoon ja pitää kirjaa äänitasosta.
/// Lähteen oletetaan toimittavan 16-bittistä PCM:ää; näytteenottotaajuus ja kanavamäärä tulevat lähteeltä.
/// WASAPI:n Silent-lipulla merkityt puskurit kirjoitetaan nollina, koska niiden sisältöä ei saa tulkita ääneksi.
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

    /// <summary>Suurin huippuarvo 0–1 edellisestä kutsusta lähtien; nollaa huipun. Tauolla ja hiljaisuudessa 0.</summary>
    public float TakeLevel() => level.Take();

    /// <summary>
    /// Onko raidalta tullut puhetasoista signaalia: jonkin kirjoitetun puskurin huippu on yltänyt samaan
    /// rajaan (-40 dBFS), jonka alittavat jaksot litterointi ohittaa.
    /// </summary>
    public bool HeardSignal { get; private set; }

    /// <summary>Tähän mennessä kirjoitetun äänen kesto.</summary>
    public TimeSpan Written => TimeSpan.FromSeconds((double)bytesWritten / capture.WaveFormat.AverageBytesPerSecond);

    /// <summary>Tauolla puskureita ei kirjoiteta eikä tasoa mitata; kaappaus jatkuu, jotta jatkaminen on välitön.</summary>
    public bool IsPaused { get; set; }

    /// <summary>Laukeaa, kun laite irtoaa tai kirjoitus epäonnistuu (esim. levy täynnä). Tallennettu osa säilyy.</summary>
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
        if (buffer.IsEmpty) return; // NAudio laukaisee tapahtuman nollapituisella puskurilla jokaisen datapaketin jälkeen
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
