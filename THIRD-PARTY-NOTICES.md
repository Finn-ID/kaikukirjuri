# Third-party notices

Kaikukirjuri is licensed under the [MIT License](LICENSE). It uses the
following third-party components, each under its own license.

## Libraries included in the release package

| Component | License | Source |
|---|---|---|
| NAudio | MIT | https://github.com/naudio/NAudio |
| Whisper.net (incl. whisper.cpp / ggml native runtimes, CPU and Vulkan) | MIT | https://github.com/sandrohanea/whisper.net, https://github.com/ggml-org/whisper.cpp |
| sherpa-onnx | Apache-2.0 | https://github.com/k2-fsa/sherpa-onnx |
| ONNX Runtime | MIT | https://github.com/microsoft/onnxruntime |
| .NET runtime and libraries (incl. Microsoft.Extensions.AI.Abstractions, System.Numerics.Tensors) | MIT | https://github.com/dotnet |

## Models downloaded by the app at runtime

The models are not part of this repository or the release package. The app
downloads them from the sources below to `%LOCALAPPDATA%\Kaikukirjuri\models`.

| Model | License | Source |
|---|---|---|
| Whisper large-v3-turbo, large-v3 (OpenAI, ggml format) | MIT | https://huggingface.co/ggerganov/whisper.cpp |
| Finnish-NLP fine-tuned Whisper models (ggml format, optional) | Apache-2.0 | https://huggingface.co/Finnish-NLP/Finnish-finetuned-whisper-models-ggml-format |
| Silero VAD v6.2.0 (ggml format) | MIT | https://github.com/snakers4/silero-vad, https://huggingface.co/sandrohanea/whisper.net |
| pyannote segmentation-3.0 (ONNX export by sherpa-onnx) | MIT | https://huggingface.co/pyannote/segmentation-3.0, https://huggingface.co/csukuangfj/sherpa-onnx-pyannote-segmentation-3-0 |
| 3D-Speaker CAM++ speaker embedding (zh_en 16k common advanced, trained on Chinese and English speaker data, ONNX export by sherpa-onnx) | Apache-2.0 | https://github.com/modelscope/3D-Speaker, https://modelscope.cn/models/iic/speech_campplus_sv_zh_en_16k-common_advanced, https://github.com/k2-fsa/sherpa-onnx/releases/tag/speaker-recongition-models |

The full license texts are available at the sources listed above.
