using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem.UI;

[DisallowMultipleComponent]
public sealed class LootCrank : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
{
    [Tooltip("Pivot centre de rotation, axe Z local. Si vide : ce Transform.")]
    public Transform rotatingObject;
    [Min(1)] public int requiredTurns = 2;
    [Min(1f)] public float deadZonePixels = 16f;
    public Camera inputCamera;
    public bool autoConfigureInput = true;
    public Transform interactionCenter;
    [SerializeField] private bool interactable;
    [SerializeField] private string inputStatus = "En attente de l'etape manivelle";
    public string InputStatus => inputStatus;

    [Header("Fin de la manivelle")]
    public UnityEvent onCompleted = new UnityEvent();

    public event Action Completed;
    public float RotatedDegrees { get; private set; }
    public float Progress => Mathf.Clamp01(RotatedDegrees / (Mathf.Max(1, requiredTurns) * 360f));
    public bool IsComplete { get; private set; }
    public bool Interactable => interactable;
    public bool IsDragging => dragging;

    private Transform pivot;
    private Quaternion baseRotation;
    private bool initialized;
    [SerializeField] private bool dragging;
    private bool hasAngle;
    private int pointerId;
    private float lastAngle;
    private float rotationSign = 1f;
    private Camera pressCamera;
    private Vector3 gestureCenter;

    private void Awake() => Initialize();

    private void Start()
    {
        Initialize();
        if (autoConfigureInput) ConfigureInput();
    }

    public void ConfigureInput()
    {
        if (!Application.isPlaying) return;
        EventSystem events = EventSystem.current;
        if (events == null) events = FindFirstObjectByType<EventSystem>();
        if (events == null) events = new GameObject("Shop EventSystem").AddComponent<EventSystem>();
        if (events.GetComponent<BaseInputModule>() == null)
            events.gameObject.AddComponent<InputSystemUIInputModule>();
        if (GetComponent<Collider>() != null)
        {
            if (inputCamera == null) inputCamera = Camera.main;
            if (inputCamera == null)
            {
                inputStatus = "Assigne Input Camera : aucune camera MainCamera trouvee";
                Debug.LogWarning("LootCrank : assigne Input Camera pour les clics 3D.", this);
                return;
            }
            if (inputCamera.GetComponent<PhysicsRaycaster>() == null)
                inputCamera.gameObject.AddComponent<PhysicsRaycaster>();
        }
    }

    private void Initialize()
    {
        if (initialized) return;
        initialized = true;
        pivot = rotatingObject != null ? rotatingObject : transform;
        // Conserve l'orientation de départ du modèle, y compris son angle Z.
        baseRotation = pivot.localRotation;
    }

    public void ResetCrank(bool interactable)
    {
        Initialize();
        StopDragging();
        RotatedDegrees = 0f;
        IsComplete = false;
        this.interactable = interactable;
        inputStatus = interactable ? "Pret : maintenir puis tourner dans le sens antihoraire" : "En attente de l'etape manivelle";
        if (interactable && autoConfigureInput) ConfigureInput();
        ApplyRotation(0f);
    }

    public void SetInteractable(bool value)
    {
        interactable = value && !IsComplete;
        if (!Interactable) StopDragging();
    }

    public void OnInitializePotentialDrag(PointerEventData eventData) => eventData.useDragThreshold = false;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!Interactable || IsComplete)
        {
            inputStatus = "Contact recu, mais manivelle verrouillee : terminer le paiement";
            return;
        }
        if (dragging || eventData.button != PointerEventData.InputButton.Left) return;
        Initialize();
        pointerId = eventData.pointerId;
        pressCamera = eventData.pressEventCamera;
        if (pressCamera == null && GetComponent<Collider>() != null)
            pressCamera = inputCamera != null ? inputCamera : Camera.main;
        gestureCenter = interactionCenter != null ? interactionCenter.position : pivot.position;
        inputStatus = "Contact recu : deplace le doigt autour du centre";
        dragging = true;
        hasAngle = TryGetAngle(eventData.position, out lastAngle);

        Vector2 centre = ScreenPoint(gestureCenter);
        Quaternion worldBase = pivot.parent != null ? pivot.parent.rotation * baseRotation : baseRotation;
        Vector2 x = ScreenPoint(gestureCenter + worldBase * Vector3.right) - centre;
        Vector2 y = ScreenPoint(gestureCenter + worldBase * Vector3.up) - centre;
        rotationSign = x.x * y.y - x.y * y.x < 0f ? -1f : 1f;
    }

    public void OnBeginDrag(PointerEventData eventData) { }

    public void OnDrag(PointerEventData eventData)
    {
        if (!dragging || eventData.pointerId != pointerId || !Interactable || IsComplete) return;
        if (!TryGetAngle(eventData.position, out float angle)) { hasAngle = false; inputStatus = "Trop pres du centre : eloigne le doigt"; return; }
        if (!hasAngle) { lastAngle = angle; hasAngle = true; return; }
        float delta = Mathf.DeltaAngle(lastAngle, angle);
        lastAngle = angle;

        if (Mathf.Abs(delta) > 120f) return;

        if (delta <= 0f) { inputStatus = "Tourne dans le sens antihoraire"; return; }
        inputStatus = "Rotation en cours";
        RotatedDegrees = Mathf.Min(Mathf.Max(1, requiredTurns) * 360f, RotatedDegrees + delta);
        ApplyRotation(RotatedDegrees * rotationSign);
        if (Progress >= 1f) CompleteRotation();
    }

    // Le double appui finit la même étape que le dernier tour de manivelle.
    public void SkipRotation()
    {
        if (dragging || !Interactable || IsComplete) return;
        RotatedDegrees = Mathf.Max(1, requiredTurns) * 360f;
        CompleteRotation();
    }

    private void CompleteRotation()
    {
        if (IsComplete || !interactable) return;
        IsComplete = true;
        interactable = false;
        inputStatus = "Rotation terminee";
        StopDragging();
        ApplyRotation(0f);
        try { Completed?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception, this); }
        try { onCompleted?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception, this); }
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (dragging && eventData.pointerId == pointerId) StopDragging();
    }

    public void OnEndDrag(PointerEventData eventData) => OnPointerUp(eventData);

    private Vector2 ScreenPoint(Vector3 worldPosition)
        => RectTransformUtility.WorldToScreenPoint(pressCamera, worldPosition);

    private bool TryGetAngle(Vector2 screenPosition, out float angle)
    {
        Vector2 offset = screenPosition - ScreenPoint(gestureCenter);
        angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
        return offset.sqrMagnitude >= deadZonePixels * deadZonePixels;
    }

    private void ApplyRotation(float z) => pivot.localRotation = baseRotation * Quaternion.AngleAxis(z, Vector3.forward);
    private void StopDragging() { dragging = false; hasAngle = false; }
    private void OnDisable() => StopDragging();
    private void OnApplicationFocus(bool hasFocus) { if (!hasFocus) StopDragging(); }
    private void OnApplicationPause(bool paused) { if (paused) StopDragging(); }
}
