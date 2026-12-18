using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class CatalogueManager : MonoBehaviour
{
    [System.Serializable]
    public sealed class CatalogueEntry
    {
        public Squishy Squishy;
    }

    [Header("Onglets du catalogue")]

    [SerializeField] private RectTransform ongletPrefab;
    [SerializeField] private Button activatedPrefab;
    [SerializeField] private RectTransform ongletStartPos;
    [SerializeField] private RectTransform boutonOngletStartPos;
    [SerializeField] private float distanceBoutonsX = 160f;
    [SerializeField] private string titreFavorit = "Favorit";
    [SerializeField] private string prefixeSerie = "Série ";

    [Header("Fiches et lignes")]
    [SerializeField] private GameObject linePrefab;
    [SerializeField] private GameObject squishySlotPrefab;
    [SerializeField] private List<CatalogueEntry> squishys = new List<CatalogueEntry>();
    [SerializeField] private string lockedName = "???";
    [SerializeField] private Sprite favorit;
    [SerializeField] private Sprite notFavorit;

    [Header("Vente et collection")]
    [SerializeField] private SquishySellMenu sellMenu;
    [SerializeField] private List<TMP_Text> tokenTexts = new List<TMP_Text>();
    [SerializeField] private UnityEvent onGardenSelected = new UnityEvent();

    internal bool HasSellMenu => sellMenu != null;

    private sealed class Onglet
    {
        public RectTransform Panel;
        public RectTransform Content;
        public Button Button;
        public GameObject EmptyCell;
    }

    private readonly List<Onglet> onglets = new List<Onglet>();
    private Onglet activeOnglet;
    private Onglet favoritOnglet;
    private List<Squishy> itemsByRarity = new List<Squishy>();
    private readonly List<Squishy> favoriteItems = new List<Squishy>();
    private readonly Dictionary<Squishy, SquishySlot> favoriteSlots =
        new Dictionary<Squishy, SquishySlot>();
    
    private readonly Dictionary<Squishy, SquishySlot> slotsBySquishy =
        new Dictionary<Squishy, SquishySlot>();

    private readonly Dictionary<Squishy, string> catalogueIds = new Dictionary<Squishy, string>();
    private bool initialized;
    private bool registered;

    public string SaveFilePath => SaveSystem.SaveFilePath;

    private void OnEnable()
    {
        if (sellMenu == null) sellMenu = GetComponent<SquishySellMenu>();
        SaveSystem.Changed += RefreshExistingSlots;
        RefreshExistingSlots();
    }

    private void OnDisable()
    {
        SaveSystem.Changed -= RefreshExistingSlots;
        if (sellMenu != null) sellMenu.Close();
    }

    public string LockedName => lockedName;
    public Sprite Favorit => favorit;
    public Sprite NotFavorit => notFavorit;

    private void Start()
    {
        InitializeCatalogue();
    }

    public void InitializeCatalogue()
    {
        if (initialized) return;
        RegisterCatalogue();
        if (!ValidatePrefabs()) return;
        if (sellMenu == null) sellMenu = GetComponent<SquishySellMenu>();
        
        itemsByRarity = itemsByRarity.OrderBy(item => item.RarityLevel).ToList();

        SyncSlotsAndFavorit();
        foreach (var group in itemsByRarity.GroupBy(item => item.SeriesId).OrderBy(g => g.Key))
        {
            Onglet tab = CreateOnglet(prefixeSerie + group.Key);
            onglets.Add(tab);
            FillRows(tab, group.ToList(), slotsBySquishy);
        }

        initialized = true;
        PositionButtons();
        if (onglets.Count != 0) SelectOnglet(onglets[0]);
    }

    private bool ValidatePrefabs()
    {
        if (ongletPrefab == null || activatedPrefab == null ||
            ongletStartPos == null || boutonOngletStartPos == null ||
            linePrefab == null || squishySlotPrefab == null)
        {
            Debug.LogError("CatalogueManager : renseigne les quatre prefabs et les deux positions de départ.", this);
            return false;
        }

        ScrollRect scroll = ongletPrefab.GetComponentInChildren<ScrollRect>(true);
        if (scroll == null || scroll.content == null || scroll.content == scroll.transform ||
            !scroll.content.IsChildOf(scroll.transform) || scroll.content.childCount != 0)
        {
            Debug.LogError("CatalogueManager : Onglet doit contenir un ScrollRect avec un Content enfant, assigné et vide.", this);
            return false;
        }

        if (!(activatedPrefab.transform is RectTransform))
        {
            Debug.LogError("CatalogueManager : place le Button sur la racine UI du prefab Activated.", this);
            return false;
        }

        if (linePrefab.GetComponent<RectTransform>() == null ||
            linePrefab.GetComponent<HorizontalLayoutGroup>() == null || linePrefab.transform.childCount != 0)
        {
            Debug.LogError("CatalogueManager : Line doit être vide, avec RectTransform et HorizontalLayoutGroup.", this);
            return false;
        }

        if (squishySlotPrefab.GetComponent<RectTransform>() == null ||
            squishySlotPrefab.GetComponent<SquishySlot>() == null)
        {
            Debug.LogError("CatalogueManager : il faut RectTransform et SquishySlot sur la racine du slot.", this);
            return false;
        }
        return true;
    }

    private Onglet CreateOnglet(string title)
    {

        RectTransform panel = Instantiate(ongletPrefab, ongletStartPos, false);
        panel.gameObject.SetActive(false);
        panel.name = "Onglet - " + title;
        panel.localPosition = Vector3.zero;

        Button button = Instantiate(activatedPrefab, boutonOngletStartPos, false);
        button.name = "Activated - " + title;
        button.interactable = true;
        TMP_Text[] labels = button.GetComponentsInChildren<TMP_Text>(true);
        foreach (TMP_Text label in labels) label.text = title;
        if (labels.Length == 0)
        {
            Text legacy = button.GetComponentInChildren<Text>(true);
            if (legacy != null) legacy.text = title;
        }

        var tab = new Onglet
        {
            Panel = panel,
            Content = panel.GetComponentInChildren<ScrollRect>(true).content,
            Button = button
        };

        button.onClick.AddListener(() =>
        {
            if (isActiveAndEnabled && (sellMenu == null || !sellMenu.IsOpen))
                SelectOnglet(tab);
        });
        button.gameObject.SetActive(true);
        return tab;
    }

    private void PositionButtons()
    {
        for (int i = 0; i < onglets.Count; i++)
        {
            RectTransform rect = (RectTransform)onglets[i].Button.transform;
            rect.anchorMin = rect.anchorMax = boutonOngletStartPos.pivot;
            rect.anchoredPosition3D = new Vector3(i * distanceBoutonsX, 0f, 0f);
            rect.SetSiblingIndex(i);
        }
    }

    private void SelectOnglet(Onglet tab)
    {
        if (activeOnglet == tab) return;
        if (activeOnglet != null)
        {
            activeOnglet.Panel.gameObject.SetActive(false);
            activeOnglet.Button.interactable = true;
        }

        activeOnglet = tab;
        if (tab == null) return;
        tab.Panel.gameObject.SetActive(true);
        tab.Button.interactable = false;
        LayoutRebuilder.MarkLayoutForRebuild(tab.Content);
    }
    
    private void FillRows(Onglet tab, List<Squishy> items, Dictionary<Squishy, SquishySlot> slots)
    {
        if (tab.EmptyCell != null)
        {
            Retire(tab.EmptyCell);
            tab.EmptyCell = null;
        }

        RectTransform content = tab.Content;
        int lineCount = (items.Count + 1) / 2;
        for (int i = 0; i < lineCount; i++)
        {
            Transform line;
            if (i < content.childCount) line = content.GetChild(i);
            else
            {
                GameObject row = Instantiate(linePrefab, content, false);
                row.name = $"Line {i + 1}";
                row.SetActive(true);
                line = row.transform;
            }

            RectTransform left = PlaceSlot(line, 0, items[2 * i], slots);
            if (2 * i + 1 < items.Count) PlaceSlot(line, 1, items[2 * i + 1], slots);
            else tab.EmptyCell = AddEmptyCell(line, left);
        }
        
        for (int i = content.childCount - 1; i >= lineCount; i--)
            Retire(content.GetChild(i).gameObject);
        if (tab.Panel.gameObject.activeInHierarchy)
            LayoutRebuilder.MarkLayoutForRebuild(content);
    }

    private RectTransform PlaceSlot(Transform line, int column, Squishy item,
        Dictionary<Squishy, SquishySlot> slots)
    {
        if (!slots.TryGetValue(item, out SquishySlot slot))
        {
            slot = Instantiate(squishySlotPrefab, line, false).GetComponent<SquishySlot>();
            slot.name = $"Slot - {item.SquishyName}";
            slots.Add(item, slot);
            SaveSystem.TryGetState(catalogueIds[item], out bool locked, out bool favorite,
                out int quantity, out bool isNew);
            slot.Initialize(this, item, locked, favorite, quantity, isNew);
            slot.gameObject.SetActive(true);
        }
        Transform rect = slot.transform;
        if (rect.parent != line) rect.SetParent(line, false);
        if (rect.GetSiblingIndex() != column) rect.SetSiblingIndex(column);
        return (RectTransform)rect;
    }

    private static void Retire(GameObject obj)
    {
        obj.SetActive(false);
        obj.transform.SetParent(null, false);
        Destroy(obj);
    }

    public SquishySlot GetSlot(Squishy squishy)
    {
        InitializeCatalogue();

        if (squishy != null && slotsBySquishy.TryGetValue(squishy, out SquishySlot slot))
            return slot;

        return null;
    }

    public void SetLocked(Squishy squishy, bool locked)
    {
        if (TryGetId(squishy, out string id))
        {
            SaveSystem.TryGetState(id, out _, out bool favorit);
            SaveSystem.SetState(id, locked, favorit);
        }
    }

    public void UnlockSquishy(Squishy squishy)
    {
        SetLocked(squishy, false);
    }

    public void SetFavorit(Squishy squishy, bool value)
    {
        if (TryGetId(squishy, out string id))
        {
            SaveSystem.TryGetState(id, out bool locked, out _);
            if (!locked) SaveSystem.SetState(id, false, value);
        }
    }

    public void ReverseFavoritState(Squishy squishy)
    {
        if (TryGetId(squishy, out string id))
        {
            SaveSystem.TryGetState(id, out bool locked, out bool favorit);
            if (!locked) SaveSystem.SetState(id, false, !favorit);
        }
    }

    public void SetSquishyState(Squishy squishy, bool locked, bool isFavorit)
    {
        if (TryGetId(squishy, out string id))
            SaveSystem.SetState(id, locked, isFavorit);
    }

    public void SetCurrentPodiumToSquishy(Squishy squishy)
    {
        if (!TryGetId(squishy, out string id))
            return;

        SaveSystem.TryGetState(id, out bool locked, out _);

        if (locked)
        {
            Debug.LogWarning("catalogueManager : ce Squishy est verrouille", this);
            return;
        }

        if (squishy.SquishyPrefabCollection == null)
        {
            Debug.LogWarning($"catalogueManager : prefab manquant pour {squishy.SquishyName}", this);
            return;
        }

        SaveSystem.SetCurrentPodiumToSquishy(id);
    }
    
    public void RefreshOnglets()
    {
        if (!initialized) InitializeCatalogue();
        else RefreshExistingSlots();
    }

    public void RefreshCatalogue() => RefreshOnglets();

    [ContextMenu("Reset Catalogue Save")]
    public void ResetCatalogueSave()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("catalogueManager : lance le PlayMode pour réinitialiser la sauvegarde", this);
            return;
        }

        RegisterCatalogue();
        SaveSystem.ResetCatalogue(catalogueIds.Values);
        RefreshExistingSlots();
    }

    [ContextMenu("Log Save File Path")]
    public void LogSaveFilePath()
    {
        Debug.Log(SaveFilePath, this);
    }

    public bool SaveCatalogue()
    {
        RegisterCatalogue();
        return SaveSystem.Save();
    }

    private void RegisterCatalogue()
    {
        if (registered)
            return;

        registered = true;
        HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);

        foreach (CatalogueEntry entry in squishys)
        {
            if (entry == null || entry.Squishy == null || catalogueIds.ContainsKey(entry.Squishy))
                continue;

            string id = entry.Squishy.SaveId;

            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id))
            {
                Debug.LogError($"catalogueManager : identifiant absent ou duplique pour {entry.Squishy.SquishyName}", this);
                continue;
            }

            catalogueIds.Add(entry.Squishy, id);
            itemsByRarity.Add(entry.Squishy);
        }

        SaveSystem.EnsureItems(catalogueIds.Values);
    }

    private bool TryGetId(Squishy squishy, out string id)
    {
        RegisterCatalogue();
        id = null;

        if (squishy != null && catalogueIds.TryGetValue(squishy, out id))
            return true;

        Debug.LogWarning("catalogueManager : Squishy absent du catalogue ou identifiant invalide", this);
        return false;
    }

    private void RefreshExistingSlots()
    {
        if (tokenTexts != null && tokenTexts.Count != 0)
            CatalogueText.Set(tokenTexts, SaveSystem.CurrentToken.ToString());

        if (initialized) SyncSlotsAndFavorit();
    }

    private void SyncSlotsAndFavorit()
    {
        
        bool membershipChanged = false;
        favoriteItems.Clear();
        foreach (Squishy item in itemsByRarity)
        {
            SaveSystem.TryGetState(catalogueIds[item], out bool locked, out bool favorite,
                out int quantity, out bool isNew);
            if (slotsBySquishy.TryGetValue(item, out SquishySlot original))
                original.ApplyState(locked, favorite, quantity, isNew);

            bool hasCopy = favoriteSlots.TryGetValue(item, out SquishySlot copy);
            if (favorite && !locked && quantity > 0)
            {
                favoriteItems.Add(item);
                if (hasCopy) copy.ApplyState(locked, true, quantity, isNew);
                else membershipChanged = true;
            }
            else if (hasCopy)
            {
                favoriteSlots.Remove(item);
                Retire(copy.gameObject);
                membershipChanged = true;
            }
        }

        if (!membershipChanged) return;
        if (favoriteItems.Count == 0)
        {
            onglets.Remove(favoritOnglet);
            if (activeOnglet == favoritOnglet)
                SelectOnglet(onglets.Count > 0 ? onglets[0] : null);
            Retire(favoritOnglet.Button.gameObject);
            Retire(favoritOnglet.Panel.gameObject);
            favoritOnglet = null;
            PositionButtons();
            return;
        }

        if (favoritOnglet == null)
        {
            favoritOnglet = CreateOnglet(titreFavorit);
            onglets.Insert(0, favoritOnglet);
            favoritOnglet.Panel.SetAsFirstSibling();
            if (initialized) PositionButtons();
        }
        FillRows(favoritOnglet, favoriteItems, favoriteSlots);
    }

    internal bool CanUseSlot(SquishySlot slot)
    {
        if (slot == null || slot.Squishy == null || slot.IsLocked ||
            (sellMenu != null && sellMenu.IsOpen)) return false;
        
        return (slotsBySquishy.TryGetValue(slot.Squishy, out SquishySlot original) && original == slot)
            || (favoriteSlots.TryGetValue(slot.Squishy, out SquishySlot copy) && copy == slot);
    }

    public void OnSquishyIconTouchedInCollection(SquishySlot slot)
    {
        if (CanUseSlot(slot) && SaveSystem.SetGardenSquishy(slot.Squishy))
            onGardenSelected?.Invoke();
    }

    public void OnSquishyIconTouchedInPodium(SquishySlot slot)
    {
        if (CanUseSlot(slot)) SetCurrentPodiumToSquishy(slot.Squishy);
    }

    public void OpenSellMenu(SquishySlot slot)
    {
        if (CanUseSlot(slot) && sellMenu != null) sellMenu.Open(slot.Squishy);
    }

    private static GameObject AddEmptyCell(Transform parent, RectTransform reference)
    {
        GameObject cell = new GameObject("EmptySpace", typeof(RectTransform), typeof(LayoutElement));
        cell.layer = reference.gameObject.layer;
        RectTransform rect = (RectTransform)cell.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = reference.anchorMin;
        rect.anchorMax = reference.anchorMax;
        rect.pivot = reference.pivot;
        rect.sizeDelta = reference.sizeDelta;
        rect.localScale = reference.localScale;

        LayoutElement layout = cell.GetComponent<LayoutElement>();
        layout.minWidth = LayoutUtility.GetMinWidth(reference);
        layout.preferredWidth = LayoutUtility.GetPreferredWidth(reference);
        layout.flexibleWidth = LayoutUtility.GetFlexibleWidth(reference);
        layout.minHeight = LayoutUtility.GetMinHeight(reference);
        layout.preferredHeight = LayoutUtility.GetPreferredHeight(reference);
        layout.flexibleHeight = LayoutUtility.GetFlexibleHeight(reference);

        LayoutElement source = reference.GetComponent<LayoutElement>();
        if (source != null && source.enabled && !reference.gameObject.activeInHierarchy)
        {
            if (source.minWidth >= 0f) layout.minWidth = source.minWidth;
            if (source.minHeight >= 0f) layout.minHeight = source.minHeight;
            if (source.preferredWidth >= 0f) layout.preferredWidth = source.preferredWidth;
            if (source.preferredHeight >= 0f) layout.preferredHeight = source.preferredHeight;
            if (source.flexibleWidth >= 0f) layout.flexibleWidth = source.flexibleWidth;
            if (source.flexibleHeight >= 0f) layout.flexibleHeight = source.flexibleHeight;
        }

        if (layout.preferredWidth <= 0f && layout.flexibleWidth <= 0f)
            layout.preferredWidth = Mathf.Max(0f, reference.rect.width);
        if (layout.preferredHeight <= 0f && layout.flexibleHeight <= 0f)
            layout.preferredHeight = Mathf.Max(0f, reference.rect.height);
        return cell;
    }
}

internal static class CatalogueText
{
    internal static void Set(List<TMP_Text> targets, string value)
    {
        if (targets == null) return;
        for (int i = 0; i < targets.Count; i++)
        {
            TMP_Text target = targets[i];
            if (target != null && target.text != value) target.text = value;
        }
    }
}
