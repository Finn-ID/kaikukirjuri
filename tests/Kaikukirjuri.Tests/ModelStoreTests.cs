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

        Assert.Equal("ggml-large-v3-turbo-q8_0.bin", first.FileName);
        Assert.Contains(ModelStore.WhisperModels, m => m.FileName == "ggml-model-fi-large-v3.bin");
        Assert.Contains(ModelStore.WhisperModels, m => m.FileName == "ggml-large-v3-turbo.bin");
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
        Assert.Empty(Unused());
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
    public async Task An_update_keeps_the_replaced_version_and_the_user_can_go_back_and_forth()
    {
        await DownloadAsync("first", null);
        await DownloadAsync("second", null);
        Assert.Equal(model, Assert.Single(Unused()).ReplacedBy);

        ModelStore.RestorePrevious(model);
        Assert.Equal(("first", "second"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));

        ModelStore.RestorePrevious(model);
        Assert.Equal(("second", "first"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    }

    [Fact]
    public async Task The_next_update_never_deletes_the_kept_version_but_waits_until_the_user_has_removed_it()
    {
        await DownloadAsync("first", null);
        await DownloadAsync("second", null);

        await Assert.ThrowsAsync<IOException>(() => DownloadAsync("third", null));
        Assert.Equal(("second", "first"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));

        await ModelStore.RemoveAsync(Unused().Single(), File.Delete, CancellationToken.None);
        await DownloadAsync("third", null);
        Assert.Equal(("third", "second"), (File.ReadAllText(model), File.ReadAllText(ModelStore.PreviousPathOf(model))));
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

        Assert.False(await ModelStore.RemoveAsync(Unused().Single(), _ => { }, CancellationToken.None));
        Assert.True(await ModelStore.RemoveAsync(Unused().Single(), File.Delete, CancellationToken.None));

        Assert.Empty(Unused());
        Assert.Empty(await OutdatedWhenSourceHas("bad"));
        Assert.Single(await OutdatedWhenSourceHas("newer"));
    }

    [Fact]
    public async Task A_silent_connection_ends_the_download_but_the_users_own_cancel_stays_a_cancel()
    {
        var limit = TimeSpan.FromMilliseconds(50);

        await Assert.ThrowsAsync<IOException>(() => ModelStore.ReadOrGiveUpAsync(new SilentStream(), new byte[1], limit, CancellationToken.None));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ModelStore.ReadOrGiveUpAsync(new SilentStream(), new byte[1], limit, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void The_earlier_default_is_used_only_until_the_current_one_exists()
    {
        var (current, earlier) = (Path.Combine(folder, "current.bin"), Path.Combine(folder, "earlier.bin"));

        Assert.Equal(current, ModelStore.CurrentOrEarlier(current, earlier));
        NewFile("earlier.bin");
        Assert.Equal(earlier, ModelStore.CurrentOrEarlier(current, earlier));
        NewFile("current.bin");
        Assert.Equal(current, ModelStore.CurrentOrEarlier(current, earlier));
    }

    [Fact]
    public void Only_optional_models_that_are_not_in_use_are_listed()
    {
        var used = NewFile("used.bin");
        var other = NewFile("other.bin");

        var unused = ModelStore.UnusedModelsOf([used, other], [used, other, Path.Combine(folder, "missing.bin")], inUse: used);

        Assert.Equal(new UnusedModel(other, null), Assert.Single(unused));
        Assert.False(unused[0].CanRestore);
    }

    [Fact]
    public async Task The_previous_version_of_a_removed_menu_model_stays_listed_and_can_take_its_place()
    {
        await DownloadAsync("old", null);
        await DownloadAsync("new", null);
        IReadOnlyList<UnusedModel> Listed() => ModelStore.UnusedModelsOf(File.Exists(model) ? [model] : [], [model], inUse: Path.Combine(folder, "default.bin"));

        await ModelStore.RemoveAsync(Listed().Single(m => !m.CanRestore), File.Delete, CancellationToken.None);
        Assert.True(Assert.Single(Listed()).CanRestore);

        ModelStore.RestorePrevious(model);
        Assert.Equal("old", File.ReadAllText(model));
        Assert.Equal(new UnusedModel(model, null), Assert.Single(Listed()));
    }

    [Fact]
    public void A_model_in_use_through_a_linked_folder_is_not_listed()
    {
        var linked = NewFile("used.bin");
        var otherPath = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "link")).FullName, "used.bin");
        File.Copy(linked, otherPath);

        Assert.Empty(ModelStore.UnusedModelsOf([], [linked], inUse: otherPath));
        Assert.Single(ModelStore.UnusedModelsOf([], [linked], inUse: Path.Combine(folder, "gone.bin")));
    }

    [Fact]
    public async Task Removal_is_suggested_only_after_the_trial_period_and_not_for_a_kept_file()
    {
        await DownloadAsync("old", null);
        File.SetLastWriteTimeUtc(model, DateTime.UtcNow.AddYears(-1));
        await DownloadAsync("new", null);
        var afterTrial = DateTime.UtcNow + ModelStore.TrialPeriod + TimeSpan.FromMinutes(1);
        var previous = Unused().Single();

        Assert.Null(ModelStore.SuggestedForRemoval(Unused(), [], DateTime.UtcNow));
        Assert.Equal(previous, ModelStore.SuggestedForRemoval(Unused(), [], afterTrial));
        Assert.Null(ModelStore.SuggestedForRemoval(Unused(), [previous.FileName], afterTrial));
        Assert.Null(ModelStore.SuggestedForRemoval([new UnusedModel(model, null)], [], afterTrial));

        File.SetLastWriteTimeUtc(ModelStore.PreviousPathOf(model), DateTime.UtcNow.AddYears(-1));
        ModelStore.RestorePrevious(model);
        Assert.Null(ModelStore.SuggestedForRemoval(Unused(), [], DateTime.UtcNow));
    }

    public ModelStoreTests() => model = Path.Combine(folder, "model.bin");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private async Task DownloadAsync(string content, string? publishedSha256)
    {
        using var http = new HttpClient(new FixedAnswer(content));
        await ModelStore.DownloadAsync(http, new ModelFile(model, Url), (_, _) => Task.FromResult(publishedSha256), new Progress<(string, double)>(), CancellationToken.None);
    }

    private IReadOnlyList<UnusedModel> Unused() => ModelStore.UnusedModelsOf([model], [], model);

    private string NewFile(string name)
    {
        var path = Path.Combine(folder, name);
        File.WriteAllText(path, name);
        return path;
    }

    private Task<IReadOnlyList<ModelFile>> OutdatedWhenSourceHas(string content) =>
        ModelUpdates.FindOutdatedAsync([new ModelFile(model, Url)], (_, _) => Task.FromResult<string?>(Sha256Of(content)), CancellationToken.None);

    private static string Sha256Of(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    private const string Url = "https://example.test/model.bin";
    private readonly string folder = Directory.CreateTempSubdirectory("kaikukirjuri-tests-").FullName;
    private readonly string model;

    /// <summary>Never sends anything, like a connection that has gone silent.</summary>
    private sealed class SilentStream : MemoryStream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }
    }

    /// <summary>Answers every request with the same text, without a network.</summary>
    private sealed class FixedAnswer(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StringContent(content) });
    }
}
