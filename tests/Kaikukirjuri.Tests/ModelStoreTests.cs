using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class ModelStoreTests : IDisposable
{
    [Fact]
    public void Catalog_starts_with_the_default_turbo_model()
    {
        var first = ModelStore.WhisperModels[0];

        Assert.Equal("ggml-large-v3-turbo.bin", first.FileName);
        Assert.Equal(ModelStore.WhisperPath, ModelStore.PathOf(first));
        Assert.Contains(ModelStore.WhisperModels, m => m.FileName == "ggml-model-fi-large-v3.bin");
    }

    [Fact]
    public void Catalog_model_is_found_by_path_and_custom_file_is_not()
    {
        var finnish = ModelStore.WhisperModels.Single(m => m.FileName == "ggml-model-fi-large-v3.bin");

        Assert.Equal(finnish, ModelStore.FindWhisperModel(ModelStore.PathOf(finnish)));
        Assert.Equal(ModelStore.WhisperModels[0], ModelStore.FindWhisperModel(null));
        Assert.Null(ModelStore.FindWhisperModel(@"D:\omat\malli.bin"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_first_download_becomes_the_model_and_leaves_no_previous_version(bool sourcePublishesChecksum)
    {
        await DownloadAsync("new", sourcePublishesChecksum ? Sha256Of("new") : null);

        Assert.Equal("new", File.ReadAllText(model));
        Assert.Equal(Sha256Of("new"), File.ReadAllText(ModelStore.Sha256PathOf(model)));
        Assert.Empty(ModelStore.PreviousModelsOf([model]));
    }

    [Fact]
    public async Task A_damaged_download_is_refused_and_changes_nothing()
    {
        await DownloadAsync("old", null);
        var before = Directory.GetFiles(folder);

        await Assert.ThrowsAsync<InvalidDataException>(() => DownloadAsync("damaged", Sha256Of("new")));

        Assert.Equal("old", File.ReadAllText(model));
        Assert.Equal(before, Directory.GetFiles(folder));
    }

    [Fact]
    public async Task An_update_keeps_the_latest_replaced_version_and_the_user_can_go_back_and_forth()
    {
        await DownloadAsync("first", null);
        await DownloadAsync("second", null);
        await DownloadAsync("third", null);
        Assert.Equal(new[] { model }, ModelStore.PreviousModelsOf([model]).Select(m => m.ModelPath));

        ModelStore.RestorePrevious(model);
        Assert.Equal(("second", "third"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));

        ModelStore.RestorePrevious(model);
        Assert.Equal(("third", "second"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    }

    [Fact]
    public async Task A_version_the_user_has_gone_back_from_is_not_offered_again_but_a_newer_one_is()
    {
        await DownloadAsync("good", null);
        await DownloadAsync("bad", null);
        ModelStore.RestorePrevious(model);

        Assert.Empty(await OutdatedWhenSourceHas("good"));
        Assert.Empty(await OutdatedWhenSourceHas("bad"));
        Assert.Single(await OutdatedWhenSourceHas("newer"));
    }

    public ModelStoreTests() => model = Path.Combine(folder, "model.bin");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private async Task DownloadAsync(string content, string? publishedSha256)
    {
        using var http = new HttpClient(new FixedAnswer(content));
        await ModelStore.DownloadAsync(http, new ModelFile(model, Url), (_, _) => Task.FromResult(publishedSha256), new Progress<(string, double)>(), CancellationToken.None);
    }

    private Task<IReadOnlyList<ModelFile>> OutdatedWhenSourceHas(string content) =>
        ModelUpdates.FindOutdatedAsync([new ModelFile(model, Url)], (_, _) => Task.FromResult<string?>(Sha256Of(content)), CancellationToken.None);

    private static string Sha256Of(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private const string Url = "https://example.test/model.bin";
    private readonly string folder = Directory.CreateTempSubdirectory("kaikukirjuri-tests-").FullName;
    private readonly string model;

    /// <summary>Answers every request with the same text, without a network.</summary>
    private sealed class FixedAnswer(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(content) });
    }
}
