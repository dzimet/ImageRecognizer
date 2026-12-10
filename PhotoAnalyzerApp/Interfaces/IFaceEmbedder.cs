using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IFaceEmbedder
    {
        float[] EmbedFace(RgbImage aligned112);
    }
}
