using System.Threading.Tasks;

namespace PhotoAnalyzer.Interfaces
{
    // Produces a semantic whole-image embedding (CLIP-class) for search.
    public interface IImageEmbedder
    {
        Task<float[]> EmbedAsync(string filePath);
    }
}
