using Microsoft.Extensions.DependencyInjection;
using PhotoAnalyzer.Implementations;
using PhotoAnalyzer.Interfaces;

if (args.Length != 1)
{
    Console.WriteLine("Usage: PhotoAnalyzerApp <album-directory>");
    return 1;
}

var services = new ServiceCollection();
services.AddSingleton<IPhotoRepository, FilePhotoRepository>();
services.AddSingleton<IImageDecoder, ImageSharpDecoder>();
services.AddSingleton<IImageAnalyzer, LocalOnnxImageAnalyzer>();
services.AddSingleton<IDescriptionGenerator, SimpleTemplateGenerator>();
services.AddSingleton<IUserInterface, ConsoleUserInterface>();

await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });

var repository = provider.GetRequiredService<IPhotoRepository>();
var analyzer = provider.GetRequiredService<IImageAnalyzer>();
var generator = provider.GetRequiredService<IDescriptionGenerator>();
var ui = provider.GetRequiredService<IUserInterface>();

List<string> images;
try
{
    images = repository.EnumerateImages(args[0]).ToList();
}
catch (Exception ex) when (ex is DirectoryNotFoundException or ArgumentException)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

foreach (var image in images)
{
    try
    {
        var result = await analyzer.AnalyzeAsync(image);
        await ui.ShowAsync(image, generator.GenerateDescription(result));
    }
    catch (Exception ex)
    {
        await ui.ShowAsync(image, $"analysis failed: {ex.Message}");
    }
}

Console.WriteLine($"Done. Processed {images.Count} image(s).");
return 0;
