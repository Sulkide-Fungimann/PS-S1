using System;
using System.Collections.Generic;
using UnityEngine;

// Grille tétraédrique découpée au niveau de la surface. Tout est calculé dans
// le repère du SoftBodyEntity. Aucun appel à PhysX, aucun collider temporaire.
internal sealed class SoftBodyMesher
{
    private readonly int nx, ny, nz;
    private readonly Vector3 origin;
    private readonly float step;
    private readonly Vector3[] grid;
    private readonly float[] field;
    private Vector3[] sourceGrid;
    private int[] sourceTriangles;
    private readonly List<Vector3> points = new List<Vector3>();
    private readonly List<int> cells = new List<int>();
    private readonly Dictionary<(int, int), int> cuts = new Dictionary<(int, int), int>();
    private readonly int[] ids;
    private readonly int[] inside = new int[4], outside = new int[4];

    internal static bool TryBuild(Vector3[] vertices, int[] triangles, int resolution,
        float margin, out SoftBodyMeshData result, out string message)
    {
        result = null;
        message = null;
        if (vertices == null || vertices.Length < 4 || triangles == null ||
            triangles.Length < 12 || triangles.Length % 3 != 0)
        {
            message = "Le mesh doit délimiter un volume triangulé.";
            return false;
        }
        Vector3 min = vertices[0], max = min;
        for (int i = 0; i < vertices.Length; i++)
        {
            Vector3 p = vertices[i];
            if (float.IsNaN(p.sqrMagnitude) || float.IsInfinity(p.sqrMagnitude))
            {
                message = "Coordonnées du mesh invalides.";
                return false;
            }
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        for (int i = 0; i < triangles.Length; i++)
            if ((uint)triangles[i] >= (uint)vertices.Length)
            {
                message = "Un indice de triangle est invalide.";
                return false;
            }

        Vector3 size = max - min;
        float longest = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        if (longest < 1e-6f || Mathf.Min(size.x, Mathf.Min(size.y, size.z)) < longest * 1e-5f)
        {
            message = "Le mesh est plat ou trop petit pour la simulation.";
            return false;
        }

        int requested = Mathf.Clamp(resolution, 3, 10);
        for (int n = requested; n <= Mathf.Min(requested + 2, 10); n++)
        {
            var mesher = new SoftBodyMesher((min + max) * 0.5f, size, longest / n);
            if (!mesher.Sample(vertices, triangles, Mathf.Clamp(margin, 0f, 0.35f), out message))
                continue;
            var candidate = mesher.CutGrid();
            if (candidate == null || !IsSingleSolid(candidate))
            {
                message = "Cage vide, disjointe ou pincée. Augmente la résolution ou utilise un proxy fermé d'un seul tenant.";
                continue;
            }
            result = candidate;
            if (n != requested) message = $"Résolution ajustée de {requested} à {n} pour préserver un volume continu. " + message;
            return true;
        }
        return false;
    }

    // Vérifie la fermeture de la peau et la connexion des tétraèdres par faces.
    private static bool IsSingleSolid(SoftBodyMeshData data)
    {
        int[] t = data.Tetrahedra, s = data.SurfaceTriangles;
        var counts = new Dictionary<(int, int), int>();
        for (int i = 0; i < s.Length; i += 3)
        for (int k = 0; k < 3; k++)
        {
            int a = s[i + k], b = s[i + (k + 1) % 3];
            if (a > b) (a, b) = (b, a);
            counts.TryGetValue((a, b), out int n);
            counts[(a, b)] = n + 1;
        }
        foreach (int count in counts.Values) if (count != 2) return false;

        var faces = new Dictionary<(int, int, int), int>();
        int[] parents = new int[t.Length / 4];
        int components = parents.Length;
        int Root(int a)
        {
            while (parents[a] != a) { parents[a] = parents[parents[a]]; a = parents[a]; }
            return a;
        }
        for (int i = 0; i < t.Length; i += 4)
        {
            parents[i / 4] = i / 4;
            for (int j = 0; j < 4; j++)
            {
                var face = SoftBodyMeshData.FaceKey(t[i + j], t[i + (j + 1) % 4], t[i + (j + 2) % 4]);
                if (!faces.TryGetValue(face, out int other)) { faces.Add(face, i / 4); continue; }
                int a = Root(other), b = Root(i / 4);
                if (a == b) continue;
                parents[b] = a;
                components--;
            }
        }
        return components == 1;
    }

    private SoftBodyMesher(Vector3 center, Vector3 size, float h)
    {
        step = h;
        // Une couche extérieure laisse de la place aux coupes et à la marge.
        int Count(float length) => Mathf.Max(2, Mathf.CeilToInt(length / h - 1e-5f)) + 3;
        nx = Count(size.x);
        ny = Count(size.y);
        nz = Count(size.z);
        origin = center - new Vector3(nx - 1, ny - 1, nz - 1) * (0.5f * h);
        grid = new Vector3[nx * ny * nz];
        field = new float[grid.Length];
        ids = new int[grid.Length];
        for (int z = 0; z < nz; z++)
        for (int y = 0; y < ny; y++)
        for (int x = 0; x < nx; x++)
        {
            int id = Index(x, y, z);
            grid[id] = new Vector3(x, y, z);
            ids[id] = -1;
        }
    }

    private int Index(int x, int y, int z) => x + nx * (y + ny * z);

    private bool Sample(Vector3[] source, int[] tris, float margin, out string message)
    {
        // En unités de cellule, les seuils ne dépendent pas de l'échelle d'import.
        var v = new Vector3[source.Length];
        for (int i = 0; i < v.Length; i++) v[i] = (source[i] - origin) / step;
        sourceGrid = v;
        sourceTriangles = tris;
        var votes = new byte[grid.Length];
        int open = 0, intersected = 0;
        for (int axis = 0; axis < 3; axis++)
            Vote(v, tris, axis, votes, ref open, ref intersected);
        message = null;
        if (intersected == 0 || open > Mathf.Max(2, intersected / 8))
        {
            message = "Surface ouverte, trop fine ou ambiguë. Utilise un mesh fermé ou un proxy.";
            return false;
        }
        if (open > 0) message = "Certaines lignes traversent une surface ouverte. Vérifie la cage dans les Gizmos.";

        // Seule la bande proche de la surface a besoin d'une distance précise.
        var nearest = new Vector3[grid.Length];
        for (int i = 0; i < field.Length; i++) field[i] = 2.25f;
        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector3 a = v[tris[t]], b = v[tris[t + 1]], c = v[tris[t + 2]];
            Vector3 min = Vector3.Min(a, Vector3.Min(b, c)) - Vector3.one * 1.5f;
            Vector3 max = Vector3.Max(a, Vector3.Max(b, c)) + Vector3.one * 1.5f;
            int x0 = Mathf.Max(0, Mathf.CeilToInt(min.x)), x1 = Mathf.Min(nx - 1, Mathf.FloorToInt(max.x));
            int y0 = Mathf.Max(0, Mathf.CeilToInt(min.y)), y1 = Mathf.Min(ny - 1, Mathf.FloorToInt(max.y));
            int z0 = Mathf.Max(0, Mathf.CeilToInt(min.z)), z1 = Mathf.Min(nz - 1, Mathf.FloorToInt(max.z));
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int i = Index(x, y, z);
                Vector3 p = grid[i];
                Vector3 q = SoftBodyEntity.ClosestTrianglePoint(p, a, b, c, out _);
                float sq = (p - q).sqrMagnitude;
                if (sq >= field[i]) continue;
                field[i] = sq;
                nearest[i] = q;
            }
        }

        for (int i = 0; i < grid.Length; i++)
        {
            float distance = Mathf.Sqrt(field[i]);
            float sign = votes[i] >= 2 ? -1f : 1f;
            field[i] = sign * distance - margin;
            // Une coupe très proche d'un sommet créerait un tétraèdre minuscule.
            // On déplace ce sommet sur l'isosurface et on le partage entre les cellules.
            if (Mathf.Abs(field[i]) > 0.18f) continue;
            if (distance > 1e-6f)
                grid[i] += (nearest[i] - grid[i]) * (sign * field[i] / distance);
            field[i] = 0f;
        }
        return true;
    }

    // Parité des intersections suivant X, Y puis Z. On projette chaque triangle
    // sur les seules colonnes qu'il recouvre. Un léger décalage évite les arêtes.
    private void Vote(Vector3[] vertices, int[] tris, int axis, byte[] votes,
        ref int open, ref int intersected)
    {
        int u = (axis + 1) % 3, v = (axis + 2) % 3;
        int[] counts = { nx, ny, nz }, strides = { 1, nx, nx * ny };
        int width = counts[u], height = counts[v], depth = counts[axis];
        var changes = new byte[grid.Length];
        var hits = new int[width * height];
        const double du = 0.0001731, dv = 0.0003117;
        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector3 a = vertices[tris[t]], b = vertices[tris[t + 1]], c = vertices[tris[t + 2]];
            double eu = (double)b[u] - a[u], ev = (double)b[v] - a[v];
            double fu = (double)c[u] - a[u], fv = (double)c[v] - a[v];
            double det = eu * fv - ev * fu;
            if (Math.Abs(det) < 1e-14) continue;
            int x0 = Mathf.Max(0, (int)Math.Ceiling(Math.Min(a[u], Math.Min(b[u], c[u])) - du));
            int x1 = Mathf.Min(width - 1, (int)Math.Floor(Math.Max(a[u], Math.Max(b[u], c[u])) - du));
            int y0 = Mathf.Max(0, (int)Math.Ceiling(Math.Min(a[v], Math.Min(b[v], c[v])) - dv));
            int y1 = Mathf.Min(height - 1, (int)Math.Floor(Math.Max(a[v], Math.Max(b[v], c[v])) - dv));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double dx = x + du - a[u], dy = y + dv - a[v];
                double s = (dx * fv - dy * fu) / det;
                double r = (dy * eu - dx * ev) / det;
                if (s < 0 || r < 0 || s + r > 1) continue;
                double z = a[axis] + s * (b[axis] - a[axis]) + r * (c[axis] - a[axis]);
                int k = Mathf.Clamp((int)Math.Ceiling(z), 0, depth - 1);
                changes[x * strides[u] + y * strides[v] + k * strides[axis]] ^= 1;
                hits[x + width * y]++;
            }
        }

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int n = hits[x + width * y];
            if (n == 0) continue;
            intersected++;
            if ((n & 1) != 0) { open++; continue; }
            int id = x * strides[u] + y * strides[v];
            byte parity = 0;
            for (int z = 0; z < depth; z++, id += strides[axis])
            {
                parity ^= changes[id];
                votes[id] += parity;
            }
        }
    }

    private SoftBodyMeshData CutGrid()
    {
        for (int z = 0; z < nz - 1; z++)
        for (int y = 0; y < ny - 1; y++)
        for (int x = 0; x < nx - 1; x++)
        {
            int a = Index(x, y, z), b = a + 1, c = a + nx, d = c + 1;
            int e = a + nx * ny, f = e + 1, g = e + nx, h = g + 1;
            // Ordre croissant des indices sur chaque chemin de a vers h.
            Clip(a, b, d, h); Clip(a, c, d, h); Clip(a, c, g, h);
            Clip(a, e, g, h); Clip(a, e, f, h); Clip(a, b, f, h);
        }
        if (cells.Count == 0) return null;
        Vector3[] local = points.ToArray();
        for (int i = 0; i < local.Length; i++) local[i] = origin + local[i] * step;
        return SoftBodyMeshData.FromTetrahedra(local, cells);
    }

    private int Vertex(int id)
    {
        if (ids[id] >= 0) return ids[id];
        ids[id] = points.Count;
        points.Add(grid[id]);
        return ids[id];
    }

    private int Cut(int a, int b)
    {
        if (field[b] == 0f) return Vertex(b);
        // a est toujours intérieur et b extérieur, y compris dans la cellule voisine.
        if (cuts.TryGetValue((a, b), out int id)) return id;
        float t = field[a] / (field[a] - field[b]);
        id = points.Count;
        points.Add(grid[a] + (grid[b] - grid[a]) * t);
        cuts.Add((a, b), id);
        return id;
    }

    private void Clip(int i0, int i1, int i2, int i3)
    {
        int n = 0, m = 0;
        void Classify(int id)
        {
            if (field[id] < 0f) inside[n++] = id;
            else outside[m++] = id;
        }
        Classify(i0); Classify(i1); Classify(i2); Classify(i3);
        if (n == 0)
        {
            // Les quatre coins peuvent se trouver sur la peau (ex. coin d'un pavé).
            // Le signe aux sommets ne suffit alors plus à départager les deux côtés.
            if (field[i0] == 0f && field[i1] == 0f && field[i2] == 0f && field[i3] == 0f &&
                InsideAt((grid[i0] + grid[i1] + grid[i2] + grid[i3]) * 0.25f))
                Add(Vertex(i0), Vertex(i1), Vertex(i2), Vertex(i3));
            return;
        }
        int a = inside[0], pa = Vertex(a);
        if (n == 1)
        {
            Add(pa, Cut(a, outside[0]), Cut(a, outside[1]), Cut(a, outside[2]));
            return;
        }
        int b = inside[1], pb = Vertex(b);
        // La même diagonale est choisie des deux côtés d'une face partagée.
        if (n == 2)
        {
            int c0 = outside[0], d0 = outside[1];
            int ac = Cut(a, c0), ad = Cut(a, d0), bc = Cut(b, c0), bd = Cut(b, d0);
            Add(pa, ac, ad, bd);
            Add(pa, ac, bc, bd);
            Add(pa, pb, bc, bd);
            return;
        }
        int c = inside[2], pc = Vertex(c);
        if (n == 4) { Add(pa, pb, pc, Vertex(inside[3])); return; }
        int d = outside[0], da = Cut(a, d), db = Cut(b, d), dc = Cut(c, d);
        Add(pa, pb, pc, dc);
        Add(pa, pb, db, dc);
        Add(pa, da, db, dc);
    }

    private bool InsideAt(Vector3 center)
    {
        center += new Vector3(0f, 0.0001731f, 0.0003117f);
        bool interior = false;
        for (int i = 0; i < sourceTriangles.Length; i += 3)
        {
            Vector3 a = sourceGrid[sourceTriangles[i]], b = sourceGrid[sourceTriangles[i + 1]],
                c = sourceGrid[sourceTriangles[i + 2]];
            if (center.y < Mathf.Min(a.y, Mathf.Min(b.y, c.y)) || center.y > Mathf.Max(a.y, Mathf.Max(b.y, c.y))) continue;
            if (SoftBodyEntity.RayTriangle(center, Vector3.right, a, b, c, out _)) interior = !interior;
        }
        return interior;
    }

    private void Add(int a, int b, int c, int d)
    {
        if (a == b || a == c || a == d || b == c || b == d || c == d) return;
        Vector3 p = points[a];
        float det = Vector3.Dot(points[b] - p, Vector3.Cross(points[c] - p, points[d] - p));
        if (det < 0f) (b, c) = (c, b);
        cells.Add(a); cells.Add(b); cells.Add(c); cells.Add(d);
    }
}
