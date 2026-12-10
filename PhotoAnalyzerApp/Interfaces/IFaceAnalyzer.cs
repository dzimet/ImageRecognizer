using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IFaceAnalyzer
    {
        // Faces are returned with coordinates/landmarks in original-image pixel space.
        Task<IReadOnlyList<FaceWithEmbedding>> DetectAndEmbedAsync(string imagePath);
    }
}
