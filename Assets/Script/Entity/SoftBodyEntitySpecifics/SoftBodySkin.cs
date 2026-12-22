using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SoftBodySkin : MonoBehaviour
{
    [SerializeField] private SoftBodyEntity body;
    [SerializeField] private bool hideSimulationMesh = true;
    [Tooltip("Utile si le materiau utilise une normal map. Necessite des UV sur le mesh.")]
    [SerializeField] private bool recalculateTangents = false;
    [Header("Debug - lecture pendant Play")]
    [SerializeField] private int boundVertexCount;
    [Tooltip("Sommets liés par extrapolation. Ils restent animés.")]
    [SerializeField] private int outsideVertexCount;
    [SerializeField] private float maximumBarycentricDistance;
    private Bounds _worldBounds;

    internal Mesh RestMesh
    {
        get
        {
            var filter = _filter != null ? _filter : GetComponent<MeshFilter>();
            if (filter == null) return null;
            return _deformedMesh != null && filter.sharedMesh == _deformedMesh ? _sourceMesh : filter.sharedMesh;
        }
    }

    private SoftBodyEntity _attachedBody;
    private MeshFilter _filter;
    private Mesh _sourceMesh;
    private Mesh _deformedMesh;
    private SoftBodyEntity.SkinBinding[] _bindings;
    private Vector3[] _worldVertices;
    private Vector3[] _localVertices;
    private int[] _triangles;
    private bool _hasUV;

    public bool IsBound { get; private set; }
    internal bool HideSimulationMesh => hideSimulationMesh;

    private void OnEnable()
    {
        _filter = GetComponent<MeshFilter>();
        if (body == null) body = GetComponentInParent<SoftBodyEntity>();
        if (body == null || body.transform == transform || !transform.IsChildOf(body.transform))
        {
            return;
        }
        if (!body.AttachSkin(this))
        {
            Debug.LogWarning("Un seul SoftBodySkin par SoftBodyEntity. Fusionne les sous-maillages visuels.", this);
            return;
        }
        _attachedBody = body;
        if (_attachedBody.IsInitialized) Rebind();
    }

    [ContextMenu("Rebind visual mesh")]
    public void Rebind()
    {
        if (!Application.isPlaying || _attachedBody == null || !_attachedBody.IsInitialized) return;
        ReleaseGeneratedMesh();
        boundVertexCount = 0;
        outsideVertexCount = 0;
        maximumBarycentricDistance = 0f;
        _sourceMesh = _filter.sharedMesh;
        if (_sourceMesh == null || !_sourceMesh.isReadable)
        {
            Debug.LogError(name + " — Mesh visuel absent ou non lisible. Active Read/Write Enabled.", this);
            _attachedBody.RefreshSkinVisibility();
            return;
        }
        for (int submesh = 0; submesh < _sourceMesh.subMeshCount; submesh++)
        {
            if (_sourceMesh.GetTopology(submesh) == MeshTopology.Triangles) continue;
            Debug.LogError(name + " — Le mesh visuel doit être triangulé.", this);
            _attachedBody.RefreshSkinVisibility();
            return;
        }

        Vector3[] sourceVertices = _sourceMesh.vertices;
        _triangles = _sourceMesh.triangles;
        if (sourceVertices.Length == 0 || _triangles.Length == 0)
        {
            _attachedBody.RefreshSkinVisibility();
            return;
        }
        Matrix4x4 visualToBody = _attachedBody.ToBody(transform);
        if (!_attachedBody.BindSkin(_sourceMesh, visualToBody, sourceVertices, out _bindings,
            out outsideVertexCount, out maximumBarycentricDistance))
        {
            Debug.LogError(name + " — Liaison du mesh impossible. Vérifie la géométrie.", this);
            _attachedBody.RefreshSkinVisibility();
            return;
        }
        if (maximumBarycentricDistance > 0.75f)
            Debug.LogWarning(name + " — Certains sommets sont loin de la cage. Augmente la résolution ou ajuste le proxy.", this);

        _deformedMesh = Instantiate(_sourceMesh);
        _deformedMesh.name = _sourceMesh.name + " - Soft body instance";
        _deformedMesh.MarkDynamic();
        _filter.sharedMesh = _deformedMesh;
        _worldVertices = new Vector3[sourceVertices.Length];
        _localVertices = new Vector3[sourceVertices.Length];
        _hasUV = _sourceMesh.HasVertexAttribute(VertexAttribute.TexCoord0);
        boundVertexCount = sourceVertices.Length;
        IsBound = true;
        UpdateVisual();
        _attachedBody.RefreshSkinVisibility();
    }

    internal void UpdateVisual()
    {
        if (!IsBound || _attachedBody == null || _deformedMesh == null) return;
        Matrix4x4 worldToVisual = transform.worldToLocalMatrix;
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        for (int i = 0; i < _localVertices.Length; i++)
        {
            Vector3 p = _attachedBody.EvaluateSkinBinding(_bindings[i]);
            _worldVertices[i] = p;
            _localVertices[i] = worldToVisual.MultiplyPoint3x4(p);
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        _worldBounds = new Bounds((min + max) * 0.5f, max - min + Vector3.one * 0.0001f);
        _deformedMesh.vertices = _localVertices;
        _deformedMesh.RecalculateNormals();
        if (recalculateTangents && _hasUV) _deformedMesh.RecalculateTangents();
        _deformedMesh.RecalculateBounds();
    }

    internal bool TryRaycast(UnityEngine.Ray ray, out float hitDistance, out Vector3 hitPoint)
    {
        hitDistance = float.PositiveInfinity;
        hitPoint = Vector3.zero;
        if (!IsBound || _attachedBody == null) return false;
        // Les doigts posés pendant la même image testent la même surface affichée.
        if (!_worldBounds.IntersectRay(ray)) return false;
        Vector3 direction = ray.direction.normalized;
        for (int i = 0; i < _triangles.Length; i += 3)
        {
            if (!SoftBodyEntity.RayTriangle(ray.origin, direction,
                _worldVertices[_triangles[i]], _worldVertices[_triangles[i + 1]],
                _worldVertices[_triangles[i + 2]], out float distance) || distance >= hitDistance) continue;
            hitDistance = distance;
        }
        if (float.IsPositiveInfinity(hitDistance)) return false;
        hitPoint = ray.origin + direction * hitDistance;
        return true;
    }

    internal void ClearBinding()
    {
        ReleaseGeneratedMesh();
        boundVertexCount = 0;
        outsideVertexCount = 0;
        if (_attachedBody != null) _attachedBody.RefreshSkinVisibility();
    }

    private void ReleaseGeneratedMesh()
    {
        IsBound = false;
        _bindings = null;
        _triangles = null;
        _worldVertices = null;
        _localVertices = null;
        if (_deformedMesh == null) return;
        if (_filter != null && _filter.sharedMesh == _deformedMesh) _filter.sharedMesh = _sourceMesh;
        Destroy(_deformedMesh);
        _deformedMesh = null;
    }

    private void OnDisable()
    {
        if (_attachedBody != null) _attachedBody.DetachSkin(this);
        _attachedBody = null;
        ReleaseGeneratedMesh();
        boundVertexCount = 0;
    }

    private void OnDestroy()
    {
        ReleaseGeneratedMesh();
    }
}
