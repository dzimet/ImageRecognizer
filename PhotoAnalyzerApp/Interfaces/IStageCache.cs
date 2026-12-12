using System;
using System.Collections.Generic;

namespace PhotoAnalyzer.Interfaces
{
    // Per-photo, per-stage result cache keyed on (path, stage, model_version, params,
    // mtime, size), so each analysis stage (scene description, face detection/embedding)
    // is skipped independently when nothing it depends on has changed.
    public interface IStageCache
    {
        string? Get(string photoPath, string stage, string modelVersion, string paramsHash, DateTime lastWriteUtc, long length);
        void Store(string photoPath, string stage, string modelVersion, string paramsHash, DateTime lastWriteUtc, long length, string result);
        int Prune(IReadOnlyCollection<string> existingPaths);
    }
}
