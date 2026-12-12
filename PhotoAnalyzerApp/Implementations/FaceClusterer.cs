using System.Collections.Generic;

namespace PhotoAnalyzer.Implementations
{
    // Groups unmatched faces greedily: each face joins the existing cluster with the
    // single highest cosine similarity to any member, at or above the threshold;
    // otherwise it starts a new cluster. Faces must arrive in id order, and a cluster's
    // id is its first (lowest-id) member, so ids are stable across runs until the
    // face rows themselves change.
    public static class FaceClusterer
    {
        public static IReadOnlyDictionary<long, long> Cluster(IReadOnlyList<(long Id, float[] Embedding)> faces, double threshold)
        {
            var members = new List<List<float[]>>();
            var clusterIds = new List<long>();
            var assignment = new Dictionary<long, long>();

            foreach (var (id, embedding) in faces)
            {
                var bestCluster = -1;
                var bestSimilarity = double.MinValue;
                for (var c = 0; c < members.Count; c++)
                {
                    foreach (var member in members[c])
                    {
                        var similarity = FaceMath.CosineSimilarity(embedding, member);
                        if (similarity > bestSimilarity)
                        {
                            bestSimilarity = similarity;
                            bestCluster = c;
                        }
                    }
                }

                if (bestCluster >= 0 && bestSimilarity >= threshold)
                {
                    members[bestCluster].Add(embedding);
                    assignment[id] = clusterIds[bestCluster];
                }
                else
                {
                    members.Add(new List<float[]> { embedding });
                    clusterIds.Add(id);
                    assignment[id] = id;
                }
            }

            return assignment;
        }
    }
}
