using System.Text.RegularExpressions;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Whisperin epävarmasti tunnistamien sanojen merkintä. Sana on epävarma, kun jonkin sen kirjaimia tai numeroita
/// sisältävän tokenin todennäköisyys jää alle <see cref="Threshold"/>. Minimi eikä keskiarvo, koska pitkä suomen
/// sana pilkkoutuu moneksi tokeniksi ja yksi väärin kuultu osa hukkuisi keskiarvoon. Merkityt sanat kulkevat
/// tekstissä merkkien <see cref="Start"/> ja <see cref="End"/> välissä litterointinäkymää varten, ja
/// <see cref="Clean"/> poistaa merkit ennen tiedostoon tallennusta ja leikepöydälle kopiointia.
/// </summary>
/// <example>
/// <code>
/// var marked = UncertainWords.Mark(" Hei Matti.", [(" Hei", 0.9f), (" Mat", 0.3f), ("ti", 0.4f), (".", 0.9f)]); // " Hei {Start}Matti{End}."
/// UncertainWords.Clean(marked); // " Hei Matti."
/// </code>
/// </example>
public static partial class UncertainWords
{
    /// <summary>Epävarman sanan alkumerkki (Unicoden yksityiskäyttöalue, ei esiinny Whisperin tekstissä).</summary>
    public const char Start = '\uE000';

    /// <summary>Epävarman sanan loppumerkki.</summary>
    public const char End = '\uE001';

    /// <summary>
    /// Tokentodennäköisyys, jonka alittava sana merkitään. Alle 0,5:n todennäköisyydellä malli piti vaihtoehtoisia
    /// tokeneita yhteensä todennäköisempinä kuin valitsemaansa. Suomenkielisellä podcast-näytteellä (large-v3-turbo)
    /// raja merkitsi noin 5 % sanoista, ja merkityissä olivat mukana väärin kuullut sanat.
    /// </summary>
    // shortcut: mitattu yhdellä podcast-näytteellä, ei palaveriäänellä; päivitetään, jos käsitesteissä oikein
    // tunnistettuja sanoja korostuu liikaa tai virheelliset jäävät korostamatta.
    public const float Threshold = 0.5f;

    /// <summary>
    /// Merkitsee segmentin tekstiin epävarmat sanat tokenien todennäköisyyksien perusteella. Sanojen tunnistus
    /// tokeneista: välilyönnillä alkava token aloittaa uuden sanan. Jos tokenien sanamäärä ei vastaa tekstin
    /// sanamäärää, teksti palautetaan merkitsemättä. Merkit ympäröivät sanan kirjain- ja numero-osan, joten
    /// välimerkit jäävät merkkien ulkopuolelle.
    /// </summary>
    /// <param name="tokens">Segmentin tokenit tekstin ja todennäköisyyden pareina; erikoistokenit ("[_BEG_]") ohitetaan.</param>
    public static string Mark(string text, IEnumerable<(string Text, float Probability)> tokens)
    {
        var probabilities = WordProbabilities(tokens);
        if (Word().Count(text) != probabilities.Count)
            return text;
        var index = 0;
        return Word().Replace(text, m => probabilities[index++] < Threshold ? Wrap(m.Value) : m.Value);
    }

    /// <summary>Poistaa epävarmuusmerkit tekstistä: epävarmat sanat ja epävarman puhujan rivimerkit (<see cref="UncertainSpeakers.Mark"/>).</summary>
    public static string Clean(string text) =>
        text.Replace(Start.ToString(), "").Replace(End.ToString(), "").Replace(UncertainSpeakers.Mark.ToString(), "");

    /// <summary>
    /// Pilkkoo merkityn tekstin peräkkäisiksi osiksi ilman merkkejä, kukin tiedolla, onko osa epävarma.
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
    /// Kokoaa tokenit sanoiksi ja palauttaa kunkin sanan kirjaimia tai numeroita sisältävien tokenien pienimmän
    /// todennäköisyyden; pelkistä välimerkeistä koostuva sana saa arvon 1.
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
