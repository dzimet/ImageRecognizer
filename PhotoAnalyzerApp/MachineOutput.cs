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

    public sealed record ReviewCandidateDto(string Name, double Similarity, double Confidence, double TemporalScore);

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

    public sealed record DedupGroupDto(
        int HashDistance,
        double? ClipSimilarity,
        IReadOnlyList<string> Paths);

    public sealed record DedupPayload(
        int Schema,
        string Verb,
        string Album,
        int MaxHashDistance,
        double MinClipSimilarity,
        int GroupCount,
        int PhotoCount,
        IReadOnlyList<DedupGroupDto> Groups);

    public sealed record AuditPhotoDto(string Path, double Sharpness);

    public sealed record AuditPayload(
        int Schema,
        string Verb,
        string Album,
        double Threshold,
        int Count,
        IReadOnlyList<AuditPhotoDto> Photos);

    public sealed record PeopleEntryDto(
        string Name,
        IReadOnlyList<string> Aliases,
        int Templates,
        IReadOnlyList<string> SourceAlbums);

    public sealed record PeoplePayload(
        int Schema,
        string Verb,
        string Catalog,
        int Count,
        IReadOnlyList<PeopleEntryDto> People);

    public sealed record PeopleSyncEntryDto(
        string Album,
        bool Present,
        int Photos);

    public sealed record PeopleSyncPayload(
        int Schema,
        string Verb,
        bool Apply,
        int AlbumCount,
        int PhotoCount,
        IReadOnlyList<PeopleSyncEntryDto> Albums);

    public sealed record PeopleSearchResultDto(
        string Album,
        string PhotoPath,
        double Similarity);

    public sealed record PeopleSearchPayload(
        int Schema,
        string Verb,
        string Catalog,
        string Person,
        int Count,
        IReadOnlyList<PeopleSearchResultDto> Results);

    public static class MachineOutput
    {
        public const int Schema = 1;

        [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
            "ReflectionAnalysis", "IL2026:RequiresUnreferencedCode",
            Justification = "Every payload type serialized here is registered in AppJsonContext.")]
        public static string ToJson<T>(T payload) => JsonSerializer.Serialize(payload, AppJsonContext.Default.Options);

        public static double Round(double value) => Math.Round(value, 3);

        public static SearchPayload Search(string album, string? text, string? person,
            IEnumerable<(string Path, double Score)> results) =>
            new(Schema, "search", album, text, person, results.Count(),
                results.Select(r => new ScoredPathDto(r.Path, Round(r.Score))).ToList());

        public static FindSimilarPayload FindSimilar(string album, string photo,
            IEnumerable<(string Path, double Score)> results) =>
            new(Schema, "find-similar", album, photo, results.Count(),
                results.Select(r => new ScoredPathDto(r.Path, Round(r.Score))).ToList());

        public static AuditPayload Audit(string album, double threshold, IReadOnlyList<AuditPhotoDto> photos) =>
            new(Schema, "audit", album, Math.Round(threshold, 1), photos.Count, photos);

        public static DedupPayload Dedup(string album, int maxHashDistance, double minClipSimilarity,
            IReadOnlyList<DedupGroupDto> groups, int photoCount) =>
            new(Schema, "dedup", album, maxHashDistance, minClipSimilarity, groups.Count, photoCount, groups);

        public static EnrollPayload Enroll(string album, string person,
            IEnumerable<EnrollPhotoDto> results)
        {
            var list = results.ToList();
            return new EnrollPayload(Schema, "enroll", album, person,
                list.Count(r => r.Ok), list.Count(r => !r.Ok), list);
        }
    }
}
