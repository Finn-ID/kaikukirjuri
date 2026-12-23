using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Kaikukirjuri.Transcription;

/// <summary>
/// Checks whether the source of a downloaded model has a newer file by comparing the source's sha256 with the one
/// saved next to the model. Hugging Face gives the sha256 in the X-Linked-ETag header of a HEAD redirect response;
/// for a GitHub release asset it comes from the release API's asset digest. The network request is passed in as a
/// function, so the comparison can be tested without a network.
/// </summary>
/// <example>
/// <code>
/// var outdated = await ModelUpdates.FindOutdatedAsync(ModelStore.UpdatableModels(), ModelUpdates.FetchSha256Async, ct);
/// </code>
/// </example>
public static class ModelUpdates
{
    /// <summary>
    /// Returns the models whose source has another sha256 than the local file. The local sha256 is calculated only when
    /// the source gives an identifier in the sha256 form. A model is skipped when there is no identifier or the local file
    /// cannot be read, because the check is optional and must not disturb the user. A version that the user has gone back
    /// from is skipped too: it is the one kept as the previous version.
    /// </summary>
    /// <param name="fetchRemoteSha256">Fetches the sha256 of an address, or returns null when it is not available.</param>
    public static async Task<IReadOnlyList<ModelFile>> FindOutdatedAsync(
        IEnumerable<ModelFile> models, Func<string, CancellationToken, Task<string?>> fetchRemoteSha256, CancellationToken ct)
    {
        var outdated = new List<ModelFile>();
        foreach (var model in models)
        {
            if (await fetchRemoteSha256(model.Url, ct) is not { } remote) continue;
            if (await TryLocalSha256Async(model.Path, ct) is not { } local || local == remote) continue;
            if (await TryLocalSha256Async(ModelStore.PreviousPathOf(model.Path), ct) != remote)
                outdated.Add(model);
        }
        return outdated;
    }

    /// <summary>
    /// Fetches the sha256 of a model's source: from the GitHub release API for a GitHub release download URL,
    /// otherwise from the headers of a HEAD request. A network error, timeout or unexpected response returns null.
    /// </summary>
    public static async Task<string?> FetchSha256Async(string url, CancellationToken ct)
    {
        try
        {
            return GitHubReleaseAssetOf(url) is { } asset
                ? await FetchGitHubDigestAsync(asset, ct)
                : await FetchHeaderSha256Async(url, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Recognises a GitHub release download URL and returns the release API URL and the asset name; any other URL
    /// returns null.
    /// </summary>
    /// <example>
    /// <code>
    /// GitHubReleaseAssetOf("https://github.com/o/r/releases/download/v1/m.onnx");
    /// // -> ("https://api.github.com/repos/o/r/releases/tags/v1", "m.onnx")
    /// </code>
    /// </example>
    public static GitHubReleaseAsset? GitHubReleaseAssetOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Host != "github.com") return null;
        var parts = uri.AbsolutePath.Trim('/').Split('/');
        return parts is [var owner, var repo, "releases", "download", var tag, var name]
            ? new GitHubReleaseAsset($"https://api.github.com/repos/{owner}/{repo}/releases/tags/{tag}", Uri.UnescapeDataString(name))
            : null;
    }

    /// <summary>
    /// Reads the sha256 of the named asset from a GitHub release API response, where the digest has the form
    /// "sha256:&lt;hex&gt;". A missing asset or digest returns null.
    /// </summary>
    public static string? Sha256FromGitHubRelease(string releaseJson, string assetName)
    {
        using var release = JsonDocument.Parse(releaseJson);
        if (!release.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var asset = assets.EnumerateArray().FirstOrDefault(a => a.TryGetProperty("name", out var n) && n.GetString() == assetName);
        if (asset.ValueKind != JsonValueKind.Object || !asset.TryGetProperty("digest", out var digest)) return null;
        return digest.GetString() is { } value && value.StartsWith(Sha256DigestPrefix, StringComparison.Ordinal)
            ? ParseSha256(value[Sha256DigestPrefix.Length..])
            : null;
    }

    /// <summary>
    /// HEAD request without following the redirect, because X-Linked-ETag is only in Hugging Face's first response.
    /// </summary>
    private static async Task<string?> FetchHeaderSha256Async(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, url);
        using var response = await Http.SendAsync(request, ct);
        return Sha256FromHeaders(response.Headers);
    }

    /// <summary>Fetches the release from the GitHub API, which requires a User-Agent header.</summary>
    private static async Task<string?> FetchGitHubDigestAsync(GitHubReleaseAsset asset, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, asset.ReleaseApiUrl);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) return null;
        return Sha256FromGitHubRelease(await response.Content.ReadAsStringAsync(ct), asset.Name);
    }

    /// <summary>Reads the sha256 from the X-Linked-ETag header, or ETag if it is missing; a value not in sha256 form → null.</summary>
    public static string? Sha256FromHeaders(HttpResponseHeaders headers) =>
        ParseSha256(FirstValue(headers, "X-Linked-ETag")) ?? ParseSha256(FirstValue(headers, "ETag"));

    /// <summary>
    /// Removes the weak identifier prefix and the quotation marks from an ETag and returns the value in lowercase
    /// if it is a sha256 of 64 hex characters; otherwise null.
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
    /// Returns the sha256 saved in the model's side file. If the side file is missing or broken,
    /// calculates the sha256 from the file and saves it. A read error → null.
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

    private const string Sha256DigestPrefix = "sha256:";
    private const string UserAgent = "Kaikukirjuri";
    private const int HeadTimeoutSeconds = 10;
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(HeadTimeoutSeconds),
    };
}

/// <summary>A GitHub release asset: the API URL of its release and the asset's file name.</summary>
public sealed record GitHubReleaseAsset(string ReleaseApiUrl, string Name);
