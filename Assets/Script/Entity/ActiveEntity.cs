using System;
using UnityEngine;

[DisallowMultipleComponent]
public class ActiveEntity : AbstractEntity
{
    [Serializable]
    public class Constrain
    {
        public bool X;
        public bool Y;
        public bool Z;

        public bool HasNoConstrain()
        {
            if (!X && !Y && !Z) return true;
            return false;
        }
        
        public void ResetConstrain()
        {
            X = false;
            Y = false;
            Z = false;
        }

        public void SetConstrain(bool x, bool y, bool z)
        {
            X = x;
            Y = y;
            Z = z;
        }
        
    }
    
    [Header("Entity Physics Settings")]
    [SerializeField] private Vector3 initialVelocity = Vector3.zero;
    [SerializeField, Min(0.001f)] private float mass = 1f;
    public float Mass
    {
        get
        {
            return Mathf.Max(0.001f, mass);
        }
        protected set
        {
            mass = Mathf.Max(0.001f, value);
        }
    }
    
    [SerializeField] private Constrain positionConstraint = new Constrain();

    public Constrain PositionConstraint
    {
        get
        {
            return positionConstraint;
        }
        set
        {
            positionConstraint = value;
            
            
        }
    }
    
    [SerializeField] private Constrain velocityConstraint = new Constrain();

    [Header("Rotation Physics")]
    [SerializeField] private bool simulateRotation = true;

    [SerializeField] private Transform rotationVisual;

    [SerializeField] private Vector3 initialAngularVelocity = Vector3.zero;

    [SerializeField, Min(0.01f)] private float inertiaFactor = 0.4f;

    [SerializeField, Min(0f)] private float angularDamping = 0f;

    [SerializeField] private Constrain rotationConstraint = new Constrain();

    private Vector3 _angularVelocity;
    private Quaternion _physicsRotation;
    private Transform _rotationTargetForStep;

    public Constrain RotationConstraint => rotationConstraint;
    public float MomentOfInertia => Mathf.Max(1e-12f, Mathf.Max(0.01f, inertiaFactor) * Mass * Radius * Radius);
    internal float InverseMass => IsKinematic ? 0f : 1f / Mass;
    internal float InverseInertia => IsKinematic || !simulateRotation ? 0f : 1f / MomentOfInertia;
    protected bool PhysicsPaused => isActiveAndEnabled && _physicsManager != null && _physicsManager.IsPaused;

    public Vector3 AngularVelocity
    {
        get => simulateRotation ? UnlockedAxes(_angularVelocity, rotationConstraint) : Vector3.zero;
        set
        {
            if (PhysicsPaused) return;
            _angularVelocity = simulateRotation ? UnlockedAxes(value, rotationConstraint) : Vector3.zero;
        }
    }


    protected virtual Transform PhysicsRotationTarget => rotationVisual != null ? rotationVisual : transform;

    private static Vector3 UnlockedAxes(Vector3 value, Constrain constraint)
    {
        if (constraint == null) return value;
        return new Vector3(constraint.X ? 0f : value.x,
            constraint.Y ? 0f : value.y, constraint.Z ? 0f : value.z);
    }

    internal Vector3 LinearImpulseResponse(Vector3 impulse)
    {
        return UnlockedAxes(impulse, velocityConstraint) * InverseMass;
    }

    internal Vector3 AngularImpulseResponse(Vector3 angularImpulse)
    {
        return UnlockedAxes(angularImpulse, rotationConstraint) * InverseInertia;
    }

    internal Vector3 ContactVelocity(Vector3 offsetFromCenter)
    {
        return Velocity + Vector3.Cross(AngularVelocity, offsetFromCenter);
    }

    internal Vector3 ContactImpulseResponse(Vector3 impulse, Vector3 offsetFromCenter)
    {
        return LinearImpulseResponse(impulse) + Vector3.Cross(
            AngularImpulseResponse(Vector3.Cross(offsetFromCenter, impulse)), offsetFromCenter);
    }

    internal void ApplyContactImpulse(Vector3 impulse, Vector3 offsetFromCenter)
    {
        if (IsKinematic || PhysicsPaused) return;
        Velocity += LinearImpulseResponse(impulse);
        AngularVelocity += AngularImpulseResponse(Vector3.Cross(offsetFromCenter, impulse));
    }

    public void AddImpulseAtPoint(Vector3 impulse, Vector3 worldPoint)
    {
        ApplyContactImpulse(impulse, worldPoint - Position);
    }

    public void AddAngularImpulse(Vector3 angularImpulse)
    {
        if (IsKinematic || PhysicsPaused) return;
        AngularVelocity += AngularImpulseResponse(angularImpulse);
    }

    protected void ResetAngularMotion()
    {
        _angularVelocity = simulateRotation
            ? UnlockedAxes(initialAngularVelocity * Mathf.Deg2Rad, rotationConstraint) : Vector3.zero;
        _rotationTargetForStep = null;
    }

    internal void BeginRotationFrame()
    {
        _rotationTargetForStep = PhysicsRotationTarget;
        if (_rotationTargetForStep != null) _physicsRotation = _rotationTargetForStep.rotation;
    }

    internal void IntegrateRotation(float dt)
    {
        if (IsKinematic || PhysicsPaused || !simulateRotation || dt <= 0f) return;
        AngularVelocity *= Mathf.Exp(-Mathf.Max(0f, angularDamping) * dt);
        Vector3 omega = AngularVelocity;
        float speed = omega.magnitude;
        if (speed <= 1e-7f) return;

        // Rotation en axes monde. Le quaternion evite les problemes d'angles d'Euler.
        _physicsRotation = (Quaternion.AngleAxis(speed * dt * Mathf.Rad2Deg, omega / speed)
            * _physicsRotation).normalized;
    }

    internal void UpdateRotationVisual()
    {
        if (IsKinematic || PhysicsPaused || !simulateRotation || _rotationTargetForStep == null) return;
        _rotationTargetForStep.rotation = _physicsRotation;
    }

    public Constrain VelocityConstraint
    {
        get
        {
            return velocityConstraint;
        }
        set
        {
            velocityConstraint = value;
        }
    }
    

    private Vector3 _velocity;
    public Vector3 Velocity {
        get
        {
            return _velocity;
        }
        set
        {
            if (isActiveAndEnabled && _physicsManager != null && _physicsManager.IsPaused) return;
            _velocity = new Vector3(
                VelocityConstraint.X ? 0 : value.x,
                VelocityConstraint.Y ? 0 : value.y,
                VelocityConstraint.Z ? 0 : value.z
            );
        } 
    }

    public override Vector3 Position
    {
        get
        {
            return transform.position;
        }
        set
        {
            if (isActiveAndEnabled && _physicsManager != null && _physicsManager.IsPaused) return;
            transform.position = new Vector3(
                PositionConstraint.X ? transform.position.x : value.x,
                PositionConstraint.Y ? transform.position.y : value.y,
                PositionConstraint.Z ? transform.position.z : value.z
                );
            
        }
    }

    public override bool UsesGravity => true;
    public virtual bool IsKinematic => false;
    public virtual bool CollidesWithWorld => true;
    
    public bool IsContained { get; internal set; }

    protected override void Awake()
    {
        base.Awake();
        
        Velocity = initialVelocity;
        AngularVelocity = initialAngularVelocity * Mathf.Deg2Rad;
    }

    protected virtual void OnEnable()
    {
        IsContained = false;
        RefreshPosition();
        if (_physicsManager == null) _physicsManager = PhysicsManager.Instance;
        if (_physicsManager != null) _physicsManager.Register(this);
    }

    protected virtual void Start()
    {
        _physicsManager = PhysicsManager.Instance;
        if (_physicsManager == null)
        {
            Debug.LogError(name + " : aucun PhysicsManager trouve", this);
            enabled = false;
            return;
        }

        _physicsManager.Register(this);
    }

    protected virtual void OnDisable()
    {
        if (_physicsManager != null) _physicsManager.Unregister(this);
    }

    protected virtual void SetObjectAllConstaint(bool x, bool y, bool z)
    {
        SetObjectConstaint(PositionConstraint, x, y, z);
        
        SetObjectConstaint(VelocityConstraint, x, y, z);
        
        
    }

    protected virtual void SetObjectConstaint(Constrain constrain, bool x, bool y, bool z)
    {
        constrain.SetConstrain(x, y, z);
    }
}
