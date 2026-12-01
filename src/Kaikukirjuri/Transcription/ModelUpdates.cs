using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Tarkistaa, onko ladattujen mallien lähteessä uudempi tiedosto. Hugging Face kertoo HEAD-pyynnön
/// uudelleenohjausvastauksessa tiedoston sha256:n otsakkeessa X-Linked-ETag; sitä verrataan mallin
/// viereen tallennettuun sha256:een. Verkkopyyntö annetaan funktiona, joten vertailun voi testata ilman verkkoa.
/// </summary>
/// <example>
/// <code>
/// var outdated = await ModelUpdates.FindOutdatedAsync(ModelStore.UpdatableModels(), ModelUpdates.FetchSha256Async, ct);
/// </code>
/// </example>
public static class ModelUpdates
{
    /// <summary>
    /// Palauttaa mallit, joiden lähteen sha256 eroaa paikallisesta. Paikallinen sha256 lasketaan vain,
    /// kun lähde kertoo sha256-muotoisen tunnisteen. Malli ohitetaan, jos tunnistetta ei saada tai
    /// paikallista tiedostoa ei voi lukea, koska tarkistus on vapaaehtoinen eikä saa häiritä käyttöä.
    /// </summary>
    /// <param name="fetchRemoteSha256">Hakee osoitteen sha256:n tai palauttaa null, jos sitä ei saada.</param>
    public static async Task<IReadOnlyList<ModelFile>> FindOutdatedAsync(
        IEnumerable<ModelFile> models, Func<string, CancellationToken, Task<string?>> fetchRemoteSha256, CancellationToken ct)
    {
        var outdated = new List<ModelFile>();
        foreach (var model in models)
        {
            if (await fetchRemoteSha256(model.Url, ct) is not { } remote) continue;
            if (await TryLocalSha256Async(model.Path, ct) is { } local && local != remote)
                outdated.Add(model);
        }
        return outdated;
    }

    /// <summary>
    /// Hakee lähteen sha256:n HEAD-pyynnöllä seuraamatta uudelleenohjausta, koska X-Linked-ETag on vain
    /// Hugging Facen ensimmäisessä vastauksessa. Verkkovirhe ja aikakatkaisu palauttavat null.
    /// </summary>
    public static async Task<string?> FetchSha256Async(string url, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await Http.SendAsync(request, ct);
            return Sha256FromHeaders(response.Headers);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>Lukee sha256:n otsakkeesta X-Linked-ETag tai sen puuttuessa ETag; muu kuin sha256-muotoinen arvo → null.</summary>
    public static string? Sha256FromHeaders(HttpResponseHeaders headers) =>
        ParseSha256(FirstValue(headers, "X-Linked-ETag")) ?? ParseSha256(FirstValue(headers, "ETag"));

    /// <summary>
    /// Poistaa ETagista heikon tunnisteen etuliitteen ja lainausmerkit ja palauttaa arvon pienillä
    /// kirjaimilla, jos se on 64 heksamerkin sha256; muuten null.
    /// </summary>
    /// <example>
    /// <code>
    /// ParseSha256("W/\"1FC7…69\""); // -> "1fc7…69"
    /// ParseSha256("\"0x8DCEC02114CE24B\""); // -> null
    /// </code>
    /// </example>
    public static string? ParseSha256(string? etag)
    {
        if (etag is null) return null;
        var tag = etag.Trim();
        if (tag.StartsWith("W/", StringComparison.Ordinal)) tag = tag[2..];
        tag = tag.Trim('"');
        return tag.Length == 64 && tag.All(Uri.IsHexDigit) ? tag.ToLowerInvariant() : null;
    }

    /// <summary>
    /// Palauttaa mallin sivutiedostoon tallennetun sha256:n. Jos sivutiedosto puuttuu tai on rikki,
    /// laskee sha256:n tiedostosta ja tallentaa sen. Lukuvirhe → null.
    /// </summary>
    public static async Task<string?> TryLocalSha256Async(string modelPath, CancellationToken ct)
    {
        var sidecar = ModelStore.Sha256PathOf(modelPath);
        try
        {
            if (File.Exists(sidecar) && ParseSha256(await File.ReadAllTextAsync(sidecar, ct)) is { } stored)
                return stored;
            string hash;
            await using (var stream = File.OpenRead(modelPath))
                hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ct));
            await File.WriteAllTextAsync(sidecar, hash, ct);
            return hash;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? FirstValue(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;

    private const int HeadTimeoutSeconds = 10;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(HeadTimeoutSeconds),
    };
}
