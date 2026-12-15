using PhotoAnalyzer;

public class CommandLineOptionsTests
{
    [Fact]
    public void BareDirectoryImpliesAnalyze()
    {
        var result = CommandLineOptions.Parse(new[] { "/photos" });

        Assert.Null(result.Error);
        Assert.Equal("analyze", result.Verb);
        Assert.Equal("/photos", result.AlbumDirectory);
        Assert.False(result.WriteSidecars);
    }

    [Fact]
    public void ExplicitAnalyzeVerbWorks()
    {
        var result = CommandLineOptions.Parse(new[] { "analyze", "/photos", "--sidecars" });

        Assert.Null(result.Error);
        Assert.Equal("analyze", result.Verb);
        Assert.True(result.WriteSidecars);
    }

    [Fact]
    public void SidecarsOnlyAppliesToAnalyze()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--person", "A", "--album", "d", "--sidecars" }).Error);
    }

    [Fact]
    public void ParsesHelp()
    {
        Assert.Equal("help", CommandLineOptions.Parse(new[] { "--help" }).Verb);
        Assert.Equal("help", CommandLineOptions.Parse(new[] { "-h" }).Verb);
        Assert.Null(CommandLineOptions.Parse(new[] { "--help" }).Error);
    }

    [Fact]
    public void ParsesEnroll()
    {
        var result = CommandLineOptions.Parse(new[]
            { "enroll", "--person", "Alice", "--album", "/photos", "/p/alice1.jpg", "/p/alice2.jpg" });

        Assert.Null(result.Error);
        Assert.Equal("enroll", result.Verb);
        Assert.Equal("Alice", result.Person);
        Assert.Equal("/photos", result.AlbumDirectory);
        Assert.Equal(new[] { "/p/alice1.jpg", "/p/alice2.jpg" }, result.PhotoPaths);
    }

    [Fact]
    public void ParsesSearchAndReview()
    {
        Assert.Equal("search", CommandLineOptions.Parse(new[] { "search", "--person", "Bob", "--album", "/photos" }).Verb);

        var review = CommandLineOptions.Parse(new[] { "review", "--album", "/photos", "--limit", "5" });
        Assert.Null(review.Error);
        Assert.Equal(5, review.ReviewLimit);
    }

    [Fact]
    public void EnrollRequiresPersonAlbumAndPhotos()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--album", "/p", "x.jpg" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "x.jpg" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p" }).Error);
    }

    [Fact]
    public void EmptyArgsIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(Array.Empty<string>()).Error);
    }

    [Fact]
    public void UnknownOptionIsAnError()
    {
        var result = CommandLineOptions.Parse(new[] { "/photos", "--frobnicate" });

        Assert.NotNull(result.Error);
        Assert.Contains("--frobnicate", result.Error);
    }

    [Fact]
    public void TwoDirectoriesForAnalyzeIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "/more-photos" }).Error);
    }

    [Fact]
    public void InvalidLimitIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "review", "--album", "/p", "--limit", "zero" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "review", "--album", "/p", "--limit", "0" }).Error);
    }

    [Fact]
    public void MinScoreDefaultsAndParses()
    {
        Assert.Equal(CommandLineOptions.DefaultMinScore, CommandLineOptions.Parse(new[] { "/photos" }).MinScore);

        var result = CommandLineOptions.Parse(new[] { "analyze", "/photos", "--min-score", "0.3" });
        Assert.Null(result.Error);
        Assert.Equal(0.3, result.MinScore);
    }

    [Fact]
    public void InvalidMinScoreIsAnError()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "--min-score", "1.5" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "--min-score", "-0.1" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "--min-score", "high" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "/photos", "--min-score" }).Error);
    }

    [Fact]
    public void ForceOnlyAppliesToAnalyze()
    {
        Assert.True(CommandLineOptions.Parse(new[] { "analyze", "/photos", "--force" }).Force);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--person", "A", "--album", "d", "--force" }).Error);
    }

    [Fact]
    public void ParsesFaceIndexForEnroll()
    {
        var result = CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p", "--face", "2", "/p/group.jpg" });
        Assert.Null(result.Error);
        Assert.Equal(2, result.Face);
    }

    [Fact]
    public void FaceRequiresSinglePhotoAndPositiveInt()
    {
        Assert.Null(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p", "x.jpg" }).Face);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p", "--face", "0", "x.jpg" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p", "--face", "two", "x.jpg" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "enroll", "--person", "A", "--album", "/p", "--face", "2", "x.jpg", "y.jpg" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/p", "--face", "1" }).Error);
    }

    [Fact]
    public void LabelParsesClusterWithPersonAndAlbum()
    {
        var result = CommandLineOptions.Parse(new[] { "label", "--person", "Bob", "--album", "/p", "--cluster", "7" });
        Assert.Null(result.Error);
        Assert.Equal("label", result.Verb);
        Assert.Equal("Bob", result.Person);
        Assert.Equal(7L, result.Cluster);
    }

    [Fact]
    public void LabelRequiresPersonAlbumAndCluster()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "label", "--album", "/p", "--cluster", "7" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "label", "--person", "Bob", "--cluster", "7" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "label", "--person", "Bob", "--album", "/p" }).Error);
    }

    [Fact]
    public void ClusterOnlyAppliesToLabelWithPositiveInt()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "review", "--album", "/p", "--cluster", "7" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "label", "--person", "Bob", "--album", "/p", "--cluster", "x" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "label", "--person", "Bob", "--album", "/p", "--cluster", "0" }).Error);
    }

    [Fact]
    public void ParsesSearchTextWithLimit()
    {
        var result = CommandLineOptions.Parse(new[] { "search", "--text", "a beach at sunset", "--album", "/photos", "--limit", "5" });

        Assert.Null(result.Error);
        Assert.Equal("search", result.Verb);
        Assert.Equal("a beach at sunset", result.Text);
        Assert.Null(result.Person);
        Assert.Equal("/photos", result.AlbumDirectory);
        Assert.Equal(5, result.ReviewLimit);
    }

    [Fact]
    public void SearchRejectsPersonAndTextTogether()
    {
        var result = CommandLineOptions.Parse(new[] { "search", "--person", "Bob", "--text", "cats", "--album", "/photos" });
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void SearchRequiresPersonOrText()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--album", "/photos" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--person", "Bob" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "search", "--text" }).Error);
    }

    [Fact]
    public void TextOnlyAppliesToSearch()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/photos", "--text", "cats" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "review", "--album", "/photos", "--text", "cats" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "find-similar", "/p/a.jpg", "--album", "/photos", "--text", "cats" }).Error);
    }

    [Fact]
    public void ParsesFindSimilar()
    {
        var result = CommandLineOptions.Parse(new[] { "find-similar", "/p/a.jpg", "--album", "/photos", "--limit", "3" });

        Assert.Null(result.Error);
        Assert.Equal("find-similar", result.Verb);
        Assert.Equal(new[] { "/p/a.jpg" }, result.PhotoPaths);
        Assert.Equal("/photos", result.AlbumDirectory);
        Assert.Equal(3, result.ReviewLimit);
    }

    [Fact]
    public void FindSimilarRequiresExactlyOnePhoto()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "find-similar", "--album", "/photos" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "find-similar", "/p/a.jpg", "/p/b.jpg", "--album", "/photos" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "find-similar", "/p/a.jpg" }).Error);
    }

    [Fact]
    public void ParsesJsonFlagOnSupportedVerbs()
    {
        foreach (var args in new[]
        {
            new[] { "search", "--text", "x", "--album", "/p", "--json" },
            new[] { "find-similar", "/p/a.jpg", "--album", "/p", "--json" },
            new[] { "enroll", "--person", "bob", "--album", "/p", "--json", "/p/a.jpg" },
            new[] { "review", "--album", "/p", "--json" },
        })
        {
            var result = CommandLineOptions.Parse(args);
            Assert.Null(result.Error);
            Assert.True(result.Json);
        }
    }

    [Fact]
    public void JsonFlagRejectedOnUnsupportedVerbs()
    {
        foreach (var args in new[]
        {
            new[] { "analyze", "/p", "--json" },
            new[] { "eval", "--album", "/p", "--json" },
            new[] { "label", "--person", "bob", "--album", "/p", "--cluster", "1", "--json" },
        })
        {
            Assert.NotNull(CommandLineOptions.Parse(args).Error);
        }
    }

    [Fact]
    public void JsonFlagDefaultsToFalse()
    {
        var result = CommandLineOptions.Parse(new[] { "search", "--person", "bob", "--album", "/p" });

        Assert.Null(result.Error);
        Assert.False(result.Json);
    }

    [Fact]
    public void PeopleDbAcceptedWhereSupported()
    {
        var ok = CommandLineOptions.Parse(new[] { "analyze", "/p", "--people-db", "/cat/people.db" });
        Assert.Null(ok.Error);
        Assert.Equal("/cat/people.db", ok.PeopleDbPath);

        var enroll = CommandLineOptions.Parse(new[] { "enroll", "--person", "bob", "--album", "/p", "--people-db", "/c.db", "/p/x.jpg" });
        Assert.Null(enroll.Error);
        Assert.Equal("/c.db", enroll.PeopleDbPath);

        var search = CommandLineOptions.Parse(new[] { "search", "--person", "bob", "--album", "/p", "--people-db", "/c.db" });
        Assert.NotNull(search.Error);
    }

    [Fact]
    public void PeopleImportRequiresAlbumAndPeopleDb()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-import" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-import", "--album", "/p" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-import", "--people-db", "/c.db" }).Error);
        var ok = CommandLineOptions.Parse(new[] { "people-import", "--album", "/p", "--people-db", "/c.db" });
        Assert.Null(ok.Error);
        Assert.Equal("people-import", ok.Verb);
    }

    [Fact]
    public void PeopleRepathRequiresFromAndTo()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-repath", "--people-db", "/c.db" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-repath", "--people-db", "/c.db", "--from", "/old" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/p", "--from", "/old" }).Error);

        var ok = CommandLineOptions.Parse(new[] { "people-repath", "--people-db", "/c.db", "--from", "/old", "--to", "/new" });
        Assert.Null(ok.Error);
        Assert.Equal("/old", ok.RepathFrom);
        Assert.Equal("/new", ok.RepathTo);
        Assert.Null(ok.AlbumDirectory);
    }

    [Fact]
    public void PeopleVerbParsesWithOptionalPeopleDbAndJson()
    {
        var ok = CommandLineOptions.Parse(new[] { "people", "--people-db", "/c.db", "--json" });
        Assert.Null(ok.Error);
        Assert.Equal("people", ok.Verb);
        Assert.Equal("/c.db", ok.PeopleDbPath);
        Assert.True(ok.Json);

        // bare `people` parses: the catalog path may come from PHOTOANALYZER_PEOPLE_DB
        Assert.Null(CommandLineOptions.Parse(new[] { "people" }).Error);

        // takes no photo paths
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people", "extra.jpg" }).Error);
    }

    [Fact]
    public void PeopleMergeRequiresPeopleDbIntoAndAtLeastOneDuplicate()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-merge" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-merge", "--people-db", "/c.db" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-merge", "--people-db", "/c.db", "--into", "Robert" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/p", "--into", "Robert" }).Error);

        var ok = CommandLineOptions.Parse(new[] { "people-merge", "--people-db", "/c.db", "--into", "Robert", "Bob", "Bobby" });
        Assert.Null(ok.Error);
        Assert.Equal("people-merge", ok.Verb);
        Assert.Equal("Robert", ok.MergeInto);
        Assert.Equal(new[] { "Bob", "Bobby" }, ok.PhotoPaths);
    }

    [Fact]
    public void PeopleSyncRequiresPeopleDbAndParsesAlbumsApplyJson()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-sync" }).Error);

        var ok = CommandLineOptions.Parse(new[] { "people-sync", "--people-db", "/c.db", "/a", "/b", "--apply", "--json" });
        Assert.Null(ok.Error);
        Assert.Equal("people-sync", ok.Verb);
        Assert.Equal(new[] { "/a", "/b" }, ok.PhotoPaths);
        Assert.True(ok.Apply);
        Assert.True(ok.Json);

        // bare people-sync is a valid dry-run over all registered albums
        var dry = CommandLineOptions.Parse(new[] { "people-sync", "--people-db", "/c.db" });
        Assert.Null(dry.Error);
        Assert.False(dry.Apply);

        // --apply only applies to people-sync
        Assert.NotNull(CommandLineOptions.Parse(new[] { "analyze", "/p", "--apply" }).Error);
    }

    [Fact]
    public void PeopleSearchRequiresPeopleDbAndPerson()
    {
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-search" }).Error);
        Assert.NotNull(CommandLineOptions.Parse(new[] { "people-search", "--people-db", "/c.db" }).Error);

        var ok = CommandLineOptions.Parse(new[] { "people-search", "--people-db", "/c.db", "--person", "Bob", "/a", "/b", "--limit", "5" });
        Assert.Null(ok.Error);
        Assert.Equal("people-search", ok.Verb);
        Assert.Equal("Bob", ok.Person);
        Assert.Equal(new[] { "/a", "/b" }, ok.PhotoPaths);
        Assert.Equal(5, ok.ReviewLimit);
    }
}
