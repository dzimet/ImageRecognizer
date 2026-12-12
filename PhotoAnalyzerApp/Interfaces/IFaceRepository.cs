using System.Collections.Generic;
using PhotoAnalyzer.Models;

namespace PhotoAnalyzer.Interfaces
{
    public sealed record StoredFace(long Id, string PhotoPath, FaceDetection Face, PersonMatch? Match, float[] Embedding);

    // A group of unmatched faces that look like the same person; Id is the
    // lowest face id in the group (also its cluster_id in storage).
    public sealed record FaceCluster(long Id, IReadOnlyList<StoredFace> Faces);

    public interface IFaceRepository
    {
        IReadOnlyList<string> GetPeople();
        void Enroll(string person, string sourcePath, float[] embedding);
        PersonMatch? Match(float[] embedding, double threshold);
        IReadOnlyList<PersonMatch> RankedCandidates(float[] embedding, int topN);
        void ReplacePhotoFaces(string photoPath, IReadOnlyList<MatchedFace> faces);
        IReadOnlyList<StoredFace> GetUnmatchedFaces(int limit);
        IReadOnlyList<(string PhotoPath, float Similarity)> FindPersonPhotos(string person);
        bool DeletePerson(string person);
        int PrunePhotos(IReadOnlyCollection<string> existingPhotoPaths);
        int Recluster(double threshold);
        IReadOnlyList<FaceCluster> GetClusters();
        IReadOnlyList<string> RematchUnmatched(double threshold);
    }
}
