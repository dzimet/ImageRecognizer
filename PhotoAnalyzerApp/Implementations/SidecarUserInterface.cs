using System.IO;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public class SidecarUserInterface : IUserInterface
    {
        public async Task ShowAsync(string filePath, string description)
        {
            var sidecarPath = Path.ChangeExtension(filePath, ".txt");
            await File.WriteAllTextAsync(sidecarPath, description);
        }
    }
}
