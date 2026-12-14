using System;
using System.Collections.Generic;
using System.Linq;
using PhotoAnalyzer.Interfaces;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Implementations
{
    // IFaceRepository decorator for the central people catalog (ADR-0001):
    // identity (names, templates, candidate ranking) is delegated to the
    // catalog; per-photo detection/match state stays album-local. Album
    // `people` rows become a pure linkage cache resolved by name.
    public sealed class CatalogFaceRepository : IFaceRepository, IDisposable
    {
        private readonly SqliteFaceRepository _album;
        private readonly PeopleCatalog _catalog;
        private readonly string _albumRoot;

        public CatalogFaceRepository(SqliteFaceRepository albumRepository, PeopleCatalog catalog, string albumRoot)
        {
            _album = albumRepository;
            _catalog = catalog;
            _albumRoot = PhotoKeys.Normalize(albumRoot);
            _catalog.NoteAlbum(_albumRoot);
        }

        public IReadOnlyList<string> GetPeople() => _catalog.GetPeople();

        public void Enroll(string person, string sourcePath, float[] embedding)
        {
            _catalog.Enroll(person, _albumRoot, sourcePath, embedding);
            // Mirror into the album so a catalog-less run of the same album
            // still carries the label; the catalog stays authoritative.
            _album.Enroll(person, sourcePath, embedding);
        }

        public PersonMatch? Match(float[] embedding, double threshold) => _catalog.Match(embedding, threshold);

        public IReadOnlyList<PersonMatch> RankedCandidates(float[] embedding, int topN) => _catalog.RankedCandidates(embedding, topN);

        public void ReplacePhotoFaces(string photoPath, IReadOnlyList<MatchedFace> faces)
        {
            foreach (var name in faces.Where(f => f.Match != null).Select(f => f.Match!.Name).Distinct(StringComparer.OrdinalIgnoreCase))
                _album.EnsurePersonLinkage(name);
            _album.ReplacePhotoFaces(photoPath, faces);
        }

        public IReadOnlyList<StoredFace> GetUnmatchedFaces(int limit) => _album.GetUnmatchedFaces(limit);

        public IReadOnlyList<(string PhotoPath, float Similarity)> FindPersonPhotos(string person) => _album.FindPersonPhotos(person);

        public bool DeletePerson(string person)
        {
            var removed = _catalog.DeletePerson(person);
            return _album.DeletePerson(person) || removed;
        }

        public int PrunePhotos(IReadOnlyCollection<string> existingPhotoPaths) => _album.PrunePhotos(existingPhotoPaths);

        public int Recluster(double threshold) => _album.Recluster(threshold);

        public IReadOnlyList<FaceCluster> GetClusters() => _album.GetClusters();

        public IReadOnlyList<string> RematchUnmatched(double threshold) =>
            _album.RematchUnmatchedAgainst(_catalog.GetTemplates().ToList(), threshold);

        // Candidate identities come from the central catalog; temporal locality is
        // still measured against this album's matched photos (a person you label
        // in one album gains time context only from where they actually appear).
        public IReadOnlyList<ClusterSuggestion> SuggestForCluster(
            IReadOnlyList<(string PhotoPath, float[] Embedding)> clusterFaces, int topN) =>
            ClusterSuggestionScoring.Rank(
                clusterFaces, _catalog.GetTemplates().ToList(),
                paths => _album.GetPhotoTimes(paths),
                person => _album.GetPersonPhotoTimes(person),
                topN);


        public void Dispose()
        {
            _album.Dispose();
            _catalog.Dispose();
        }
    }
}
