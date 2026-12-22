using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.InputSystem.EnhancedTouch;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;


[DisallowMultipleComponent]
public class SoftBodyGrabber : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private InputManager inputManager;
    [SerializeField] private Camera gameplayCamera;
    public List<SoftBodyEntity> targets = new List<SoftBodyEntity>();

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
    // Une entrée par contact, jamais par position dans Touch.activeTouches.
    // Les identifiants peuvent être réutilisés après la fin d'un toucher.
    private sealed class Drag
    {
        internal int Id, Token, Frame;
        internal double StartTime, LastTime;
        internal SoftBodyEntity Body;
        internal Plane Plane;
        internal Vector2 Screen;
        internal Vector3 Offset, LastTarget, Velocity;
    }
    private readonly List<Drag> _drags = new List<Drag>(10);
    private readonly Stack<Drag> _pool = new Stack<Drag>(10);
    private SoftBodyEntity _eventBody;
    private bool _acceptFocus = true, _paused, _touchEnabled;
#if UNITY_EDITOR
    private bool _ownsSimulation;
#endif
    private int _pressFrame = -1;
    private readonly List<(Vector2 point, float distance)> _presses = new List<(Vector2, float)>(10);
    private EventSystem _pointerEventSystem;
    private PointerEventData _pointerData;
    private readonly List<RaycastResult> _uiHits = new List<RaycastResult>(16);

    public int ActiveGrabCount => _drags.Count;
    private bool CanRead => isActiveAndEnabled && _acceptFocus && !_paused && Time.timeScale > 0f &&
        gameplayCamera != null && gameplayCamera.isActiveAndEnabled &&
        (inputManager == null || inputManager.isActiveAndEnabled);

    private void OnEnable()
    {
        _acceptFocus = true;
        _paused = false;
        if (gameplayCamera == null) gameplayCamera = Camera.main;
        if (gameplayCamera == null)
        {
            Debug.LogError(name + " — Assigne une Gameplay Camera au SoftBodyGrabber.", this);
            enabled = false;
            return;
        }
        // Enable et Disable sont comptés par EnhancedTouch. L'InputManager
        // garde ses propres abonnements PrimaryContact pour les autres modes.
        EnhancedTouchSupport.Enable();
        _touchEnabled = true;
#if UNITY_EDITOR
        if (inputManager == null && TouchSimulation.instance == null)
        {
            TouchSimulation.Enable();
            _ownsSimulation = true;
        }
#endif
        if (!ActiveGrabbers.Contains(this)) ActiveGrabbers.Add(this);
    }

    private void OnDisable()
    {
        ActiveGrabbers.Remove(this);
        ReleaseAll();
        _presses.Clear();
#if UNITY_EDITOR
        if (_ownsSimulation) TouchSimulation.Disable();
        _ownsSimulation = false;
#endif
        if (_touchEnabled) EnhancedTouchSupport.Disable();
        _touchEnabled = false;
    }

    public void AddSoftBodyToList(SoftBodyEntity bodyEntity)
    {
        if (bodyEntity == null) return;
        targets ??= new List<SoftBodyEntity>();
        if (!targets.Contains(bodyEntity)) targets.Add(bodyEntity);
    }

    private int Find(int id, double start)
    {
        for (int i = 0; i < _drags.Count; i++)
            if (_drags[i].Id == id && _drags[i].StartTime == start) return i;
        return -1;
    }

    private void Update()
    {
        if (!CanRead) { ReleaseAll(); return; }
        var touches = Touch.activeTouches;
        int frame = Time.frameCount;
        double now = Time.realtimeSinceStartupAsDouble;
        for (int i = 0; i < touches.Count; i++)
        {
            if (!CanRead || !_touchEnabled) break;
            var touch = touches[i];
            if (!touch.valid) continue;
            ProcessContact(touch.touchId, touch.startTime, touch.phase, touch.screenPosition, now, frame);
        }
        // Nettoie aussi une interruption qui n'a livré ni Ended ni Canceled.
        for (int i = _drags.Count - 1; i >= 0; i--)
            if (i < _drags.Count && _drags[i].Frame != frame) ReleaseAt(i, true, now);
    }

    private void ProcessContact(int id, double startTime, TouchPhase phase, Vector2 screen, double now, int frame)
    {
        int i = Find(id, startTime);
        if (i < 0)
        {
            if (phase == TouchPhase.Began) Begin(id, startTime, screen, now, frame);
            return;
        }

        Drag drag = _drags[i];
        drag.Frame = frame;
        if (phase == TouchPhase.Canceled || drag.Body == null || !drag.Body.AcceptsGrabs ||
            !drag.Body.HasGrip(drag.Token))
        {
            ReleaseAt(i, true, now);
            return;
        }
        // Les échantillons stationnaires amortissent la vitesse avant un lâcher.
        Move(drag, screen, now);
        if (phase == TouchPhase.Ended) ReleaseAt(i, false, now);
    }

    private void Begin(int id, double start, Vector2 screen, double now, int frame)
    {
        if (!gameplayCamera.pixelRect.Contains(screen) || targets == null) return;
        for (int i = 0; i < ActiveGrabbers.Count; i++)
        {
            var other = ActiveGrabbers[i];
            if (other != null && other != this && other.Find(id, start) >= 0) return;
        }
        Ray ray = gameplayCamera.ScreenPointToRay(screen);
        float closest = Mathf.Max(0.01f, maximumPickDistance);
        SoftBodyEntity selected = null;
        Vector3 hit = Vector3.zero;
        int particle = -1;
        for (int i = 0; i < targets.Count; i++)
        {
            var candidate = targets[i];
            if (candidate == null || !candidate.AcceptsGrabs ||
                (gameplayCamera.cullingMask & (1 << candidate.gameObject.layer)) == 0) continue;
            if (!candidate.TryRaycast(ray, out float distance, out Vector3 p, out int index) ||
                distance >= closest) continue;
            closest = distance;
            selected = candidate;
            hit = p;
            particle = index;
        }
        if (selected == null) return;
        if (ignoreTouchesOverUI && IsOverUI(screen, id, ray, closest)) return;
        bool first = !selected.IsGrabbed;
        if (!selected.BeginGrip(particle, out int token, out Vector3 point)) return;

        if (_pressFrame != frame) { _pressFrame = frame; _presses.Clear(); }
        _presses.Add((screen, closest));
        Drag d = _pool.Count != 0 ? _pool.Pop() : new Drag();
        d.Id = id;
        d.StartTime = start;
        d.Token = token;
        d.Frame = frame;
        d.Body = selected;
        d.Screen = screen;
        d.Plane = new Plane(gameplayCamera.transform.forward, hit);
        d.Offset = point - hit;
        d.LastTarget = point;
        d.Velocity = Vector3.zero;
        d.LastTime = now;
        _drags.Add(d);
        if (selected.IsGrabPointZLocked) AlignZ(d);
        if (!first) return;
        _eventBody = selected;
        try { OnGrab?.Invoke(selected, this); }
        finally { _eventBody = null; }
    }

    // Conserve la signature appelée par SuikaGameFonction. Les doigts ajoutés
    // sur le même objet héritent du plan jusqu'à la dernière libération.
    public void OnEntityBeenGrabbedOverridePos(float newZPos)
    {
        if (gameplayCamera == null || float.IsNaN(newZPos) || float.IsInfinity(newZPos)) return;
        var body = _eventBody;
        if (body == null && _drags.Count > 0) body = _drags[_drags.Count - 1].Body;
        if (body == null || !body.AcceptsGrabs) return;
        body.SetGrabPointZ(newZPos);
        for (int i = 0; i < _drags.Count; i++)
            if (_drags[i].Body == body) AlignZ(_drags[i]);
    }

    private void AlignZ(Drag d)
    {
        Vector3 point = d.Body.GripPosition(d.Token);
        d.Plane = new Plane(Vector3.forward, point);
        Ray ray = gameplayCamera.ScreenPointToRay(d.Screen);
        if (d.Plane.Raycast(ray, out float distance)) d.Offset = point - ray.GetPoint(distance);
        d.Offset.z = 0f;
        d.LastTarget = point;
        d.Velocity = Vector3.zero;
    }

    private void Move(Drag d, Vector2 screen, double now)
    {
        if (d.Body.IsGrabPointZLocked && !Mathf.Approximately(d.LastTarget.z, d.Body.GripPosition(d.Token).z))
            AlignZ(d);
        d.Screen = screen;
        Ray ray = gameplayCamera.ScreenPointToRay(screen);
        if (!d.Plane.Raycast(ray, out float distance)) return;
        Vector3 target = d.Body.MoveGrip(d.Token, ray.GetPoint(distance) + d.Offset);
        float dt = (float)(now - d.LastTime);
        if (dt <= 0.000001f) return;
        if (dt > 0.25f) d.Velocity = Vector3.zero;
        else
        {
            Vector3 measured = (target - d.LastTarget) / dt;
            if (d.Body.IsGrabPointZLocked) measured.z = 0f;
            float blend = velocitySmoothing <= 0f ? 1f : 1f - Mathf.Exp(-dt / velocitySmoothing);
            d.Velocity = Vector3.Lerp(d.Velocity, measured, blend);
        }
        d.LastTime = now;
        d.LastTarget = target;
    }

    private void ReleaseAt(int i, bool canceled, double now)
    {
        Drag d = _drags[i];
        _drags.RemoveAt(i);
        var body = d.Body;
        if (body != null)
        {
            bool stale = now - d.LastTime > 0.12;
            Vector3 launch = canceled || stale ? Vector3.zero :
                Vector3.ClampMagnitude(d.Velocity * Mathf.Max(0f, throwMultiplier), Mathf.Max(0f, maximumThrowSpeed));
            body.EndGrip(d.Token, launch, canceled);
        }
        d.Body = null;
        _pool.Push(d);

        // Si un ResetSimulation a déjà vidé les prises physiques, n'envoyer
        // l'événement qu'au retrait de la dernière entrée de cet objet.
        if (body == null || body.IsGrabbed) return;
        for (int k = 0; k < _drags.Count; k++) if (_drags[k].Body == body) return;
        OnUngrab?.Invoke(body, this);
    }

    private void ReleaseAll()
    {
        while (_drags.Count != 0) ReleaseAt(_drags.Count - 1, true, Time.realtimeSinceStartupAsDouble);
    }

    private bool IsOverUI(Vector2 screenPosition, int id, Ray ray, float bodyDistance)
    {
        EventSystem events = EventSystem.current;
        if (events == null) return false;
        if (_pointerData == null || _pointerEventSystem != events)
        {
            _pointerEventSystem = events;
            _pointerData = new PointerEventData(events);
        }
        _pointerData.Reset();
        _pointerData.pointerId = id;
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
            if (grabber == null || !grabber.CanRead || !grabber.ignoreTouchesOverUI ||
                grabber.gameplayCamera != camera) continue;

            if (grabber._pressFrame == Time.frameCount)
            {
                for (int j = 0; j < grabber._presses.Count; j++)
                {
                    var press = grabber._presses[j];
                    if ((press.point - screenPosition).sqrMagnitude > 0.25f) continue;
                    distance = Mathf.Min(distance, press.distance);
                    found = true;
                }
            }

            if (grabber.targets == null) continue;
            float limit = Mathf.Max(0.01f, grabber.maximumPickDistance);
            for (int i = 0; i < grabber.targets.Count; i++)
            {
                SoftBodyEntity candidate = grabber.targets[i];
                if (candidate == null || !candidate.AcceptsGrabs || (camera.cullingMask & (1 << candidate.gameObject.layer)) == 0) continue;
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
        _acceptFocus = hasFocus;
        if (!hasFocus) ReleaseAll();
    }

    private void OnApplicationPause(bool paused)
    {
        _paused = paused;
        if (paused) ReleaseAll();
    }
}
