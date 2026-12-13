using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PhotoAnalyzer.Implementations;
using Xunit;

public class ClipBpeTokenizerTests : IDisposable
{
    // Fixture-first: committed copies under TestAssets so these tests always run
    // (including CI without model downloads); the models/ dir is only a fallback.
    private static readonly string Vocab = FindAsset("clip-vocab.json")
        ?? throw new InvalidOperationException("missing test asset: TestAssets/clip-bpe/clip-vocab.json");
    private static readonly string Merges = FindAsset("clip-merges.txt")
        ?? throw new InvalidOperationException("missing test asset: TestAssets/clip-bpe/clip-merges.txt");

    // Reference ids captured from HF tokenizers against openai/clip-vit-base-patch16.
    [Theory]
    [InlineData("a photo of a cat", new[] { 320, 1125, 539, 320, 2368 })]
    [InlineData("volleyball", new[] { 7458 })]
    [InlineData("a beach at sunset", new[] { 320, 2117, 536, 3424 })]
    [InlineData("Bob's dog!", new[] { 4423, 568, 1929, 256 })]
    [InlineData("Hello, World!", new[] { 3306, 267, 1002, 256 })]
    [InlineData("unseenwoword", new[] { 569, 36273, 1613, 2653 })]
    [InlineData("café ☕ photo", new[] { 15304, 26561, 1125 })]
    public void MatchesHfReferenceContentIds(string text, int[] expected)
    {
        var tokenizer = new ClipBpeTokenizer(Vocab, Merges);
        var (ids, mask) = tokenizer.Encode(text);

        var content = new List<int>();
        for (var i = 1; ids[i] != ClipBpeTokenizer.EndToken; i++) content.Add(ids[i]);
        Assert.Equal(expected, content);
    }

    [Fact]
    public void WrapsInSpecialTokensWithMask()
    {
        var (ids, mask) = new ClipBpeTokenizer(Vocab, Merges).Encode("dog");

        Assert.Equal(ClipBpeTokenizer.ContextLength, ids.Length);
        Assert.Equal(ClipBpeTokenizer.ContextLength, mask.Length);
        Assert.Equal(ClipBpeTokenizer.StartToken, ids[0]);

        var end = Array.IndexOf(ids, ClipBpeTokenizer.EndToken);
        Assert.True(end > 0);
        Assert.Equal(1, mask[end]);
        Assert.Equal(0, mask[end + 1]);
        for (var i = end + 1; i < ids.Length; i++) { Assert.Equal(0, ids[i]); Assert.Equal(0, mask[i]); }
    }

    [Fact]
    public void TruncatesLongQueriesToFitContext()
    {
        var (ids, mask) = new ClipBpeTokenizer(Vocab, Merges)
            .Encode(string.Concat(new string[30].Select(_ => "a photograph of a cat ")));

        // ContextLength slots minus SOT and EOS == 75 content tokens.
        var end = Array.IndexOf(ids, ClipBpeTokenizer.EndToken);
        Assert.Equal(ClipBpeTokenizer.ContextLength - 1, end);
        Assert.All(mask, m => Assert.Equal(1, m));
    }

    private static string? FindAsset(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var depth = 0; depth < 8 && dir != null; depth++, dir = dir.Parent)
        {
            foreach (var subdir in new[] { "TestAssets/clip-bpe", "models" })
            {
                var candidate = Path.Combine(dir.FullName, subdir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
        }
        return null;
    }

    public void Dispose() { }
}
