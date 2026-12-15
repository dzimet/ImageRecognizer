using Microsoft.Extensions.DependencyInjection;
using PhotoAnalyzer;
using PhotoAnalyzer.Eval;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

var parsed = CommandLineOptions.Parse(args);
if (parsed.Verb == "help")
{
    Console.WriteLine(CommandLineOptions.Usage);
    return 0;
}
if (parsed.Error != null)
{
    Console.Error.WriteLine(parsed.Error);
    Console.Error.WriteLine(CommandLineOptions.Usage);
    return 1;
}

if (parsed.Verb == "people-import") return RunPeopleImport(parsed);
if (parsed.Verb == "people-repath") return RunPeopleRepath(parsed);
if (parsed.Verb == "people-merge") return RunPeopleMerge(parsed);
if (parsed.Verb == "people-sync") return RunPeopleSync(parsed);
if (parsed.Verb == "people-search") return RunPeopleSearch(parsed);
if (parsed.Verb == "people")
    return RunPeople(parsed.PeopleDbPath ??
        (Environment.GetEnvironmentVariable("PHOTOANALYZER_PEOPLE_DB") is { Length: > 0 } peopleDbEnv2 ? peopleDbEnv2 : null),
        parsed.Json);

var peopleDbPath = parsed.PeopleDbPath ??
    (Environment.GetEnvironmentVariable("PHOTOANALYZER_PEOPLE_DB") is { Length: > 0 } peopleDbEnv ? peopleDbEnv : null);

var album = parsed.AlbumDirectory!;

var services = new ServiceCollection();
services.AddSingleton<IPhotoRepository, FilePhotoRepository>();
services.AddSingleton<IImageDecoder, ImageSharpDecoder>();
services.AddSingleton<IImageAnalyzer, LocalOnnxImageAnalyzer>();
services.AddSingleton<IDescriptionGenerator, SimpleTemplateGenerator>();
if (parsed.WriteSidecars)
    services.AddSingleton<IUserInterface>(new CompositeUserInterface(new ConsoleUserInterface(), new SidecarUserInterface()));
else
    services.AddSingleton<IUserInterface, ConsoleUserInterface>();
services.AddSingleton<IFaceDetector, ScrfdFaceDetector>();
services.AddSingleton<IFaceEmbedder, ArcFaceEmbedder>();
services.AddSingleton<IFaceAnalyzer, OnnxFaceAnalyzer>();
services.AddSingleton<IFaceRepository>(BuildFaceRepository(album, peopleDbPath));
services.AddSingleton<IStageCache>(new SqliteStageCache(Path.Combine(album, "faces.db")));
services.AddSingleton<IImageEmbedder, ClipImageEmbedder>();
services.AddSingleton<IImageEmbeddings>(new SqliteImageEmbeddings(Path.Combine(album, "faces.db")));
services.AddSingleton(new SqlitePhotoMetadata(Path.Combine(album, "faces.db")));
services.AddSingleton<IClipTextEmbedder, ClipTextEmbedder>();

if (NeedsModelBootstrap(parsed.Verb))
    await ModelSetup.RunAsync();

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

try
{
    return parsed.Verb switch
    {
        "analyze" => await RunAnalyzeAsync(provider, album, parsed),
        "enroll" => await RunEnrollAsync(provider, parsed),
        "search" => await RunSearchAsync(provider, parsed),
        "find-similar" => RunFindSimilar(provider, parsed),
        "audit" => RunAudit(provider, parsed),
        "dedup" => RunDedupe(provider, parsed),
        "review" => RunReview(provider, parsed),
        "label" => RunLabel(provider, parsed),
        "eval" => await RunEvalAsync(provider, album, parsed),
        _ => 1,
    };
}
catch (FileNotFoundException ex) when (ex.Message.Contains("get-model.sh"))
{
    Console.Error.WriteLine(
        "error: required model files are missing and were not downloaded " +
        "(remove PHOTOANALYZER_NO_DOWNLOAD=1 to fetch them automatically, or run scripts/get-model.sh).");
    return 1;
}

static bool NeedsModelBootstrap(string verb) =>
    verb is "analyze" or "enroll" or "search" or "find-similar" or "eval";

static async Task<int> RunAnalyzeAsync(IServiceProvider provider, string album, ParseResult options)
{
    const string ConceptSceneModelVersion = "clip-concepts-v1";
    var repository = provider.GetRequiredService<IPhotoRepository>();
    var analyzer = provider.GetRequiredService<IImageAnalyzer>();
    var generator = provider.GetRequiredService<IDescriptionGenerator>();
    var ui = provider.GetRequiredService<IUserInterface>();
    var cache = provider.GetRequiredService<IStageCache>();

    var photoMetadata = provider.GetRequiredService<SqlitePhotoMetadata>();

    IFaceAnalyzer? faceAnalyzer = null;
    IFaceRepository? faceRepository = null;
    try
    {
        faceAnalyzer = provider.GetRequiredService<IFaceAnalyzer>();
        faceRepository = provider.GetRequiredService<IFaceRepository>();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"note: face stage disabled ({ex.Message})");
    }

    IImageEmbedder? clipEmbedder = null;
    IImageEmbeddings? clipStore = null;
    try
    {
        clipEmbedder = provider.GetRequiredService<IImageEmbedder>();
        clipStore = provider.GetRequiredService<IImageEmbeddings>();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"note: clip stage disabled ({ex.Message})");
    }

    List<string> images;
    try
    {
        images = repository.EnumerateImages(album).ToList();
    }
    catch (Exception ex) when (ex is DirectoryNotFoundException or ArgumentException)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }

    var keys = images.Select(PhotoKeys.Normalize).ToList();
    var prunedCache = cache.Prune(keys);
    var prunedFaces = faceRepository?.PrunePhotos(keys) ?? 0;
    var prunedEmbeddings = clipStore?.Prune(keys) ?? 0;
    var prunedMetadata = photoMetadata.Prune(keys);
    if (prunedCache > 0 || prunedFaces > 0 || prunedEmbeddings > 0)
        Console.Error.WriteLine($"pruned cached stage results for {prunedCache} deleted photo(s), {prunedFaces} photo(s) with faces, {prunedEmbeddings} embedding(s), {prunedMetadata} metadata row(s)");

    const double faceThreshold = FaceStageCodec.MatchThreshold;
    var sceneParams = options.MinScore.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    ClipConceptTagger? conceptTagger = null;
    var conceptsUnavailable = false;
    IClipTextEmbedder? conceptTextEmbedder = null;
    if (clipEmbedder != null && clipStore != null)
    {
        try
        {
            conceptTextEmbedder = provider.GetRequiredService<IClipTextEmbedder>();
        }
        catch (Exception ex)
        {
            conceptTextEmbedder = null;
            Console.Error.WriteLine($"note: concept tags unavailable ({ex.Message})");
        }
    }
    var analyzed = 0;
    var facesRecomputed = 0;
    var clipComputed = 0;
    var upToDate = 0;
    var failures = 0;
    var xmpWritten = 0;
    foreach (var image in images)
    {
        var key = PhotoKeys.Normalize(image);
        var info = new FileInfo(image);

        if (options.Force || !photoMetadata.IsCurrent(key, info.LastWriteTimeUtc, info.Length))
        {
            try
            {
                double? sharpness = null;
                try
                {
                    sharpness = Sharpness.ScoreFile(image);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"{image}: sharpness failed: {ex.Message}");
                }
                photoMetadata.Upsert(key, ExifReader.Read(image), info.LastWriteTimeUtc, info.Length, sharpness);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{image}: exif read failed: {ex.Message}");
            }
        }

        var clipRan = false;
        float[]? clipVector = null;
        if (clipEmbedder != null && clipStore != null)
        {
            try
            {
                clipVector = options.Force ? null
                    : clipStore.Get(key, ClipImageEmbedder.ModelVersion, info.LastWriteTimeUtc, info.Length);
                if (clipVector == null)
                {
                    clipVector = await clipEmbedder.EmbedAsync(image);
                    clipStore.Upsert(key, ClipImageEmbedder.ModelVersion, info.LastWriteTimeUtc, info.Length, clipVector);
                    clipRan = true;
                    clipComputed++;
                }
            }
            catch (Exception ex)
            {
                clipVector = null;
                Console.Error.WriteLine($"{image}: clip stage failed: {ex.Message}");
                if (ex is FileNotFoundException)
                {
                    clipEmbedder = null;
                    Console.Error.WriteLine("note: clip stage disabled (model not found)");
                }
            }
        }

        var conceptsActive = clipVector != null && !conceptsUnavailable
            && conceptTextEmbedder != null
            && ClipConceptTagger.IsVocabularyAvailable();

        var sceneModel = conceptsActive ? ConceptSceneModelVersion : LocalOnnxImageAnalyzer.ModelVersion;
        var sceneParamsHash = conceptsActive
            ? $"{sceneParams}|concepts:{Path.GetFileNameWithoutExtension(ClipConceptTagger.ActiveVocabularyPath()!)}"
            : sceneParams;

        var sceneCached = options.Force ? null
            : cache.Get(key, SqliteStageCache.SceneStage, sceneModel, sceneParamsHash, info.LastWriteTimeUtc, info.Length);

        string description;
        if (sceneCached != null)
        {
            description = sceneCached;
        }
        else
        {
            try
            {
                if (conceptsActive && conceptTagger == null)
                {
                    try
                    {
                        conceptTagger = new ClipConceptTagger(conceptTextEmbedder!, Path.Combine(album, "faces.db"));
                        Console.Error.WriteLine("building concept vocabulary embeddings (one-time, ~4 minutes)...");
                        await conceptTagger.PrepareAsync(new Progress<string>(m => Console.Error.WriteLine(m)));
                    }
                    catch (Exception ex)
                    {
                        conceptTagger?.Dispose();
                        conceptTagger = null;
                        conceptsUnavailable = true;
                        conceptsActive = false;
                        sceneModel = LocalOnnxImageAnalyzer.ModelVersion;
                        sceneParamsHash = sceneParams;
                        sceneCached = options.Force ? null
                            : cache.Get(key, SqliteStageCache.SceneStage, sceneModel, sceneParamsHash, info.LastWriteTimeUtc, info.Length);
                        Console.Error.WriteLine($"note: concept tags disabled ({ex.Message}); using MobileNetV2 tags");
                    }
                }

                if (sceneCached != null)
                {
                    description = sceneCached;
                }
                else if (conceptsActive)
                {
                    var tags = conceptTagger!.Classify(clipVector!, 5, ClipConceptTagger.FloorForMinScore(options.MinScore))
                        .Select(t => new PhotoAnalyzer.Models.Tag(t.Name, ClipConceptTagger.DisplayConfidence(t.Confidence)))
                        .ToList();
                    description = generator.GenerateDescription(new PhotoAnalyzer.Models.ImageAnalysisResult(image, tags));
                    cache.Store(key, SqliteStageCache.SceneStage, sceneModel, sceneParamsHash, info.LastWriteTimeUtc, info.Length, description);
                }
                else
                {
                    var result = await analyzer.AnalyzeAsync(image);
                    result = TagFilter.ApplyScoreFloor(result, options.MinScore);
                    description = generator.GenerateDescription(result);
                    cache.Store(key, SqliteStageCache.SceneStage, sceneModel, sceneParamsHash, info.LastWriteTimeUtc, info.Length, description);
                }
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"{image}: analysis failed: {ex.Message}");
                continue;
            }
        }


        var facesRan = false;
        IReadOnlyList<string> peopleNames = Array.Empty<string>();
        if (faceAnalyzer != null && faceRepository != null)
        {
            try
            {
                var facesJson = options.Force ? null
                    : cache.Get(key, SqliteStageCache.FacesStage, SqliteFaceRepository.ModelVersion, FaceStageCodec.ParamsHash, info.LastWriteTimeUtc, info.Length);

                IReadOnlyList<(FaceDetection Face, float[] Embedding)> faces;
                if (facesJson != null)
                {
                    faces = FaceStageCodec.Decode(facesJson);
                }
                else
                {
                    var detectedFaces = await faceAnalyzer.DetectAndEmbedAsync(image);
                    faces = detectedFaces.Select(f => (Face: f.Face, Embedding: f.Embedding)).ToList();
                    cache.Store(key, SqliteStageCache.FacesStage, SqliteFaceRepository.ModelVersion, FaceStageCodec.ParamsHash, info.LastWriteTimeUtc, info.Length, FaceStageCodec.Encode(faces));
                    facesRan = true;
                    facesRecomputed++;
                }

                var detected = new List<MatchedFace>(faces.Count);
                foreach (var face in faces)
                {
                    var match = faceRepository.Match(face.Embedding, faceThreshold);
                    detected.Add(new MatchedFace(face.Face, face.Embedding, match));
                }
                faceRepository.ReplacePhotoFaces(key, detected);
                var names = detected.Select(m => m.Match?.Name).ToList();
                peopleNames = names.Where(n => n != null).Select(n => n!).Distinct().ToList();
                var peopleLine = SimpleTemplateGenerator.GeneratePeopleLine(names);
                if (peopleLine.Length > 0) description += " " + peopleLine;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{image}: face stage failed: {ex.Message}");
                if (ex is FileNotFoundException)
                {
                    faceAnalyzer = null;
                    Console.Error.WriteLine("note: face stage disabled (model not found)");
                }
            }
        }

        if (options.Xmp)
        {
            try
            {
                var keywords = new List<string>();
                if (conceptsActive && conceptTagger == null)
                {
                    var candidate = new ClipConceptTagger(conceptTextEmbedder!, Path.Combine(album, "faces.db"));
                    if (await candidate.TryPrepareCachedAsync())
                        conceptTagger = candidate;
                    else
                        candidate.Dispose();
                }
                if (conceptsActive && conceptTagger != null)
                    keywords.AddRange(conceptTagger.Classify(clipVector!, 8, ClipConceptTagger.FloorForMinScore(options.MinScore)).Select(t => t.Name));
                keywords.AddRange(peopleNames);
                var unique = keywords.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (XmpSidecar.WriteMergedIfChanged(XmpSidecar.PathFor(image), unique, description, "PhotoAnalyzer", options.Force))
                    xmpWritten++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{image}: xmp write failed: {ex.Message}");
            }
        }

        await ui.ShowAsync(image, description);
        if (sceneCached == null) analyzed++;
        else if (!facesRan && !clipRan) upToDate++;
    }

    conceptTagger?.Dispose();

    var xmpNote = options.Xmp ? $", {xmpWritten} xmp sidecar(s) written" : "";
    Console.WriteLine($"Done. Analyzed {analyzed} scene(s), recomputed {facesRecomputed} faces-stage(s), {clipComputed} clip-embedding(s), up-to-date {upToDate}, {failures} failure(s){xmpNote}.");

    if (faceRepository != null)
    {
        try
        {
            faceRepository.Recluster(faceThreshold);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"note: clustering failed ({ex.Message})");
        }
    }

    return failures == 0 ? 0 : 2;
}

static async Task<int> RunEnrollAsync(IServiceProvider provider, ParseResult options)
{
    var faceAnalyzer = provider.GetRequiredService<IFaceAnalyzer>();
    var faceRepository = provider.GetRequiredService<IFaceRepository>();

    var enrolled = 0;
    var failures = 0;
    var outcomes = new List<EnrollPhotoDto>();
    foreach (var path in options.PhotoPaths)
    {
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException("photo not found");
            var faces = await faceAnalyzer.DetectAndEmbedAsync(path);
            int faceIndex;
            try
            {
                faceIndex = FaceSelection.ResolveIndex(faces.Count, options.Face);
            }
            catch (InvalidOperationException ex)
            {
                failures++;
                var listing = faces.Count > 1 ? Environment.NewLine + FaceSelection.DescribeFaces(faces) : "";
                Console.Error.WriteLine($"{path}: enroll failed: {ex.Message}{listing}");
                continue;
            }

            faceRepository.Enroll(options.Person!, PhotoKeys.Normalize(path), faces[faceIndex].Embedding);
            enrolled++;
            outcomes.Add(new EnrollPhotoDto(path, true, null));
            if (!options.Json)
                Console.WriteLine($"enrolled {options.Person} from {path}{(options.Face != null ? $" (face {options.Face})" : "")}");
        }
        catch (Exception ex)
        {
            failures++;
            outcomes.Add(new EnrollPhotoDto(path, false, ex.Message));
            Console.Error.WriteLine($"{path}: enroll failed: {ex.Message}");
        }
    }

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.Enroll(
            PhotoKeys.Normalize(options.AlbumDirectory!), options.Person!, outcomes)));
        return failures == 0 ? 0 : 2;
    }
    Console.WriteLine($"Done. Enrolled {enrolled} photo(s), {failures} failure(s).");
    return failures == 0 ? 0 : 2;
}

static async Task<int> RunSearchAsync(IServiceProvider provider, ParseResult options)
{
    HashSet<string>? metadataFilter = null;
    if (options.AfterUtc != null || options.BeforeUtc != null || options.Place != null)
    {
        var meta = provider.GetRequiredService<SqlitePhotoMetadata>();
        GeoPlace.Place? place = null;
        if (options.Place != null)
        {
            place = GeoPlace.Resolve(options.Place);
            if (place == null)
            {
                Console.Error.WriteLine($"unknown place: {options.Place} (try 'City, Country'; see assets/places.csv)");
                return 1;
            }
        }
        metadataFilter = meta.Filter(options.AfterUtc, options.BeforeUtc, place)
            .Select(r => r.PhotoPath).ToHashSet();
        Console.Error.WriteLine($"date/place filter: {metadataFilter.Count} photo(s) matched");
        if (options.Text == null && options.Person == null)
        {
            var rows = meta.Filter(options.AfterUtc, options.BeforeUtc, place)
                .OrderByDescending(r => r.TakenAt ?? DateTime.MinValue)
                .Take(options.ReviewLimit)
                .ToList();
            if (options.Json)
            {
                Console.WriteLine(MachineOutput.ToJson(MachineOutput.Search(
                    PhotoKeys.Normalize(options.AlbumDirectory!),
                    $"after:{options.AfterUtc?.ToString("yyyy-MM-dd") ?? "*"} before:{options.BeforeUtc?.ToString("yyyy-MM-dd") ?? "*"} place:{options.Place ?? "*"}",
                    null, rows.Select(r => (r.PhotoPath, 1.0)))));
                return 0;
            }

            foreach (var r in rows)
                Console.WriteLine($"{r.TakenAt?.ToString("yyyy-MM-dd HH:mm") ?? "      -       "}  {r.PhotoPath}" +
                    (r.CameraModel != null ? $"  [{r.CameraMake} {r.CameraModel}]".Replace("  ", " ") : ""));
            Console.WriteLine($"Found {rows.Count} photo(s) matching the date/place filter.");
            return 0;
        }
    }

    if (options.Text != null)
        return await RunSearchTextAsync(provider, options, metadataFilter);

    var faceRepository = provider.GetRequiredService<IFaceRepository>();
    if (!faceRepository.GetPeople().Contains(options.Person!))
    {
        Console.Error.WriteLine($"unknown person: {options.Person}");
        Console.Error.WriteLine($"known people: {string.Join(", ", faceRepository.GetPeople())}");
        return 1;
    }

    var photos = faceRepository.FindPersonPhotos(options.Person!);
    if (metadataFilter != null)
        photos = photos.Where(p => metadataFilter.Contains(p.PhotoPath)).ToList();
    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.Search(
            PhotoKeys.Normalize(options.AlbumDirectory!), null, options.Person,
            photos.Select(p => (p.PhotoPath, (double)p.Similarity)))));
        return 0;
    }
    foreach (var (path, similarity) in photos)
        Console.WriteLine($"{similarity:F2}  {path}");
    Console.WriteLine($"Found {photos.Count} photo(s) of {options.Person}.");
    return 0;
}

static async Task<int> RunSearchTextAsync(IServiceProvider provider, ParseResult options, HashSet<string>? metadataFilter)
{
    IClipTextEmbedder embedder;
    try
    {
        embedder = provider.GetRequiredService<IClipTextEmbedder>();
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"clip text model unavailable: {ex.Message}");
        return 1;
    }

    var store = provider.GetRequiredService<IImageEmbeddings>();
    var all = store.GetAll(ClipImageEmbedder.ModelVersion);
    if (all.Count == 0)
    {
        Console.Error.WriteLine("no image embeddings yet; run analyze first.");
        return 1;
    }

    var queryVectors = new[] { await embedder.EmbedTextAsync(options.Text!) };
    if (ClipConceptTagger.IsVocabularyAvailable())
    {
        ClipConceptTagger? queryTagger = null;
        try
        {
            queryTagger = new ClipConceptTagger(embedder, Path.Combine(options.AlbumDirectory!, "faces.db"));
            if (await queryTagger.TryPrepareCachedAsync())
                queryVectors = await QueryEncoder.EncodeConceptMaxAsync(embedder, queryTagger, options.Text!);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"note: query expansion disabled ({ex.Message})");
        }
        finally
        {
            queryTagger?.Dispose();
        }
    }

    var ranked = all
        .Select(kv => (kv.Key, Similarity: queryVectors.Max(qv => FaceMath.CosineSimilarity(qv, kv.Value))))
        .Where(kv => metadataFilter == null || metadataFilter.Contains(kv.Key))
        .OrderByDescending(kv => kv.Similarity)
        .Take(options.ReviewLimit)
        .ToList();

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.Search(
            PhotoKeys.Normalize(options.AlbumDirectory!), options.Text, null, ranked)));
        return 0;
    }
    foreach (var (path, similarity) in ranked)
        Console.WriteLine($"{similarity:F3}  {path}");
    Console.WriteLine($"Found {ranked.Count} photo(s) matching \"{options.Text}\".");
    return 0;
}

static int RunFindSimilar(IServiceProvider provider, ParseResult options)
{
    var store = provider.GetRequiredService<IImageEmbeddings>();
    var all = store.GetAll(ClipImageEmbedder.ModelVersion);

    var target = PhotoKeys.Normalize(options.PhotoPaths[0]);
    var query = all.TryGetValue(target, out var queryVector) ? queryVector : null;
    if (query == null)
    {
        Console.Error.WriteLine($"no embedding for {options.PhotoPaths[0]}; run analyze on the album first.");
        return 1;
    }

    var ranked = all
        .Where(kv => kv.Key != target)
        .Select(kv => (kv.Key, Similarity: FaceMath.CosineSimilarity(query, kv.Value)))
        .OrderByDescending(kv => kv.Similarity)
        .Take(options.ReviewLimit)
        .ToList();

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.FindSimilar(
            PhotoKeys.Normalize(options.AlbumDirectory!), target, ranked)));
        return 0;
    }
    foreach (var (path, similarity) in ranked)
        Console.WriteLine($"{similarity:F3}  {path}");
    Console.WriteLine($"Found {ranked.Count} photo(s) similar to {options.PhotoPaths[0]}.");
    return 0;
}

static int RunAudit(IServiceProvider provider, ParseResult options)
{
    if (!options.BlurAudit) return 1;

    var photoMetadata = provider.GetRequiredService<SqlitePhotoMetadata>();
    var blurry = photoMetadata.BelowSharpness(options.BlurThreshold);
    if (blurry.Count == 0)
    {
        Console.Error.WriteLine("no sharpness scores yet; run analyze on the album first.");
        return 1;
    }

    if (options.ReviewLimit > 0 && blurry.Count > options.ReviewLimit)
        blurry = new List<PhotoMetadataRow>(blurry.Take(options.ReviewLimit));

    if (options.Json)
    {
        var dtos = blurry.Select(r => new AuditPhotoDto(r.PhotoPath, Math.Round(r.Sharpness!.Value, 1))).ToList();
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.Audit(
            PhotoKeys.Normalize(options.AlbumDirectory!), options.BlurThreshold, dtos)));
        return 0;
    }

    foreach (var row in blurry)
        Console.WriteLine($"{row.Sharpness,9:F1}  {row.PhotoPath}");
    Console.WriteLine($"Found {blurry.Count} photo(s) below sharpness {options.BlurThreshold:F0} " +
                      $"(lower is blurrier; run analyze to refresh scores).");
    return 0;
}

static int RunDedupe(IServiceProvider provider, ParseResult options)
{
    const double ClipNearDuplicateCosine = 0.95;
    const int ComboHashDistance = 20;
    const double ComboClipCosine = 0.92;

    var repository = provider.GetRequiredService<IPhotoRepository>();
    var paths = repository.EnumerateImages(options.AlbumDirectory!).Select(PhotoKeys.Normalize).ToList();
    if (paths.Count < 2)
    {
        Console.Error.WriteLine("need at least two photos in the album.");
        return 1;
    }

    var hashes = new List<ulong>();
    foreach (var path in paths)
    {
        try
        {
            hashes.Add(PerceptualHash.DHashFile(path));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"skipped {path}: {ex.Message}");
            hashes.Add(0);
        }
    }

    var embeddings = provider.GetRequiredService<IImageEmbeddings>();
    var vectors = embeddings.GetAll(ClipImageEmbedder.ModelVersion);

    var grouper = new DedupGrouper(paths.Count);
    var pairs = new List<(int I, int J, int Distance, double? Similarity)>();
    for (var i = 0; i < paths.Count; i++)
    {
        for (var j = i + 1; j < paths.Count; j++)
        {
            var distance = PerceptualHash.Hamming(hashes[i], hashes[j]);
            double? similarity = null;
            if (vectors.TryGetValue(paths[i], out var va) && vectors.TryGetValue(paths[j], out var vb))
                similarity = FaceMath.CosineSimilarity(va, vb);
            var near = distance <= options.MaxHashDistance
                || similarity >= ClipNearDuplicateCosine
                || (distance <= ComboHashDistance && similarity >= ComboClipCosine);
            if (!near) continue;
            pairs.Add((i, j, distance, similarity));
            grouper.Union(i, j);
        }
    }

    var groups = grouper.Groups().Select(g =>
    {
        var maxDistance = 0;
        double? minSimilarity = null;
        foreach (var (pi, pj, distance, similarity) in pairs)
        {
            if (!g.Contains(pi) || !g.Contains(pj)) continue;
            maxDistance = Math.Max(maxDistance, distance);
            if (similarity != null) minSimilarity = minSimilarity == null ? similarity : Math.Min(minSimilarity.Value, similarity.Value);
        }
        var groupPaths = g.Select(idx => paths[idx]).OrderBy(x => x, StringComparer.Ordinal).ToList();
        return new DedupGroupDto(maxDistance, minSimilarity == null ? null : MachineOutput.Round(minSimilarity.Value), groupPaths);
    }).ToList();

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(MachineOutput.Dedup(
            PhotoKeys.Normalize(options.AlbumDirectory!), options.MaxHashDistance, ClipNearDuplicateCosine,
            groups, paths.Count)));
        return 0;
    }

    if (groups.Count == 0)
    {
        Console.WriteLine($"No near-duplicate groups found among {paths.Count} photo(s).");
        return 0;
    }
    for (var g = 0; g < groups.Count; g++)
    {
        var group = groups[g];
        var sim = group.ClipSimilarity == null ? "" : $", clip {group.ClipSimilarity:F3}";
        Console.WriteLine($"group {g + 1}: {group.Paths.Count} photo(s), max hash distance {group.HashDistance}{sim}");
        foreach (var path in group.Paths)
            Console.WriteLine($"  {path}");
    }
    Console.WriteLine($"Found {groups.Count} near-duplicate group(s) covering {groups.Sum(x => x.Paths.Count)} of {paths.Count} photo(s).");
    return 0;
}

static int RunReview(IServiceProvider provider, ParseResult options)
{
    var faceRepository = provider.GetRequiredService<IFaceRepository>();
    const double faceThreshold = FaceStageCodec.MatchThreshold;

    try
    {
        faceRepository.Recluster(faceThreshold);
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"note: clustering failed ({ex.Message})");
    }

    var clusters = faceRepository.GetClusters();
    if (clusters.Count == 0)
    {
        Console.WriteLine("No unrecognized faces.");
        return 0;
    }

    var shown = 0;
    if (options.Json)
    {
        var payloads = new List<ReviewClusterDto>();
        foreach (var cluster in clusters)
        {
            if (shown >= options.ReviewLimit) break;
            shown++;
            payloads.Add(new ReviewClusterDto(
                cluster.Id,
                cluster.Faces.Count,
                cluster.Faces.Select(f => new ReviewFaceDto(f.Id, f.PhotoPath,
                    new[] { f.Face.X, f.Face.Y, f.Face.Width, f.Face.Height }
                        .Select(v => MachineOutput.Round(v)).ToList())).ToList(),
                faceRepository.SuggestForCluster(
                        cluster.Faces.Select(f => (f.PhotoPath, f.Embedding)).ToList(), 3)
                    .Select(c => new ReviewCandidateDto(c.Name,
                        MachineOutput.Round(c.Similarity), MachineOutput.Round(c.Confidence),
                        MachineOutput.Round(c.TemporalScore))).ToList()));
        }
        Console.WriteLine(MachineOutput.ToJson(new ReviewPayload(
            MachineOutput.Schema, "review", PhotoKeys.Normalize(options.AlbumDirectory!),
            shown, clusters.Count, payloads)));
        return 0;
    }
    foreach (var cluster in clusters)
    {
        if (shown >= options.ReviewLimit) break;
        shown++;
        Console.WriteLine($"cluster {cluster.Id} ({cluster.Faces.Count} face(s)):");
        foreach (var face in cluster.Faces)
            Console.WriteLine($"    face {face.Id}  {face.PhotoPath}  box=({face.Face.X:F0},{face.Face.Y:F0},{face.Face.Width:F0}x{face.Face.Height:F0})");
        foreach (var candidate in faceRepository.SuggestForCluster(
                     cluster.Faces.Select(f => (f.PhotoPath, f.Embedding)).ToList(), 3))
            Console.WriteLine($"    candidate: {candidate.Name}  conf={candidate.Confidence:F2}  (face {candidate.Similarity:F2}, recent {candidate.TemporalScore:F2})");
        Console.WriteLine($"    to name this cluster: label --person <name> --album {options.AlbumDirectory} --cluster {cluster.Id}");
    }

    var suffix = clusters.Count > shown ? $" ({clusters.Count - shown} more)" : "";
    Console.WriteLine($"Showing {shown} cluster(s){suffix}.");
    return 0;
}

static int RunLabel(IServiceProvider provider, ParseResult options)
{
    var faceRepository = provider.GetRequiredService<IFaceRepository>();
    const double faceThreshold = FaceStageCodec.MatchThreshold;

    faceRepository.Recluster(faceThreshold);
    var clusters = faceRepository.GetClusters();
    FaceCluster? cluster = null;
    foreach (var candidate in clusters)
    {
        if (candidate.Id == options.Cluster) cluster = candidate;
    }
    if (cluster == null)
    {
        Console.Error.WriteLine($"unknown cluster: {options.Cluster}");
        Console.Error.WriteLine($"known clusters: {string.Join(", ", clusters.Select(c => c.Id))}");
        return 1;
    }

    // One template per cluster member makes labeling idempotent (source_path is a
    // stable face-id marker) and lets RematchUnmatched reach the whole cluster
    // even when single-linkage members are only borderline similar to each other.
    foreach (var face in cluster.Faces)
        faceRepository.Enroll(options.Person!, $"{face.PhotoPath}#face{face.Id}", face.Embedding);

    var affected = faceRepository.RematchUnmatched(faceThreshold);
    Console.WriteLine($"labeled cluster {cluster.Id} as {options.Person} ({cluster.Faces.Count} face(s), {affected.Count} photo(s) affected).");
    Console.WriteLine("Run analyze to refresh descriptions for the affected photos.");
    return 0;
}

static async Task<int> RunEvalAsync(IServiceProvider provider, string album, ParseResult options)
{
    var queriesPath = options.QueriesPath ?? Path.Combine("eval", "queries-v1.jsonl");
    if (!File.Exists(queriesPath))
    {
        Console.Error.WriteLine($"query file not found: {queriesPath}");
        return 2;
    }
    var queries = EvalProtocol.LoadQueries(queriesPath);
    var conceptExpandK = QueryEncoder.ExpandK;
    var conceptExpandMinCos = QueryEncoder.ExpandMinCos;
    if (Environment.GetEnvironmentVariable("EXPAND_TUNING") is { Length: > 0 } tune)
    {
        var parts = tune.Split(',');
        conceptExpandK = int.Parse(parts[0]);
        conceptExpandMinCos = double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    var vectors = provider.GetRequiredService<IImageEmbeddings>().GetAll(ClipImageEmbedder.ModelVersion);
    if (vectors.Count == 0)
    {
        Console.Error.WriteLine("no CLIP embeddings in the album DB — run analyze first");
        return 2;
    }

    var textEmbedder = provider.GetRequiredService<IClipTextEmbedder>();
    ClipConceptTagger? queryConceptTagger = null;
    var evalTaggerReady = false;
    var queryModeForSetup = options.QueryMode ?? "conceptmax";
    if (queryModeForSetup is "concept" or "conceptmax")
    {
        try
        {
            queryConceptTagger = new ClipConceptTagger(textEmbedder, Path.Combine(album, "faces.db"));
            await queryConceptTagger.PrepareAsync(new Progress<string>(m => Console.Error.WriteLine(m)));
            evalTaggerReady = true;
        }
        catch (Exception ex)
        {
            queryConceptTagger?.Dispose();
            queryConceptTagger = null;
            Console.Error.WriteLine($"note: concept expansion unavailable ({ex.Message})");
        }
    }
    var recallPerFamily = new Dictionary<string, List<double>>();
    var allRecall = new List<double>();
    var queryMode = options.QueryMode ?? "conceptmax";
    Console.Error.WriteLine($"query mode: {queryMode}");
    foreach (var query in queries)
    {
        float[][] queryVectors;
        switch (queryMode)
        {
            case "mean":
                queryVectors = new[] { await QueryEncoder.EncodeMeanAsync(textEmbedder, query.Query) };
                break;
            case "max":
                queryVectors = await QueryEncoder.EncodeVariantsAsync(textEmbedder, query.Query);
                break;
            case "word":
                var words = query.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(w => w.Length >= 3)
                    .ToList();
                var wordVecs = new List<float[]> { await textEmbedder.EmbedTextAsync(query.Query) };
                foreach (var w in words.Distinct())
                    wordVecs.Add(await textEmbedder.EmbedTextAsync(w));
                queryVectors = wordVecs.ToArray();
                break;
            case "concept":
            case "conceptmax":
                var rawVec = await textEmbedder.EmbedTextAsync(query.Query);
                var related = queryConceptTagger != null && evalTaggerReady
                    ? queryConceptTagger.NearestConcepts(rawVec, conceptExpandK, conceptExpandMinCos)
                    : new List<string>();
                if (related.Count == 0) { queryVectors = new[] { rawVec }; break; }
                var expanded = await textEmbedder.EmbedTextAsync(query.Query + ", " + string.Join(", ", related));
                queryVectors = queryMode == "conceptmax" ? new[] { rawVec, expanded } : new[] { expanded };
                break;
            default:
                queryVectors = new[] { await textEmbedder.EmbedTextAsync(query.Query) };
                break;
        }
        var ranked = vectors
            .Select(kv => (File: Path.GetFileName(kv.Key), Score: queryVectors.Max(qv => FaceMath.CosineSimilarity(qv, kv.Value))))
            .OrderByDescending(x => x.Score)
            .Select(x => x.File)
            .ToList();
        var recall = EvalProtocol.RecallAt10(query.ExpectedFiles, ranked);
        allRecall.Add(recall);
        if (!recallPerFamily.TryGetValue(query.Family, out var family))
            recallPerFamily[query.Family] = family = new List<double>();
        family.Add(recall);
    }
    var textRecall = new TextRecallMetrics(
        allRecall.Average(),
        recallPerFamily.ToDictionary(kv => kv.Key, kv => kv.Value.Average()),
        queries.Count);

    TagMatchMetrics? tagMatch = null;
    var metadataPath = Path.Combine(album, "metadata.jsonl");
    var evalClipVectors = provider.GetRequiredService<IImageEmbeddings>().GetAll(ClipImageEmbedder.ModelVersion);
    var evalUseConcepts = evalClipVectors.Count > 0;
    if (evalUseConcepts)
        Console.Error.WriteLine("tag metric source: clip-concepts-v1 (active description path)");
    if (File.Exists(metadataPath))
    {
        var aliasPath = Path.Combine("eval", "tag-aliases-v1.txt");
        var aliases = EvalProtocol.LoadAliasMap(aliasPath);
        var analyzer = provider.GetRequiredService<IImageAnalyzer>();
        ClipConceptTagger? evalTagger = null;
        if (evalUseConcepts)
        {
            try
            {
                evalTagger = new ClipConceptTagger(provider.GetRequiredService<IClipTextEmbedder>(), Path.Combine(album, "faces.db"));
                await evalTagger.PrepareAsync(new Progress<string>(m => Console.Error.WriteLine(m)));
            }
            catch (Exception ex)
            {
                evalTagger?.Dispose();
                evalTagger = null;
                evalUseConcepts = false;
                Console.Error.WriteLine($"note: falling back to MobileNetV2 tag metric ({ex.Message})");
            }
        }
        var perPhoto = new List<(IReadOnlyList<string> Gold, IReadOnlyList<string> Predicted)>();
        foreach (var line in File.ReadLines(metadataPath))
        {
            if (line.Trim().Length == 0) continue;
            using var doc = System.Text.Json.JsonDocument.Parse(line);
            var file = doc.RootElement.GetProperty("file").GetString()!;
            var imagePath = Path.Combine(album, file);
            if (!File.Exists(imagePath)) continue;
            IReadOnlyList<string> predicted;
            if (evalTagger != null && evalClipVectors.TryGetValue(PhotoKeys.Normalize(imagePath), out var photoVector))
            {
                predicted = evalTagger
                    .Classify(photoVector, 5, ClipConceptTagger.FloorForMinScore(CommandLineOptions.DefaultMinScore))
                    .Select(t => t.Name).ToList();
            }
            else
            {
                var result = TagFilter.ApplyScoreFloor(await analyzer.AnalyzeAsync(imagePath), CommandLineOptions.DefaultMinScore);
                predicted = result.Tags.Select(t => t.Name).ToList();
            }
            var gold = doc.RootElement.GetProperty("keywords").GetString()!
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(k => k.Length >= 2)
                .ToList();
            if (gold.Count == 0) continue;
            perPhoto.Add((gold, predicted));
        }
        if (perPhoto.Count > 0) tagMatch = EvalProtocol.EvaluateTagMatches(perPhoto, aliases);
        evalTagger?.Dispose();
    }
    else
    {
        Console.Error.WriteLine($"no metadata.jsonl in {album} — skipping tag micro-F1");
    }

    TagMatchMetrics? conceptTagMatch = null;

    FacePairMetrics? facePairs = null;
    if (options.FacesDir != null)
    {
        var pairsPath = Path.Combine("eval", "face-pairs-v1.txt");
        if (!File.Exists(pairsPath))
        {
            Console.Error.WriteLine($"face pair file not found: {pairsPath}");
            return 2;
        }
        var pairs = EvalProtocol.LoadFacePairs(pairsPath);
        var faceAnalyzer = provider.GetRequiredService<IFaceAnalyzer>();
        var topFaces = new Dictionary<string, float[]>(StringComparer.Ordinal);
        foreach (var photo in pairs.SelectMany(p => new[] { p.PhotoA, p.PhotoB }).Distinct())
        {
            try
            {
                var faces = await faceAnalyzer.DetectAndEmbedAsync(Path.Combine(options.FacesDir, photo));
                var top = faces.OrderByDescending(f => (double)f.Face.Width * f.Face.Height).FirstOrDefault();
                if (top != null) topFaces[photo] = top.Embedding;
                else Console.Error.WriteLine($"{photo}: no face detected");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{photo}: face pipeline failed: {ex.Message}");
            }
        }
        var scored = pairs
            .Where(p => topFaces.ContainsKey(p.PhotoA) && topFaces.ContainsKey(p.PhotoB))
            .Select(p => (p.Same, Cosine: FaceMath.CosineSimilarity(topFaces[p.PhotoA], topFaces[p.PhotoB])))
            .ToList();
        if (scored.Count < pairs.Count)
            Console.Error.WriteLine($"skipped {pairs.Count - scored.Count} face pair(s) with missing faces");
        if (Environment.GetEnvironmentVariable("PHOTOANALYZER_EVAL_VERBOSE") == "1")
            foreach (var pair in pairs)
            {
                if (!topFaces.ContainsKey(pair.PhotoA) || !topFaces.ContainsKey(pair.PhotoB)) continue;
                var cosine = FaceMath.CosineSimilarity(topFaces[pair.PhotoA], topFaces[pair.PhotoB]);
                Console.Error.WriteLine($"pair {pair.PhotoA} vs {pair.PhotoB}: expect {pair.Same} got {cosine:F3} {(cosine >= FaceStageCodec.MatchThreshold == pair.Same ? "ok" : "WRONG")}");
            }
        if (scored.Count > 0)
            facePairs = EvalProtocol.PairF1(scored, FaceStageCodec.MatchThreshold);
    }

    var metrics = new EvalMetrics(
        EvalProtocol.MetricsSchema,
        DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
        album,
        textRecall,
        tagMatch,
        facePairs,
        new Dictionary<string, string>
        {
            ["mobilenet"] = LocalOnnxImageAnalyzer.ModelVersion,
            ["faces"] = SqliteFaceRepository.ModelVersion,
            ["clip"] = ClipImageEmbedder.ModelVersion,
            ["concepts"] = "concepts-v1",
        },
        conceptTagMatch);

    Console.WriteLine($"eval: {queries.Count} queries over {vectors.Count} embedding(s)");
    Console.WriteLine($"text recall@10: {textRecall.Overall:F3}  ({string.Join(", ", textRecall.ByFamily.Select(f => $"{f.Key} {f.Value:F3}"))})");
    if (tagMatch != null)
        Console.WriteLine($"tag hit rate: {tagMatch.HitRate:F3}  (precision {tagMatch.Precision:F3} over {tagMatch.Photos} photos)");
    if (facePairs != null)
        Console.WriteLine($"face pair F1: {facePairs.F1:F3}  (P {facePairs.Precision:F3} R {facePairs.Recall:F3}, {facePairs.Pairs} pairs @ {facePairs.Threshold})");

    if (options.OutPath != null)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(options.OutPath));
        if (directory != null) Directory.CreateDirectory(directory);
        File.WriteAllText(options.OutPath, EvalProtocol.SerializeMetrics(metrics));
        Console.WriteLine($"wrote {options.OutPath}");
    }

    if (options.BaselinePath != null)
    {
        if (!File.Exists(options.BaselinePath))
        {
            Console.Error.WriteLine($"baseline file not found: {options.BaselinePath}");
            return 2;
        }
        var failures = EvalProtocol.CheckRegression(metrics, EvalProtocol.LoadMetrics(options.BaselinePath));
        if (failures.Count > 0)
        {
            foreach (var failure in failures) Console.Error.WriteLine($"REGRESSION: {failure}");
            return 2;
        }
        Console.WriteLine($"baseline check passed ({options.BaselinePath})");
    }

    return 0;
}

static IFaceRepository BuildFaceRepository(string album, string? peopleDbPath)
{
    var albumRepository = new SqliteFaceRepository(Path.Combine(album, "faces.db"));
    if (peopleDbPath == null) return albumRepository;
    return new CatalogFaceRepository(albumRepository, new PeopleCatalog(peopleDbPath), album);
}

static int RunPeopleImport(ParseResult options)
{
    var albumDb = Path.Combine(options.AlbumDirectory!, "faces.db");
    if (!File.Exists(albumDb))
    {
        Console.Error.WriteLine($"no album database: {albumDb} (run analyze/enroll on the album first)");
        return 1;
    }

    using var album = new SqliteFaceRepository(albumDb);
    using var catalog = new PeopleCatalog(options.PeopleDbPath!);
    var templates = album.GetTemplateEmbeddings();
    foreach (var (name, sourcePath, embedding) in templates)
        catalog.Enroll(name, options.AlbumDirectory!, sourcePath, embedding);

    Console.WriteLine($"imported {templates.Count} template(s) for {catalog.GetPeople().Count} person(s) into {options.PeopleDbPath}");
    return 0;
}

static int RunPeopleRepath(ParseResult options)
{
    int catalogRows;
    using (var catalog = new PeopleCatalog(options.PeopleDbPath!))
        catalogRows = catalog.Repath(options.RepathFrom!, options.RepathTo!);

    var albumRows = 0;
    if (options.AlbumDirectory != null)
    {
        var albumDb = Path.Combine(options.AlbumDirectory, "faces.db");
        if (!File.Exists(albumDb))
        {
            Console.Error.WriteLine($"warning: no album database at {albumDb} — catalog updated, album rows were not");
        }
        else
        {
            using var album = new SqliteFaceRepository(albumDb);
            albumRows = album.Repath(options.RepathFrom!, options.RepathTo!);
        }
    }

    Console.WriteLine($"re-pathed {catalogRows} catalog template(s) and {albumRows} album row(s): {options.RepathFrom} -> {options.RepathTo}");
    return 0;
}

static int RunPeopleMerge(ParseResult options)
{
    if (!File.Exists(options.PeopleDbPath!))
    {
        Console.Error.WriteLine($"no catalog at {options.PeopleDbPath}");
        return 1;
    }

    var canonical = options.MergeInto!;
    using var catalog = new PeopleCatalog(options.PeopleDbPath!);
    int moved = 0, mergedCount = 0;
    foreach (var source in options.PhotoPaths)
    {
        var result = catalog.Merge(source, canonical);
        if (result < 0)
        {
            Console.Error.WriteLine($"skipped {source}: not a catalog identity, or same as {canonical}");
            continue;
        }

        moved += result;
        mergedCount++;
        Console.WriteLine($"merged {source} into {canonical} ({result} template(s))");
    }

    if (mergedCount == 0)
    {
        Console.Error.WriteLine("nothing merged.");
        return 1;
    }

    Console.WriteLine($"merged {mergedCount} duplicate(s), {moved} template(s) total into {canonical}.");
    return 0;
}

static int RunPeopleSync(ParseResult options)
{
    var catalogPath = options.PeopleDbPath!;
    if (!File.Exists(catalogPath))
    {
        Console.Error.WriteLine($"no catalog at {catalogPath}");
        return 1;
    }

    static string NormalizeAlbumRoot(string p)
    {
        var r = PhotoKeys.Normalize(p);
        return r.Length > 1 ? r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : r;
    }

    List<(string Name, float[] Embedding)> templates;
    List<string> albumRoots;
    using (var catalog = new PeopleCatalog(catalogPath))
    {
        templates = catalog.GetTemplates().ToList();
        albumRoots = options.PhotoPaths.Count > 0
            ? options.PhotoPaths.Select(NormalizeAlbumRoot).ToList()
            : catalog.GetAlbums().ToList();
    }

    if (templates.Count == 0)
    {
        Console.Error.WriteLine("catalog has no templates; nothing to propagate.");
        return 0;
    }

    var threshold = FaceStageCodec.MatchThreshold;
    var entries = new List<PeopleSyncEntryDto>();
    var totalPhotos = 0;
    foreach (var root in albumRoots)
    {
        var albumDb = Path.Combine(root, "faces.db");
        if (!File.Exists(albumDb))
        {
            entries.Add(new PeopleSyncEntryDto(root, false, 0));
            continue;
        }

        using var album = new SqliteFaceRepository(albumDb);
        var affected = album.RematchUnmatchedAgainst(templates, threshold, apply: options.Apply);
        entries.Add(new PeopleSyncEntryDto(root, true, affected.Count));
        totalPhotos += affected.Count;
    }

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(new PeopleSyncPayload(
            MachineOutput.Schema, "people-sync", options.Apply, albumRoots.Count, totalPhotos, entries)));
        return 0;
    }

    var word = options.Apply ? "relabeled" : "would relabel";
    Console.WriteLine($"people sync ({(options.Apply ? "applied" : "dry-run")}): {templates.Count} template(s), {albumRoots.Count} album(s), {totalPhotos} photo(s) {word}");
    foreach (var e in entries)
    {
        if (!e.Present) { Console.WriteLine($"  {e.Album}: skipped (no faces.db)"); continue; }
        Console.WriteLine($"  {e.Album}: {e.Photos} photo(s) {word}");
    }
    if (!options.Apply && totalPhotos > 0)
        Console.WriteLine("re-run with --apply to write; then analyze the affected albums to refresh descriptions.");
    return 0;
}

static int RunPeopleSearch(ParseResult options)
{
    var catalogPath = options.PeopleDbPath!;
    if (!File.Exists(catalogPath))
    {
        Console.Error.WriteLine($"no catalog at {catalogPath}");
        return 1;
    }

    static string NormalizeAlbumRoot(string p)
    {
        var r = PhotoKeys.Normalize(p);
        return r.Length > 1 ? r.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : r;
    }

    List<float[]> templates;
    List<string> albumRoots;
    using (var catalog = new PeopleCatalog(catalogPath))
    {
        templates = catalog.GetTemplates()
            .Where(t => t.Name.Equals(options.Person!, StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Embedding)
            .ToList();
        albumRoots = options.PhotoPaths.Count > 0
            ? options.PhotoPaths.Select(NormalizeAlbumRoot).ToList()
            : catalog.GetAlbums().ToList();
    }

    if (templates.Count == 0)
    {
        Console.Error.WriteLine($"no catalog templates for person: {options.Person}");
        return 1;
    }

    var threshold = FaceStageCodec.MatchThreshold;
    var hits = new List<PeopleSearchResultDto>();
    foreach (var root in albumRoots)
    {
        var albumDb = Path.Combine(root, "faces.db");
        if (!File.Exists(albumDb)) continue;
        using var album = new SqliteFaceRepository(albumDb);
        foreach (var (photoPath, similarity) in album.SearchFacesAgainst(templates, threshold))
            hits.Add(new PeopleSearchResultDto(root, photoPath, MachineOutput.Round(similarity)));
    }

    var ordered = hits.OrderByDescending(h => h.Similarity).Take(options.ReviewLimit).ToList();

    if (options.Json)
    {
        Console.WriteLine(MachineOutput.ToJson(new PeopleSearchPayload(
            MachineOutput.Schema, "people-search", catalogPath, options.Person!, ordered.Count, ordered)));
        return 0;
    }

    Console.WriteLine($"people search '{options.Person}': {ordered.Count} photo(s) across {albumRoots.Count} album(s)");
    foreach (var h in ordered)
        Console.WriteLine($"  sim={h.Similarity:0.000}  [{h.Album}] {h.PhotoPath}");
    return 0;
}

static int RunPeople(string? peopleDbPath, bool json)
{
    if (peopleDbPath == null)
    {
        Console.Error.WriteLine("people requires --people-db <path> (or PHOTOANALYZER_PEOPLE_DB).");
        return 1;
    }

    var entries = new List<PeopleEntryDto>();
    if (File.Exists(peopleDbPath))
    {
        using var catalog = new PeopleCatalog(peopleDbPath);
        foreach (var p in catalog.GetCatalog())
            entries.Add(new PeopleEntryDto(p.Name, p.Aliases, p.Templates, p.SourceAlbums));
    }

    if (json)
    {
        Console.WriteLine(MachineOutput.ToJson(
            new PeoplePayload(MachineOutput.Schema, "people", peopleDbPath, entries.Count, entries)));
        return 0;
    }

    Console.WriteLine($"people catalog: {peopleDbPath}");
    if (entries.Count == 0)
    {
        Console.WriteLine(File.Exists(peopleDbPath) ? "no people enrolled." : "no catalog yet (nothing enrolled).");
        return 0;
    }
    foreach (var e in entries)
    {
        var aliasPart = e.Aliases.Count > 0 ? $" ({string.Join(", ", e.Aliases)})" : "";
        var albumPart = e.SourceAlbums.Count > 0 ? string.Join(", ", e.SourceAlbums) : "-";
        Console.WriteLine($"  {e.Name}{aliasPart}  templates={e.Templates}  albums={albumPart}");
    }
    Console.WriteLine($"{entries.Count} person(s).");
    return 0;
}
