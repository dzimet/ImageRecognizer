using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using PhotoAnalyzer;
using Xunit;

namespace PhotoAnalyzerTests
{
    public class MachineOutputTests
    {
        [Fact]
        public void SearchPayloadSerializesStableSchema()
        {
            var json = MachineOutput.ToJson(MachineOutput.Search(
                "/photos/album", "dragonfly", null,
                new[] { ("/photos/album/a.jpg", 0.3194) }.Select(x => (x.Item1, (double)x.Item2))));
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            Assert.Equal(1, root.GetProperty("Schema").GetInt32());
            Assert.Equal("search", root.GetProperty("Verb").GetString());
            Assert.Equal("dragonfly", root.GetProperty("Text").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("Person").ValueKind);
            Assert.Equal(1, root.GetProperty("Count").GetInt32());
            var result = root.GetProperty("Results")[0];
            Assert.Equal("/photos/album/a.jpg", result.GetProperty("Path").GetString());
            Assert.Equal(0.319, result.GetProperty("Score").GetDouble(), 9);
        }

        [Fact]
        public void PeoplePayloadCarriesCatalogEntries()
        {
            var payload = new PeoplePayload(MachineOutput.Schema, "people", "/x/people.db", 1,
                new[] { new PeopleEntryDto("Alex", new[] { "al" }, 3, new[] { "/a/album" }) });
            using var doc = JsonDocument.Parse(MachineOutput.ToJson(payload));
            var root = doc.RootElement;
            Assert.Equal(1, root.GetProperty("Schema").GetInt32());
            Assert.Equal("people", root.GetProperty("Verb").GetString());
            Assert.Equal("/x/people.db", root.GetProperty("Catalog").GetString());
            Assert.Equal(1, root.GetProperty("Count").GetInt32());
            var p = root.GetProperty("People")[0];
            Assert.Equal("Alex", p.GetProperty("Name").GetString());
            Assert.Equal(3, p.GetProperty("Templates").GetInt32());
            Assert.Equal("al", p.GetProperty("Aliases")[0].GetString());
            Assert.Equal("/a/album", p.GetProperty("SourceAlbums")[0].GetString());
        }

        [Fact]
        public void FindSimilarPayloadKeepsTargetPhoto()
        {
            var payload = MachineOutput.FindSimilar("/a", "/a/target.jpg",
                new[] { ("/a/other.jpg", 0.85) });
            using var doc = JsonDocument.Parse(MachineOutput.ToJson(payload));

            Assert.Equal("find-similar", doc.RootElement.GetProperty("Verb").GetString());
            Assert.Equal("/a/target.jpg", doc.RootElement.GetProperty("Photo").GetString());
        }

        [Fact]
        public void EnrollPayloadCountsSuccessesAndFailures()
        {
            var payload = MachineOutput.Enroll("/a", "bob", new[]
            {
                new EnrollPhotoDto("/a/x.jpg", true, null),
                new EnrollPhotoDto("/a/y.jpg", false, "no face detected"),
            });

            Assert.Equal(1, payload.Enrolled);
            Assert.Equal(1, payload.Failed);

            using var doc = JsonDocument.Parse(MachineOutput.ToJson(payload));
            var results = doc.RootElement.GetProperty("Results");
            Assert.True(results[0].GetProperty("Ok").GetBoolean());
            Assert.Equal("no face detected", results[1].GetProperty("Error").GetString());
        }

        [Fact]
        public void ReviewPayloadCarriesClustersFacesAndCandidates()
        {
            var payload = new ReviewPayload(MachineOutput.Schema, "review", "/a", 1, 2,
                new[]
                {
                    new ReviewClusterDto(7, 1,
                        new[] { new ReviewFaceDto(3, "/a/p.jpg",
                            new[] { 1.1234, 2.0, 3.0, 4.0 }.Select(MachineOutput.Round).ToList()) },
                        new[] { new ReviewCandidateDto("bob", MachineOutput.Round(0.61234), MachineOutput.Round(0.66), MachineOutput.Round(0.5)) }),
                });

            using var doc = JsonDocument.Parse(MachineOutput.ToJson(payload));
            var cluster = doc.RootElement.GetProperty("Clusters")[0];

            Assert.Equal(2, doc.RootElement.GetProperty("Total").GetInt32());
            Assert.Equal(7, cluster.GetProperty("Id").GetInt64());
            Assert.Equal(1, cluster.GetProperty("FaceCount").GetInt32());
            Assert.Equal(1.123, cluster.GetProperty("Faces")[0].GetProperty("Box")[0].GetDouble(), 9);
            Assert.Equal(0.612, cluster.GetProperty("Candidates")[0].GetProperty("Similarity").GetDouble(), 9);
            Assert.Equal(0.66, cluster.GetProperty("Candidates")[0].GetProperty("Confidence").GetDouble(), 9);
            Assert.Equal(0.5, cluster.GetProperty("Candidates")[0].GetProperty("TemporalScore").GetDouble(), 9);
        }
    }
}
