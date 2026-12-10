using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;

public class CompositeUserInterfaceTests
{
    private class RecordingUi : IUserInterface
    {
        public List<string> Calls { get; } = new();

        public Task ShowAsync(string filePath, string description)
        {
            Calls.Add($"{filePath}|{description}");
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task FansOutToAllChildrenInOrder()
    {
        var first = new RecordingUi();
        var second = new RecordingUi();

        await new CompositeUserInterface(first, second).ShowAsync("a.jpg", "hello");

        Assert.Equal(new[] { "a.jpg|hello" }, first.Calls);
        Assert.Equal(new[] { "a.jpg|hello" }, second.Calls);
    }
}
