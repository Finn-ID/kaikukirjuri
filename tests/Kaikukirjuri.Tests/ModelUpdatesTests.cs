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
    private readonly string folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "kaikukirjuri-tests", Guid.NewGuid().ToString("N"))).FullName;
}
