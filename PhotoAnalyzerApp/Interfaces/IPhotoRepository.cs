using System.Collections.Generic;

namespace PhotoAnalyzer.Interfaces
{
    public interface IPhotoRepository
    {
        IEnumerable<string> EnumerateImages(string rootDirectory);
    }
}
