using System.Threading.Tasks;

namespace PhotoAnalyzer.Interfaces
{
    public interface IUserInterface
    {
        Task ShowAsync(string filePath, string description);
    }
}
