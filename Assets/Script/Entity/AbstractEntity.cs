using UnityEngine;

public abstract class AbstractEntity : MonoBehaviour
{    
    protected PhysicsManager _physicsManager;
    private bool _autoDestructRequested;
    public virtual bool UsesGravity => false;

    public virtual void AutoDestruct()
    {
        if (_autoDestructRequested) return;
        _autoDestructRequested = true;

        if (_physicsManager != null) _physicsManager.Unregister(this);
        _physicsManager = null;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    [Header("Entity Collider Settings")]
    [SerializeField, Min(0.001f)] private float _radius = 0.2f;

    [Header("Contact Friction")]

    [SerializeField, Min(0f)] private float staticFriction = 0.6f;

    [SerializeField, Min(0f)] private float dynamicFriction = 0.45f;

    [SerializeField, Min(0f)] private float rollingResistance = 0.02f;

    public float StaticFriction => Mathf.Max(0f, staticFriction);
    public float DynamicFriction => Mathf.Clamp(dynamicFriction, 0f, StaticFriction);
    public float RollingResistance => Mathf.Max(0f, rollingResistance);

    [Header("Visual Settings")]
    [SerializeField] private MeshRenderer visualRenderer;
    public MeshRenderer VisualRenderer
    {
        get
        {
            return visualRenderer;
        }
    }
    
    [SerializeField] private MeshFilter visualFilter;
    public MeshFilter VisualFilter
    {
        get
        {
            return visualFilter;
        }
        
    }
    
    
    [Header("Debug")]
    [SerializeField] private bool enableDebug = true;
    [SerializeField] private bool debugOnContact = false;
    [SerializeField] protected Color colliderGizmoColor = Color.red;

    
    protected bool DebugEnabled => enableDebug;

    public virtual float Radius
    {
        get
        {
            return Mathf.Max(0.001f, _radius);
        }
        protected set
        {
            _radius = Mathf.Max(0.001f, value);
        }
    }
    
    

    public virtual Vector3 Position { get; set; }

    protected virtual void Awake()
    {
        RefreshPosition();
    }

    
    
    protected bool SetVisual(Mesh sourceMesh, Material sourceMaterial, float scale)
    {
        if (!visualFilter || !visualRenderer)
        {
            return false;
        }

        if (!sourceMesh || !sourceMaterial)
        {
            return false;
        }

        Transform visualTransform = visualFilter.transform;
        if (visualRenderer.transform != visualTransform || (visualTransform != transform && !visualTransform.IsChildOf(transform)))
        {
            return false;
        }

        visualFilter.sharedMesh = sourceMesh;
        visualRenderer.sharedMaterial = sourceMaterial;
        visualTransform.localScale = Vector3.one * scale;
        visualRenderer.enabled = true;
        return true;
    }
    internal void RefreshPosition()
    {
        Position = transform.position;
    }

    public virtual void OnCollision(AbstractEntity other, Vector3 contactPoint)
    {
        if (debugOnContact && enableDebug)
        {
            Debug.Log(name + " est rentrer en contacte avec  " + other.name + " au point : " + contactPoint);
        }
    }

    protected virtual void OnDrawGizmos()
    {
        if (!enableDebug) return;

        Gizmos.color = colliderGizmoColor;
        Vector3 center = Application.isPlaying ? Position : transform.position;
        Gizmos.DrawWireSphere(center, Radius);
    }


    public void ChangeLayer(string layerName)
    {
        gameObject.layer = LayerMask.NameToLayer(layerName);
    }
}
