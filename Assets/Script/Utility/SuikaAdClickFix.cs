using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[DisallowMultipleComponent, RequireComponent(typeof(SuikaManager))]
public sealed class SuikaAdClickFix : MonoBehaviour
{
    private SuikaManager game;
    private Button offer;
    private bool results;
    private Coroutine pending;

    private void OnEnable()
    {
        game = GetComponent<SuikaManager>();
        results = false;
    }

    private void Start()
    {
        var ad = game.Ads;
        if (ad == null || game.ContinueAdButton == null)
        {
            Debug.LogWarning("[Pub] Vérifie Ads et Continue Ad Button sur SuikaManager.", game);
            return;
        }

        PrepareButton(game.ContinueAdButton);
        if (ad.SkipButton != null)
        {
            PrepareButton(ad.SkipButton);
            // Les deux visuels peuvent être placés devant le bouton dans la hiérarchie.
            if (ad.SkipFill != null && ad.SkipFill.gameObject != ad.SkipButton.gameObject)
                ad.SkipFill.raycastTarget = false;
            if (ad.SkipLabel != null && ad.SkipLabel.gameObject != ad.SkipButton.gameObject)
                ad.SkipLabel.raycastTarget = false;
            if (ad.SkipFill != null && ad.SkipFill.sprite == null && ad.SkipButton.image != null)
                ad.SkipFill.sprite = ad.SkipButton.image.sprite;
        }

        if (ad.AdCanvas != null && ad.AdCanvas.transform.parent == null &&
            !game.transform.IsChildOf(ad.AdCanvas.transform) && !ad.transform.IsChildOf(ad.AdCanvas.transform)
            && !game.ContinueAdButton.transform.IsChildOf(ad.AdCanvas.transform))
        {
            ad.AdCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            ad.AdCanvas.sortingOrder = 32760;
            ad.AdCanvas.enabled = true;
        }
    }

    private static void PrepareButton(Button button)
    {
        Graphic graphic = button.GetComponent<Graphic>();
        if (graphic != null) graphic.raycastTarget = true;
        else if (button.targetGraphic != null &&
                 button.targetGraphic.transform.IsChildOf(button.transform))
            button.targetGraphic.raycastTarget = true;
        else
        {
            var hit = button.gameObject.AddComponent<Image>();
            hit.color = Color.clear;
            hit.raycastTarget = true;
        }

        Canvas canvas = button.GetComponentInParent<Canvas>(true);
        if (canvas == null) return;
        var raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster == null) raycaster = canvas.gameObject.AddComponent<GraphicRaycaster>();
        raycaster.enabled = true;
    }

    private void LateUpdate()
    {
        bool visible = game.IsDefeated && !game.IsEnding && !game.HasUsedAdContinue &&
            game.ResultsPopup != null && game.ResultsPopup.gameObject.activeInHierarchy;
        if (visible == results) return;
        results = visible;
        if (pending != null) StopCoroutine(pending);
        pending = null;
        if (!visible) return;

        if (game.ContinueAdButton != null)
        {
            RestoreListener();
            offer = game.ContinueAdButton;
            // Rebrancher après l'activation du pop-up, sans effacer les autres événements.
            offer.onClick.RemoveListener(game.WatchAdToContinue);
            offer.onClick.AddListener(Click);
            PrepareButton(offer);
        }
        pending = StartCoroutine(CheckAfterMove());
    }

    private IEnumerator CheckAfterMove()
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, game.PopupMoveDuration) + 0.15f);
        pending = null;
        if (results && game.ResultsPopup != null && game.ResultsPopup.gameObject.activeInHierarchy)
            Diagnose();
    }

    private void RestoreListener()
    {
        if (offer == null) return;
        offer.onClick.RemoveListener(Click);
        if (game != null && game.ContinueAdButton == offer)
        {
            offer.onClick.RemoveListener(game.WatchAdToContinue);
            offer.onClick.AddListener(game.WatchAdToContinue);
        }
        offer = null;
    }

    private void OnDisable()
    {
        if (pending != null) StopCoroutine(pending);
        pending = null;
        RestoreListener();
    }

    private string Blocker()
    {
        if (game == null || !game.isActiveAndEnabled) return "SuikaManager est désactivé.";
        if (!game.IsDefeated || game.IsEnding) return "Attends la fin de Finish et le panneau de résultats.";
        if (game.HasUsedAdContinue) return "La prolongation est déjà utilisée pour cette partie.";
        if (!game.IsPaused) return "La partie doit rester en pause sur les résultats.";
        if (game.ResultsPopup == null || !game.ResultsPopup.gameObject.activeInHierarchy)
            return "Results Popup est absent ou masqué par un parent.";
        if (!(game.AdBonusSeconds > 0) || float.IsInfinity(game.AdBonusSeconds))
            return "Ad Bonus Seconds doit être positif et fini.";
        var ad = game.Ads;
        if (ad == null || !ad.isActiveAndEnabled) return "AdManager est absent ou désactivé.";
        if (ad.IsShowing) return "Une pub est déjà en cours.";
        if (ad.AdCanvas == null || !ad.AdCanvas.gameObject.scene.IsValid())
            return "Ad Canvas doit désigner un Canvas de la scène.";
        if (ad.transform.IsChildOf(ad.AdCanvas.transform) || ad.transform.IsChildOf(game.ResultsPopup))
            return "Déplace AdManager hors du Canvas de pub et du panneau de résultats.";
        if (ad.SkipButton == null || !ad.SkipButton.transform.IsChildOf(ad.AdCanvas.transform))
            return "Skip Button doit être sous Ad Canvas.";
        if (ad.SkipFill == null || !ad.SkipFill.transform.IsChildOf(ad.AdCanvas.transform))
            return "Skip Fill doit être sous Ad Canvas.";
        if (ad.SkipFill.sprite == null)
            return "Assigne un sprite circulaire dans Source Image de " + ad.SkipFill.name + ".";
        if (!ad.CanShow)
            return "Vérifie qu'une entrée possède un seul média, un délai positif et un affichage sous Ad Canvas.";
        return null;
    }

    [ContextMenu("Pub - Diagnostiquer le bouton Ads")]
    private void Diagnose()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[Pub] Lance le mode Play."); return; }
        string problem = Blocker();
        if (problem != null) { Debug.LogWarning("[Pub] " + problem, this); return; }
        var b = game.ContinueAdButton;
        if (b == null || !b.isActiveAndEnabled)
        {
            Debug.LogWarning("[Pub] Continue Ad Button est absent ou inactif.", game);
            return;
        }
        if (!b.IsInteractable())
        {
            Debug.LogWarning("[Pub] Interactable est désactivé sur le bouton ou un CanvasGroup parent.", b);
            return;
        }
        var es = EventSystem.current;
        if (es == null || es.currentInputModule == null)
        {
            Debug.LogWarning("[Pub] Vérifie l'EventSystem actif et son module d'entrée UI.", b);
            return;
        }
        var rect = (RectTransform)b.transform;
        var canvas = b.GetComponentInParent<Canvas>();
        if (canvas == null) { Debug.LogWarning("[Pub] Bouton sans Canvas.", b); return; }
        var ray = canvas.GetComponent<GraphicRaycaster>();
        var cam = ray != null ? ray.eventCamera : null;
        var point = RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
        var hits = new List<RaycastResult>();
        es.RaycastAll(new PointerEventData(es) { position = point }, hits);
        if (hits.Count == 0)
        {
            Debug.LogWarning("[Pub] Aucun objet au centre du bouton. Vérifie Blocks Raycasts, les masques et la caméra du Canvas.", b);
            return;
        }
        GameObject top = hits[0].gameObject;
        if (ExecuteEvents.GetEventHandler<IPointerClickHandler>(top) != b.gameObject)
            Debug.LogWarning("[Pub] Le centre du bouton est intercepté par " + top.name +
                ". Clique sur ce message pour sélectionner l'objet.", top);
        else Debug.Log("[Pub] Le centre du bouton est accessible. En attente du clic.", b);
    }

    private void Click()
    {
        Debug.Log("[Pub] Clic reçu.", this);
        Launch();
    }

    [ContextMenu("Pub - Tester la reprise sans clic")]
    private void Launch()
    {
        if (!Application.isPlaying) { Debug.LogWarning("[Pub] Lance le mode Play."); return; }
        string problem = Blocker();
        if (problem != null) { Debug.LogWarning("[Pub] " + problem, this); return; }
        // Le même chemin valide la récompense et la limite d'une pub par partie.
        game.WatchAdToContinue();
        if (!game.Ads.IsShowing)
            Debug.LogWarning("[Pub] La demande n'a pas ouvert la pub. Vérifie les avertissements AdManager.", game);
        else Debug.Log("[Pub] Publicité ouverte sur " + game.Ads.AdCanvas.name, game.Ads.AdCanvas);
    }
}
