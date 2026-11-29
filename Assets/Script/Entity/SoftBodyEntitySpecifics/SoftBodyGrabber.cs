using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;


[DisallowMultipleComponent]
public class SoftBodyGrabber : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private InputManager inputManager;
    [SerializeField] private Camera gameplayCamera;
    public List<SoftBodyEntity> targets;

    [Header("Selection")]
    [SerializeField, Min(0.01f)] private float maximumPickDistance = 100f;
    [SerializeField] private bool ignoreTouchesOverUI = true;

    [Header("Lancer au relachement")]
    [SerializeField, Min(0f)] private float throwMultiplier = 1f;
    [SerializeField, Min(0f)] private float maximumThrowSpeed = 12f;
    [SerializeField, Min(0f)] private float velocitySmoothing = 0.04f;

    [Header("Grab Events")]
    public UnityEvent<SoftBodyEntity, SoftBodyGrabber> OnGrab =
        new UnityEvent<SoftBodyEntity, SoftBodyGrabber>();
    public UnityEvent<SoftBodyEntity, SoftBodyGrabber> OnUngrab =
        new UnityEvent<SoftBodyEntity, SoftBodyGrabber>();

    private static readonly List<SoftBodyGrabber> ActiveGrabbers = new List<SoftBodyGrabber>();
    public const float UIDepthTolerance = 0.0001f;
    private int _pressFrame = -1;
    private Vector2 _pressPosition;
    private float _pressDistance;

    private InputManager _subscribedInput;
    private SoftBodyEntity _body;
    private bool _dragging;
    private UnityEngine.Plane _dragPlane;
    
    private Vector3 _grabOffset;

    private Vector3 _lastTarget;
    private Vector2 _lastScreenPosition;
    private double _lastSampleTime;
    private Vector3 _estimatedVelocity;

    private EventSystem _pointerEventSystem;
    private PointerEventData _pointerData;
    private readonly List<RaycastResult> _uiHits = new List<RaycastResult>(16);

    private void Awake()
    {
        if (gameplayCamera == null) gameplayCamera = Camera.main;
    }

    private void OnEnable()
    {
        if (inputManager == null || gameplayCamera == null)
        {
            Debug.LogError(name + " : pas d'input manager ou de gamemanager dans SoftBodyGrabber", this);
            enabled = false;
            return;
        }
        if (targets == null || targets.Count == 0) Debug.LogWarning(name + " : Attention aucun softbody n'est renseigner dans la liste du physics manager", this);

        if (!ActiveGrabbers.Contains(this)) ActiveGrabbers.Add(this);
        _subscribedInput = inputManager;
        _subscribedInput.PrimaryContactStarted += ContactStarted;
        _subscribedInput.PrimaryContactMoved += ContactMoved;
        _subscribedInput.PrimaryContactEnded += ContactEnded;
    }

    private void OnDisable()
    {
        ActiveGrabbers.Remove(this);
        if (_subscribedInput != null)
        {
            _subscribedInput.PrimaryContactStarted -= ContactStarted;
            _subscribedInput.PrimaryContactMoved -= ContactMoved;
            _subscribedInput.PrimaryContactEnded -= ContactEnded;
        }
        _subscribedInput = null;
        Release(true);
    }

    private void Update()
    {
        if (!_dragging) return;
        if (_body == null || !_body.isActiveAndEnabled || !_body.IsGrabbed || gameplayCamera == null || !gameplayCamera.isActiveAndEnabled || _subscribedInput == null || !_subscribedInput.isActiveAndEnabled || Time.timeScale <= 0f) Release(true);
    }

    public void OnEntityBeenGrabbedOverridePos(float newZPos)
    {
        if (!_dragging || _body == null || !_body.IsGrabbed || gameplayCamera == null
            || float.IsNaN(newZPos) || float.IsInfinity(newZPos)) return;

        _body.SetGrabPointZ(newZPos);
        Vector3 grabbedPoint = _body.GrabPosition;
        _dragPlane = new Plane(Vector3.forward, grabbedPoint);
        Ray ray = gameplayCamera.ScreenPointToRay(_lastScreenPosition);
        if (_dragPlane.Raycast(ray, out float distance)) _grabOffset = grabbedPoint - ray.GetPoint(distance);
        _grabOffset.z = 0f;
        _lastTarget = grabbedPoint;
        _estimatedVelocity = Vector3.zero;
    }
    
    public void AddSoftBodyToList(SoftBodyEntity bodyEntity)
    {
        targets.Add(bodyEntity);
    }

    private void ContactStarted(Vector2 screenPosition, double sampleTime)
    {
        Release(true);
        if (!isActiveAndEnabled || Time.timeScale <= 0f || gameplayCamera == null || !gameplayCamera.isActiveAndEnabled || !gameplayCamera.pixelRect.Contains(screenPosition) || targets == null) return;

        Ray ray = gameplayCamera.ScreenPointToRay(screenPosition);
        float closest = Mathf.Max(0.01f, maximumPickDistance);
        SoftBodyEntity selected = null;
        Vector3 selectedHit = Vector3.zero;
        int selectedParticle = -1;
        for (int i = 0; i < targets.Count; i++)
        {
            SoftBodyEntity candidate = targets[i];
            if (candidate == null || (gameplayCamera.cullingMask & (1 << candidate.gameObject.layer)) == 0) continue;
            if (!candidate.TryRaycast(ray, out float distance, out Vector3 point, out int particle) || distance >= closest) continue;
            selected = candidate;
            selectedHit = point;
            selectedParticle = particle;
            closest = distance;
        }
        if (selected == null) return;
        if (ignoreTouchesOverUI && IsOverUI(screenPosition, ray, closest)) return;
        if (!selected.TryBeginGrab(selectedParticle, out Vector3 particlePosition)) return;
        
        _pressFrame = Time.frameCount;
        _pressPosition = screenPosition;
        _pressDistance = closest;

        _body = selected;
        _dragging = true;
        _dragPlane = new Plane(gameplayCamera.transform.forward, selectedHit);

        _grabOffset = particlePosition - selectedHit;
        _lastScreenPosition = screenPosition;
        _lastTarget = particlePosition;
        _lastSampleTime = sampleTime;
        _estimatedVelocity = Vector3.zero;
        OnGrab?.Invoke(_body, this);
    }

    private void ContactMoved(Vector2 screenPosition, double sampleTime)
    {
        if (!_dragging) return;
        if (_body == null || !_body.isActiveAndEnabled || !_body.IsGrabbed || gameplayCamera == null
            || Time.timeScale <= 0f)
        {
            Release(true);
            return;
        }

        _lastScreenPosition = screenPosition;
        if (_body.IsGrabPointZLocked)
            _dragPlane = new Plane(Vector3.forward, _body.GrabPosition);
        Ray ray = gameplayCamera.ScreenPointToRay(screenPosition);
        if (!_dragPlane.Raycast(ray, out float distance)) return;
        Vector3 target = _body.SetGrabTarget(ray.GetPoint(distance) + _grabOffset);
        double elapsed = sampleTime - _lastSampleTime;

        if (elapsed <= 0.000001) return;

        float dt = (float)elapsed;
        if (dt > 0.25f)
        {
            _estimatedVelocity = Vector3.zero;
        }
        else
        {
            Vector3 measuredVelocity = (target - _lastTarget) / dt;
            if (_body.IsGrabPointZLocked) measuredVelocity.z = 0f;
            float blend = velocitySmoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / velocitySmoothing);
            _estimatedVelocity = Vector3.Lerp(_estimatedVelocity, measuredVelocity, blend);
        }
        _lastTarget = target;
        _lastSampleTime = sampleTime;
    }

    private void ContactEnded(bool canceled)
    {
        Release(canceled);
    }

    private void Release(bool canceled)
    {
        bool wasDragging = _dragging;
        SoftBodyEntity releasedBody = _body;
        if (_dragging && _body != null && _body.IsGrabbed)
        {

            bool stale = Time.realtimeSinceStartupAsDouble - _lastSampleTime > 0.12;
            Vector3 velocity = canceled || stale ? Vector3.zero : Vector3.ClampMagnitude(_estimatedVelocity * Mathf.Max(0f, throwMultiplier), Mathf.Max(0f, maximumThrowSpeed));
            _body.EndGrab(velocity, canceled);
        }

        _body = null;
        _dragging = false;
        _estimatedVelocity = Vector3.zero;
        if (wasDragging) OnUngrab?.Invoke(releasedBody, this);
    }

    private bool IsOverUI(Vector2 screenPosition, Ray ray, float bodyDistance)
    {
        EventSystem events = EventSystem.current;
        if (events == null) return false;
        if (_pointerData == null || _pointerEventSystem != events)
        {
            _pointerEventSystem = events;
            _pointerData = new PointerEventData(events);
        }
        _pointerData.Reset();
        _pointerData.position = screenPosition;
        _uiHits.Clear();
        events.RaycastAll(_pointerData, _uiHits);
        for (int i = 0; i < _uiHits.Count; i++)
        {
            RaycastResult hit = _uiHits[i];
            if (!(hit.module is GraphicRaycaster graphicRaycaster)) continue;
            Canvas canvas = graphicRaycaster.GetComponent<Canvas>();
            if (canvas == null || canvas.renderMode != RenderMode.WorldSpace) return true;
            if (graphicRaycaster.eventCamera != gameplayCamera) return true;
            float uiDistance = Vector3.Dot(hit.worldPosition - ray.origin, ray.direction);
            if (uiDistance <= bodyDistance + UIDepthTolerance) return true;
        }
        return false;
    }
    
    public static bool TryGetUIBlockingDistance(Camera camera, Vector2 screenPosition, out float distance)
    {
        distance = float.PositiveInfinity;
        if (camera == null || !camera.isActiveAndEnabled || Time.timeScale <= 0f
            || !camera.pixelRect.Contains(screenPosition)) return false;

        Ray ray = camera.ScreenPointToRay(screenPosition);
        bool found = false;
        for (int g = 0; g < ActiveGrabbers.Count; g++)
        {
            SoftBodyGrabber grabber = ActiveGrabbers[g];
            if (grabber == null || !grabber.isActiveAndEnabled || !grabber.ignoreTouchesOverUI
                || grabber.gameplayCamera != camera || grabber._subscribedInput == null
                || !grabber._subscribedInput.isActiveAndEnabled) continue;

            if (grabber._pressFrame == Time.frameCount
                && (grabber._pressPosition - screenPosition).sqrMagnitude <= 0.25f)
            {
                distance = Mathf.Min(distance, grabber._pressDistance);
                found = true;
            }

            if (grabber.targets == null) continue;
            float limit = Mathf.Max(0.01f, grabber.maximumPickDistance);
            for (int i = 0; i < grabber.targets.Count; i++)
            {
                SoftBodyEntity candidate = grabber.targets[i];
                if (candidate == null || (camera.cullingMask & (1 << candidate.gameObject.layer)) == 0) continue;
                if (!candidate.TryRaycast(ray, out float hitDistance, out _, out _, true)
                    || hitDistance >= limit || hitDistance >= distance) continue;
                distance = hitDistance;
                found = true;
            }
        }
        return found;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus) Release(true);
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) Release(true);
    }
}
