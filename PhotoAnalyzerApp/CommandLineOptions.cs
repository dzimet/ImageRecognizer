using System.Collections.Generic;
using System.Globalization;
using PhotoAnalyzer.Implementations;

namespace PhotoAnalyzer
{
    public record ParseResult(
        string Verb,
        string? AlbumDirectory,
        bool WriteSidecars,
        string? Person,
        IReadOnlyList<string> PhotoPaths,
        int ReviewLimit,
        double MinScore,
        bool Force,
        int? Face,
        long? Cluster,
        string? Text,
        string? QueriesPath,
        string? OutPath,
        string? BaselinePath,
        string? FacesDir,
        bool Json,
        string? QueryMode,
        bool Xmp,
        bool ConceptTags,
        bool BlurAudit,
        double BlurThreshold,
        int MaxHashDistance,
        DateTime? AfterUtc,
        DateTime? BeforeUtc,
        string? Place,
        string? PeopleDbPath,
        string? RepathFrom,
        string? RepathTo,
        string? Error,
        string? MergeInto,
        bool Apply);

    public static class CommandLineOptions
    {
        public const double DefaultMinScore = 0.10;

        public const string Usage = """
            PhotoAnalyzer - local photo analysis

            Usage:
              PhotoAnalyzerApp analyze <album-directory> [--sidecars] [--min-score N] [--force]
              PhotoAnalyzerApp enroll --person <name> --album <dir> [--face N] <photo>
              PhotoAnalyzerApp enroll --person <name> --album <dir> <photo...>
              PhotoAnalyzerApp search --person <name> --album <dir> [--after D] [--before D] [--place P]
              PhotoAnalyzerApp search --text "<query>" --album <dir> [--limit N] [--after D] [--before D] [--place P]
              PhotoAnalyzerApp search --album <dir> --after D [--before D] [--place P]   (metadata-only)
              PhotoAnalyzerApp find-similar <photo> --album <dir> [--limit N]
              PhotoAnalyzerApp review  --album <dir> [--limit N]
              PhotoAnalyzerApp label   --person <name> --album <dir> --cluster N
              PhotoAnalyzerApp audit   --album <dir> --blur [--threshold N] [--limit N]
              PhotoAnalyzerApp dedup   --album <dir> [--max-distance N]
              PhotoAnalyzerApp eval    --album <dir> [--faces <dir>] [--queries <file>]
                                        [--out <file>] [--baseline <file>]
              PhotoAnalyzerApp people   [--people-db <file>]   (list central catalog identities)
              PhotoAnalyzerApp people-import --album <dir> --people-db <file>
              PhotoAnalyzerApp people-repath --people-db <file> --from <old-dir> --to <new-dir>
                                             [--album <moved-album>]
              PhotoAnalyzerApp people-merge --people-db <file> --into <canonical> <duplicate...>
                                             (unify duplicate catalog identities)
              PhotoAnalyzerApp people-sync --people-db <file> [<album-dir>...] [--apply]
                                             (preview label propagation across albums; --apply writes)
              PhotoAnalyzerApp people-search --people-db <file> --person <name> [<album-dir>...] [--limit N]
                                             (find a catalog person across albums)

            Exit codes: 0 success; 1 usage error or unrecoverable failure;
            2 partial failure (analyze/enroll with failed photos, eval baseline regression).

            A bare <album-directory> is equivalent to: analyze <album-directory>

            Options:
              --sidecars       Also write <photo>.jpg.txt sidecar files
              --min-score N    Minimum tag confidence (0..1, default 0.10) to include a tag
                               in the description; the top tag is always kept
              --force          Re-analyze photos even if an up-to-date cached result exists
              --face N         With a single photo: which detected face (1-based, ordered by
                               detection score) to enroll; without it, enrollment fails if the
                               photo contains more than one face
              --cluster N      With label: id of the face cluster (from review) to
                               name as --person
              --people-db F    Use the central people catalog (ADR-0001) for identity:
                               analyze/enroll/label/review read and write person templates
                               in F (SQLite) instead of album-local faces.db; the PHOTOANALYZER_PEOPLE_DB
                               environment variable sets the default (people-import/people-repath
                               require the explicit flag)

            Analysis results are cached in <album>/faces.db; unchanged photos are skipped
            on re-analysis (their cached description is still printed / written).
            --json prints machine-readable JSON (schema field for evolution) instead
            of human text for search/find-similar/enroll/review.
            review groups unrecognized faces into clusters (same person candidates);
            label names a whole cluster at once.
            search --text and find-similar rank photos by CLIP embedding similarity and
            need the CLIP model (scripts/get-model.sh); --limit caps the result count.
            eval runs the frozen evaluation suite (eval/queries-v1.jsonl, tag aliases,
            face pairs) over an analyzed album and prints tag hit rate, text recall@10
            and face pair F1; --out writes metrics.json, --baseline compares against it
            (exit 2 on >2pt regression). --faces enables the face-pair metric.
            """;

        private static readonly string[] Verbs = { "analyze", "enroll", "search", "review", "label", "find-similar", "audit", "dedup", "eval", "people", "people-import", "people-repath", "people-merge", "people-sync", "people-search" };

        public static bool TryParseDateFilter(string value, out DateTime utc, bool endOfDay = false)
        {
            utc = default;
            if (!DateTime.TryParseExact(value.Trim(), new[] { "yyyy-MM-dd", "yyyy-MM" },
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var date))
                return false;
            if (endOfDay) date = date.Date.AddDays(1).AddTicks(-1);
            else date = date.Date;
            utc = DateTime.SpecifyKind(date, DateTimeKind.Utc);
            return true;
        }

        public static ParseResult Parse(string[] args)
        {
            if (args.Length == 0)
                return Invalid("An album directory or command is required.");
            if (args[0] is "-h" or "--help")
                return new ParseResult("help", null, false, null, new string[0], 0, DefaultMinScore, false, null, null, null, null, null, null, null, false, null, false, false, false, 0.0, 0, null, null, null, null, null, null, null, null, false);

            string verb;
            string[] rest;
            if (args[0].ToLowerInvariant() is string head && System.Array.IndexOf(Verbs, head) >= 0)
            {
                verb = head;
                rest = args[1..];
            }
            else if (args[0].StartsWith('-'))
            {
                return Invalid($"Unknown option: {args[0]}");
            }
            else
            {
                verb = "analyze";
                rest = args;
            }

            string? album = null;
            var sidecars = false;
            string? person = null;
            var photos = new List<string>();
            var reviewLimit = 25;
            var minScore = DefaultMinScore;
            var force = false;
            int? face = null;
            long? cluster = null;
            string? text = null;
            string? queries = null;
            string? outPath = null;
            string? baseline = null;
            string? facesDir = null;
            var json = false;
            var xmp = false;
            string? queryMode = null;
            var concepts = false;
            var blurAudit = false;
            var blurThreshold = Sharpness.DefaultBlurThreshold;
            var maxHashDistance = PerceptualHash.DefaultMaxDistance;
            DateTime? afterUtc = null, beforeUtc = null;
            string? place = null;
            string? peopleDb = null;
            string? repathFrom = null, repathTo = null;
            string? mergeInto = null;
            var apply = false;

            for (var i = 0; i < rest.Length; i++)
            {
                var arg = rest[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--sidecars":
                        if (verb != "analyze") return Invalid($"--sidecars only applies to analyze.");
                        sidecars = true;
                        break;
                    case "--min-score":
                        if (verb != "analyze") return Invalid($"--min-score only applies to analyze.");
                        if (i + 1 >= rest.Length ||
                            !double.TryParse(rest[++i], System.Globalization.CultureInfo.InvariantCulture, out minScore) ||
                            minScore < 0 || minScore > 1)
                            return Invalid("--min-score requires a value between 0 and 1.");
                        break;
                    case "--force":
                        if (verb != "analyze") return Invalid($"--force only applies to analyze.");
                        force = true;
                        break;
                    case "--face":
                        if (verb != "enroll") return Invalid($"--face only applies to enroll.");
                        if (i + 1 >= rest.Length || !int.TryParse(rest[++i], out var faceIndex) || faceIndex <= 0)
                            return Invalid("--face requires a positive integer (1-based).");
                        face = faceIndex;
                        break;
                    case "--cluster":
                        if (verb != "label") return Invalid($"--cluster only applies to label.");
                        if (i + 1 >= rest.Length || !long.TryParse(rest[++i], out var clusterId) || clusterId <= 0)
                            return Invalid("--cluster requires a positive integer (from review).");
                        cluster = clusterId;
                        break;
                    case "--person":
                        if (i + 1 >= rest.Length) return Invalid("--person requires a value.");
                        person = rest[++i];
                        break;
                    case "--text":
                        if (verb != "search") return Invalid("--text only applies to search.");
                        if (i + 1 >= rest.Length) return Invalid("--text requires a value.");
                        text = rest[++i];
                        break;
                    case "--album":
                        if (i + 1 >= rest.Length) return Invalid("--album requires a value.");
                        album = rest[++i];
                        break;
                    case "--limit":
                        if (i + 1 >= rest.Length || !int.TryParse(rest[++i], out reviewLimit) || reviewLimit <= 0)
                            return Invalid("--limit requires a positive integer.");
                        break;
                    case "--queries":
                        if (verb != "eval") return Invalid("--queries only applies to eval.");
                        if (i + 1 >= rest.Length) return Invalid("--queries requires a value.");
                        queries = rest[++i];
                        break;
                    case "--out":
                        if (verb != "eval") return Invalid("--out only applies to eval.");
                        if (i + 1 >= rest.Length) return Invalid("--out requires a value.");
                        outPath = rest[++i];
                        break;
                    case "--baseline":
                        if (verb != "eval") return Invalid("--baseline only applies to eval.");
                        if (i + 1 >= rest.Length) return Invalid("--baseline requires a value.");
                        baseline = rest[++i];
                        break;
                    case "--json":
                        if (verb is not ("search" or "find-similar" or "enroll" or "review" or "audit" or "dedup" or "people" or "people-sync" or "people-search"))
                            return Invalid("--json only applies to search, find-similar, enroll, review, audit, dedup, people, people-sync or people-search.");
                        json = true;
                        break;
                    case "--faces":
                        if (verb != "eval") return Invalid("--faces only applies to eval.");
                        if (i + 1 >= rest.Length) return Invalid("--faces requires a value.");
                        facesDir = rest[++i];
                        break;
                    case "--query-mode":
                        if (verb != "eval") return Invalid("--query-mode only applies to eval.");
                        if (i + 1 >= rest.Length) return Invalid("--query-mode requires raw|mean|max.");
                        queryMode = rest[++i].ToLowerInvariant();
                        if (queryMode is not ("raw" or "mean" or "max" or "word" or "concept" or "conceptmax"))
                            return Invalid("--query-mode must be raw, mean, max, word, concept or conceptmax.");
                        break;
                    case "--xmp":
                        if (verb != "analyze") return Invalid("--xmp only applies to analyze.");
                        xmp = true;
                        break;
                    case "--concepts":
                        if (verb != "eval") return Invalid("--concepts only applies to eval.");
                        concepts = true;
                        break;
                    case "--blur":
                        if (verb != "audit") return Invalid("--blur only applies to audit.");
                        blurAudit = true;
                        break;
                    case "--threshold":
                        if (verb != "audit") return Invalid("--threshold only applies to audit.");
                        if (i + 1 >= rest.Length || !double.TryParse(rest[++i], NumberStyles.Float, CultureInfo.InvariantCulture, out blurThreshold))
                            return Invalid("--threshold requires a number.");
                        break;
                    case "--max-distance":
                        if (verb != "dedup") return Invalid("--max-distance only applies to dedup.");
                        if (i + 1 >= rest.Length || !int.TryParse(rest[++i], out maxHashDistance) || maxHashDistance < 0 || maxHashDistance > 64)
                            return Invalid("--max-distance requires an integer 0..64.");
                        break;
                    case "--after":
                        if (verb != "search") return Invalid("--after only applies to search.");
                        if (i + 1 >= rest.Length || !TryParseDateFilter(rest[++i], out var after))
                            return Invalid("--after requires an ISO date (YYYY-MM-DD).");
                        afterUtc = after;
                        break;
                    case "--before":
                        if (verb != "search") return Invalid("--before only applies to search.");
                        if (i + 1 >= rest.Length || !TryParseDateFilter(rest[++i], out var before, endOfDay: true))
                            return Invalid("--before requires an ISO date (YYYY-MM-DD).");
                        beforeUtc = before;
                        break;
                    case "--place":
                        if (verb != "search") return Invalid("--place only applies to search.");
                        if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[++i]))
                            return Invalid("--place requires a place name.");
                        place = rest[i];
                        break;
                    case "--people-db":
                        if (verb is not ("analyze" or "enroll" or "label" or "review" or "people" or "people-import" or "people-repath" or "people-merge" or "people-sync" or "people-search"))
                            return Invalid("--people-db only applies to analyze, enroll, label, review, people, people-import, people-repath, people-merge, people-sync or people-search.");
                        if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[++i]))
                            return Invalid("--people-db requires a path.");
                        peopleDb = rest[i];
                        break;
                    case "--from":
                        if (verb != "people-repath") return Invalid("--from only applies to people-repath.");
                        if (i + 1 >= rest.Length) return Invalid("--from requires a value.");
                        repathFrom = rest[++i];
                        break;
                    case "--to":
                        if (verb != "people-repath") return Invalid("--to only applies to people-repath.");
                        if (i + 1 >= rest.Length) return Invalid("--to requires a value.");
                        repathTo = rest[++i];
                        break;
                    case "--into":
                        if (verb != "people-merge") return Invalid("--into only applies to people-merge.");
                        if (i + 1 >= rest.Length || string.IsNullOrWhiteSpace(rest[++i]))
                            return Invalid("--into requires a canonical person name.");
                        mergeInto = rest[i];
                        break;
                    case "--apply":
                        if (verb != "people-sync") return Invalid("--apply only applies to people-sync.");
                        apply = true;
                        break;
                    default:
                        if (arg.StartsWith('-')) return Invalid($"Unknown option: {arg}");
                        if (verb == "analyze")
                        {
                            if (album != null) return Invalid("Only one album directory may be specified.");
                            album = arg;
                        }
                        else photos.Add(arg);
                        break;
                }
            }

            switch (verb)
            {
                case "analyze":
                    if (album == null) return Invalid("An album directory is required.");
                    break;
                case "enroll":
                    if (person == null) return Invalid("enroll requires --person <name>.");
                    if (album == null) return Invalid("enroll requires --album <dir>.");
                    if (photos.Count == 0) return Invalid("enroll requires at least one photo path.");
                    if (face != null && photos.Count != 1) return Invalid("--face requires exactly one photo path.");
                    break;
                case "search":
                    if (person != null && text != null)
                        return Invalid("search accepts either --person or --text, not both.");
                    if (person == null && text == null && afterUtc == null && beforeUtc == null && place == null)
                        return Invalid("search requires --person <name>, --text \"query\", or a date/place filter.");
                    if (album == null) return Invalid("search requires --album <dir>.");
                    break;
                case "review":
                    if (album == null) return Invalid("review requires --album <dir>.");
                    break;
                case "find-similar":
                    if (album == null) return Invalid("find-similar requires --album <dir>.");
                    if (photos.Count == 0) return Invalid("find-similar requires a photo path.");
                    if (photos.Count > 1) return Invalid("find-similar requires exactly one photo path.");
                    break;
                case "label":
                    if (person == null) return Invalid("label requires --person <name>.");
                    if (album == null) return Invalid("label requires --album <dir>.");
                    if (cluster == null) return Invalid("label requires --cluster <id> (from review).");
                    break;
                case "audit":
                    if (album == null) return Invalid("audit requires --album <dir>.");
                    if (!blurAudit) return Invalid("audit currently supports --blur only.");
                    if (photos.Count > 0) return Invalid("audit takes no photo paths.");
                    break;
                case "dedup":
                    if (album == null) return Invalid("dedup requires --album <dir>.");
                    if (photos.Count > 0) return Invalid("dedup takes no photo paths.");
                    break;
                case "eval":
                    if (album == null) return Invalid("eval requires --album <dir>.");
                    if (photos.Count > 0) return Invalid("eval takes no photo paths.");
                    break;
                case "people":
                    if (photos.Count > 0) return Invalid("people takes no photo paths.");
                    break;
                case "people-import":
                    if (album == null) return Invalid("people-import requires --album <dir>.");
                    if (peopleDb == null) return Invalid("people-import requires --people-db <path>.");
                    if (photos.Count > 0) return Invalid("people-import takes no photo paths.");
                    break;
                case "people-repath":
                    if (peopleDb == null) return Invalid("people-repath requires --people-db <path>.");
                    if (repathFrom == null || repathTo == null) return Invalid("people-repath requires --from <old-dir> --to <new-dir>.");
                    if (photos.Count > 0) return Invalid("people-repath takes no photo paths.");
                    break;
                case "people-merge":
                    if (peopleDb == null) return Invalid("people-merge requires --people-db <path>.");
                    if (mergeInto == null) return Invalid("people-merge requires --into <canonical-name>.");
                    if (photos.Count == 0) return Invalid("people-merge requires at least one duplicate name to absorb.");
                    break;
                case "people-sync":
                    if (peopleDb == null) return Invalid("people-sync requires --people-db <path>.");
                    break;
                case "people-search":
                    if (peopleDb == null) return Invalid("people-search requires --people-db <path>.");
                    if (person == null) return Invalid("people-search requires --person <name>.");
                    break;
            }

            return new ParseResult(verb, album, sidecars, person, photos, reviewLimit, minScore, force, face, cluster, text, queries, outPath, baseline, facesDir, json, queryMode, xmp, concepts, blurAudit, blurThreshold, maxHashDistance, afterUtc, beforeUtc, place, peopleDb, repathFrom, repathTo, null, mergeInto, apply);
        }

        private static ParseResult Invalid(string error) =>
            new ParseResult("", null, false, null, new string[0], 0, DefaultMinScore, false, null, null, null, null, null, null, null, false, null, false, false, false, 0.0, 0, null, null, null, null, null, null, error, null, false);
    }
}
