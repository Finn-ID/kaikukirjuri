using System.Text.RegularExpressions;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Marks the words that Whisper recognized with uncertainty. A word is uncertain when the probability of any of its
/// tokens that contain letters or digits is below <see cref="Threshold"/>. Minimum and not mean, because a long Finnish
/// word splits into many tokens and one misheard part would drown in the mean. The marked words travel
/// in the text between the <see cref="Start"/> and <see cref="End"/> marks for the transcript view, and
/// <see cref="Clean"/> removes the marks before saving to a file and copying to the clipboard.
/// </summary>
/// <example>
/// <code>
/// var marked = UncertainWords.Mark(" Hei Matti.", [(" Hei", 0.9f), (" Mat", 0.3f), ("ti", 0.4f), (".", 0.9f)]); // " Hei {Start}Matti{End}."
/// UncertainWords.Clean(marked); // " Hei Matti."
/// </code>
/// </example>
public static partial class UncertainWords
{
    /// <summary>Start mark of an uncertain word (Unicode private use area, does not occur in Whisper's text).</summary>
    public const char Start = '\uE000';

    /// <summary>End mark of an uncertain word.</summary>
    public const char End = '\uE001';

    /// <summary>
    /// Token probability below which a word is marked. At a probability below 0.5 the model considered the alternative
    /// tokens together more likely than the one it chose. On a Finnish podcast sample (large-v3-turbo)
    /// the limit marked about 5 % of the words, and the marked ones included the misheard words.
    /// </summary>
    // shortcut: measured with one podcast sample, not with meeting audio; change if in manual testing too many correctly
    // recognized words are highlighted or wrong ones stay unhighlighted.
    public const float Threshold = 0.5f;

    /// <summary>
    /// Marks the uncertain words in the text of a segment based on the token probabilities. Recognizing words
    /// from tokens: a token starting with a space starts a new word. If the word count of the tokens does not match the word count
    /// of the text, the text is returned unmarked. The marks surround the letter and digit part of a word, so
    /// punctuation stays outside the marks.
    /// </summary>
    /// <param name="tokens">The tokens of the segment as pairs of text and probability; special tokens ("[_BEG_]") are skipped.</param>
    public static string Mark(string text, IEnumerable<(string Text, float Probability)> tokens)
    {
        var probabilities = WordProbabilities(tokens);
        if (Word().Count(text) != probabilities.Count)
            return text;
        var index = 0;
        return Word().Replace(text, m => probabilities[index++] < Threshold ? Wrap(m.Value) : m.Value);
    }

    /// <summary>Removes the uncertainty marks from the text: the marks around uncertain words and the line marks of an uncertain speaker (<see cref="UncertainSpeakers.Mark"/>).</summary>
    public static string Clean(string text) =>
        text.Replace(Start.ToString(), "").Replace(End.ToString(), "").Replace(UncertainSpeakers.Mark.ToString(), "");

    /// <summary>
    /// Splits a marked text into consecutive parts without the marks, each with the information whether the part is uncertain.
    /// </summary>
    /// <example>
    /// <code>
    /// Parts("Hei {Start}Matti{End}.") // ("Hei ", false), ("Matti", true), (".", false)
    /// </code>
    /// </example>
    public static IEnumerable<(string Text, bool Uncertain)> Parts(string text)
    {
        var uncertain = false;
        var from = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] is not Start and not End)
                continue;
            if (i > from)
                yield return (text[from..i], uncertain);
            if (i < text.Length)
                uncertain = text[i] == Start;
            from = i + 1;
        }
    }

    /// <summary>
    /// Joins the tokens into words and returns for each word the lowest probability of its tokens that contain
    /// letters or digits; a word that consists of punctuation only gets the value 1.
    /// </summary>
    /// <example>
    /// <code>
    /// WordProbabilities([("[_BEG_]", 0.1f), (" Mat", 0.2f), ("ti", 0.4f), (",", 0.1f), (" moi", 0.9f)]) // [0.2, 0.9]
    /// </code>
    /// </example>
    internal static List<float> WordProbabilities(IEnumerable<(string Text, float Probability)> tokens) =>
        [.. GroupIntoWords(tokens).Select(word => word.Where(t => t.Text.Any(char.IsLetterOrDigit)).Select(t => t.Value).Append(1f).Min())];

    /// <summary>
    /// Groups the tokens of a segment into words: a token starting with whitespace (or following a whitespace-only
    /// token) starts a new word, and special tokens ("[_BEG_]") and whitespace-only tokens are dropped.
    /// Each token carries a value of the caller's choice (probability, timing…).
    /// </summary>
    /// <example>
    /// <code>
    /// GroupIntoWords([("[_BEG_]", 0), (" Mat", 1), ("ti", 2), (",", 3), (" moi", 4)]) // [[(" Mat", 1), ("ti", 2), (",", 3)], [(" moi", 4)]]
    /// </code>
    /// </example>
    internal static List<List<(string Text, T Value)>> GroupIntoWords<T>(IEnumerable<(string Text, T Value)> tokens)
    {
        var words = new List<List<(string, T)>>();
        var newWord = true;
        foreach (var token in tokens)
        {
            if (IsSpecial(token.Text))
                continue;
            if (string.IsNullOrWhiteSpace(token.Text))
            {
                newWord = true;
                continue;
            }
            if (newWord || char.IsWhiteSpace(token.Text[0]))
                words.Add([]);
            newWord = false;
            words[^1].Add(token);
        }
        return words;
    }

    private static bool IsSpecial(string token) =>
        (token.StartsWith("[_", StringComparison.Ordinal) && token.EndsWith(']'))
        || (token.StartsWith("<|", StringComparison.Ordinal) && token.EndsWith("|>", StringComparison.Ordinal));

    private static string Wrap(string word)
    {
        var first = 0;
        while (first < word.Length && !char.IsLetterOrDigit(word[first])) first++;
        if (first == word.Length)
            return word;
        var last = word.Length - 1;
        while (!char.IsLetterOrDigit(word[last])) last--;
        return $"{word[..first]}{Start}{word[first..(last + 1)]}{End}{word[(last + 1)..]}";
    }

    [GeneratedRegex(@"\S+")]
    private static partial Regex Word();
}
