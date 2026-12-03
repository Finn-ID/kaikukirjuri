using System.Globalization;
using System.Text;

namespace Kaikukirjuri.Tests.DiarizationEval;

/// <summary>One RTTM "SPEAKER" row: file id, start and duration in seconds, and the speaker label.</summary>
internal readonly record struct RttmSegment(string File, double Start, double Duration, string Speaker)
{
    public double End => Start + Duration;
}

/// <summary>
/// Reads and writes the RTTM diarization format (one "SPEAKER file 1 start duration NA NA label NA NA" row per
/// speech segment), the reference format of the public diarization corpora and of the dscore and pyannote tools.
/// </summary>
/// <example>
/// <code>
/// var segments = Rttm.Read("SPEAKER meeting 1 0.000 4.500 &lt;NA&gt; &lt;NA&gt; alice &lt;NA&gt; &lt;NA&gt;");
/// File.WriteAllText("out.rttm", Rttm.Write(segments));
/// </code>
/// </example>
internal static class Rttm
{
    /// <summary>Parses RTTM text; rows of other types (such as "SPKR-INFO") and blank lines are skipped.</summary>
    /// <exception cref="FormatException">A SPEAKER row has too few fields or a number that cannot be read.</exception>
    public static List<RttmSegment> Read(string text) =>
        [.. text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length > 0 && fields[0] == "SPEAKER")
            .Select(ParseRow)];

    /// <summary>Formats segments as RTTM rows, one per line, with a dot as the decimal separator.</summary>
    public static string Write(IEnumerable<RttmSegment> segments)
    {
        var text = new StringBuilder();
        foreach (var s in segments)
            text.Append(CultureInfo.InvariantCulture, $"SPEAKER {s.File} 1 {s.Start:F3} {s.Duration:F3} <NA> <NA> {s.Speaker} <NA> <NA>\n");
        return text.ToString();
    }

    /// <summary>Converts the fields of one SPEAKER row; the speaker label is the eighth field.</summary>
    private static RttmSegment ParseRow(string[] fields)
    {
        if (fields.Length < MinimumFields)
            throw new FormatException($"An RTTM row needs at least {MinimumFields} fields, found {fields.Length}.");
        return new RttmSegment(
            fields[1],
            double.Parse(fields[3], CultureInfo.InvariantCulture),
            double.Parse(fields[4], CultureInfo.InvariantCulture),
            fields[7]);
    }

    private const int MinimumFields = 8;
}
