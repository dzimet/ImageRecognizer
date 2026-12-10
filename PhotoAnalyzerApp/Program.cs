using Microsoft.Extensions.DependencyInjection;
using PhotoAnalyzer;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;

const string Usage = "Usage: PhotoAnalyzerApp <album-directory> [--sidecars]";

var parsed = CommandLineOptions.Parse(args);
if (parsed.ShowHelp)
{
    Console.WriteLine(Usage);
    return 0;
}
if (parsed.Error != null || parsed.AlbumDirectory == null)
{
    Console.Error.WriteLine(parsed.Error ?? Usage);
    Console.Error.WriteLine(Usage);
    return 1;
}

var services = new ServiceCollection();
services.AddSingleton<IPhotoRepository, FilePhotoRepository>();
services.AddSingleton<IImageDecoder, ImageSharpDecoder>();
services.AddSingleton<IImageAnalyzer, LocalOnnxImageAnalyzer>();
services.AddSingleton<IDescriptionGenerator, SimpleTemplateGenerator>();
if (parsed.WriteSidecars)
    services.AddSingleton<IUserInterface>(new CompositeUserInterface(new ConsoleUserInterface(), new SidecarUserInterface()));
else
    services.AddSingleton<IUserInterface, ConsoleUserInterface>();

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

var repository = provider.GetRequiredService<IPhotoRepository>();
var analyzer = provider.GetRequiredService<IImageAnalyzer>();
var generator = provider.GetRequiredService<IDescriptionGenerator>();
var ui = provider.GetRequiredService<IUserInterface>();

List<string> images;
try
{
    images = repository.EnumerateImages(parsed.AlbumDirectory).ToList();
}
catch (Exception ex) when (ex is DirectoryNotFoundException or ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var failures = 0;
foreach (var image in images)
{
    try
    {
        var result = await analyzer.AnalyzeAsync(image);
        await ui.ShowAsync(image, generator.GenerateDescription(result));
    }
    catch (Exception ex)
    {
        failures++;
        Console.Error.WriteLine($"{image}: analysis failed: {ex.Message}");
    }
}

Console.WriteLine($"Done. Processed {images.Count} image(s), {failures} failure(s).");
return failures == 0 ? 0 : 2;
