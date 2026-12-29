using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class SoftBodyEntity : AbstractEntity
{
    public enum CageMode { Adaptive, Cube }

    [Header("Maillage physique")]
    [SerializeField] private CageMode cageMode = CageMode.Adaptive;
    [Tooltip("Vide = mesh du SoftBodySkin enfant. Sinon, MeshFilter enfant fermé servant de proxy.")]
    [SerializeField] private MeshFilter cageSource;
    [Tooltip("Cellules sur le plus grand axe. Commence à 4 sur mobile.")]
    [SerializeField, Range(3, 10)] private int cageResolution = 4;
    [Tooltip("Épaisseur ajoutée en fraction de cellule. Une marge élevée peut combler les creux.")]
    [SerializeField, Range(0f, 0.35f)] private float cageMargin = 0.12f;
    [SerializeField] private SoftBodyCageAsset bakedCage;
    [Header("Ancien cube et secours")]
    [SerializeField, Min(0.05f)] private float size = 1f;

    [SerializeField, Range(1, 6)] private int subdivisions = 2;

    [Header("Simulation")]
    [SerializeField, Min(0.001f)] private float particleMass = 1f;
    [SerializeField] private Vector3 initialVelocity = Vector3.zero;

    [SerializeField] private bool pinFirstPoint = false;

    [Header("Souplesse")]

    [SerializeField, Min(0f)] private float edgeCompliance = 0.005f;

    [SerializeField, Min(0f)] private float volumeCompliance = 0f;

    [SerializeField, Min(0f)] private float damping = 0.5f;

    [Header("Contacts")]
    [SerializeField] private bool collideWithWorld = true;
    [SerializeField] private bool collideWithPassives = true;
    [SerializeField] private bool collideWithActives = true;

    [SerializeField, Min(0.001f)] private float particleRadius = 0.025f;

    [field: SerializeField, Tooltip("Vrai si le soft body a touché au moins une PassiveEntity pendant le dernier pas de physique.")]
    public bool IsTouchingPassiveEntity { get; private set; }

    [field: SerializeField, Tooltip("Vrai si une particule a touché le sol, une paroi ou le plafond actif du monde pendant le dernier pas de physique.")]
    public bool IsTouchingWorldBounds { get; private set; }
    private bool _touchedWorldThisStep;

    [Header("Debug")]
    [SerializeField] private bool drawGizmos = true;
    [SerializeField, Min(0.001f)] private float pointGizmoRadius = 0.04f;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    [SerializeField] private float currentVolumeRatio = 1f;
    [SerializeField] private float minimumVolumeRatio = 1f;
#endif
    [SerializeField] private int particleCount;
    [SerializeField] private int tetrahedronCount;

    private SoftBodyMeshData _data;
    private SoftBodyMeshData _previewData;
    private Mesh _previewSource;
    private Matrix4x4 _previewMatrix;

    private MeshFilter _meshFilter;
    private Mesh _mesh;
    private Mesh _previousMesh;
    private bool _initialized;
    private Vector3 _pinLocalPosition;
    private Bounds _simulationBounds;
    private bool _boundsDirty = true;

    public override bool UsesGravity => true;

    public bool CollidesWithActives => collideWithActives;
    public float ParticleRadius => Mathf.Max(0.001f, particleRadius);

    public override Vector3 Position
    {
        get => _initialized ? SimulationBounds.center : transform.position;
        set
        {
            if (_initialized && isActiveAndEnabled && _physicsManager != null && _physicsManager.IsPaused) return;
            Vector3 offset = value - Position;
            transform.position += offset;
            for (int i = 0; i < _positions.Length; i++)
            {
                _positions[i] += offset;
                _previousPositions[i] += offset;
            }
            for (int i = 0; i < _grips.Count; i++)
            {
                Grip g = _grips[i];
                g.Requested += offset;
                if (_lockGrabPointZ) g.Requested.z = _grabPointZ;
                _grips[i] = g;
            }
            EnforceGrabPointZ();
            _boundsDirty = true;
            _visualDirty = true;
        }
    }

    public override float Radius
    {
        get => _initialized ? SimulationBounds.extents.magnitude : base.Radius;
        protected set => base.Radius = value;
    }

    internal Bounds SimulationBounds
    {
        get
        {
            if (_boundsDirty && _positions.Length > 0)
            {
                Vector3 min = _positions[0], max = _positions[0];
                for (int i = 1; i < _positions.Length; i++)
                {
                    min = Vector3.Min(min, _positions[i]);
                    max = Vector3.Max(max, _positions[i]);
                }
                _simulationBounds = new Bounds((min + max) * 0.5f,
                    max - min + Vector3.one * (2f * ParticleRadius));
                _boundsDirty = false;
            }
            return _simulationBounds;
        }
    }


    private Vector3[] _positions = new Vector3[0];
    private Vector3[] _previousPositions = new Vector3[0];
    private Vector3[] _velocities = new Vector3[0];
    private float[] _inverseMasses = new float[0];
    private Vector3[] _meshVertices = new Vector3[0];
    private DistanceConstraint[] _distanceConstraints = new DistanceConstraint[0];
    private VolumeConstraint[] _volumeConstraints = new VolumeConstraint[0];

    // Le numéro de contact reste dans le grabber. Ce jeton local empêche
    // un ancien doigt de libérer une nouvelle prise après un ResetSimulation.
    private struct Grip
    {
        public int Token;
        public int Particle;
        public Vector3 Requested;
    }
    private readonly System.Collections.Generic.List<Grip> _grips =
        new System.Collections.Generic.List<Grip>(10);
    private int[] _holdCounts = new int[0];
    private bool[] _surface = new bool[0];
    private int _nextToken;
    private bool _visualDirty;
    private bool _lockGrabPointZ;
    private float _grabPointZ;
    public int GrabCount => _grips.Count;
    public bool IsGrabbed => GrabCount != 0;
    public bool IsInitialized => _initialized;
    public bool IsGrabPointZLocked => IsGrabbed && _lockGrabPointZ;
    public Vector3 GrabPosition => IsGrabbed ? _positions[_grips[0].Particle] : Position;
    internal bool AcceptsGrabs => _initialized && isActiveAndEnabled && _physicsManager != null && !_physicsManager.IsPaused;

    public void SetGrabPointZ(float worldZ)
    {
        if (!AcceptsGrabs || !IsGrabbed || float.IsNaN(worldZ) || float.IsInfinity(worldZ)) return;
        _grabPointZ = worldZ;
        _lockGrabPointZ = true;
        for (int i = 0; i < _grips.Count; i++)
            MoveGrip(_grips[i].Token, _grips[i].Requested);
    }

    private void EnforceGrabPointZ()
    {
        if (!IsGrabPointZLocked) return;
        for (int i = 0; i < _grips.Count; i++)
        {
            int p = _grips[i].Particle;
            _positions[p].z = _grabPointZ;
            _velocities[p].z = 0f;
        }
    }

    private SoftBodySkin _skin;
    private bool _cageHiddenBySkin;
    private bool _cageRendererWasEnabled;
    private MeshRenderer _cageRenderer;

    [System.Serializable]
    internal struct SkinBinding
    {
        public int A, B, C, D;
        public Vector4 Weights;
    }

    protected override void Awake()
    {
        base.Awake();
        _meshFilter = GetComponent<MeshFilter>();
        _cageRenderer = GetComponent<MeshRenderer>();
        if (_meshFilter == null || _cageRenderer == null)
        {
            Debug.LogError(name + " : ajoute MeshFilter et MeshRenderer au GameObject du soft body", this);
            enabled = false;
            return;
        }

        if (TryGetComponent(out LineRenderer oldLine)) oldLine.enabled = false;
        _previousMesh = _meshFilter.sharedMesh;
        ResetSimulation();
    }

    private void OnEnable()
    {
        if (_initialized && _physicsManager != null) _physicsManager.Register(this);
    }

    private void Start()
    {
        _physicsManager = PhysicsManager.Instance;
        if (_physicsManager == null)
        {
            Debug.LogError(name + " : aucun PhysicsManager trouve pour le soft body", this);
            enabled = false;
            return;
        }

        if (_initialized) _physicsManager.Register(this);
    }

    private void OnDisable()
    {
        ResetContactFlags();
        EndGrab(Vector3.zero, true);
        if (_physicsManager != null) _physicsManager.Unregister(this);
    }

    private void ResetContactFlags()
    {
        IsTouchingPassiveEntity = false;
        IsTouchingWorldBounds = false;
        _touchedWorldThisStep = false;
    }

    public override void OnCollision(AbstractEntity other, Vector3 contactPoint)
    {
        if (other is PassiveEntity) IsTouchingPassiveEntity = true;
        base.OnCollision(other, contactPoint);
    }

    [ContextMenu("Reset simulation")]
    public void ResetSimulation()
    {
        ResetContactFlags();
        if (!Application.isPlaying || _meshFilter == null) return;
        EndGrab(Vector3.zero, true);
        if (_skin != null) _skin.ClearBinding();
        _initialized = false;
        Mesh source = FindSource(FindSkin(), out Matrix4x4 matrix);
        _data = CreateCage(source, matrix, true);
        particleCount = _data.Positions.Length;
        tetrahedronCount = _data.Tetrahedra.Length / 4;
        _positions = new Vector3[particleCount];
        _previousPositions = new Vector3[particleCount];
        _velocities = new Vector3[particleCount];
        _inverseMasses = new float[particleCount];
        _holdCounts = new int[particleCount];
        _surface = new bool[particleCount];
        foreach (int id in _data.SurfaceTriangles) _surface[id] = true;
        _meshVertices = new Vector3[particleCount];
        _distanceConstraints = new DistanceConstraint[_data.Edges.Length / 2];
        _volumeConstraints = new VolumeConstraint[tetrahedronCount];

        for (int i = 0; i < _positions.Length; i++)
        {
            Vector3 localPoint = _data.Positions[i];
            _positions[i] = transform.TransformPoint(localPoint);
            _previousPositions[i] = _positions[i];
            _velocities[i] = initialVelocity;
        }
        _pinLocalPosition = _data.Positions[0];
        RefreshInverseMasses();
        if (pinFirstPoint) _velocities[0] = Vector3.zero;

        for (int i = 0; i < tetrahedronCount; i++)
        {
            int offset = i * 4;
            int a = _data.Tetrahedra[offset], b = _data.Tetrahedra[offset + 1];
            int c = _data.Tetrahedra[offset + 2], d = _data.Tetrahedra[offset + 3];
            float restVolume = VolumeConstraint.GetSignedVolume(
                _positions[a], _positions[b], _positions[c], _positions[d]);
            if (float.IsNaN(restVolume) || float.IsInfinity(restVolume) || Mathf.Abs(restVolume) <= 1e-10f)
            {
                Debug.LogError(name + " — Cellule trop petite. Vérifie l’échelle 3D ou diminue Cage Resolution.", this);
                enabled = false;
                return;
            }
            _volumeConstraints[i] = new VolumeConstraint(a, b, c, d, restVolume, volumeCompliance);
        }

        for (int i = 0; i < _distanceConstraints.Length; i++)
        {
            int first = _data.Edges[i * 2];
            int second = _data.Edges[i * 2 + 1];
            float restLength = Vector3.Distance(_positions[first], _positions[second]);
            _distanceConstraints[i] = new DistanceConstraint(first, second, restLength, edgeCompliance);
        }

        if (_mesh == null)
        {
            _mesh = new Mesh { name = "Soft body - spawn auto !" };
            _mesh.MarkDynamic();
        }
        for (int i = 0; i < _meshVertices.Length; i++)
            _meshVertices[i] = transform.InverseTransformPoint(_positions[i]);

        _mesh.Clear();
        _mesh.vertices = _meshVertices;
        _mesh.triangles = _data.SurfaceTriangles;
        _meshFilter.sharedMesh = _mesh;
        _initialized = true;
        _boundsDirty = true;
        if (_skin != null && _skin.isActiveAndEnabled) _skin.Rebind();
        RefreshMeshes();
    }

    private void RefreshInverseMasses()
    {
        float inverseMass = 1f / Mathf.Max(0.001f, particleMass);
        for (int i = 0; i < _inverseMasses.Length; i++)
            _inverseMasses[i] = (i == 0 && pinFirstPoint) || _holdCounts[i] != 0 ? 0f : inverseMass;
    }

    internal void BeginSubstep(float dt, Vector3 gravity)
    {
        // PhysicsManager envoie les OnCollision après le dernier sous-pas.
        IsTouchingPassiveEntity = false;
        _boundsDirty = true;
        if (pinFirstPoint && _holdCounts[0] != 0)
            for (int i = _grips.Count - 1; i >= 0; i--)
                if (_grips[i].Particle == 0) EndGrip(_grips[i].Token, Vector3.zero, true);
        RefreshInverseMasses();
        if (pinFirstPoint)
        {
            _positions[0] = transform.TransformPoint(_pinLocalPosition);
            _velocities[0] = Vector3.zero;
        }
        // Les prises sont cinématiques. Leur masse inverse reste nulle
        // jusqu'au relâchement du dernier doigt attaché à cette particule.
        EnforceGrabPointZ();

        for (int i = 0; i < _distanceConstraints.Length; i++)
        {
            _distanceConstraints[i].Compliance = edgeCompliance;
            _distanceConstraints[i].BeginSubstep();
        }
        for (int i = 0; i < _volumeConstraints.Length; i++)
        {
            _volumeConstraints[i].Compliance = volumeCompliance;
            _volumeConstraints[i].BeginSubstep();
        }

        for (int i = 0; i < _positions.Length; i++)
        {
            _previousPositions[i] = _positions[i];
            if (_inverseMasses[i] == 0f) continue;
            _velocities[i] += gravity * dt;
            _positions[i] += _velocities[i] * dt;
        }
    }

    internal void SolveConstraints(float dt)
    {
        _boundsDirty = true;
        for (int i = 0; i < _distanceConstraints.Length; i++)
            _distanceConstraints[i].Solve(_positions, _inverseMasses, dt);
        for (int i = 0; i < _volumeConstraints.Length; i++)
            _volumeConstraints[i].Solve(_positions, _inverseMasses, dt);
    }

    internal void SolveEnvironmentContacts()
    {
        if (!collideWithWorld && !collideWithPassives) return;
        _boundsDirty = true;
        float radius = Mathf.Max(0.001f, particleRadius);
        for (int i = 0; i < _positions.Length; i++)
        {
            if (pinFirstPoint && i == 0) continue;
            _positions[i] = _physicsManager.ResolveSoftBodyMotion(
                this, _previousPositions[i], _positions[i], _velocities[i], radius,
                collideWithWorld, collideWithPassives, true);
        }

        EnforceGrabPointZ();
    }

    private bool TryGetWorldContactLimits(float radius, out Vector3 min, out Vector3 max)
    {
        min = max = default;
        if (!collideWithWorld || _touchedWorldThisStep) return false;

        // La projection borne chaque axe au centre admissible de la particule.
        // Un axe libre reste infini, notamment en l'absence de plafond.
        min = _physicsManager.ProjectSoftBodyPoint(Vector3.negativeInfinity, radius);
        if (float.IsNegativeInfinity(min.x)) return false; // Use World Bounds désactivé.
        max = _physicsManager.ProjectSoftBodyPoint(Vector3.positiveInfinity, radius);

        // Même tolérance que ClipSoftBodyAxisVelocity, y compris au repos.
        const float contactTolerance = 0.00001f;
        min += Vector3.one * contactTolerance;
        max -= Vector3.one * contactTolerance;
        return true;
    }

    internal void EndSubstep(float dt)
    {
        if (dt <= 0f) return;
        EnforceGrabPointZ();
        float dampingFactor = Mathf.Exp(-Mathf.Max(0f, damping) * dt);
        float radius = Mathf.Max(0.001f, particleRadius);
        bool checkWorld = TryGetWorldContactLimits(radius, out Vector3 min, out Vector3 max);
        for (int i = 0; i < _positions.Length; i++)
        {
            if (checkWorld)
            {
                Vector3 p = _positions[i];
                if (p.x <= min.x || p.x >= max.x || p.y <= min.y || p.y >= max.y ||
                    p.z <= min.z || p.z >= max.z)
                {
                    _touchedWorldThisStep = true;
                    checkWorld = false;
                }
            }
            if (_inverseMasses[i] == 0f)
            {
                if (collideWithPassives)
                {
                    Vector3 ignoredVelocity = Vector3.zero;
                    _physicsManager.ClipSoftBodyPassiveVelocity(this, _positions[i], ref ignoredVelocity, radius, true);
                }
                continue;
            }
            _velocities[i] = (_positions[i] - _previousPositions[i]) / dt;
            if (collideWithPassives) _physicsManager.ClipSoftBodyPassiveVelocity(this, _positions[i], ref _velocities[i], radius, true);
            if (collideWithWorld) _physicsManager.ClipSoftBodyVelocity(_positions[i], ref _velocities[i], radius);
            _velocities[i] *= dampingFactor;
        }
    }

    internal struct SurfaceContact
    {
        public int A, B, C;
        public Vector3 Weights;
        public Vector3 Point, Normal;
        public float Penetration;
    }


    internal bool TryGetSphereContact(Vector3 center, float radius, out SurfaceContact contact)
    {
        contact = default;
        if (!_initialized || SimulationBounds.SqrDistance(center) > radius * radius) return false;
        float closestSquared = float.PositiveInfinity;
        for (int i = 0; i < _data.SurfaceTriangles.Length; i += 3)
        {
            int a = _data.SurfaceTriangles[i];
            int b = _data.SurfaceTriangles[i + 1];
            int c = _data.SurfaceTriangles[i + 2];
            Vector3 point = ClosestTrianglePoint(center, _positions[a], _positions[b], _positions[c], out Vector3 weights);
            float squared = (center - point).sqrMagnitude;
            if (squared >= closestSquared) continue;
            closestSquared = squared;
            contact.A = a;
            contact.B = b;
            contact.C = c;
            contact.Weights = weights;
            contact.Point = point;
        }
        if (float.IsInfinity(closestSquared)) return false;
        bool inside = ContainsSimulationPoint(center);
        float combinedRadius = radius + ParticleRadius;
        if (!inside && closestSquared > combinedRadius * combinedRadius) return false;

        float distance = Mathf.Sqrt(closestSquared);
        if (distance > 0.000001f)
            contact.Normal = (center - contact.Point) * ((inside ? -1f : 1f) / distance);
        else
        {
            contact.Normal = Vector3.Cross(_positions[contact.B] - _positions[contact.A],
                _positions[contact.C] - _positions[contact.A]).normalized;
            if (contact.Normal.sqrMagnitude < 0.000001f) contact.Normal = Vector3.up;
        }
        contact.Penetration = inside ? combinedRadius + distance : combinedRadius - distance;
        return true;
    }

    private bool ContainsSimulationPoint(Vector3 point)
    {
        for (int i = 0; i < _data.Tetrahedra.Length; i += 4)
        {
            Vector3 a = _positions[_data.Tetrahedra[i]];
            Vector3 b = _positions[_data.Tetrahedra[i + 1]] - a;
            Vector3 c = _positions[_data.Tetrahedra[i + 2]] - a;
            Vector3 d = _positions[_data.Tetrahedra[i + 3]] - a;
            Vector3 relative = point - a;
            float determinant = Vector3.Dot(b, Vector3.Cross(c, d));
            if (Mathf.Abs(determinant) < 1e-12f) continue;
            float u = Vector3.Dot(relative, Vector3.Cross(c, d)) / determinant;
            float v = Vector3.Dot(b, Vector3.Cross(relative, d)) / determinant;
            float w = Vector3.Dot(b, Vector3.Cross(c, relative)) / determinant;
            if (u >= -0.000001f && v >= -0.000001f && w >= -0.000001f &&
                u + v + w <= 1.000001f) return true;
        }
        return false;
    }

    internal static Vector3 ClosestTrianglePoint(Vector3 p, Vector3 a, Vector3 b, Vector3 c,
        out Vector3 weights)
    {
        Vector3 ab = b - a, ac = c - a;
        Vector3 normal = Vector3.Cross(ab, ac);
        float normalSquared = normal.sqrMagnitude;
        if (normalSquared > 1e-20f)
        {
            Vector3 projected = p - normal * (Vector3.Dot(p - a, normal) / normalSquared);
            float v = Vector3.Dot(Vector3.Cross(projected - a, ac), normal) / normalSquared;
            float w = Vector3.Dot(Vector3.Cross(ab, projected - a), normal) / normalSquared;
            float u = 1f - v - w;
            if (u >= 0f && v >= 0f && w >= 0f)
            {
                weights = new Vector3(u, v, w);
                return projected;
            }
        }


        float t = SegmentParameter(p, a, b);
        Vector3 closest = a + ab * t;
        weights = new Vector3(1f - t, t, 0f);
        float squared = (p - closest).sqrMagnitude;
        t = SegmentParameter(p, b, c);
        Vector3 candidate = b + (c - b) * t;
        float candidateSquared = (p - candidate).sqrMagnitude;
        if (candidateSquared < squared)
        {
            closest = candidate;
            squared = candidateSquared;
            weights = new Vector3(0f, 1f - t, t);
        }
        t = SegmentParameter(p, c, a);
        candidate = c + (a - c) * t;
        if ((p - candidate).sqrMagnitude < squared)
        {
            closest = candidate;
            weights = new Vector3(t, 0f, 1f - t);
        }
        return closest;
    }

    private static float SegmentParameter(Vector3 point, Vector3 from, Vector3 to)
    {
        Vector3 edge = to - from;
        return edge.sqrMagnitude > 1e-20f
            ? Mathf.Clamp01(Vector3.Dot(point - from, edge) / edge.sqrMagnitude) : 0f;
    }

    internal float GetSurfaceInverseMass(SurfaceContact contact)
    {
        Vector3 w = contact.Weights;
        return w.x * w.x * _inverseMasses[contact.A]
            + w.y * w.y * _inverseMasses[contact.B]
            + w.z * w.z * _inverseMasses[contact.C];
    }

    internal Vector3 GetSurfaceVelocity(SurfaceContact contact)
    {
        return _velocities[contact.A] * contact.Weights.x
            + _velocities[contact.B] * contact.Weights.y
            + _velocities[contact.C] * contact.Weights.z;
    }

    internal void ApplySurfaceCorrection(SurfaceContact contact, Vector3 correction)
    {
        CorrectParticle(contact.A, correction * (contact.Weights.x * _inverseMasses[contact.A]));
        CorrectParticle(contact.B, correction * (contact.Weights.y * _inverseMasses[contact.B]));
        CorrectParticle(contact.C, correction * (contact.Weights.z * _inverseMasses[contact.C]));
        _boundsDirty = true;
    }

    private void CorrectParticle(int index, Vector3 offset)
    {
        _positions[index] += offset;
        _previousPositions[index] += offset;
    }

    internal void ApplySurfaceImpulse(SurfaceContact contact, Vector3 impulse, float dt)
    {
        ImpulseParticle(contact.A, impulse * (contact.Weights.x * _inverseMasses[contact.A]), dt);
        ImpulseParticle(contact.B, impulse * (contact.Weights.y * _inverseMasses[contact.B]), dt);
        ImpulseParticle(contact.C, impulse * (contact.Weights.z * _inverseMasses[contact.C]), dt);
    }

    private void ImpulseParticle(int index, Vector3 velocityChange, float dt)
    {
        _velocities[index] += velocityChange;
        _previousPositions[index] -= velocityChange * dt;
    }

    internal float GetMaximumParticleSpeed()
    {
        float speedSquared = 0f;
        for (int i = 0; i < _velocities.Length; i++)
            speedSquared = Mathf.Max(speedSquared, _velocities[i].sqrMagnitude);
        return Mathf.Sqrt(speedSquared);
    }

    internal bool OverlapsDetection(DetectionGeometry.Shape zone)
    {
        if (!_initialized || _data == null || _positions.Length == 0) return false;
        if (!zone.Bounds.Intersects(SimulationBounds)) return false;
        for (int offset = 0; offset < _data.Tetrahedra.Length; offset += 4)
        {
            if (DetectionGeometry.OverlapsTetrahedron(zone,
                _positions[_data.Tetrahedra[offset]], _positions[_data.Tetrahedra[offset + 1]],
                _positions[_data.Tetrahedra[offset + 2]], _positions[_data.Tetrahedra[offset + 3]])) return true;
        }
        return false;
    }

    // PhysicsManager appelle cette méthode après chaque pas fixe.
    // On regroupe tous les pas et tous les doigts en un seul envoi par image.
    internal void UpdateVisual()
    {
        // Conserve un contact bref, même s'il a eu lieu au premier sous-pas.
        IsTouchingWorldBounds = _touchedWorldThisStep;
        _touchedWorldThisStep = false;
        _visualDirty = true;
    }

    private void RefreshMeshes()
    {
        if (!_initialized || _mesh == null) return;
        bool hidden = _cageHiddenBySkin;
        RefreshSkinVisibility();
        if (!_cageHiddenBySkin && !hidden) UploadCageMesh();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        float totalRestVolume = 0f;
        float totalOrientedVolume = 0f;
        minimumVolumeRatio = float.PositiveInfinity;
        for (int i = 0; i < _volumeConstraints.Length; i++)
        {
            int offset = i * 4;
            float volume = VolumeConstraint.GetSignedVolume(_positions[_data.Tetrahedra[offset]], _positions[_data.Tetrahedra[offset + 1]], _positions[_data.Tetrahedra[offset + 2]], _positions[_data.Tetrahedra[offset + 3]]);
            float rest = _volumeConstraints[i].RestVolume;
            minimumVolumeRatio = Mathf.Min(minimumVolumeRatio, volume / rest);
            totalRestVolume += Mathf.Abs(rest);
            totalOrientedVolume += volume * Mathf.Sign(rest);
        }
        currentVolumeRatio = totalRestVolume > 0f ? totalOrientedVolume / totalRestVolume : 0f;
#endif
        _visualDirty = false;
        if (_skin != null && _skin.IsBound && _skin.isActiveAndEnabled)
        {
            _skin.UpdateVisual();
        }
    }

    private void UploadCageMesh()
    {
        if (!_initialized || _mesh == null) return;
        Matrix4x4 worldToBody = transform.worldToLocalMatrix;
        for (int i = 0; i < _meshVertices.Length; i++)
            _meshVertices[i] = worldToBody.MultiplyPoint3x4(_positions[i]);
        _mesh.vertices = _meshVertices;
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
    }

    private void LateUpdate()
    {
        if (_visualDirty) RefreshMeshes();
    }

    // Les appels sans jeton restent disponibles pour les scripts à une seule prise.
    public bool TryBeginGrab(int particleIndex, out Vector3 pointPosition)
    {
        pointPosition = Vector3.zero;
        return !IsGrabbed && BeginGrip(particleIndex, out _, out pointPosition);
    }

    public Vector3 SetGrabTarget(Vector3 target) =>
        IsGrabbed ? MoveGrip(_grips[0].Token, target) : target;

    public void EndGrab(Vector3 releaseVelocity, bool canceled = false)
    {
        while (IsGrabbed) EndGrip(_grips[_grips.Count - 1].Token, releaseVelocity, canceled);
    }

    private int FindGrip(int token)
    {
        for (int i = 0; i < _grips.Count; i++)
            if (_grips[i].Token == token) return i;
        return -1;
    }

    internal bool HasGrip(int token) => FindGrip(token) >= 0;

    internal Vector3 GripPosition(int token)
    {
        int i = FindGrip(token);
        return i >= 0 ? _positions[_grips[i].Particle] : Position;
    }

    internal bool BeginGrip(int p, out int token, out Vector3 point)
    {
        point = Vector3.zero;
        token = 0;
        if (!AcceptsGrabs || (uint)p >= (uint)_positions.Length || (pinFirstPoint && p == 0)) return false;
        token = ++_nextToken;
        point = _positions[p];
        _grips.Add(new Grip { Token = token, Particle = p, Requested = point });
        _holdCounts[p]++;
        _inverseMasses[p] = 0f;
        _velocities[p] = Vector3.zero;
        if (IsGrabPointZLocked) point = MoveGrip(token, point);
        return true;
    }

    internal Vector3 MoveGrip(int token, Vector3 target)
    {
        int i = FindGrip(token);
        if (i < 0) return target;
        Grip grip = _grips[i];
        int p = grip.Particle;
        Vector3 from = _positions[p];
        if (!AcceptsGrabs) return from;
        if (_lockGrabPointZ) target.z = _grabPointZ;
        grip.Requested = target;
        _grips[i] = grip;

        // Sur une cage très grossière, deux doigts peuvent finir sur le
        // dernier point disponible. Leur moyenne évite un conflit entre cibles.
        if (_holdCounts[p] > 1)
        {
            target = Vector3.zero;
            for (int j = 0; j < _grips.Count; j++)
                if (_grips[j].Particle == p) target += _grips[j].Requested;
            target /= _holdCounts[p];
        }

        if ((target - from).sqrMagnitude <= 1e-16f) return from;
        if (collideWithPassives) _physicsManager.RefreshSoftBodyPassiveColliders();
        target = _physicsManager.ResolveSoftBodyMotion(this, from, target, target - from,
            ParticleRadius, collideWithWorld, collideWithPassives);
        if (_lockGrabPointZ) target.z = _grabPointZ;
        _positions[p] = target;
        _boundsDirty = true;
        _visualDirty = true;
        return target;
    }

    internal void EndGrip(int token, Vector3 velocity, bool canceled)
    {
        int i = FindGrip(token);
        if (i < 0) return;
        int p = _grips[i].Particle;
        bool locked = _lockGrabPointZ;
        if (locked) velocity.z = 0f;
        _grips.RemoveAt(i);
        if (!IsGrabbed) _lockGrabPointZ = false;
        if (--_holdCounts[p] > 0) return;

        _inverseMasses[p] = (pinFirstPoint && p == 0) ? 0f : 1f / Mathf.Max(0.001f, particleMass);
        _velocities[p] = Vector3.zero;
        if (canceled || !AcceptsGrabs || _inverseMasses[p] == 0f) return;
        _velocities[p] = velocity;
        if (collideWithPassives)
        {
            _physicsManager.RefreshSoftBodyPassiveColliders();
            _physicsManager.ClipSoftBodyPassiveVelocity(this, _positions[p], ref _velocities[p], ParticleRadius);
        }
        if (collideWithWorld) _physicsManager.ClipSoftBodyVelocity(_positions[p], ref _velocities[p], ParticleRadius);
        if (locked) _velocities[p].z = 0f;
    }

    public bool TryRaycast(Ray ray, out float hitDistance, out Vector3 hitPoint,
        out int particleIndex, bool includeGrabbed = false)
    {
        hitDistance = float.PositiveInfinity;
        hitPoint = Vector3.zero;
        particleIndex = -1;
        if (!_initialized || !isActiveAndEnabled) return false;

        if (_skin != null && _skin.IsBound && _skin.isActiveAndEnabled)
        {
            if (!_skin.TryRaycast(ray, out hitDistance, out hitPoint)) return false;
        }
        else
        {
            if (!SimulationBounds.IntersectRay(ray)) return false;
            Vector3 direction = ray.direction.normalized;
            int[] s = _data.SurfaceTriangles;
            for (int i = 0; i < s.Length; i += 3)
            {
                if (RayTriangle(ray.origin, direction, _positions[s[i]], _positions[s[i+1]],
                    _positions[s[i+2]], out float d) && d < hitDistance) hitDistance = d;
            }
            if (float.IsPositiveInfinity(hitDistance)) return false;
            hitPoint = ray.origin + direction * hitDistance;
        }

        // Les tests UI peuvent inclure les particules occupées. Pour le jeu,
        // prendre d'abord un sommet de surface libre, sans voler le premier.
        int occupied = -1;
        float best = float.PositiveInfinity, shared = float.PositiveInfinity;
        for (int i = 0; i < _positions.Length; i++)
        {
            if (!_surface[i] || (pinFirstPoint && i == 0)) continue;
            float sq = (_positions[i] - hitPoint).sqrMagnitude;
            if (!includeGrabbed && _holdCounts[i] != 0)
            {
                if (sq < shared) { shared = sq; occupied = i; }
            }
            else if (sq < best) { best = sq; particleIndex = i; }
        }
        if (particleIndex < 0) particleIndex = occupied;
        return particleIndex >= 0;
    }

    internal static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 first, Vector3 second, Vector3 third, out float distance)
    {
        distance = 0f;
        Vector3 edge1 = second - first;
        Vector3 edge2 = third - first;
        Vector3 cross = Vector3.Cross(direction, edge2);
        float determinant = Vector3.Dot(edge1, cross);
        if (Mathf.Abs(determinant) < 0.00000001f) return false;

        float inverse = 1f / determinant;
        Vector3 offset = origin - first;
        float u = Vector3.Dot(offset, cross) * inverse;
        if (u < 0f || u > 1f) return false;
        Vector3 secondCross = Vector3.Cross(offset, edge1);
        float v = Vector3.Dot(direction, secondCross) * inverse;
        if (v < 0f || u + v > 1f) return false;
        distance = Vector3.Dot(edge2, secondCross) * inverse;
        return distance >= 0f;
    }

    internal bool AttachSkin(SoftBodySkin skin)
    {
        if (_skin != null && _skin != skin) return false;
        _skin = skin;
        return true;
    }

    internal void DetachSkin(SoftBodySkin skin)
    {
        if (_skin != skin) return;
        _skin = null;
        RefreshSkinVisibility();
    }

    internal void RefreshSkinVisibility()
    {
        MeshRenderer renderer = _cageRenderer;
        if (renderer == null) return;
        bool hide = _skin != null && _skin.IsBound && _skin.isActiveAndEnabled && _skin.HideSimulationMesh;
        if (hide && !_cageHiddenBySkin)
        {
            _cageRendererWasEnabled = renderer.enabled;
            renderer.enabled = false;
            _cageHiddenBySkin = true;
        }
        else if (!hide && _cageHiddenBySkin)
        {
            UploadCageMesh();
            renderer.enabled = _cageRendererWasEnabled;
            _cageHiddenBySkin = false;
        }
    }

    // Le Transform du parent peut être déplacé ou tourné après le précalcul.
    // Les matrices locales évitent les erreurs d'arrondi loin de l'origine.
    internal Matrix4x4 ToBody(Transform child)
    {
        Matrix4x4 result = Matrix4x4.identity;
        for (var t = child; t != null && t != transform; t = t.parent)
            result = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * result;
        return result;
    }

    private SoftBodySkin FindSkin()
    {
        if (_skin != null) return _skin;
        // Awake du parent peut précéder OnEnable de l'enfant.
        SoftBodySkin child = GetComponentInChildren<SoftBodySkin>(true);
        return child != null && child.transform != transform &&
               child.GetComponentInParent<SoftBodyEntity>(true) == this ? child : null;
    }

    private Mesh FindSource(SoftBodySkin skin, out Matrix4x4 matrix)
    {
        matrix = Matrix4x4.identity;
        if (cageSource != null)
        {
            if (cageSource.transform == transform || !cageSource.transform.IsChildOf(transform)) return null;
            matrix = ToBody(cageSource.transform);
            if (skin == null || skin.transform != cageSource.transform) return cageSource.sharedMesh;
        }
        if (skin == null) return null;
        matrix = ToBody(skin.transform);
        return skin.RestMesh;
    }

    private bool BuildAdaptive(Mesh source, Matrix4x4 matrix, bool useBake,
        out SoftBodyMeshData shape, out string message)
    {
        shape = null;
        message = null;
        if (source == null || !source.isReadable)
        {
            message = "Il faut un MeshFilter enfant lisible. Active Read/Write Enabled sur le modèle.";
            return false;
        }
        for (int i = 0; i < source.subMeshCount; i++)
            if (source.GetTopology(i) != MeshTopology.Triangles)
            {
                message = "Tous les sous-maillages de la source doivent être triangulés.";
                return false;
            }

        Vector3[] p = source.vertices;
        int[] tris = source.triangles;
        if (useBake && bakedCage != null &&
            bakedCage.Matches(source, matrix, cageResolution, cageMargin, p, tris))
        {
            shape = bakedCage.Data;
            return true;
        }
        // Mesh.vertices renvoie une copie. Le mesh importé reste intact.
        for (int i = 0; i < p.Length; i++) p[i] = matrix.MultiplyPoint3x4(p[i]);
        return SoftBodyMesher.TryBuild(p, tris, cageResolution, cageMargin, out shape, out message);
    }

    private SoftBodyMeshData CreateCage(Mesh source, Matrix4x4 matrix, bool diagnostics)
    {
        if (cageMode == CageMode.Cube || (source == null && cageSource == null && FindSkin() == null))
            return SoftBodyMeshData.CreateCube(size, subdivisions);
        if (BuildAdaptive(source, matrix, true, out SoftBodyMeshData shape, out string note))
        {
            if (diagnostics && note != null) Debug.LogWarning(name + " — " + note, this);
            if (diagnostics && bakedCage != null && shape != bakedCage.Data)
                Debug.LogWarning(name + " — Précalcul périmé, cage régénérée. Relance le précalcul sur le prefab.", this);
            return shape;
        }
        if (diagnostics)
            Debug.LogWarning(name + " — " + note + " Retour à la cage de secours.", this);

        // Garde aussi une peau décentrée dans les limites du volume de secours.
        if (source == null || !source.isReadable || source.vertexCount == 0)
            return SoftBodyMeshData.CreateCube(size, subdivisions);
        Vector3[] v = source.vertices;
        Vector3 lo = matrix.MultiplyPoint3x4(v[0]), hi = lo;
        for (int i = 1; i < v.Length; i++)
        {
            Vector3 p = matrix.MultiplyPoint3x4(v[i]);
            lo = Vector3.Min(lo, p);
            hi = Vector3.Max(hi, p);
        }
        Vector3 span = Vector3.Max(hi - lo, Vector3.one * 0.05f);
        if (float.IsNaN(span.sqrMagnitude) || float.IsInfinity(span.sqrMagnitude))
            return SoftBodyMeshData.CreateCube(size, subdivisions);
        var box = SoftBodyMeshData.CreateCube(1f, subdivisions);
        for (int i = 0; i < box.Positions.Length; i++)
            box.Positions[i] = (lo + hi) * 0.5f + Vector3.Scale(box.Positions[i], span);
        return box;
    }

    internal bool BindSkin(Mesh mesh, Matrix4x4 matrix, Vector3[] vertices, out SkinBinding[] bindings,
        out int outside, out float worst)
    {
        if (bakedCage != null && _data == bakedCage.Data)
        {
            if (bakedCage.TryGetBindings(mesh, matrix, vertices, out bindings, out outside, out worst)) return true;
            Debug.LogWarning(name + " — Peau modifiée, poids recalculés. Relance le précalcul sur le prefab.", this);
        }
        return SoftBodyCageAsset.BuildBindings(_data, matrix, vertices, out bindings, out outside, out worst);
    }

#if UNITY_EDITOR
    [ContextMenu("Précalculer la cage")]
    public void BakeCage()
    {
        if (Application.isPlaying || cageMode != CageMode.Adaptive)
        {
            Debug.LogWarning("Choisis Adaptive et quitte le mode Play avant le précalcul.", this);
            return;
        }
        SoftBodySkin visual = FindSkin();
        Mesh source = FindSource(visual, out Matrix4x4 matrix);
        if (!BuildAdaptive(source, matrix, false, out var shape, out string note))
        {
            Debug.LogError(name + " — " + note, this);
            return;
        }
        if (note != null) Debug.LogWarning(name + " — " + note, this);
        string path = UnityEditor.EditorUtility.SaveFilePanelInProject("Enregistrer la cage",
            name + "_Cage", "asset", "Choisis le dossier de ton Squishy.");
        if (string.IsNullOrEmpty(path)) return;
        var asset = ScriptableObject.CreateInstance<SoftBodyCageAsset>();
        if (!asset.Store(shape, source, matrix, cageResolution, cageMargin,
            visual != null ? visual.RestMesh : null, visual != null ? ToBody(visual.transform) : Matrix4x4.identity))
        {
            DestroyImmediate(asset);
            Debug.LogError("Précalcul impossible. Vérifie le Read/Write de la peau.", this);
            return;
        }
        // Une autre instance peut continuer d'utiliser l'ancien fichier.
        path = UnityEditor.AssetDatabase.GenerateUniqueAssetPath(path);
        UnityEditor.AssetDatabase.CreateAsset(asset, path);
        UnityEditor.Undo.RecordObject(this, "Précalculer la cage");
        bakedCage = asset;
        _previewData = null;
        particleCount = shape.Positions.Length;
        tetrahedronCount = shape.Tetrahedra.Length / 4;
        UnityEditor.EditorUtility.SetDirty(this);
        if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(this))
            UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
        UnityEditor.AssetDatabase.SaveAssets();
        Debug.Log($"{name} — {particleCount} particules, {tetrahedronCount} tétraèdres. Cage enregistrée dans {path}", this);
    }

    private void OnValidate() { _previewData = null; }
#endif

    private SoftBodyMeshData GetPreview()
    {
        var mesh = FindSource(FindSkin(), out Matrix4x4 matrix);
        if (_previewData == null || mesh != _previewSource ||
            !SoftBodyCageAsset.SameMatrix(matrix, _previewMatrix))
        {
            _previewData = CreateCage(mesh, matrix, false);
            _previewSource = mesh;
            _previewMatrix = matrix;
        }
        return _previewData;
    }

    internal Vector3 EvaluateSkinBinding(SkinBinding binding)
    {
        return _positions[binding.A] * binding.Weights.x + _positions[binding.B] * binding.Weights.y + _positions[binding.C] * binding.Weights.z
               + _positions[binding.D] * binding.Weights.w;
    }

    protected override void OnDrawGizmos()
    {
        if (!DebugEnabled || !drawGizmos) return;
        SoftBodyMeshData data;
        bool simulated = Application.isPlaying && _initialized;
        data = simulated ? _data : GetPreview();
        Vector3 Point(int index) => simulated ? _positions[index] : transform.TransformPoint(data.Positions[index]);
        Color previousColor = Gizmos.color;
        Gizmos.color = Color.white;
        for (int i = 0; i < data.Edges.Length; i += 2) Gizmos.DrawLine(Point(data.Edges[i]), Point(data.Edges[i + 1]));
        for (int i = 0; i < data.Positions.Length; i++)
        {
            Gizmos.color = simulated && _holdCounts[i] > 0 ? Color.magenta : i == 0 && pinFirstPoint ? Color.yellow : Color.cyan;
            Gizmos.DrawSphere(Point(i), Mathf.Max(0.001f, pointGizmoRadius));
        }
        Gizmos.color = previousColor;
    }

    private void OnDestroy()
    {
        if (_mesh == null) return;
        if (_meshFilter != null && _meshFilter.sharedMesh == _mesh)
            _meshFilter.sharedMesh = _previousMesh;
        Destroy(_mesh);
    }
}
