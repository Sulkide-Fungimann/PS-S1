using UnityEngine;

// Données immuables partagées par les instances d'un prefab. Les positions
// animées, vitesses et contraintes restent propres à chaque SoftBodyEntity.
public sealed class SoftBodyCageAsset : ScriptableObject
{
    [SerializeField, HideInInspector] private Mesh source, visual;
    [SerializeField, HideInInspector] private Matrix4x4 sourceToBody, visualToBody;
    [SerializeField, HideInInspector] private int resolution, geometryHash, visualHash;
    [SerializeField, HideInInspector] private float margin;
    [SerializeField, HideInInspector] private SoftBodyMeshData data;
    [SerializeField, HideInInspector] private SoftBodyEntity.SkinBinding[] bindings;
    [SerializeField, HideInInspector] private int outside;
    [SerializeField, HideInInspector] private float worstDistance;

    internal SoftBodyMeshData Data => data;

    internal static bool SameMatrix(Matrix4x4 a, Matrix4x4 b)
    {
        for (int i = 0; i < 16; i++)
            if (Mathf.Abs(a[i] - b[i]) > 1e-5f) return false;
        return true;
    }

    // Détecte aussi une réimportation du même fichier avec le même nombre de points.
    private static int Fingerprint(Vector3[] p, int[] indices)
    {
        unchecked
        {
            int value = p.Length;
            for (int i = 0; i < p.Length; i++)
            {
                value = value * 31 + p[i].x.GetHashCode();
                value = value * 31 + p[i].y.GetHashCode();
                value = value * 31 + p[i].z.GetHashCode();
            }
            if (indices != null)
                for (int i = 0; i < indices.Length; i++) value = value * 31 + indices[i];
            return value;
        }
    }

    internal bool Matches(Mesh mesh, Matrix4x4 matrix, int n, float padding, Vector3[] p, int[] tris)
    {
        return data != null && data.Positions != null && data.Positions.Length >= 4 &&
               mesh == source && resolution == n && Mathf.Approximately(padding, margin) &&
               SameMatrix(matrix, sourceToBody) && Fingerprint(p, tris) == geometryHash;
    }

    internal bool TryGetBindings(Mesh mesh, Matrix4x4 matrix, Vector3[] p,
        out SoftBodyEntity.SkinBinding[] map, out int exterior, out float worst)
    {
        map = bindings;
        exterior = outside;
        worst = worstDistance;
        return mesh == visual && map != null && p.Length == map.Length &&
               SameMatrix(matrix, visualToBody) && Fingerprint(p, null) == visualHash;
    }

    internal static bool BuildBindings(SoftBodyMeshData shape, Matrix4x4 matrix, Vector3[] vertices,
        out SoftBodyEntity.SkinBinding[] map, out int exterior, out float worst)
    {
        var index = new SoftBodyEmbedding(shape);
        map = new SoftBodyEntity.SkinBinding[vertices.Length];
        exterior = 0;
        worst = 0f;
        for (int i = 0; i < vertices.Length; i++)
        {
            if (!index.TryMap(matrix.MultiplyPoint3x4(vertices[i]), out map[i], out float distance))
                return false;
            if (distance > 0.0001f) exterior++;
            worst = Mathf.Max(worst, distance);
        }
        return true;
    }

#if UNITY_EDITOR
    internal bool Store(SoftBodyMeshData shape, Mesh mesh, Matrix4x4 matrix, int n, float padding,
        Mesh skin, Matrix4x4 skinMatrix)
    {
        source = mesh;
        sourceToBody = matrix;
        resolution = n;
        margin = padding;
        data = shape;
        geometryHash = Fingerprint(mesh.vertices, mesh.triangles);
        visual = skin;
        visualToBody = skinMatrix;
        if (skin == null) return true;
        if (!skin.isReadable) return false;
        Vector3[] positions = skin.vertices;
        visualHash = Fingerprint(positions, null);
        return BuildBindings(shape, skinMatrix, positions, out bindings, out outside, out worstDistance);
    }
#endif
}
