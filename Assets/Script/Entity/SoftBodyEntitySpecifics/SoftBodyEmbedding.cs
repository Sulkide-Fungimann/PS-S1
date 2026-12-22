using System.Collections.Generic;
using UnityEngine;

// Liaison au repos (Ten Minute Physics 12). Les poids restent constants
// pendant le jeu, même quand les quatre particules se déplacent.
internal sealed class SoftBodyEmbedding
{
    private const float SearchMargin = 0.30f;
    private readonly struct Tet
    {
        public readonly int a, b, c, d;
        public readonly Vector3 origin, row1, row2, row3;
        public Tet(Vector3[] p, int[] indices, int i)
        {
            a = indices[i]; b = indices[i + 1]; c = indices[i + 2]; d = indices[i + 3];
            origin = p[a];
            Vector3 x = p[b] - origin, y = p[c] - origin, z = p[d] - origin;
            float det = Vector3.Dot(x, Vector3.Cross(y, z));
            row1 = Vector3.Cross(y, z) / det;
            row2 = Vector3.Cross(z, x) / det;
            row3 = Vector3.Cross(x, y) / det;
        }
    }

    private readonly Tet[] tets;
    private readonly Vector3 min;
    private readonly float scale;
    private const int Side = 12;
    private readonly List<int>[] bins = new List<int>[Side * Side * Side];

    internal SoftBodyEmbedding(SoftBodyMeshData data)
    {
        Vector3[] p = data.Positions;
        Vector3 low = p[0], high = p[0];
        for (int i = 1; i < p.Length; i++)
        {
            low = Vector3.Min(low, p[i]);
            high = Vector3.Max(high, p[i]);
        }
        min = low;
        Vector3 size = high - low;
        scale = Side / Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        tets = new Tet[data.Tetrahedra.Length / 4];
        for (int i = 0; i < tets.Length; i++)
        {
            Tet t = new Tet(p, data.Tetrahedra, 4 * i);
            tets[i] = t;
            Vector3 a = p[t.a], b = p[t.b], c = p[t.c], d = p[t.d];
            Vector3 lo = Vector3.Min(Vector3.Min(a, b), Vector3.Min(c, d));
            Vector3 hi = Vector3.Max(Vector3.Max(a, b), Vector3.Max(c, d));
            // Si tous les poids >= -m, le point est dans le tétraèdre
            // dilaté d'un facteur 1+4m autour de son barycentre.
            Vector3 center = (a + b + c + d) * 0.25f;
            lo = Grid(lo + (lo - center) * (4f * SearchMargin));
            hi = Grid(hi + (hi - center) * (4f * SearchMargin));
            for (int z = (int)lo.z; z <= (int)hi.z; z++)
            for (int y = (int)lo.y; y <= (int)hi.y; y++)
            for (int x = (int)lo.x; x <= (int)hi.x; x++)
            {
                int index = x + Side * (y + Side * z);
                (bins[index] ??= new List<int>()).Add(i);
            }
        }
    }

    private Vector3 Grid(Vector3 p)
    {
        Vector3 q = (p - min) * scale;
        return new Vector3(Mathf.Clamp(Mathf.FloorToInt(q.x), 0, Side - 1),
                           Mathf.Clamp(Mathf.FloorToInt(q.y), 0, Side - 1),
                           Mathf.Clamp(Mathf.FloorToInt(q.z), 0, Side - 1));
    }

    internal bool TryMap(Vector3 p, out SoftBodyEntity.SkinBinding binding, out float distance)
    {
        binding = default;
        distance = float.PositiveInfinity;
        Vector3 cell = Grid(p);
        var candidates = bins[(int)cell.x + Side * ((int)cell.y + Side * (int)cell.z)];
        if (candidates != null)
            for (int i = 0; i < candidates.Count; i++)
                if (Test(in tets[candidates[i]], p, ref binding, ref distance)) return true;

        // Un sommet hors de la cage ne doit pas faire échouer tout le skin.
        // On garde ses poids signés, sans rabattre la géométrie sur la surface.
        if (distance > SearchMargin)
            for (int i = 0; i < tets.Length; i++)
                if (Test(in tets[i], p, ref binding, ref distance)) return true;
        return !float.IsInfinity(distance) && !float.IsNaN(distance);
    }

    private static bool Test(in Tet t, Vector3 p, ref SoftBodyEntity.SkinBinding result, ref float best)
    {
        Vector3 r = p - t.origin;
        float b = Vector3.Dot(r, t.row1), c = Vector3.Dot(r, t.row2), d = Vector3.Dot(r, t.row3);
        float a = 1f - b - c - d;
        float score = -Mathf.Min(Mathf.Min(a, b), Mathf.Min(c, d));
        if (!(score < best)) return false;
        best = score;
        result = new SoftBodyEntity.SkinBinding
        {
            A = t.a, B = t.b, C = t.c, D = t.d, Weights = new Vector4(a, b, c, d)
        };
        return score <= 0f;
    }
}
