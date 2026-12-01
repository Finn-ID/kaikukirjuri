using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class ModelUpdatesTests : IDisposable
{
    [Theory]
    [InlineData("\"1FC70F774D38EB169993AC391EEA357EF47C88757EF72EE5943879B7E8E2BC69\"", Sha)]
    [InlineData("W/\"1fc70f774d38eb169993ac391eea357ef47c88757ef72ee5943879b7e8e2bc69\"", Sha)]
    [InlineData(Sha, Sha)]
    [InlineData("\"0x8DCEC02114CE24B\"", null)]
    [InlineData("W/\"f-mY2VvLxuxB7KhsoOdQTlMTccuAQ\"", null)]
    [InlineData("\"c7d9f3332a950355d5a77d85000f05e6f45435ea\"", null)]
    [InlineData(null, null)]
    public void Etag_is_accepted_only_as_sha256(string? etag, string? expected) =>
        Assert.Equal(expected, ModelUpdates.ParseSha256(etag));

    [Fact]
    public void Linked_etag_wins_over_plain_etag_and_plain_etag_is_fallback()
    {
        using var redirect = new HttpResponseMessage();
        redirect.Headers.TryAddWithoutValidation("X-Linked-ETag", $"\"{Sha}\"");
        redirect.Headers.TryAddWithoutValidation("ETag", "\"0x8DCEC02114CE24B\"");
        using var plain = new HttpResponseMessage();
        plain.Headers.TryAddWithoutValidation("ETag", $"\"{Sha}\"");
        using var none = new HttpResponseMessage();

        Assert.Equal(Sha, ModelUpdates.Sha256FromHeaders(redirect.Headers));
        Assert.Equal(Sha, ModelUpdates.Sha256FromHeaders(plain.Headers));
        Assert.Null(ModelUpdates.Sha256FromHeaders(none.Headers));
    }

    [Fact]
    public void GitHub_release_download_url_maps_to_release_api_and_asset_name()
    {
        var asset = ModelUpdates.GitHubReleaseAssetOf(
            "https://github.com/k2-fsa/sherpa-onnx/releases/download/speaker-recongition-models/3dspeaker_campplus.onnx");

        Assert.Equal(new GitHubReleaseAsset("https://api.github.com/repos/k2-fsa/sherpa-onnx/releases/tags/speaker-recongition-models", "3dspeaker_campplus.onnx"), asset);
    }

    [Theory]
    [InlineData("https://huggingface.co/ggerganov/whisper.cpp/resolve/main/ggml-large-v3-turbo.bin")]
    [InlineData("https://github.com/k2-fsa/sherpa-onnx/blob/master/README.md")]
    [InlineData("not a url")]
    public void Other_urls_are_not_github_release_assets(string url) =>
        Assert.Null(ModelUpdates.GitHubReleaseAssetOf(url));

    [Fact]
    public void Digest_of_the_named_asset_is_read_from_release_json()
    {
        const string json = $$"""
            {"tag_name":"models","assets":[
              {"name":"other.onnx","digest":"sha256:{{OtherSha}}"},
              {"name":"wanted.onnx","digest":"sha256:{{UpperSha}}"},
              {"name":"no-digest.onnx","digest":null},
              {"name":"md5.onnx","digest":"md5:0123"}]}
            """;

        Assert.Equal(Sha, ModelUpdates.Sha256FromGitHubRelease(json, "wanted.onnx"));
        Assert.Null(ModelUpdates.Sha256FromGitHubRelease(json, "no-digest.onnx"));
        Assert.Null(ModelUpdates.Sha256FromGitHubRelease(json, "md5.onnx"));
        Assert.Null(ModelUpdates.Sha256FromGitHubRelease(json, "missing.onnx"));
        Assert.Null(ModelUpdates.Sha256FromGitHubRelease("""{"message":"Not Found"}""", "wanted.onnx"));
    }

    [Fact]
    public async Task Missing_sidecar_is_computed_once_and_saved()
    {
        var model = WriteModel("malli");

        var hash = await ModelUpdates.TryLocalSha256Async(model.Path, CancellationToken.None);

        Assert.Equal(Sha256Of("malli"), hash);
        Assert.Equal(hash, File.ReadAllText(ModelStore.Sha256PathOf(model.Path)));
        File.WriteAllText(model.Path, "muuttunut");
        Assert.Equal(hash, await ModelUpdates.TryLocalSha256Async(model.Path, CancellationToken.None));
    }

    [Fact]
    public async Task Differing_remote_sha256_is_reported_and_matching_is_not()
    {
        var same = WriteModel("sama");
        var changed = WriteModel("vanha");
        var remote = new Dictionary<string, string?> { [same.Url] = Sha256Of("sama"), [changed.Url] = Sha256Of("uusi") };

        var outdated = await ModelUpdates.FindOutdatedAsync([same, changed], (url, _) => Task.FromResult(remote[url]), CancellationToken.None);

        Assert.Equal(new[] { changed }, outdated);
    }

    [Fact]
    public async Task Without_remote_sha256_nothing_is_compared_or_hashed()
    {
        var model = WriteModel("malli");

        var outdated = await ModelUpdates.FindOutdatedAsync([model], (_, _) => Task.FromResult<string?>(null), CancellationToken.None);

        Assert.Empty(outdated);
        Assert.False(File.Exists(ModelStore.Sha256PathOf(model.Path)));
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private ModelFile WriteModel(string content)
    {
        var path = Path.Combine(folder, content + ".bin");
        File.WriteAllText(path, content);
        return new ModelFile(path, "https://example.test/" + content);
    }

    private static string Sha256Of(string content) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private const string Sha = "1fc70f774d38eb169993ac391eea357ef47c88757ef72ee5943879b7e8e2bc69";
    private const string UpperSha = "1FC70F774D38EB169993AC391EEA357EF47C88757EF72EE5943879B7E8E2BC69";
    private const string OtherSha = "e6af4d4c444f3dab01d991bb9b7d5af98eb979e329f6c8880a19d5553561ed25";
    private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kaikukirjuri-tests", Guid.NewGuid().ToString("N"))).FullName;
}
