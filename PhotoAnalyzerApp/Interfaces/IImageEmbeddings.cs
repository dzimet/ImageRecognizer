using System;
using System.Collections.Generic;

namespace PhotoAnalyzer.Interfaces
{
    // Searchable store of whole-image embeddings (one row per photo); freshness is
    // keyed on model version + file mtime/size, mirroring the stage cache.
    public interface IImageEmbeddings
    {
        float[]? Get(string photoPath, string modelVersion, DateTime lastWriteUtc, long length);
        void Upsert(string photoPath, string modelVersion, DateTime lastWriteUtc, long length, float[] embedding);
        IReadOnlyDictionary<string, float[]> GetAll(string modelVersion);
        int Prune(IReadOnlyCollection<string> existingPaths);
    }
}
