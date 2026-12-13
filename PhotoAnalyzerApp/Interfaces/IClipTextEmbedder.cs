using System.Threading.Tasks;

namespace PhotoAnalyzer.Interfaces
{
    // Encodes a free-text query into the same normalized embedding space as
    // IImageEmbedder, so cosine similarity against stored image embeddings ranks matches.
    public interface IClipTextEmbedder
    {
        Task<float[]> EmbedTextAsync(string text);
    }
}
