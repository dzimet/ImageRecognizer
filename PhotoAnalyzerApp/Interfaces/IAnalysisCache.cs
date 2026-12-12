using System;
using System.Collections.Generic;

namespace PhotoAnalyzer.Interfaces
{
    // Per-photo analysis result cache keyed on (path, mtime, size, settings),
    // so unchanged photos are skipped on re-analysis.
    public interface IAnalysisCache
    {
        string? GetCachedDescription(string photoPath, DateTime lastWriteUtc, long length, double minScore);
        void Store(string photoPath, DateTime lastWriteUtc, long length, double minScore, string description);
        int Prune(IReadOnlyCollection<string> existingPaths);
        int Remove(IReadOnlyCollection<string> photoPaths);
    }
}
