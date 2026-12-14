using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using FingerTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using FingerPhase = UnityEngine.InputSystem.TouchPhase;

/// <summary>
/// Lit les appuis sans superposer d'Image au Canvas. Les raycasts de la manivelle
/// 3D et les clics des boutons restent donc gérés par l'EventSystem de la scène.
/// </summary>
internal sealed class LootDoubleTap
{
    private readonly List<RaycastResult> hits = new List<RaycastResult>(16);
    private EventSystem eventSystem;
    private PointerEventData pointer;
    private bool tracking;
    private bool touchInput;
    private int fingerId;
    private Vector2 origin;
    private float downTime;
    private float lastTapTime = float.NegativeInfinity;
    private float maxMovementSquared;

    public void Reset()
    {
        tracking = false;
        lastTapTime = float.NegativeInfinity;
    }

    // Appelé en LateUpdate après les événements de la manivelle et de l'UI.
    public bool Poll(float interval)
    {
        var touches = FingerTouch.activeTouches;
        if (touches.Count > 1)
        {
            Reset();
            return false;
        }

        if (touches.Count == 1)
        {
            var touch = touches[0];
            if (touch.phase == FingerPhase.Canceled)
            {
                Reset();
                return false;
            }
            return Sample(touch.screenPosition, touch.phase == FingerPhase.Began,
                touch.phase == FingerPhase.Ended, true, touch.touchId, interval);
        }

        if (tracking && touchInput) Reset();
        Mouse mouse = Mouse.current;
        if (mouse == null) return false;
        if (!tracking && !mouse.leftButton.wasPressedThisFrame) return false;
        return Sample(mouse.position.ReadValue(), mouse.leftButton.wasPressedThisFrame,
            mouse.leftButton.wasReleasedThisFrame, false, -1, interval);
    }

    private bool Sample(Vector2 position, bool down, bool up, bool fromTouch, int id, float interval)
    {
        float now = Time.unscaledTime;
        if (down)
        {
            if (tracking || touchInput != fromTouch) Reset();
            if (OnControl(position))
            {
                Reset();
                return false;
            }
            tracking = true;
            touchInput = fromTouch;
            fingerId = id;
            origin = position;
            downTime = now;
            float tolerance = Screen.dpi > 0f ? Mathf.Max(12f, Screen.dpi * 0.12f) : 20f;
            maxMovementSquared = tolerance * tolerance;
        }

        // Un relâchement dont l'appui a lancé l'étape précédente ne compte jamais.
        if (!tracking) return false;
        if (touchInput != fromTouch || fingerId != id || now - downTime > interval ||
            (position - origin).sqrMagnitude > maxMovementSquared)
        {
            Reset();
            return false;
        }
        if (!up) return false;
        tracking = false;
        if (OnControl(position))
        {
            Reset();
            return false;
        }

        // Les deux appuis peuvent avoir lieu à des endroits différents de l'écran.
        if (now - lastTapTime <= interval)
        {
            Reset();
            return true;
        }
        lastTapTime = now;
        return false;
    }

    private bool OnControl(Vector2 position)
    {
        EventSystem current = EventSystem.current;
        if (current == null) return true;
        if (current != eventSystem || pointer == null)
        {
            eventSystem = current;
            pointer = new PointerEventData(current);
        }
        pointer.Reset();
        pointer.position = position;
        hits.Clear();
        current.RaycastAll(pointer, hits);
        foreach (var hit in hits)
        {
            GameObject target = hit.gameObject;
            if (target == null) continue;
            if (target.GetComponentInParent<Selectable>() != null ||
                target.GetComponentInParent<LootCrank>() != null ||
                ExecuteEvents.GetEventHandler<IPointerClickHandler>(target) != null)
                return true;
        }
        return false;
    }
}
