namespace Kaikukirjuri.Transcription;

/// <summary>
/// Tuning of <see cref="SpeakerClustering.Refine"/>: how similar two speakers must be to be merged and how little
/// speech makes a speaker too small to keep.
/// </summary>
/// <param name="MergeSimilarity">Speakers whose centroids have at least this cosine similarity are merged.</param>
/// <param name="MinShare">A speaker with a smaller share of all speech than this (0-1) is merged into the nearest speaker.</param>
/// <param name="MinSeconds">A speaker with less speech than this many seconds is merged into the nearest speaker.</param>
public sealed record SpeakerRefinement(double MergeSimilarity, double MinShare, double MinSeconds)
{
    /// <summary>
    /// Chosen on seven AMI meetings, four Finnish meetings and the test podcast, after a sherpa clustering threshold of
    /// 0.75. Merge limits from 0.7 to 0.85 behave the same, because centroids of one voice rarely get closer than that
    /// after the small speakers are folded in; below 0.7 different speakers merge and the diarization error jumps
    /// (0.65 gave 0.139 against 0.113), so 0.75 sits in the middle of the safe range. A share of 3 % removes spurious
    /// speakers (without it the AMI count error is +2.4 speakers on average). The 3 s floor only matters when the
    /// speech is shorter than about 100 s, because above that the share is larger; on the long meetings it gives
    /// exactly the same result as 8 s did. 8 s was too much for a short clip: a real speaker with a few seconds of
    /// speech was folded into another voice, so a one-minute recording with three speakers came out with two.
    /// </summary>
    public static readonly SpeakerRefinement Default = new(0.75, 0.03, 3);
}

/// <summary>
/// Post-processes an over-split diarization: merges speakers with similar voices, folds speakers with almost no
/// speech into the nearest speaker, enforces a maximum speaker count and rates how clearly each span belongs to its
/// speaker. Pure logic over speaker embeddings, so it is tested with synthetic vectors.
/// </summary>
/// <example>
/// <code>
/// var refined = SpeakerClustering.Refine(spans, embeddings, SpeakerRefinement.Default, maxSpeakers: 3);
/// </code>
/// </example>
public static class SpeakerClustering
{
    /// <summary>
    /// Returns the spans with merged speakers, renumbered 0, 1, 2… in order of first appearance, and each span's
    /// <see cref="SpeakerSpan.Confidence"/> set.
    /// </summary>
    /// <param name="spans">Diarization spans ordered by start time, typically produced with a deliberately low clustering threshold.</param>
    /// <param name="embeddings">One speaker embedding per span, or null for a span too short to embed; same order as <paramref name="spans"/>.</param>
    /// <param name="refinement">Merge limit and small-speaker cutoffs.</param>
    /// <param name="maxSpeakers">The most speakers to return; null for no limit. The result may have fewer.</param>
    /// <remarks>
    /// Confidence is the cosine similarity of the span's embedding to its own speaker's centroid (without the span
    /// itself) minus the highest similarity to any other centroid: near 0 means doubtful, large means clear. It is null for a span without an
    /// embedding and when only one speaker remains. Spans of speakers that have no embedded span at all take the
    /// speaker of the nearest span in time. When no span has an embedding at all, the maximum is applied by time alone:
    /// the speakers with the most speech stay, and the spans of the others take the nearest kept speaker in time.
    /// </remarks>
    public static List<SpeakerSpan> Refine(IReadOnlyList<SpeakerSpan> spans, IReadOnlyList<float[]?> embeddings, SpeakerRefinement refinement, int? maxSpeakers = null)
    {
        if (spans.Count != embeddings.Count)
            throw new ArgumentException("Every span needs exactly one embedding entry.", nameof(embeddings));

        var vectors = embeddings.Select(Normalize).ToList();
        var clusters = BuildClusters(spans, vectors);
        if (clusters.Count == 0)
            return Renumber(spans, CapWithoutEmbeddings(spans, maxSpeakers), vectors, []);

        var totalSpeech = spans.Sum(s => Seconds(s));
        MergeSimilar(clusters, refinement.MergeSimilarity);
        MergeSmall(clusters, totalSpeech, refinement);
        MergeToLimit(clusters, maxSpeakers);

        var labels = AssignSpeakers(spans, clusters);
        return Renumber(spans, labels, vectors, clusters);
    }

    /// <summary>
    /// The sherpa speaker of every span when no span could be embedded, so voices cannot be compared: with a maximum,
    /// the speakers with the most speech stay and the spans of the others take the speaker of the nearest span in time
    /// that belongs to a kept speaker.
    /// </summary>
    private static List<int> CapWithoutEmbeddings(IReadOnlyList<SpeakerSpan> spans, int? maxSpeakers)
    {
        if (maxSpeakers is not { } max)
            return [.. spans.Select(s => s.Speaker)];
        var kept = spans.GroupBy(s => s.Speaker)
            .OrderByDescending(group => group.Sum(Seconds))
            .Take(Math.Max(1, max))
            .Select(group => group.Key)
            .ToHashSet();
        var anchored = spans.Where(s => kept.Contains(s.Speaker)).ToList();
        return [.. spans.Select(s => kept.Contains(s.Speaker) ? s.Speaker : anchored.MinBy(a => Gap(a, s)).Speaker)];
    }

    /// <summary>One cluster per sherpa speaker that has at least one embedded span; the vectors are summed so that clusters merge exactly.</summary>
    private static List<Cluster> BuildClusters(IReadOnlyList<SpeakerSpan> spans, IReadOnlyList<double[]?> vectors)
    {
        var bySpeaker = new Dictionary<int, Cluster>();
        for (var i = 0; i < spans.Count; i++)
        {
            if (!bySpeaker.TryGetValue(spans[i].Speaker, out var cluster))
                bySpeaker[spans[i].Speaker] = cluster = new Cluster([spans[i].Speaker]);
            cluster.Speech += Seconds(spans[i]);
            if (vectors[i] is { } vector)
                cluster.Add(vector);
        }
        return [.. bySpeaker.Values.Where(c => c.Count > 0)];
    }

    /// <summary>Repeatedly merges the most similar pair while its similarity reaches the limit.</summary>
    private static void MergeSimilar(List<Cluster> clusters, double limit)
    {
        while (clusters.Count > 1 && MostSimilarPair(clusters) is var (a, b, similarity) && similarity >= limit)
            Merge(clusters, a, b);
    }

    /// <summary>Folds the speaker with the least speech into its nearest speaker until none is too small.</summary>
    private static void MergeSmall(List<Cluster> clusters, double totalSpeech, SpeakerRefinement refinement)
    {
        while (clusters.Count > 1)
        {
            var smallest = clusters.MinBy(c => c.Speech)!;
            if (smallest.Speech >= refinement.MinSeconds && smallest.Speech >= refinement.MinShare * totalSpeech)
                return;
            var nearest = clusters.Where(c => c != smallest).MaxBy(c => Cosine(c.Sum, smallest.Sum))!;
            Merge(clusters, nearest, smallest);
        }
    }

    /// <summary>Merges the most similar pairs, whatever their similarity, until at most the given number of speakers remain.</summary>
    private static void MergeToLimit(List<Cluster> clusters, int? maxSpeakers)
    {
        while (maxSpeakers is { } max && clusters.Count > Math.Max(1, max))
        {
            var (a, b, _) = MostSimilarPair(clusters);
            Merge(clusters, a, b);
        }
    }

    /// <summary>The pair of clusters with the highest centroid similarity; the first such pair when several tie.</summary>
    private static (Cluster A, Cluster B, double Similarity) MostSimilarPair(List<Cluster> clusters)
    {
        var best = (A: clusters[0], B: clusters[1], Similarity: double.NegativeInfinity);
        for (var i = 0; i < clusters.Count; i++)
            for (var j = i + 1; j < clusters.Count; j++)
            {
                var similarity = Cosine(clusters[i].Sum, clusters[j].Sum);
                if (similarity > best.Similarity)
                    best = (clusters[i], clusters[j], similarity);
            }
        return best;
    }

    /// <summary>Moves everything of <paramref name="from"/> into <paramref name="into"/> and removes it.</summary>
    private static void Merge(List<Cluster> clusters, Cluster into, Cluster from)
    {
        into.Labels.AddRange(from.Labels);
        into.Speech += from.Speech;
        into.Add(from.Sum, from.Count);
        clusters.Remove(from);
    }

    /// <summary>The cluster of every span: its speaker's cluster, or for a speaker without any embedded span the cluster of the nearest embedded span in time.</summary>
    private static List<int> AssignSpeakers(IReadOnlyList<SpeakerSpan> spans, List<Cluster> clusters)
    {
        var clusterOfLabel = clusters
            .SelectMany((cluster, index) => cluster.Labels.Select(label => (label, index)))
            .ToDictionary(x => x.label, x => x.index);
        var anchored = spans.Where(s => clusterOfLabel.ContainsKey(s.Speaker)).ToList();
        return [.. spans.Select(s => clusterOfLabel.TryGetValue(s.Speaker, out var index)
            ? index
            : clusterOfLabel[anchored.MinBy(a => Gap(a, s)).Speaker])];
    }

    /// <summary>Numbers the clusters in order of first appearance and rates each span against the final centroids.</summary>
    private static List<SpeakerSpan> Renumber(IReadOnlyList<SpeakerSpan> spans, List<int> clusterOfSpan, IReadOnlyList<double[]?> vectors, List<Cluster> clusters)
    {
        var numbers = new Dictionary<int, int>();
        var result = new List<SpeakerSpan>(spans.Count);
        for (var i = 0; i < spans.Count; i++)
        {
            numbers.TryAdd(clusterOfSpan[i], numbers.Count);
            result.Add(spans[i] with { Speaker = numbers[clusterOfSpan[i]], Confidence = Confidence(vectors[i], clusterOfSpan[i], clusters) });
        }
        return result;
    }

    /// <summary>
    /// Similarity to the own centroid, without the span's own embedding, minus the highest similarity to another
    /// centroid; null without an embedding, without another speaker, or when the span is the only embedded one of its
    /// speaker (nothing is left to compare it with).
    /// </summary>
    private static double? Confidence(double[]? vector, int own, List<Cluster> clusters)
    {
        if (vector is null || clusters.Count < 2 || clusters[own].Count < 2)
            return null;
        var ownCentroid = clusters[own].Sum.Zip(vector, (x, y) => x - y).ToArray();
        var other = clusters.Where((_, index) => index != own).Max(c => Cosine(vector, c.Sum));
        return Cosine(vector, ownCentroid) - other;
    }

    /// <summary>The embedding scaled to length 1; null for a missing, all-zero or non-finite embedding, which carries no usable voice.</summary>
    private static double[]? Normalize(float[]? embedding)
    {
        if (embedding is null)
            return null;
        var norm = Math.Sqrt(embedding.Sum(x => (double)x * x));
        return norm == 0 || !double.IsFinite(norm) ? null : [.. embedding.Select(x => x / norm)];
    }

    /// <summary>Cosine similarity of two vectors of the same length.</summary>
    private static double Cosine(double[] a, double[] b)
    {
        double dot = 0, normA = 0, normB = 0;
        for (var i = 0; i < a.Length; i++)
        {
            dot += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }
        return dot / Math.Sqrt(normA * normB);
    }

    /// <summary>Length of a span in seconds.</summary>
    private static double Seconds(SpeakerSpan span) => (span.End - span.Start).TotalSeconds;

    /// <summary>Seconds between two spans; 0 when they overlap.</summary>
    private static double Gap(SpeakerSpan a, SpeakerSpan b) =>
        Math.Max(0, Math.Max(a.Start.TotalSeconds, b.Start.TotalSeconds) - Math.Min(a.End.TotalSeconds, b.End.TotalSeconds));

    /// <summary>The sherpa speaker labels merged into one speaker, their summed normalized embeddings and total speech seconds.</summary>
    private sealed class Cluster(List<int> labels)
    {
        public List<int> Labels { get; } = labels;
        public double[] Sum { get; private set; } = [];
        public int Count { get; private set; }
        public double Speech { get; set; }

        public void Add(double[] vector, int count = 1)
        {
            Sum = Count == 0 ? [.. vector] : [.. Sum.Zip(vector, (x, y) => x + y)];
            Count += count;
        }
    }
}
