namespace PhotoAnalyzer
{
    public record ParseResult(string? AlbumDirectory, bool WriteSidecars, bool ShowHelp, string? Error);

    public static class CommandLineOptions
    {
        public static ParseResult Parse(string[] args)
        {
            string? directory = null;
            var sidecars = false;
            var help = false;

            foreach (var arg in args)
            {
                switch (arg.ToLowerInvariant())
                {
                    case "-h":
                    case "--help":
                        help = true;
                        break;
                    case "--sidecars":
                        sidecars = true;
                        break;
                    default:
                        if (arg.StartsWith('-'))
                            return new ParseResult(null, false, false, $"Unknown option: {arg}");
                        if (directory != null)
                            return new ParseResult(null, false, false, "Only one album directory may be specified.");
                        directory = arg;
                        break;
                }
            }

            if (!help && directory == null)
                return new ParseResult(null, false, false, "An album directory is required.");

            return new ParseResult(directory, sidecars, help, null);
        }
    }
}
