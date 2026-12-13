using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using PhotoAnalyzer;

namespace PhotoAnalyzer.Implementations
{
    // OpenAI CLIP BPE tokenizer: byte-level pre-tokenizer + greedy merge, with the
    // legacy `</w>` end-of-word suffix the openai vocab uses. Byte -> symbol map and the
    // regex split match HF's clip-vit-base-patch16 tokenizer.json exactly (verified against
    // it for ASCII, unicode, and >77-token truncation).
    public sealed class ClipBpeTokenizer
    {
        public const int ContextLength = 77;
        public const int StartToken = 49406; // startoftext
        public const int EndToken = 49407;   // endoftext

        // 33..126, 161..172, 174..255 print as themselves; every other byte is remapped
        // to a fresh codepoint starting at 256 so no control char ever appears in a token.
        private static readonly Dictionary<char, char> ByteToSymbol = BuildByteMap();

        // Word pieces, mirroring tokenizer.json pre_tokenizer (contractions first, then
        // letter runs, single digits, then runs of other non-space characters).
        private static readonly Regex WordPattern =
            new(@"'s|'t|'re|'ve|'m|'ll|'d|\p{L}+|\p{N}|[^\s\p{L}\p{N}]+", RegexOptions.Compiled);

        private readonly Dictionary<string, int> _vocab;
        private readonly Dictionary<(string, string), int> _ranks;

        public ClipBpeTokenizer(string vocabPath, string mergesPath)
        {
            _vocab = JsonSerializer.Deserialize(File.ReadAllText(vocabPath), AppJsonContext.Default.DictionaryStringInt32)
                     ?? throw new InvalidDataException($"unparseable vocab: {vocabPath}");

            _ranks = new Dictionary<(string, string), int>();
            var rank = 0;
            foreach (var line in File.ReadLines(mergesPath))
            {
                if (line.StartsWith("#version") || line.Length == 0) continue;
                var space = line.IndexOf(' ');
                if (space <= 0 || space == line.Length - 1) continue;
                var pair = (line[..space], line[(space + 1)..]);
                if (!_ranks.ContainsKey(pair)) _ranks[pair] = rank++;
            }
        }

        // Returns exactly ContextLength token ids (SOT ... EOS padded with 0) plus the
        // attention mask (1 for real tokens including SOT/EOS, 0 for padding).
        public (int[] Ids, int[] AttentionMask) Encode(string text)
        {
            var normalized = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();

            var content = new List<int>();
            foreach (Match word in WordPattern.Matches(normalized))
                foreach (var id in TokenizeWord(word.Value))
                    if (content.Count < ContextLength - 2)
                        content.Add(id);

            var ids = new int[ContextLength];
            var mask = new int[ContextLength];
            var n = 0;
            ids[n] = StartToken; mask[n] = 1; n++;
            foreach (var id in content) { ids[n] = id; mask[n] = 1; n++; }
            ids[n] = EndToken; mask[n] = 1;
            return (ids, mask);
        }

        private IEnumerable<int> TokenizeWord(string word)
        {
            var symbols = new List<string>();
            foreach (var b in Encoding.UTF8.GetBytes(word))
                symbols.Add(((char)ByteToSymbol[(char)b]).ToString());
            symbols[^1] += "</w>";

            while (true)
            {
                int bestRank = int.MaxValue, bestPair = -1;
                for (var i = 0; i < symbols.Count - 1; i++)
                {
                    if (_ranks.TryGetValue((symbols[i], symbols[i + 1]), out var r) && r < bestRank)
                    {
                        bestRank = r;
                        bestPair = i;
                    }
                }
                if (bestPair < 0) break;

                symbols[bestPair] += symbols[bestPair + 1];
                symbols.RemoveAt(bestPair + 1);
            }

            foreach (var symbol in symbols)
                if (_vocab.TryGetValue(symbol, out var id))
                    yield return id;
        }

        private static Dictionary<char, char> BuildByteMap()
        {
            var printable = new HashSet<int>();
            for (var b = 33; b <= 126; b++) printable.Add(b);
            for (var b = 161; b <= 172; b++) printable.Add(b);
            for (var b = 174; b <= 255; b++) printable.Add(b);

            var map = new Dictionary<char, char>();
            var n = 0;
            for (var b = 0; b < 256; b++)
            {
                if (!printable.Contains(b)) { map[(char)b] = (char)(256 + n); n++; }
                else map[(char)b] = (char)b;
            }
            return map;
        }
    }
}
