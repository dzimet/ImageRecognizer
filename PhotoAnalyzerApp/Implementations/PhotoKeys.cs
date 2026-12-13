using System.IO;

namespace PhotoAnalyzer.Implementations
{
    // Single source of truth for how photos are keyed in the database.
    // All stores key rows by the normalized (absolute) path; display/UI code may
    // keep using the path exactly as the user passed it.
    public static class PhotoKeys
    {
        public static string Normalize(string path) => Path.GetFullPath(path);
    }
}
