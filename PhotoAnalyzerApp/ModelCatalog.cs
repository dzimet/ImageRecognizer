using System.Collections.Generic;
using System.Linq;

namespace PhotoAnalyzer
{
    public sealed record ModelAsset(string FileName, string Url, string Sha256);

    public sealed record ModelZipMember(string Member, string Sha256);

    public sealed record ModelZip(string FileName, string Url, IReadOnlyList<ModelZipMember> Members);

    // Single source of truth for first-run model provisioning (P1-18). Mirrors
    // scripts/get-model.sh: identical immutable URLs and the SHA256 pins in
    // scripts/model-checksums.txt. Keep the two in sync when bumping an artifact.
    public static class ModelCatalog
    {
        public static readonly IReadOnlyList<ModelAsset> Files = new[]
        {
            new ModelAsset("mobilenetv2-7.onnx",
                "https://github.com/onnx/models/raw/4c46cd00fbdb7cd30b6c1c17ab54f2e1f4f7b177/validated/vision/classification/mobilenet/model/mobilenetv2-7.onnx",
                "c1c513582d56afceff8516c73804e484c81c6a830712ab6d682253f4a3cd042f"),
            new ModelAsset("imagenet_classes.txt",
                "https://raw.githubusercontent.com/pytorch/hub/a6fc887fbbbda0dd37c440bf8a145f1da6707d6b/imagenet_classes.txt",
                "1f386e0d1cb6e28b9c2dac651c3dea6801e98ad1b41a14ce6bb1a093d72069f5"),
            new ModelAsset("clip-vit-base-patch16-vision.onnx",
                "https://huggingface.co/xplato/clip-vit-base-patch16-vision-onnx/resolve/a118e0583c63cc058b472a49fc7d08c01988ed56/model.onnx",
                "1cbd15a878d4a021b9ba13bceec6730fa43a5ac211fecf07d61266e12c324ff5"),
            new ModelAsset("clip-vit-base-patch16-text.onnx",
                "https://huggingface.co/xplato/clip-vit-base-patch16-text-onnx/resolve/e17fd7cbd40725d8a4b1177dc6924ce2a9588ef2/model.onnx",
                "09a87e94678a82167363f92f914162ec813bfc19107edd06af99939a690b42a4"),
            new ModelAsset("clip-vocab.json",
                "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/1c7590e262dd0f131ae553346b24560cf76210/vocab.json",
                "5047b556ce86ccaf6aa22b3ffccfc52d391ea4accdab9c2f2407da5b742d4363"),
            new ModelAsset("clip-merges.txt",
                "https://huggingface.co/onnx-community/clip-vit-base-patch16-ONNX/resolve/1c7590e262dd0f131ae553346b24560cf76210/merges.txt",
                "9fd691f7c8039210e0fced15865466c65820d09b63988b0174bfe25de299051a"),
        };

        // Face models ship inside the insightface buffalo_l release zip; only the
        // two members we use are extracted (the zip itself is transient).
        public static readonly IReadOnlyList<ModelZip> Zips = new[]
        {
            new ModelZip("buffalo_l.zip",
                "https://github.com/deepinsight/insightface/releases/download/v0.7/buffalo_l.zip",
                new[]
                {
                    new ModelZipMember("det_10g.onnx",
                        "5838f7fe053675b1c7a08b633df49e7af5495cee0493c7dcf6697200b85b5b91"),
                    new ModelZipMember("w600k_r50.onnx",
                        "4c06341c33c2ca1f86781dab0e829f88ad5b64be9fba56e56bc9ebdefc619e43"),
                }),
        };

        public static IEnumerable<string> RequiredFileNames =>
            Files.Select(f => f.FileName).Concat(Zips.SelectMany(z => z.Members.Select(m => m.Member)));
    }
}
