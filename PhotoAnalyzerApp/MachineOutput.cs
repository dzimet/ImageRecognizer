using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PhotoAnalyzer
{
    public sealed record ScoredPathDto(string Path, double Score);

    public sealed record SearchPayload(
        int Schema,
        string Verb,
        string Album,
        string? Text,
        string? Person,
        int Count,
        IReadOnlyList<ScoredPathDto> Results);

    public sealed record FindSimilarPayload(
        int Schema,
        string Verb,
        string Album,
        string Photo,
        int Count,
        IReadOnlyList<ScoredPathDto> Results);

    public sealed record EnrollPhotoDto(string Path, bool Ok, string? Error);

    public sealed record EnrollPayload(
        int Schema,
        string Verb,
        string Album,
        string Person,
        int Enrolled,
        int Failed,
        IReadOnlyList<EnrollPhotoDto> Results);

    public sealed record ReviewFaceDto(long Id, string Path, IReadOnlyList<double> Box);

    public sealed record ReviewCandidateDto(string Name, double Similarity);

    public sealed record ReviewClusterDto(
        long Id,
        int FaceCount,
        IReadOnlyList<ReviewFaceDto> Faces,
        IReadOnlyList<ReviewCandidateDto> Candidates);

    public sealed record ReviewPayload(
        int Schema,
        string Verb,
        string Album,
        int Shown,
        int Total,
        IReadOnlyList<ReviewClusterDto> Clusters);

    public static class MachineOutput
    {
        public const int Schema = 1;

        public static string ToJson(object payload) => JsonSerializer.Serialize(payload);

        public static double Round(double value) => Math.Round(value, 3);

        public static SearchPayload Search(string album, string? text, string? person,
            IEnumerable<(string Path, double Score)> results) =>
            new(Schema, "search", album, text, person, results.Count(),
                results.Select(r => new ScoredPathDto(r.Path, Round(r.Score))).ToList());

        public static FindSimilarPayload FindSimilar(string album, string photo,
            IEnumerable<(string Path, double Score)> results) =>
            new(Schema, "find-similar", album, photo, results.Count(),
                results.Select(r => new ScoredPathDto(r.Path, Round(r.Score))).ToList());

        public static EnrollPayload Enroll(string album, string person,
            IEnumerable<EnrollPhotoDto> results)
        {
            var list = results.ToList();
            return new EnrollPayload(Schema, "enroll", album, person,
                list.Count(r => r.Ok), list.Count(r => !r.Ok), list);
        }
    }
}
