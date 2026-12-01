using Kaikukirjuri.Transcription;

namespace Kaikukirjuri.Tests;

public class ModelStoreTests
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
}
