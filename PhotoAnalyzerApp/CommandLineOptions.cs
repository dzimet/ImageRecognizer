using System.Collections.Generic;

namespace PhotoAnalyzer
{
    public record ParseResult(
        string Verb,
        string? AlbumDirectory,
        bool WriteSidecars,
        string? Person,
        IReadOnlyList<string> PhotoPaths,
        int ReviewLimit,
        string? Error);

    public static class CommandLineOptions
    {
        public const string Usage = """
            PhotoAnalyzer - local photo analysis

            Usage:
              PhotoAnalyzerApp analyze <album-directory> [--sidecars]
              PhotoAnalyzerApp enroll --person <name> --album <dir> <photo...>
              PhotoAnalyzerApp search --person <name> --album <dir>
              PhotoAnalyzerApp review --album <dir> [--limit N]

            A bare <album-directory> is equivalent to: analyze <album-directory>
            """;

        private static readonly string[] Verbs = { "analyze", "enroll", "search", "review" };

        public static ParseResult Parse(string[] args)
        {
            if (args.Length == 0)
                return Invalid("An album directory or command is required.");
            if (args[0] is "-h" or "--help")
                return new ParseResult("help", null, false, null, new string[0], 0, null);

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

            for (var i = 0; i < rest.Length; i++)
            {
                var arg = rest[i];
                switch (arg.ToLowerInvariant())
                {
                    case "--sidecars":
                        if (verb != "analyze") return Invalid($"--sidecars only applies to analyze.");
                        sidecars = true;
                        break;
                    case "--person":
                        if (i + 1 >= rest.Length) return Invalid("--person requires a value.");
                        person = rest[++i];
                        break;
                    case "--album":
                        if (i + 1 >= rest.Length) return Invalid("--album requires a value.");
                        album = rest[++i];
                        break;
                    case "--limit":
                        if (i + 1 >= rest.Length || !int.TryParse(rest[++i], out reviewLimit) || reviewLimit <= 0)
                            return Invalid("--limit requires a positive integer.");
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
                    break;
                case "search":
                    if (person == null) return Invalid("search requires --person <name>.");
                    if (album == null) return Invalid("search requires --album <dir>.");
                    break;
                case "review":
                    if (album == null) return Invalid("review requires --album <dir>.");
                    break;
            }

            return new ParseResult(verb, album, sidecars, person, photos, reviewLimit, null);
        }

        private static ParseResult Invalid(string error) =>
            new ParseResult("", null, false, null, new string[0], 0, error);
    }
}
