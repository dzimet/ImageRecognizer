using Microsoft.Extensions.DependencyInjection;
using PhotoAnalyzer;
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
services.AddSingleton<IFaceRepository>(new SqliteFaceRepository(Path.Combine(album, "faces.db")));
services.AddSingleton<IStageCache>(new SqliteStageCache(Path.Combine(album, "faces.db")));
services.AddSingleton<IImageEmbedder, ClipImageEmbedder>();
services.AddSingleton<IImageEmbeddings>(new SqliteImageEmbeddings(Path.Combine(album, "faces.db")));
services.AddSingleton<IClipTextEmbedder, ClipTextEmbedder>();

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

return parsed.Verb switch
{
    "analyze" => await RunAnalyzeAsync(provider, album, parsed),
    "enroll" => await RunEnrollAsync(provider, parsed),
    "search" => await RunSearchAsync(provider, parsed),
    "find-similar" => RunFindSimilar(provider, parsed),
    "review" => RunReview(provider, parsed),
    "label" => RunLabel(provider, parsed),
    _ => 1,
};

static async Task<int> RunAnalyzeAsync(IServiceProvider provider, string album, ParseResult options)
{
    var repository = provider.GetRequiredService<IPhotoRepository>();
    var analyzer = provider.GetRequiredService<IImageAnalyzer>();
    var generator = provider.GetRequiredService<IDescriptionGenerator>();
    var ui = provider.GetRequiredService<IUserInterface>();
    var cache = provider.GetRequiredService<IStageCache>();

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
    if (prunedCache > 0 || prunedFaces > 0 || prunedEmbeddings > 0)
        Console.Error.WriteLine($"pruned cached stage results for {prunedCache} deleted photo(s), {prunedFaces} photo(s) with faces, {prunedEmbeddings} embedding(s)");

    const double faceThreshold = FaceStageCodec.MatchThreshold;
    var sceneParams = options.MinScore.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
    var analyzed = 0;
    var facesRecomputed = 0;
    var clipComputed = 0;
    var upToDate = 0;
    var failures = 0;
    foreach (var image in images)
    {
        var key = PhotoKeys.Normalize(image);
        var info = new FileInfo(image);

        var sceneCached = options.Force ? null
            : cache.Get(key, SqliteStageCache.SceneStage, LocalOnnxImageAnalyzer.ModelVersion, sceneParams, info.LastWriteTimeUtc, info.Length);

        string description;
        if (sceneCached != null)
        {
            description = sceneCached;
        }
        else
        {
            try
            {
                var result = await analyzer.AnalyzeAsync(image);
                result = TagFilter.ApplyScoreFloor(result, options.MinScore);
                description = generator.GenerateDescription(result);
            }
            catch (Exception ex)
            {
                failures++;
                Console.Error.WriteLine($"{image}: analysis failed: {ex.Message}");
                continue;
            }
            cache.Store(key, SqliteStageCache.SceneStage, LocalOnnxImageAnalyzer.ModelVersion, sceneParams, info.LastWriteTimeUtc, info.Length, description);
        }

        var facesRan = false;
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
                var peopleLine = SimpleTemplateGenerator.GeneratePeopleLine(names);
                if (peopleLine.Length > 0) description += " " + peopleLine;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{image}: face stage failed: {ex.Message}");
            }
        }

        var clipRan = false;
        if (clipEmbedder != null && clipStore != null)
        {
            try
            {
                if (options.Force || clipStore.Get(key, ClipImageEmbedder.ModelVersion, info.LastWriteTimeUtc, info.Length) == null)
                {
                    var embedding = await clipEmbedder.EmbedAsync(image);
                    clipStore.Upsert(key, ClipImageEmbedder.ModelVersion, info.LastWriteTimeUtc, info.Length, embedding);
                    clipRan = true;
                    clipComputed++;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"{image}: clip stage failed: {ex.Message}");
            }
        }

        await ui.ShowAsync(image, description);
        if (sceneCached == null) analyzed++;
        else if (!facesRan && !clipRan) upToDate++;
    }

    Console.WriteLine($"Done. Analyzed {analyzed} scene(s), recomputed {facesRecomputed} faces-stage(s), {clipComputed} clip-embedding(s), up-to-date {upToDate}, {failures} failure(s).");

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
            Console.WriteLine($"enrolled {options.Person} from {path}{(options.Face != null ? $" (face {options.Face})" : "")}");
        }
        catch (Exception ex)
        {
            failures++;
            Console.Error.WriteLine($"{path}: enroll failed: {ex.Message}");
        }
    }

    Console.WriteLine($"Done. Enrolled {enrolled} photo(s), {failures} failure(s).");
    return failures == 0 ? 0 : 2;
}

static async Task<int> RunSearchAsync(IServiceProvider provider, ParseResult options)
{
    if (options.Text != null)
        return await RunSearchTextAsync(provider, options);

    var faceRepository = provider.GetRequiredService<IFaceRepository>();
    if (!faceRepository.GetPeople().Contains(options.Person!))
    {
        Console.Error.WriteLine($"unknown person: {options.Person}");
        Console.Error.WriteLine($"known people: {string.Join(", ", faceRepository.GetPeople())}");
        return 1;
    }

    var photos = faceRepository.FindPersonPhotos(options.Person!);
    foreach (var (path, similarity) in photos)
        Console.WriteLine($"{similarity:F2}  {path}");
    Console.WriteLine($"Found {photos.Count} photo(s) of {options.Person}.");
    return 0;
}

static async Task<int> RunSearchTextAsync(IServiceProvider provider, ParseResult options)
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

    var query = await embedder.EmbedTextAsync(options.Text!);
    var ranked = all
        .Select(kv => (kv.Key, Similarity: FaceMath.CosineSimilarity(query, kv.Value)))
        .OrderByDescending(kv => kv.Similarity)
        .Take(options.ReviewLimit)
        .ToList();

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

    foreach (var (path, similarity) in ranked)
        Console.WriteLine($"{similarity:F3}  {path}");
    Console.WriteLine($"Found {ranked.Count} photo(s) similar to {options.PhotoPaths[0]}.");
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
    foreach (var cluster in clusters)
    {
        if (shown >= options.ReviewLimit) break;
        shown++;
        Console.WriteLine($"cluster {cluster.Id} ({cluster.Faces.Count} face(s)):");
        foreach (var face in cluster.Faces)
            Console.WriteLine($"    face {face.Id}  {face.PhotoPath}  box=({face.Face.X:F0},{face.Face.Y:F0},{face.Face.Width:F0}x{face.Face.Height:F0})");
        foreach (var candidate in faceRepository.RankedCandidates(cluster.Faces[0].Embedding, 3))
            Console.WriteLine($"    candidate: {candidate.Name} ({candidate.Similarity:F2})");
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
