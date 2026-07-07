using Xunit;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Models;

public class TemplateGeneratorTests
{
    [Fact]
    public void GeneratesExpectedSentence()
    {
        var generator = new SimpleTemplateGenerator();
        var result = new ImageAnalysisResult("test.jpg", new[]
            {
                new Tag("cat", 0.9),
                new Tag("dog", 0.8)
            }.ToList());

        var description = generator.GenerateDescription(result);

        Assert.StartsWith("This photo shows cat (90%)", description);
    }
}
