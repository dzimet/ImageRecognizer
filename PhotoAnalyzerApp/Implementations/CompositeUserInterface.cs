using System.Collections.Generic;
using System.Threading.Tasks;
using PhotoAnalyzer.Interfaces;

namespace PhotoAnalyzer.Implementations
{
    public class CompositeUserInterface : IUserInterface
    {
        private readonly IReadOnlyList<IUserInterface> _children;

        public CompositeUserInterface(params IUserInterface[] children) => _children = children;

        public async Task ShowAsync(string filePath, string description)
        {
            foreach (var child in _children)
                await child.ShowAsync(filePath, description);
        }
    }
}
