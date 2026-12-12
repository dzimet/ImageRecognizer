using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IImageDecoder
    {
        RgbImage LoadRgb(string path, int width, int height);

        LetterboxDecode LoadRgbLetterbox(string path, int size);

        RgbImage LoadRgbCenterCrop(string path, int size);
    }
}
