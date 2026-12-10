using System;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public class ConsoleUserInterface : IUserInterface
    {
        public Task ShowAsync(string filePath, string description)
        {
            Console.WriteLine($"{filePath}: {description}");
            return Task.CompletedTask;
        }
    }
}
