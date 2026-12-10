using System.Collections.Generic;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public interface IFaceDetector
    {
        IReadOnlyList<FaceDetection> DetectFaces(LetterboxDecode source);
    }
}
