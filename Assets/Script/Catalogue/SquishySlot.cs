using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class SquishySlot : MonoBehaviour
{
    [SerializeField] private Squishy squishy;
    [SerializeField] private bool isLocked = true;
    [SerializeField] private bool isFavorit;
    [SerializeField] private Image squishyImage;
    [SerializeField] private TMP_Text nameText;
    [SerializeField] private Image favoritImage;
    [SerializeField] private Button favoritButton;
    [SerializeField] private Button currentSquishy;
    [SerializeField] private bool canBePlayed;
    [SerializeField] private bool canBeOnPodium;

    [Header("Collection")]
    [SerializeField] private Image backgroundImage;
    [Tooltip("Nombre total d'exemplaires, premier inclus. C'est le maximum du curseur de vente.")]
    [SerializeField] private List<TMP_Text> ownedCountTexts = new List<TMP_Text>();
    [Tooltip("Exemplaires supplémentaires uniquement. Par exemple 3 exemplaires donnent 2 doublons.")]
    [SerializeField] private List<TMP_Text> duplicateCountTexts = new List<TMP_Text>();
    [SerializeField] private GameObject newOne;
    [SerializeField] private Button sellButton;

    private CatalogueManager manager;
    private Sprite initialBackground;
    private bool hasState;

    public Squishy Squishy => squishy;
    public bool IsLocked => isLocked;
    public bool IsFavorit => isFavorit;
    public int Quantity { get; private set; }
    public int DuplicateCount => Mathf.Max(0, Quantity - 1);
    public bool IsNew { get; private set; }

    internal void Initialize(CatalogueManager catalogueManager, Squishy data,
        bool locked, bool favorit, int quantity, bool isNew)
    {
        manager = catalogueManager;
        squishy = data;
        if (backgroundImage != null) initialBackground = backgroundImage.sprite;

        if (favoritButton != null) favoritButton.onClick.AddListener(SwitchFavValue);
        if (currentSquishy != null) currentSquishy.onClick.AddListener(OnIconTouched);
        if (sellButton != null) sellButton.onClick.AddListener(OnSellTouched);

        ApplyState(locked, favorit, quantity, isNew);
    }

    internal void ApplyState(bool locked, bool favorit, int quantity, bool isNew)
    {
        // Un changement de solde seul ne doit pas redessiner toutes les fiches.
        if (hasState && locked == isLocked && favorit == isFavorit &&
            quantity == Quantity && isNew == IsNew) return;

        hasState = true;
        isLocked = locked;
        isFavorit = !locked && favorit;
        Quantity = quantity;
        IsNew = !locked && isNew;
        RefreshVisuals();
    }

    public void RefreshVisuals()
    {
        if (manager == null || squishy == null) return;

        if (squishyImage != null)
            squishyImage.sprite = isLocked ? squishy.iconLocked : squishy.iconUnlocked;

        if (backgroundImage != null)
        {
            Sprite background = isLocked ? squishy.SquishyBackgroundLock : squishy.SquishyBackground;
            backgroundImage.sprite = background != null ? background : initialBackground;
        }

        if (nameText != null)
            nameText.text = isLocked ? manager.LockedName : squishy.SquishyName;

        if (favoritImage != null)
            favoritImage.sprite = isFavorit ? manager.Favorit : manager.NotFavorit;

        if (favoritButton != null) favoritButton.interactable = !isLocked;
        if (currentSquishy != null) currentSquishy.interactable = !isLocked;
        if (sellButton != null) sellButton.interactable = !isLocked && manager.HasSellMenu;

        if (newOne != null && newOne != gameObject && newOne.activeSelf != IsNew)
            newOne.SetActive(IsNew);

        CatalogueText.Set(ownedCountTexts, Quantity.ToString());
        CatalogueText.Set(duplicateCountTexts, DuplicateCount.ToString());
    }

    public void SwitchFavValue()
    {
        if (manager != null && manager.CanUseSlot(this))
            manager.SetFavorit(squishy, !isFavorit);
    }

    public void OnIconTouched()
    {
        if (manager == null || isLocked) return;
        if (canBePlayed) manager.OnSquishyIconTouchedInCollection(this);
        if (canBeOnPodium) manager.OnSquishyIconTouchedInPodium(this);
    }

    public void OnSellTouched()
    {
        if (manager != null && !isLocked) manager.OpenSellMenu(this);
    }

    private void OnValidate()
    {
        if (isLocked) isFavorit = false;
    }

    private void OnDestroy()
    {
        if (favoritButton != null) favoritButton.onClick.RemoveListener(SwitchFavValue);
        if (currentSquishy != null) currentSquishy.onClick.RemoveListener(OnIconTouched);
        if (sellButton != null) sellButton.onClick.RemoveListener(OnSellTouched);
    }
}
