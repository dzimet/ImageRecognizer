using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    internal sealed class SqliteConceptEmbeddings : IDisposable
    {
        private readonly SqliteConnection _connection;

        public SqliteConceptEmbeddings(string databasePath)
        {
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath }.ToString());
            _connection.Open();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS concept_embeddings (
                    concept TEXT NOT NULL,
                    model_version TEXT NOT NULL,
                    embedding BLOB NOT NULL,
                    PRIMARY KEY (concept, model_version)
                );
                """;
            command.ExecuteNonQuery();
        }

        public Dictionary<string, float[]> GetAll(string modelVersion)
        {
            var result = new Dictionary<string, float[]>(StringComparer.Ordinal);
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT concept, embedding FROM concept_embeddings WHERE model_version = $v";
            command.Parameters.AddWithValue("$v", modelVersion);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                result[reader.GetString(0)] = FaceMath.FloatsFromBytes(reader.GetFieldValue<byte[]>(1));
            }
            return result;
        }

        public void Upsert(string concept, string modelVersion, float[] embedding)
        {
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO concept_embeddings (concept, model_version, embedding)
                VALUES ($concept, $v, $e)
                ON CONFLICT(concept, model_version) DO UPDATE SET embedding = excluded.embedding
                """;
            command.Parameters.AddWithValue("$concept", concept);
            command.Parameters.AddWithValue("$v", modelVersion);
            command.Parameters.AddWithValue("$e", FaceMath.BytesFromFloats(embedding));
            command.ExecuteNonQuery();
        }

        public void Dispose() => _connection.Dispose();
    }

    public sealed class ClipConceptTagger : IDisposable
    {
        public const string VocabularyFileName = "assets/concepts-v1.txt";
        public const string VocabularyEnvVar = "PHOTOANALYZER_CONCEPTS";
        public const int DefaultTopK = 8;
        public const double DefaultThreshold = 0.26;

        public static readonly string[] PromptTemplates =
        {
            "a photo of {0}",
            "a photo showing {0}",
            "{0}",
        };

        private readonly IClipTextEmbedder _textEmbedder;
        private readonly SqliteConceptEmbeddings? _cache;
        private readonly string _modelVersion;
        private IReadOnlyList<string> _concepts = Array.Empty<string>();
        private float[][] _matrix = Array.Empty<float[]>();

        public ClipConceptTagger(IClipTextEmbedder textEmbedder, string? databasePath = null, string? modelVersion = null)
        {
            _textEmbedder = textEmbedder;
            _modelVersion = modelVersion ?? ClipImageEmbedder.ModelVersion;
            _cache = databasePath == null ? null : new SqliteConceptEmbeddings(databasePath);
        }

        public static string? ActiveVocabularyPath()
        {
            var env = Environment.GetEnvironmentVariable(VocabularyEnvVar);
            if (!string.IsNullOrWhiteSpace(env))
                return File.Exists(env) ? Path.GetFullPath(env) : null;
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, VocabularyFileName);
                if (File.Exists(candidate)) return candidate;
            }
            var cwd = Path.Combine(Directory.GetCurrentDirectory(), VocabularyFileName);
            return File.Exists(cwd) ? cwd : null;
        }

        public static bool IsVocabularyAvailable() => ActiveVocabularyPath() != null;

        public static IReadOnlyList<string> LoadVocabulary()
        {
            var path = ActiveVocabularyPath();
            if (path == null) return Array.Empty<string>();
            return File.ReadAllLines(path)
                .Select(l => l.Trim())
                .Where(l => l.Length > 0 && !l.StartsWith('#'))
                .ToList();
        }

        public const double CosineFloorBase = 0.11;
        public const double CosineFloorSlope = 0.5;

        public static double FloorForMinScore(double minScore) =>
            CosineFloorBase + Math.Clamp(minScore, 0.0, 1.0) * CosineFloorSlope;

        public static double DisplayConfidence(double cosine) =>
            Math.Clamp((cosine - CosineFloorBase) / CosineFloorSlope, 0.0, 1.0);

        public int Count => _concepts.Count;

        public async Task PrepareAsync(IProgress<string>? progress = null, IReadOnlyList<string>? concepts = null)
        {
            _concepts = concepts ?? LoadVocabulary();
            if (_concepts.Count == 0)
                throw new FileNotFoundException($"concept vocabulary not found ({VocabularyFileName})");

            var cached = _cache?.GetAll(_modelVersion) ?? new Dictionary<string, float[]>();
            _matrix = new float[_concepts.Count][];
            var computed = 0;
            for (var i = 0; i < _concepts.Count; i++)
            {
                var concept = _concepts[i];
                if (cached.TryGetValue(concept, out var hit))
                {
                    _matrix[i] = hit;
                    continue;
                }

                var acc = new float[_textEmbedder.EmbedTextAsync(PromptTemplates[0]).Result.Length];
                foreach (var template in PromptTemplates)
                {
                    var vec = await _textEmbedder.EmbedTextAsync(string.Format(template, concept));
                    for (var d = 0; d < acc.Length; d++) acc[d] += vec[d];
                }
                for (var d = 0; d < acc.Length; d++) acc[d] /= PromptTemplates.Length;
                var normalized = FaceMath.L2Normalize(acc);
                _matrix[i] = normalized;
                _cache?.Upsert(concept, _modelVersion, normalized);
                computed++;
                if (progress != null && computed % 250 == 0)
                    progress.Report($"concept embeddings {computed}/{_concepts.Count - cached.Count}");
            }
        }

        public Task<bool> TryPrepareCachedAsync()
        {
            var concepts = LoadVocabulary();
            if (concepts.Count == 0 || _cache == null) return Task.FromResult(false);

            var cached = _cache.GetAll(_modelVersion);
            if (cached.Count < concepts.Count) return Task.FromResult(false);

            var matrix = new float[concepts.Count][];
            for (var i = 0; i < concepts.Count; i++)
            {
                if (!cached.TryGetValue(concepts[i], out var hit)) return Task.FromResult(false);
                matrix[i] = hit;
            }
            _concepts = concepts;
            _matrix = matrix;
            return Task.FromResult(true);
        }

        public IReadOnlyList<string> NearestConcepts(float[] queryEmbedding, int k, double minCos)
        {
            var norm = FaceMath.L2Normalize(queryEmbedding);
            var scored = new List<(string Concept, double Cos)>();
            for (var i = 0; i < _concepts.Count; i++)
            {
                var cos = FaceMath.CosineSimilarity(norm, _matrix[i]);
                if (cos >= minCos) scored.Add((_concepts[i], cos));
            }
            return scored.OrderByDescending(x => x.Cos).Take(k).Select(x => x.Concept).ToList();
        }

        public IReadOnlyList<Tag> Classify(float[] imageEmbedding, int topK = DefaultTopK, double threshold = DefaultThreshold)
        {
            var scored = new List<(string Name, double Score)>();
            var norm = FaceMath.L2Normalize(imageEmbedding);
            for (var i = 0; i < _concepts.Count; i++)
            {
                var cos = FaceMath.CosineSimilarity(norm, _matrix[i]);
                if (cos >= threshold) scored.Add((_concepts[i], cos));
            }
            return scored
                .OrderByDescending(x => x.Score)
                .Take(topK)
                .Select(x => new Tag(x.Name, Math.Round(x.Score, 4)))
                .ToList();
        }

        public void Dispose() => _cache?.Dispose();
    }
}
