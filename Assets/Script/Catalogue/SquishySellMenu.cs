using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Un seul composant sur un objet actif. Toutes les fiches ouvrent le même panneau.
[DisallowMultipleComponent]
public sealed class SquishySellMenu : MonoBehaviour
{
    [Header("Vente")]
    [SerializeField] private GameObject menuRoot;
    [SerializeField] private Slider quantitySlider;
    [SerializeField] private Button cancelButton;
    [SerializeField] private Button sellButton;
    [Tooltip("Facultatif. Groupe du catalogue, en dehors du panneau de vente.")]
    [SerializeField] private CanvasGroup catalogueGroup;

    [Header("Confirmation")]
    [SerializeField] private GameObject confirmationPopup;
    [SerializeField] private Button noButton;
    [SerializeField] private Button yesButton;

    [Header("Textes du menu et du rappel de confirmation")]
    [SerializeField] private List<TMP_Text> squishyNameTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> ownedCountTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> unitPriceTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> quantityTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> totalTokenTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> confirmationTexts = new List<TMP_Text>();
    [SerializeField] private List<TMP_Text> errorTexts = new List<TMP_Text>();

    private enum Phase { Closed, Selecting, Confirming, Saving }
    private Phase phase;
    private Squishy selected;
    private int owned;
    private int unitPrice;
    private int quantity;
    private bool ready;
    private bool wasInteractable;
    private bool wasRaycastTarget;

    public bool IsOpen => phase != Phase.Closed;
    private bool IsReady => ready && isActiveAndEnabled;
    private long Total => (long)quantity * unitPrice;

    private void OnEnable()
    {
        ready = menuRoot != null && confirmationPopup != null && menuRoot != confirmationPopup
            && !transform.IsChildOf(menuRoot.transform) && !transform.IsChildOf(confirmationPopup.transform)
            && quantitySlider != null && cancelButton != null && sellButton != null
            && noButton != null && yesButton != null
            && cancelButton != sellButton && noButton != yesButton
            && sellButton != yesButton && sellButton != noButton
            && cancelButton != yesButton && cancelButton != noButton
            && (catalogueGroup == null || (!menuRoot.transform.IsChildOf(catalogueGroup.transform)
                && !confirmationPopup.transform.IsChildOf(catalogueGroup.transform)));
        if (!ready)
        {
            Debug.LogError("Vérifie les deux panneaux, le curseur et les quatre boutons distincts de vente. " +
                "Place SquishySellMenu hors des panneaux et les panneaux hors du Catalogue Group.", this);
            return;
        }

        Close();
        quantitySlider.wholeNumbers = true;
        quantitySlider.onValueChanged.AddListener(ChangeQuantity);
        cancelButton.onClick.AddListener(Cancel);
        sellButton.onClick.AddListener(AskForConfirmation);
        noButton.onClick.AddListener(Decline);
        yesButton.onClick.AddListener(Confirm);
        SaveSystem.Changed += OnSaveChanged;
    }

    private void OnDisable()
    {
        SaveSystem.Changed -= OnSaveChanged;
        if (!ready) return;
        if (quantitySlider != null) quantitySlider.onValueChanged.RemoveListener(ChangeQuantity);
        if (cancelButton != null) cancelButton.onClick.RemoveListener(Cancel);
        if (sellButton != null) sellButton.onClick.RemoveListener(AskForConfirmation);
        if (noButton != null) noButton.onClick.RemoveListener(Decline);
        if (yesButton != null) yesButton.onClick.RemoveListener(Confirm);
        Close();
        ready = false;
    }

    public void Open(Squishy item)
    {
        if (!IsReady || IsOpen || item == null || SaveSystem.GetSquishyCount(item) < 1)
            return;

        selected = item;
        if (catalogueGroup != null)
        {
            wasInteractable = catalogueGroup.interactable;
            wasRaycastTarget = catalogueGroup.blocksRaycasts;
            catalogueGroup.interactable = false;
            catalogueGroup.blocksRaycasts = false;
        }
        phase = Phase.Selecting;
        menuRoot.SetActive(true);
        ResetSelection(1);
        // Cliquer sur Vente acquitte la nouveauté. Le stock reste intact jusqu'au Oui.
        if (IsOpen && !SaveSystem.MarkSquishySeen(item))
            ShowError("Sauvegarde impossible. La pastille reste affichée.");
    }

    public void Close()
    {
        if (!ready) return;
        if (IsOpen && catalogueGroup != null)
        {
            catalogueGroup.interactable = wasInteractable;
            catalogueGroup.blocksRaycasts = wasRaycastTarget;
        }
        phase = Phase.Closed;
        selected = null;
        if (confirmationPopup != null) confirmationPopup.SetActive(false);
        if (menuRoot != null) menuRoot.SetActive(false);
    }

    private void ResetSelection(int requested)
    {
        owned = SaveSystem.GetSquishyCount(selected);
        if (owned < 1) { Close(); return; }

        unitPrice = selected.squishyTokenValue;
        CatalogueText.Set(squishyNameTexts, selected.SquishyName);
        CatalogueText.Set(ownedCountTexts, owned.ToString());
        CatalogueText.Set(unitPriceTexts, unitPrice.ToString());
        quantitySlider.minValue = 1;
        quantitySlider.maxValue = owned;
        quantity = Mathf.Clamp(requested, 1, owned);
        quantitySlider.SetValueWithoutNotify(quantity);
        ShowSelection();
    }

    private void ShowSelection()
    {
        phase = Phase.Selecting;
        confirmationPopup.SetActive(false);
        cancelButton.interactable = true;
        quantitySlider.interactable = owned > 1;
        RefreshAmounts();
    }

    private void ChangeQuantity(float value)
    {
        if (phase != Phase.Selecting) return;
        int next = value >= owned ? owned : Mathf.Clamp(Mathf.RoundToInt(value), 1, owned);
        if (quantity == next) return;
        quantity = next;
        RefreshAmounts();
    }

    private void RefreshAmounts()
    {
        CatalogueText.Set(quantityTexts, quantity.ToString());
        CatalogueText.Set(totalTokenTexts, Total.ToString());
        bool valid = unitPrice > 0 && Total <= int.MaxValue - SaveSystem.CurrentToken;
        sellButton.interactable = valid;
        ShowError(valid ? "" : (unitPrice < 1 ? "Prix de vente invalide." : "Limite de jetons dépassée."));
    }

    private void Cancel()
    {
        if (phase == Phase.Selecting) Close();
    }

    private void AskForConfirmation()
    {
        if (phase != Phase.Selecting || !sellButton.interactable || !CheckOffer()) return;

        // Le choix reste fixe pendant la confirmation, y compris en cas de deuxième doigt.
        phase = Phase.Confirming;
        quantitySlider.interactable = false;
        sellButton.interactable = false;
        cancelButton.interactable = false;
        string warning = quantity == owned ? "\nTu vends le dernier exemplaire. Il faudra le débloquer à nouveau." : "";
        string currency = Total == 1 ? "jeton" : "jetons";
        CatalogueText.Set(confirmationTexts,
            $"Vendre {quantity} × {selected.SquishyName} pour {Total} {currency} ?{warning}");
        confirmationPopup.SetActive(true);
    }

    private void Decline()
    {
        if (phase != Phase.Confirming) return;
        quantitySlider.SetValueWithoutNotify(quantity);
        ShowSelection();
    }

    private void Confirm()
    {
        if (phase != Phase.Confirming || !CheckOffer()) return;
        phase = Phase.Saving;
        if (SaveSystem.TrySellSquishy(selected, quantity, owned, unitPrice, out string error))
        {
            Close();
            return;
        }

        ResetSelection(quantity);
        if (IsOpen) ShowError(error);
    }

    private bool CheckOffer()
    {
        if (selected != null && selected.squishyTokenValue == unitPrice &&
            SaveSystem.GetSquishyCount(selected) == owned) return true;

        // Une autre action a modifié le stock ou le tarif depuis l'affichage.
        ResetSelection(quantity);
        if (IsOpen) ShowError("Le stock ou le prix a changé. Vérifie ta sélection.");
        return false;
    }

    private void OnSaveChanged()
    {
        if (phase != Phase.Selecting && phase != Phase.Confirming) return;
        if (CheckOffer() && phase == Phase.Selecting) RefreshAmounts();
    }

    private void ShowError(string message)
    {
        CatalogueText.Set(errorTexts, message);
        if (!string.IsNullOrEmpty(message) && (errorTexts == null || errorTexts.Count == 0))
            Debug.LogWarning(message, this);
    }
}
