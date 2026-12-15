using System.Collections.Generic;
using System.Text.Json.Serialization;
using PhotoAnalyzer.Eval;
using PhotoAnalyzer.Implementations;

namespace PhotoAnalyzer
{
    // Source-generated STJ metadata for every JSON the app reads or writes, so
    // trimming and NativeAOT work (reflection-based serialization is disabled in
    // self-contained trimmed/AOT builds). See P1-7 spike / P1-12.
    [JsonSerializable(typeof(List<FaceStageCodec.Entry>))]
    [JsonSerializable(typeof(Dictionary<string, int>))]
    [JsonSerializable(typeof(EvalMetrics))]
    [JsonSerializable(typeof(SearchPayload))]
    [JsonSerializable(typeof(FindSimilarPayload))]
    [JsonSerializable(typeof(EnrollPayload))]
    [JsonSerializable(typeof(ReviewPayload))]
    [JsonSerializable(typeof(DedupPayload))]
    [JsonSerializable(typeof(AuditPayload))]
    [JsonSerializable(typeof(PeoplePayload))]
    [JsonSerializable(typeof(PeopleSyncPayload))]
    [JsonSerializable(typeof(PeopleSyncEntryDto))]
    [JsonSerializable(typeof(PeopleSearchPayload))]
    [JsonSerializable(typeof(PeopleSearchResultDto))]
    internal partial class AppJsonContext : JsonSerializerContext
    {
    }
}

namespace PhotoAnalyzer.Eval
{
    [JsonSourceGenerationOptions(WriteIndented = true)]
    [JsonSerializable(typeof(EvalMetrics))]
    internal partial class EvalWriteJsonContext : JsonSerializerContext
    {
    }
}
