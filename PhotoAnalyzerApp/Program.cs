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
services.AddSingleton<IAnalysisCache>(new SqliteAnalysisCache(Path.Combine(album, "faces.db")));

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

return parsed.Verb switch
{
    "analyze" => await RunAnalyzeAsync(provider, album, parsed),
    "enroll" => await RunEnrollAsync(provider, parsed),
    "search" => RunSearch(provider, parsed),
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
    var cache = provider.GetRequiredService<IAnalysisCache>();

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

    var prunedCache = cache.Prune(images);
    var prunedFaces = faceRepository?.PrunePhotos(images) ?? 0;
    if (prunedCache > 0 || prunedFaces > 0)
        Console.Error.WriteLine($"pruned {prunedCache} cached result(s), {prunedFaces} photo(s) with faces for deleted files");

    const double faceThreshold = 0.45;
    var analyzed = 0;
    var skipped = 0;
    var failures = 0;
    foreach (var image in images)
    {
        var info = new FileInfo(image);

        if (!options.Force &&
            cache.GetCachedDescription(image, info.LastWriteTimeUtc, info.Length, options.MinScore) is string cachedDescription)
        {
            await ui.ShowAsync(image, cachedDescription);
            skipped++;
            continue;
        }

        string description;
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

        var faceStageFailed = false;
        if (faceAnalyzer != null && faceRepository != null)
        {
            try
            {
                var faces = await faceAnalyzer.DetectAndEmbedAsync(image);
                var detected = new List<MatchedFace>();
                foreach (var face in faces)
                {
                    var match = faceRepository.Match(face.Embedding, faceThreshold);
                    detected.Add(new MatchedFace(face.Face, face.Embedding, match));
                }
                faceRepository.ReplacePhotoFaces(image, detected);
                var names = detected.Select(m => m.Match?.Name).ToList();
                var peopleLine = SimpleTemplateGenerator.GeneratePeopleLine(names);
                if (peopleLine.Length > 0) description += " " + peopleLine;
            }
            catch (Exception ex)
            {
                faceStageFailed = true;
                Console.Error.WriteLine($"{image}: face stage failed: {ex.Message}");
            }
        }

        if (!faceStageFailed)
            cache.Store(image, info.LastWriteTimeUtc, info.Length, options.MinScore, description);

        await ui.ShowAsync(image, description);
        analyzed++;
    }

    Console.WriteLine($"Done. Analyzed {analyzed}, up-to-date {skipped}, {failures} failure(s).");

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

            faceRepository.Enroll(options.Person!, Path.GetFullPath(path), faces[faceIndex].Embedding);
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

static int RunSearch(IServiceProvider provider, ParseResult options)
{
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

static int RunReview(IServiceProvider provider, ParseResult options)
{
    var faceRepository = provider.GetRequiredService<IFaceRepository>();
    const double faceThreshold = 0.45;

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
    var cache = provider.GetRequiredService<IAnalysisCache>();
    const double faceThreshold = 0.45;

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
    cache.Remove(affected);
    Console.WriteLine($"labeled cluster {cluster.Id} as {options.Person} ({cluster.Faces.Count} face(s), {affected.Count} photo(s) affected).");
    Console.WriteLine("Run analyze to refresh descriptions for the affected photos.");
    return 0;
}
