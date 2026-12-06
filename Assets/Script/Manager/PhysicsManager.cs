using System;
using System.Collections.Generic;
using UnityEngine;

[DisallowMultipleComponent]
public class PhysicsManager : MonoBehaviour
{
    private static PhysicsManager _instance;
    private bool _autoDestructRequested;
    public bool IsPaused { get; private set; }
    public static PhysicsManager Instance
    {
        get
        {
            if (_instance == null)
            {
                Debug.LogWarning("!!! PhysicsManager est null !!!");
            }
            
            return _instance;
        }
    }
    
    [Header("Physics Settings")]
    
    public SoftBodyGrabber softBodyGrabber;
    [SerializeField] private Vector3 gravity = new Vector3(0, -9.81f, 0);

    public Vector3 Gravity => gravity;
    public float SubstepDeltaTime => Time.fixedDeltaTime / Substeps;
    
    [SerializeField, Range(0f, 1f)] private float restitution = 1f;
    public float Restitution
    {
        get
        {
            return restitution;
        }
    }

    [SerializeField, Range(1, 20)] private int substeps = 3; 
    private int Substeps
    {
        get
        {
            return Mathf.Clamp(substeps, 1, 20);
        }
    }

    [SerializeField, Range(1, 20)] private int solverIterations = 6;
    private int SolverIterations
    {
        get
        {
            return Mathf.Clamp(solverIterations, 1, 20);
        }
    }
    
    [Header("Fast Ball Collisions")]
    [SerializeField] private bool adaptiveSubsteps = true;
    [SerializeField, Range(20, 256)] private int maximumAdaptiveSubsteps = 128;
    [SerializeField, Range(0.1f, 1f)] private float maximumTravelPerRadius = 0.5f;
    [SerializeField] private int lastSubstepCount;

    [SerializeField, Min(0f)] private float bounceThreshold = 0.5f;
    private float BounceThreshold
    {
        get
        {
            return Mathf.Abs(bounceThreshold);
        }
    }

    [Header("World Collider Settings")]

    [SerializeField] private bool useWorldBounds = true;

    [SerializeField] private bool captureIncomingEntities = true;

    [SerializeField] private Vector2 worldCenterXZ = Vector2.zero;
    
    [SerializeField] private bool useSpatialHashing = true;
    
    [SerializeField, Min(0.001f)] private float halfWidth = 1.5f;
    
    [SerializeField, Min(0.001f)] private float halfDepth = 2.5f;
    
    [SerializeField] private float floorY = 0f;

    [SerializeField] private bool useCeiling = false;

    [SerializeField, Min(0.001f)] private float containerHeight = 6f;

    [Header("World Contact Friction")]
    [SerializeField, Min(0f)] private float worldStaticFriction = 0.6f;
    [SerializeField, Min(0f)] private float worldDynamicFriction = 0.45f;
    [SerializeField, Min(0f)] private float worldRollingResistance = 0.02f;

    private const float RigidContactSkin = 0.00001f;
    

    [Header("Debug")]
    
    [SerializeField] private bool enableDebug = true;

    [SerializeField] private Color floorGizmoColor = Color.cyan;
    
    [SerializeField] private float lastCellSize;

    [SerializeField] private long lastCandidatePairTests;

    [SerializeField] private long lastAllPairTests;
    
    
    private readonly List<ActiveEntity> _allActiveEntitiesRegistered = new List<ActiveEntity>(); 
    public IReadOnlyList<ActiveEntity> ActiveEntities => _allActiveEntitiesRegistered;

    private readonly List<ActiveEntity> _simulationEntities = new List<ActiveEntity>(128); 
    private readonly List<PassiveEntity> _allPassiveEntitiesRegistered = new List<PassiveEntity>();
    private readonly List<PassiveEntity> _passiveEntities = new List<PassiveEntity>(128);
    private readonly List<SoftBodyEntity> _allSoftBodyEntitiesRegistered = new List<SoftBodyEntity>();
    private readonly List<SoftBodyEntity> _softBodyEntities = new List<SoftBodyEntity>(8);
    private readonly List<DetectionEntity> _allDetectionEntitiesRegistered = new List<DetectionEntity>();
    private readonly List<DetectionEntity> _detectionEntities = new List<DetectionEntity>(16);
    private readonly List<AbstractEntity> _detectionCandidates = new List<AbstractEntity>(128);

    private readonly SpatialHash3D _spatialHash = new SpatialHash3D(128);
    private Vector3[] _hashPositions = new Vector3[128];

    private readonly HashSet<ulong> _collisionPairs = new HashSet<ulong>();
    private readonly List<CollisionContact> _pendingContacts = new List<CollisionContact>(128);

    private struct CollisionContact
    {
        public AbstractEntity First;
        public AbstractEntity Second;
        public Vector3 Point;
    }


    
    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            enabled = false;
            Destroy(gameObject);
            return;
        }
        else
        {
            _instance = this;
        }
    }
    
    public void SetPause(bool value)
    {
        if (_autoDestructRequested) return;
        IsPaused = value;
    }

    public void AutoDestruct()
    {
        if (_autoDestructRequested) return;
        ReleaseGravityEntities();
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        ReleaseGravityEntities();
    }

    private void ReleaseGravityEntities()
    {
        if (_autoDestructRequested) return;
        _autoDestructRequested = true;
        enabled = false;
        if (_instance == this) _instance = null;

        var targets = new List<AbstractEntity>();
        CollectGravityEntities(_allActiveEntitiesRegistered, targets);
        CollectGravityEntities(_allSoftBodyEntitiesRegistered, targets);
        CollectGravityEntities(_allPassiveEntitiesRegistered, targets);
        CollectGravityEntities(_allDetectionEntitiesRegistered, targets);

        for (int i = 0; i < targets.Count; i++)
        {
            AbstractEntity entity = targets[i];
            if (entity == null) continue;
            try
            {
                entity.AutoDestruct();
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, entity);
            }
        }

        _allActiveEntitiesRegistered.Clear();
        _allSoftBodyEntitiesRegistered.Clear();
        _allPassiveEntitiesRegistered.Clear();
        _allDetectionEntitiesRegistered.Clear();
    }

    private static void CollectGravityEntities<T>(List<T> entities, List<AbstractEntity> targets)
        where T : AbstractEntity
    {
        for (int i = 0; i < entities.Count; i++)
        {
            T entity = entities[i];
            if (entity != null && entity.UsesGravity) targets.Add(entity);
        }
    }

    public void Register(AbstractEntity entity)
    {
        switch (entity)
        {
            case SoftBodyEntity soft: Register(soft); break;
            case DetectionEntity detection: Register(detection); break;
            case ActiveEntity active: Register(active); break;
            case PassiveEntity passive: Register(passive); break;
        }
    }

    public void Unregister(AbstractEntity entity)
    {
        switch (entity)
        {
            case SoftBodyEntity soft: Unregister(soft); break;
            case DetectionEntity detection: Unregister(detection); break;
            case ActiveEntity active: Unregister(active); break;
            case PassiveEntity passive: Unregister(passive); break;
        }
    }

    public void Register(ActiveEntity entity)
    {
        if (_autoDestructRequested || entity == null || _allActiveEntitiesRegistered.Contains(entity)) return;
        
        _allActiveEntitiesRegistered.Add(entity);
    }
    
    public void Unregister(ActiveEntity entity)
    {
        _allActiveEntitiesRegistered.Remove(entity);
    }

    public void Register(PassiveEntity entity)
    {
        if (_autoDestructRequested || entity == null || _allPassiveEntitiesRegistered.Contains(entity)) return;
        _allPassiveEntitiesRegistered.Add(entity);
    }

    public void Unregister(PassiveEntity entity)
    {
        _allPassiveEntitiesRegistered.Remove(entity);
    }
    
    public void Register(SoftBodyEntity entity)
    {
        if (_autoDestructRequested || entity == null || _allSoftBodyEntitiesRegistered.Contains(entity)) return;
        _allSoftBodyEntitiesRegistered.Add(entity);
        if (softBodyGrabber != null)
        {
            if (softBodyGrabber.targets == null) softBodyGrabber.targets = new List<SoftBodyEntity>();
            if (!softBodyGrabber.targets.Contains(entity)) softBodyGrabber.AddSoftBodyToList(entity);
        }
    }

    public void Unregister(SoftBodyEntity entity)
    {
        _allSoftBodyEntitiesRegistered.Remove(entity);
        if (softBodyGrabber != null && softBodyGrabber.targets != null) softBodyGrabber.targets.Remove(entity);
    }

    public void Register(DetectionEntity entity)
    {
        if (_autoDestructRequested || entity == null || _allDetectionEntitiesRegistered.Contains(entity)) return;
        _allDetectionEntitiesRegistered.Add(entity);
    }

    public void Unregister(DetectionEntity entity)
    {
        _allDetectionEntitiesRegistered.Remove(entity);
    }

    private void ProcessDetections()
    {
        if (IsPaused || _autoDestructRequested || _allDetectionEntitiesRegistered.Count == 0) return;
        _detectionEntities.Clear();
        _detectionCandidates.Clear();
        for (int i = 0; i < _allDetectionEntitiesRegistered.Count; i++)
        {
            DetectionEntity zone = _allDetectionEntitiesRegistered[i];
            if (zone == null || !zone.isActiveAndEnabled) continue;
            zone.RefreshDetectionShape();
            _detectionEntities.Add(zone);
            _detectionCandidates.Add(zone);
        }
        AddDetectionCandidates(_allActiveEntitiesRegistered);
        AddDetectionCandidates(_allPassiveEntitiesRegistered);
        AddDetectionCandidates(_allSoftBodyEntitiesRegistered);
        
        for (int i = 0; !IsPaused && !_autoDestructRequested && i < _detectionEntities.Count; i++)
            _detectionEntities[i].Evaluate(_detectionCandidates);
        for (int i = 0; !IsPaused && !_autoDestructRequested && i < _detectionEntities.Count; i++)
        {
            DetectionEntity zone = _detectionEntities[i];
            if (zone != null && zone.isActiveAndEnabled) zone.DispatchEvents();
        }
        _detectionCandidates.Clear();
        _detectionEntities.Clear();
    }

    private void AddDetectionCandidates<T>(List<T> entities) where T : AbstractEntity
    {
        for (int i = 0; i < entities.Count; i++)
        {
            T entity = entities[i];
            if (entity != null && entity.isActiveAndEnabled) _detectionCandidates.Add(entity);
        }
    }

    void FixedUpdate()
    {
        if (IsPaused || _autoDestructRequested) return;
        _collisionPairs.Clear();
        _pendingContacts.Clear();

        int iterationCount = SolverIterations;
        float maxRadius = PrepareSimulationEntities();
        PrepareSoftBodyEntities();
        int stepCount = GetAdaptiveSubstepCount();
        lastSubstepCount = stepCount;
        int entityCount = _simulationEntities.Count;
        int softBodyCount = _softBodyEntities.Count;
        
        lastCellSize = entityCount > 0 ? (2f * maxRadius) : 0f;
        lastCandidatePairTests = 0;
        lastAllPairTests = ((long)entityCount * (entityCount - 1) / 2 + (long)entityCount * _passiveEntities.Count) * stepCount * iterationCount;

        if (entityCount == 0 && softBodyCount == 0)
        {
            ProcessDetections();
            return;
        }
        
        float dt = Time.fixedDeltaTime / stepCount;

        for (int i = 0; i < entityCount; i++) _simulationEntities[i].BeginRotationFrame();

        for (int step = 0; step < stepCount; step++)
        {
            for (int i = 0; i < entityCount; i++)
            {
                ActiveEntity entity = _simulationEntities[i];

                if (entity.IsKinematic) continue;
                if (entity.UsesGravity) entity.Velocity += gravity * dt;
                entity.Position += entity.Velocity * dt;
            }
            
            for (int i = 0; i < softBodyCount; i++) _softBodyEntities[i].BeginSubstep(dt, gravity);

            for (int iteration = 0; iteration < iterationCount; iteration++)
            {
                if (useSpatialHashing)
                {
                    SolveSpatialContacts(maxRadius);
                }
                else
                {
                    SolveAllPairs();
                }
                
                for (int i = 0; i < entityCount; i++)
                {
                    HandleWorldCollision(_simulationEntities[i]);
                }

                for (int i = 0; i < softBodyCount; i++)
                {
                    SoftBodyEntity soft = _softBodyEntities[i];
                    soft.SolveConstraints(dt);
                    if (soft.CollidesWithActives)
                    {
                        for (int j = 0; j < entityCount; j++)
                            HandleSoftBodyActiveCollision(soft, _simulationEntities[j], dt);
                    }
                    soft.SolveEnvironmentContacts();
                }
            }

            for (int i = 0; i < softBodyCount; i++) _softBodyEntities[i].EndSubstep(dt);
            for (int i = 0; i < entityCount; i++) _simulationEntities[i].IntegrateRotation(dt);
        }

        for (int i = 0; i < entityCount; i++)
        {
            ActiveEntity entity = _simulationEntities[i];
            entity.transform.position = entity.Position;
            entity.UpdateRotationVisual();
        }


        for (int i = 0; i < softBodyCount; i++) _softBodyEntities[i].UpdateVisual();

        DispatchCollisions();
        ProcessDetections();
    }
    
    private int GetAdaptiveSubstepCount()
    {
        int baseline = Substeps;
        if (!adaptiveSubsteps || _simulationEntities.Count == 0) return baseline;
        float minRadius = float.PositiveInfinity;
        float maxSpeed = 0f;
        for (int i = 0; i < _simulationEntities.Count; i++)
        {
            ActiveEntity entity = _simulationEntities[i];
            minRadius = Mathf.Min(minRadius, entity.Radius);
            if (!entity.IsKinematic) maxSpeed = Mathf.Max(maxSpeed, entity.Velocity.magnitude);
        }
        for (int i = 0; i < _softBodyEntities.Count; i++)
        {
            SoftBodyEntity soft = _softBodyEntities[i];
            if (soft.CollidesWithActives) maxSpeed = Mathf.Max(maxSpeed, soft.GetMaximumParticleSpeed());
        }
  
        float travel = (2f * maxSpeed + gravity.magnitude * Time.fixedDeltaTime) * Time.fixedDeltaTime;
        float allowedTravel = Mathf.Max(0.0001f, minRadius * maximumTravelPerRadius);
        int limit = Mathf.Max(baseline, maximumAdaptiveSubsteps);
        float required = travel / allowedTravel;
        if (required >= limit) return limit;
        return Mathf.Clamp(Mathf.CeilToInt(required), baseline, limit);
    }

    private void PrepareSoftBodyEntities()
    {
        _softBodyEntities.Clear();
        for (int i = 0; i < _allSoftBodyEntitiesRegistered.Count; i++)
        {
            SoftBodyEntity entity = _allSoftBodyEntitiesRegistered[i];
            if (entity == null || !entity.isActiveAndEnabled || !entity.IsInitialized) continue;
            _softBodyEntities.Add(entity);
        }
    }

    private float PrepareSimulationEntities()
    {
        _simulationEntities.Clear();
        float maxRadius = 0f;

        for (int i = 0; i < _allActiveEntitiesRegistered.Count; i++)
        {
            ActiveEntity entity = _allActiveEntitiesRegistered[i];
            if (!IsSimulated(entity)) continue;

            _simulationEntities.Add(entity);
            maxRadius = Mathf.Max(maxRadius, entity.Radius);
        }

        _passiveEntities.Clear();
        for (int i = 0; i < _allPassiveEntitiesRegistered.Count; i++)
        {
            PassiveEntity entity = _allPassiveEntitiesRegistered[i];
            if (entity == null || !entity.isActiveAndEnabled) continue;

            entity.RefreshCollider();
            _passiveEntities.Add(entity);
        }

        int colliderCount = _simulationEntities.Count;
        if (_hashPositions.Length < colliderCount)
        {
            Array.Resize(ref _hashPositions, Mathf.NextPowerOfTwo(colliderCount));
        }

        return maxRadius;
    }
    
    private void SolveSpatialContacts(float maxRadius)
    {
        int count = _simulationEntities.Count;
        if (count == 0) return;

        for (int i = 0; i < count; i++)
        {
            _hashPositions[i] = _simulationEntities[i].Position;
        }
        
        _spatialHash.Build(_hashPositions, count, lastCellSize);

        for (int i = 0; i < count; i++)
        {
            ActiveEntity firstEntity = _simulationEntities[i];
            
            float searchRadius = firstEntity.Radius + maxRadius + RigidContactSkin;
            int neighbourCount = _spatialHash.Query(i, searchRadius);

            for (int neighbour = 0; neighbour < neighbourCount; neighbour++)
            {
                int j = _spatialHash.QueryIds[neighbour];
                
                if (j <= i) continue;

                lastCandidatePairTests++;
                HandleActiveCollision(firstEntity, _simulationEntities[j]);
            }
            
            for (int j = 0; j < _passiveEntities.Count; j++)
            {
                lastCandidatePairTests++;
                HandlePassiveCollision(firstEntity, _passiveEntities[j]);
            }
        }
    }
    
    private void SolveAllPairs()
    {
        for (int i = 0; i < _simulationEntities.Count; i++)
        {
            for (int j = i + 1; j < _simulationEntities.Count; j++)
            {
                lastCandidatePairTests++;
                HandleActiveCollision(_simulationEntities[i], _simulationEntities[j]);
            }

            for (int j = 0; j < _passiveEntities.Count; j++)
            {
                lastCandidatePairTests++;
                HandlePassiveCollision(_simulationEntities[i], _passiveEntities[j]);
            }
        }
    }

    private void HandlePassiveCollision(ActiveEntity active, PassiveEntity passive)
    {
        if (active.IsKinematic || !CanLayersCollide(active, passive)) return;
        Vector3 freePositionAxes = new Vector3(active.PositionConstraint.X ? 0f : 1f, active.PositionConstraint.Y ? 0f : 1f, active.PositionConstraint.Z ? 0f : 1f);
        if (!passive.TryGetContact(active.Position, active.Radius + RigidContactSkin, active.Velocity,
            freePositionAxes, out Vector3 normal, out float penetration, out Vector3 contactPoint)) return;
        penetration = Mathf.Max(0f, penetration - RigidContactSkin);

        Vector3 correction = Vector3.Scale(normal, freePositionAxes);
        float positionResponse = Vector3.Dot(correction, normal);
        if (positionResponse > 0.000001f) active.Position += correction * (penetration / positionResponse);
        RecordCollision(active, passive, contactPoint);

   
        ResolveRigidContact(active, null, normal, -normal * active.Radius, Vector3.zero,
            passive.StaticFriction, passive.DynamicFriction, passive.RollingResistance);
    }
    
    private void HandleActiveCollision(ActiveEntity firstEntity, ActiveEntity nextEntity)
    {
        if (!CanLayersCollide(firstEntity, nextEntity)) return;

        Vector3 delta = nextEntity.Position - firstEntity.Position;
        float distanceSquared = delta.sqrMagnitude;
        float radiusSum = firstEntity.Radius + nextEntity.Radius;
        
        float contactDistance = radiusSum + RigidContactSkin;
        if (distanceSquared > contactDistance * contactDistance) return;

        float distance;
        Vector3 normal;

        if (distanceSquared > 1e-12f)
        {
            distance = Mathf.Sqrt(distanceSquared);
            normal = delta / distance;
        }
        else
        {
            distance = 0f;
            
            Vector3 relativeVelocity = firstEntity.Velocity - nextEntity.Velocity;
            
            float relativeSpeedSquared = relativeVelocity.sqrMagnitude;
            
            if (relativeSpeedSquared > 1e-12f)
            {
                normal = relativeVelocity / Mathf.Sqrt(relativeSpeedSquared);
            }
            else
            {
                normal = Vector3.right;
            }
        }
        
        float inverseMass1 = firstEntity.IsKinematic ? 0f : 1f / firstEntity.Mass;
        float inverseMass2 = nextEntity.IsKinematic ? 0f : 1f / nextEntity.Mass;
        Vector3 positionResponse1 = FreeAxes(normal, firstEntity.PositionConstraint) * inverseMass1;
        Vector3 positionResponse2 = FreeAxes(normal, nextEntity.PositionConstraint) * inverseMass2;
        float positionResponse = Vector3.Dot(normal, positionResponse1 + positionResponse2);
        float penetration = Mathf.Max(0f, radiusSum - distance);
        if (positionResponse > 0.000001f)
        {
            firstEntity.Position -= positionResponse1 * (penetration / positionResponse);
            nextEntity.Position += positionResponse2 * (penetration / positionResponse);
        }

        Vector3 contactPoint = firstEntity.Position + normal * firstEntity.Radius;
        RecordCollision(firstEntity, nextEntity, contactPoint);
        
        ResolveRigidContact(firstEntity, nextEntity, -normal,
            normal * firstEntity.Radius, -normal * nextEntity.Radius,
            nextEntity.StaticFriction, nextEntity.DynamicFriction, nextEntity.RollingResistance);
    }

    private void HandleSoftBodyActiveCollision(SoftBodyEntity soft, ActiveEntity active, float dt)
    {
        if (!CanLayersCollide(soft, active)) return;
        if (!soft.TryGetSphereContact(active.Position, active.Radius, out SoftBodyEntity.SurfaceContact contact)) return;

        Vector3 normal = contact.Normal;
        float softInverseMass = soft.GetSurfaceInverseMass(contact);
        float activeInverseMass = active.IsKinematic ? 0f : 1f / active.Mass;
        Vector3 activePositionResponse = FreeAxes(normal, active.PositionConstraint) * activeInverseMass;
        float positionResponse = softInverseMass + Vector3.Dot(normal, activePositionResponse);
        if (positionResponse > 0.000001f && contact.Penetration > 0f)
        {
            float correction = contact.Penetration / positionResponse;
            if (!active.IsKinematic) active.Position += activePositionResponse * correction;
            soft.ApplySurfaceCorrection(contact, -normal * correction);
        }
        RecordCollision(soft, active, contact.Point);

        Vector3 offset = -normal * active.Radius;
        float relativeSpeed = Vector3.Dot(active.ContactVelocity(offset) - soft.GetSurfaceVelocity(contact), normal);
        if (relativeSpeed >= 0f) return;
        Vector3 activeVelocityResponse = active.ContactImpulseResponse(normal, offset);
        float velocityResponse = softInverseMass + Vector3.Dot(normal, activeVelocityResponse);
        if (velocityResponse <= 0.000001f) return;
        float bounce = -relativeSpeed < BounceThreshold ? 0f : Mathf.Clamp01(restitution);
        float impulse = -(1f + bounce) * relativeSpeed / velocityResponse;
        active.ApplyContactImpulse(normal * impulse, offset);
        soft.ApplySurfaceImpulse(contact, -normal * impulse, dt);
        
        Vector3 relativeVelocity = active.ContactVelocity(offset) - soft.GetSurfaceVelocity(contact);
        Vector3 frictionImpulse = ComputeFrictionImpulse(active, null, offset, Vector3.zero,
            softInverseMass, normal, relativeVelocity, impulse,
            MixFriction(active.StaticFriction, soft.StaticFriction),
            MixFriction(active.DynamicFriction, soft.DynamicFriction));
        active.ApplyContactImpulse(frictionImpulse, offset);
        soft.ApplySurfaceImpulse(contact, -frictionImpulse, dt);
    }

    private static float MixFriction(float first, float second)
    {
        return Mathf.Sqrt(Mathf.Max(0f, first) * Mathf.Max(0f, second));
    }

    private static Vector3 RelativeContactResponse(ActiveEntity first, ActiveEntity second,
        Vector3 firstOffset, Vector3 secondOffset, Vector3 impulse, float surfaceInverseMass = 0f)
    {
        Vector3 response = first.ContactImpulseResponse(impulse, firstOffset);
        if (second != null) response += second.ContactImpulseResponse(impulse, secondOffset);
        return response + impulse * surfaceInverseMass;
    }

    private void ResolveRigidContact(ActiveEntity first, ActiveEntity second,
        Vector3 normal, Vector3 firstOffset, Vector3 secondOffset,
        float otherStaticFriction, float otherDynamicFriction, float otherRollingResistance)
    {
        Vector3 relativeVelocity = first.ContactVelocity(firstOffset);
        if (second != null) relativeVelocity -= second.ContactVelocity(secondOffset);
        float normalVelocity = Vector3.Dot(relativeVelocity, normal);
        if (normalVelocity >= 0f) return;

        float normalResponse = Vector3.Dot(normal,
            RelativeContactResponse(first, second, firstOffset, secondOffset, normal));
        if (normalResponse <= 1e-9f) return;
        float bounce = -normalVelocity < BounceThreshold ? 0f : Mathf.Clamp01(restitution);
        float normalImpulse = -(1f + bounce) * normalVelocity / normalResponse;

        first.ApplyContactImpulse(normal * normalImpulse, firstOffset);
        if (second != null) second.ApplyContactImpulse(-normal * normalImpulse, secondOffset);
        
        ApplyRollingResistance(first, second, normal, normalImpulse, otherRollingResistance);

        relativeVelocity = first.ContactVelocity(firstOffset);
        if (second != null) relativeVelocity -= second.ContactVelocity(secondOffset);
        Vector3 frictionImpulse = ComputeFrictionImpulse(first, second, firstOffset, secondOffset,
            0f, normal, relativeVelocity, normalImpulse,
            MixFriction(first.StaticFriction, otherStaticFriction),
            MixFriction(first.DynamicFriction, otherDynamicFriction));
        first.ApplyContactImpulse(frictionImpulse, firstOffset);
        if (second != null) second.ApplyContactImpulse(-frictionImpulse, secondOffset);
    }

    private static Vector3 ComputeFrictionImpulse(ActiveEntity first, ActiveEntity second,
        Vector3 firstOffset, Vector3 secondOffset, float surfaceInverseMass,
        Vector3 normal, Vector3 relativeVelocity, float normalImpulse, float staticMu, float dynamicMu)
    {
        if (normalImpulse <= 0f || staticMu <= 0f) return Vector3.zero;
        Vector3 slip = relativeVelocity - normal * Vector3.Dot(relativeVelocity, normal);
        float slipSpeed = slip.magnitude;
        if (slipSpeed <= 1e-7f) return Vector3.zero;

        Vector3 tangent = slip / slipSpeed;
        Vector3 response = RelativeContactResponse(first, second, firstOffset, secondOffset, tangent, surfaceInverseMass);
        float k11 = Vector3.Dot(tangent, response);
        if (k11 <= 1e-9f) return Vector3.zero;

        Vector3 stopImpulse = -tangent * (slipSpeed / k11);
        Vector3 bitangent = Vector3.Cross(normal, tangent);
        float k12 = Vector3.Dot(bitangent, response);
        if (Mathf.Abs(k12) > 1e-6f * k11)
        {
            float k22 = Vector3.Dot(bitangent, RelativeContactResponse(first, second,
                firstOffset, secondOffset, bitangent, surfaceInverseMass));
            float determinant = k11 * k22 - k12 * k12;
            if (determinant > 1e-6f * k11 * k22)
                stopImpulse = (-tangent * k22 + bitangent * k12) * (slipSpeed / determinant);
        }

        float staticLimit = staticMu * normalImpulse;
        if (stopImpulse.sqrMagnitude <= staticLimit * staticLimit) return stopImpulse;

        float magnitude = Mathf.Min(dynamicMu * normalImpulse, slipSpeed / k11);
        return -tangent * magnitude;
    }

    private static void ApplyRollingResistance(ActiveEntity first, ActiveEntity second,
        Vector3 normal, float normalImpulse, float otherRollingResistance)
    {
        float coefficient = MixFriction(first.RollingResistance, otherRollingResistance);
        if (coefficient <= 0f) return;

        Vector3 relativeSpin = first.AngularVelocity;
        if (second != null) relativeSpin -= second.AngularVelocity;

        Vector3 rollingSpin = relativeSpin - normal * Vector3.Dot(relativeSpin, normal);
        float speed = rollingSpin.magnitude;
        if (speed <= 1e-7f) return;
        Vector3 axis = rollingSpin / speed;
        Vector3 response = first.AngularImpulseResponse(axis);
        if (second != null) response += second.AngularImpulseResponse(axis);
        float inverseInertia = Vector3.Dot(axis, response);
        if (inverseInertia <= 1e-9f) return;

        float radius = second != null ? Mathf.Min(first.Radius, second.Radius) : first.Radius;
        float limit = coefficient * radius * normalImpulse;
        Vector3 angularImpulse = -axis * Mathf.Min(speed / inverseInertia, limit);
        first.AddAngularImpulse(angularImpulse);
        if (second != null) second.AddAngularImpulse(-angularImpulse);
    }
    
    public static bool CanLayersCollide(AbstractEntity first, AbstractEntity second)
    {
        return first != null && second != null && first != second
            && !Physics.GetIgnoreLayerCollision(first.gameObject.layer, second.gameObject.layer);
    }

    private static Vector3 FreeAxes(Vector3 value, ActiveEntity.Constrain constraint)
    {
        return new Vector3(constraint.X ? 0f : value.x,
            constraint.Y ? 0f : value.y, constraint.Z ? 0f : value.z);
    }

    private void RecordCollision(AbstractEntity first, AbstractEntity second, Vector3 point)
    {
        
        uint firstId = unchecked((uint)first.GetInstanceID());
        uint secondId = unchecked((uint)second.GetInstanceID());
        uint minId = firstId < secondId ? firstId : secondId;
        uint maxId = firstId < secondId ? secondId : firstId;
        ulong pairKey = ((ulong)minId << 32) | maxId;


        if (!_collisionPairs.Add(pairKey)) return;

        _pendingContacts.Add(new CollisionContact { First = first, Second = second, Point = point });
    }

    private void DispatchCollisions()
    {
        for (int i = 0; !IsPaused && !_autoDestructRequested && i < _pendingContacts.Count; i++)
        {
            CollisionContact contact = _pendingContacts[i];
            NotifyCollision(contact.First, contact.Second, contact.Point);
            if (!IsPaused && !_autoDestructRequested) NotifyCollision(contact.Second, contact.First, contact.Point);
        }

        _pendingContacts.Clear();
    }

    private static void NotifyCollision(AbstractEntity receiver, AbstractEntity other, Vector3 point)
    {
        if (receiver == null || other == null || !receiver.isActiveAndEnabled) return;

        if (!other.isActiveAndEnabled) return;
        if (!CanLayersCollide(receiver, other)) return;

        receiver.OnCollision(other, point);
        
    }

    private void HandleWorldCollision(ActiveEntity entity)
    {
        if (!useWorldBounds || entity.IsKinematic) return;

        if (!entity.CollidesWithWorld && !entity.IsContained)
        {
            if (!captureIncomingEntities || !FitsInsideWorld(entity.Position, entity.Radius)) return;
        }
        entity.IsContained = true;

        float radius = entity.Radius;
        
        float minX = worldCenterXZ.x - halfWidth + radius;
        float maxX = worldCenterXZ.x + halfWidth - radius;
        
        float minZ = worldCenterXZ.y - halfDepth + radius;
        float maxZ = worldCenterXZ.y + halfDepth - radius;
        
        float minY = floorY + radius;
        
        float maxY = useCeiling ? floorY + Mathf.Max(0.001f, containerHeight) - radius
            : float.PositiveInfinity;
        ConstrainWorldAxis(entity, Vector3.right, minX, maxX);
        ConstrainWorldAxis(entity, Vector3.forward, minZ, maxZ);
        ConstrainWorldAxis(entity, Vector3.up, minY, maxY);
    }
    
    private const float SoftBodyContactSkin = 0.0001f;

    internal void RefreshSoftBodyPassiveColliders()
    {
        for (int i = 0; i < _allPassiveEntitiesRegistered.Count; i++)
        {
            PassiveEntity passive = _allPassiveEntitiesRegistered[i];
            if (passive != null && passive.isActiveAndEnabled) passive.RefreshCollider();
        }
    }

    internal Vector3 ResolveSoftBodyMotion(SoftBodyEntity soft, Vector3 from, Vector3 target, Vector3 velocity,
        float radius, bool withWorld, bool withPassives, bool recordContacts = false)
    {
        if (!withWorld && !withPassives) return target;
        Vector3 position = from;
        ProjectSoftBodyOverlaps(soft, ref position, velocity, radius, withWorld, withPassives, recordContacts);
        Vector3 remaining = target - position;

        if (withPassives)
        {
            for (int slide = 0; slide < 4 && remaining.sqrMagnitude > 0.000000000001f; slide++)
            {
                float firstFraction = 1f;
                Vector3 firstNormal = Vector3.zero;
                Vector3 firstPoint = Vector3.zero;
                PassiveEntity firstPassive = null;
                bool found = false;
                for (int i = 0; i < _allPassiveEntitiesRegistered.Count; i++)
                {
                    PassiveEntity passive = _allPassiveEntitiesRegistered[i];
                    if (passive == null || !passive.isActiveAndEnabled || !CanLayersCollide(soft, passive)) continue;
                    if (!SweepSoftBodyParticle(passive, position, remaining, radius,
                        out float fraction, out Vector3 normal, out Vector3 point) || fraction > firstFraction) continue;
                    firstFraction = fraction;
                    firstNormal = normal;
                    firstPoint = point;
                    firstPassive = passive;
                    found = true;
                }

                position += remaining * firstFraction;
                if (!found) { remaining = Vector3.zero; break; }
                if (recordContacts) RecordCollision(soft, firstPassive, firstPoint);
                remaining *= 1f - firstFraction;
                float inward = Vector3.Dot(remaining, firstNormal);
                if (inward < 0f) remaining -= firstNormal * inward;
                else break;
            }
        }
        else position = target;

        ProjectSoftBodyOverlaps(soft, ref position, velocity, radius, withWorld, withPassives, recordContacts);
        return position;
    }

    private void ProjectSoftBodyOverlaps(SoftBodyEntity soft, ref Vector3 position, Vector3 velocity,
        float radius, bool withWorld, bool withPassives, bool recordContacts)
    {

        for (int pass = 0; pass < 4; pass++)
        {
            Vector3 before = position;
            if (withPassives)
            {
                for (int i = 0; i < _allPassiveEntitiesRegistered.Count; i++)
                {
                    PassiveEntity passive = _allPassiveEntitiesRegistered[i];
                    if (passive == null || !passive.isActiveAndEnabled || !CanLayersCollide(soft, passive)) continue;
                    if (passive.TryGetContact(position, radius, velocity, Vector3.one,
                        out Vector3 normal, out float depth, out Vector3 point))
                    {
                        if (depth > 0f) position += normal * (depth + SoftBodyContactSkin);
                        if (recordContacts) RecordCollision(soft, passive, point);
                    }
                }
            }
            if (withWorld) position = ProjectSoftBodyPoint(position, radius);
            if ((position - before).sqrMagnitude < 0.000000000001f) break;
        }
    }

    private static bool SweepSoftBodyParticle(PassiveEntity passive, Vector3 from, Vector3 movement,
        float radius, out float fraction, out Vector3 normal, out Vector3 point)
    {
        fraction = 0f;
        normal = Vector3.zero;
        point = Vector3.zero;
        float travel = movement.magnitude;
        if (travel <= 0.000001f) return false;
        
        for (int iteration = 0; iteration < 20; iteration++)
        {
            float extraRadius = travel * (1f - fraction) + SoftBodyContactSkin;
            if (!passive.TryGetContact(from + movement * fraction, radius + extraRadius, movement, Vector3.one, out normal, out float depth, out point)) return false;

            float gap = extraRadius - depth;
            float approach = -Vector3.Dot(movement, normal);
            if (approach <= 0.0000001f) return false;
            if (gap <= SoftBodyContactSkin * 1.5f) return true;

            float next = fraction + (gap - SoftBodyContactSkin) / approach;
            if (next > 1f) return false;
            fraction = Mathf.Clamp01(next);
        }
        return true;
    }

    internal void ClipSoftBodyPassiveVelocity(SoftBodyEntity soft, Vector3 position, ref Vector3 velocity,
        float radius, bool recordContacts = false)
    {
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < _allPassiveEntitiesRegistered.Count; i++)
            {
                PassiveEntity passive = _allPassiveEntitiesRegistered[i];
                if (passive == null || !passive.isActiveAndEnabled || !CanLayersCollide(soft, passive)) continue;
                if (!passive.TryGetContact(position, radius + SoftBodyContactSkin * 2f, velocity, Vector3.one, out Vector3 normal, out _, out Vector3 point)) continue;
                if (recordContacts) RecordCollision(soft, passive, point);
                float inward = Vector3.Dot(velocity, normal);
                if (inward < 0f) velocity -= normal * inward;
            }
        }
    }
    
    internal Vector3 ProjectSoftBodyPoint(Vector3 position, float radius)
    {
        if (!useWorldBounds) return position;
        GetSoftBodyWorldLimits(radius, out Vector3 min, out Vector3 max);
        position.x = ClampSoftBodyAxis(position.x, min.x, max.x);
        position.y = ClampSoftBodyAxis(position.y, min.y, max.y);
        position.z = ClampSoftBodyAxis(position.z, min.z, max.z);
        return position;
    }

    internal void ClipSoftBodyVelocity(Vector3 position, ref Vector3 velocity, float radius)
    {
        if (!useWorldBounds) return;
        GetSoftBodyWorldLimits(radius, out Vector3 min, out Vector3 max);
        ClipSoftBodyAxisVelocity(position.x, ref velocity.x, min.x, max.x);
        ClipSoftBodyAxisVelocity(position.y, ref velocity.y, min.y, max.y);
        ClipSoftBodyAxisVelocity(position.z, ref velocity.z, min.z, max.z);
    }

    private void GetSoftBodyWorldLimits(float radius, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(worldCenterXZ.x - halfWidth + radius,
            floorY + radius, worldCenterXZ.y - halfDepth + radius);
        max = new Vector3(worldCenterXZ.x + halfWidth - radius,
            useCeiling ? floorY + Mathf.Max(0.001f, containerHeight) - radius : float.PositiveInfinity,
            worldCenterXZ.y + halfDepth - radius);
    }

    private static float ClampSoftBodyAxis(float position, float min, float max)
    {
        return min > max ? (min + max) * 0.5f : Mathf.Clamp(position, min, max);
    }

    private static void ClipSoftBodyAxisVelocity(float position, ref float velocity, float min, float max)
    {
        const float contactTolerance = 0.00001f;
        if (min > max || (position <= min + contactTolerance && velocity < 0f)
            || (position >= max - contactTolerance && velocity > 0f))
            velocity = 0f;
    }

    private bool FitsInsideWorld(Vector3 position, float radius)
    {
        if (radius > halfWidth || radius > halfDepth) return false;
        if (Mathf.Abs(position.x - worldCenterXZ.x) > halfWidth - radius ||
            Mathf.Abs(position.z - worldCenterXZ.y) > halfDepth - radius ||
            position.y < floorY + radius) return false;
        return !useCeiling || position.y <= floorY + Mathf.Max(0.001f, containerHeight) - radius;
    }

    private void ConstrainWorldAxis(ActiveEntity entity, Vector3 axis, float min, float max)
    {
        float position = Vector3.Dot(entity.Position, axis);
        if (min > max)
        {
            entity.Position += axis * ((min + max) * 0.5f - position);
            entity.Velocity -= axis * Vector3.Dot(entity.Velocity, axis);
            return;
        }

        float staticMu = Mathf.Max(0f, worldStaticFriction);
        float dynamicMu = Mathf.Clamp(worldDynamicFriction, 0f, staticMu);
        if (position <= min + RigidContactSkin)
        {
            if (position < min) entity.Position += axis * (min - position);
            ResolveRigidContact(entity, null, axis, -axis * entity.Radius, Vector3.zero,
                staticMu, dynamicMu, worldRollingResistance);
        }
        if (position >= max - RigidContactSkin)
        {
            if (position > max) entity.Position += axis * (max - position);
            ResolveRigidContact(entity, null, -axis, axis * entity.Radius, Vector3.zero,
                staticMu, dynamicMu, worldRollingResistance);
        }
    }
    
    private static bool IsSimulated(ActiveEntity entity)
    {
        return entity && entity.isActiveAndEnabled;
    }
    
    
    
    private void OnDrawGizmos()
    {
        if (!enableDebug || !useWorldBounds) return;
        Color oldColor = Gizmos.color;
        Matrix4x4 oldMatrix = Gizmos.matrix;
        Gizmos.color = floorGizmoColor;
        Gizmos.matrix = Matrix4x4.identity;
        float height = Mathf.Max(0.001f, containerHeight);
        if (useCeiling)
        {
            Gizmos.DrawWireCube(new Vector3(worldCenterXZ.x, floorY + height * 0.5f, worldCenterXZ.y),
                new Vector3(halfWidth * 2f, height, halfDepth * 2f));
        }
        else
        {
            Vector3 a = new Vector3(worldCenterXZ.x - halfWidth, floorY, worldCenterXZ.y - halfDepth);
            Vector3 b = new Vector3(worldCenterXZ.x + halfWidth, floorY, worldCenterXZ.y - halfDepth);
            Vector3 c = new Vector3(worldCenterXZ.x + halfWidth, floorY, worldCenterXZ.y + halfDepth);
            Vector3 d = new Vector3(worldCenterXZ.x - halfWidth, floorY, worldCenterXZ.y + halfDepth);
            Vector3 up = Vector3.up * height;
            Gizmos.DrawLine(a, b); Gizmos.DrawLine(b, c);
            Gizmos.DrawLine(c, d); Gizmos.DrawLine(d, a);
            Gizmos.DrawLine(a, a + up); Gizmos.DrawLine(b, b + up);
            Gizmos.DrawLine(c, c + up); Gizmos.DrawLine(d, d + up);
        }
        Gizmos.matrix = oldMatrix;
        Gizmos.color = oldColor;
    }

}
