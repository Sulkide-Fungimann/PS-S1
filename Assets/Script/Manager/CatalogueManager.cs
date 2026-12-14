using System;
using System.Collections.Generic;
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

    [SerializeField] private RectTransform content;
    [SerializeField] private GameObject linePrefab;
    [SerializeField] private GameObject squishySlotPrefab;
    [SerializeField] private List<CatalogueEntry> squishys = new List<CatalogueEntry>();
    [SerializeField] private string lockedName = "???";
    [SerializeField] private Sprite favorit;
    [SerializeField] private Sprite notFavorit;

    [Header("Vente et collection")]
    [SerializeField] private SquishySellMenu sellMenu;
    [SerializeField] private List<TMP_Text> tokenTexts = new List<TMP_Text>();
    [Tooltip("Appelé après le choix du jardin. Laisser vide si le bouton gère déjà le changement de scène.")]
    [SerializeField] private UnityEvent onGardenSelected = new UnityEvent();

    internal bool HasSellMenu => sellMenu != null;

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
        if (initialized)
            return;

        RegisterCatalogue();

        if (content == null || linePrefab == null || squishySlotPrefab == null)
        {
            Debug.LogError("catalogueManager : renseigne Content, Line Prefab et Squishy Slot Prefab", this);
            return;
        }

        if (linePrefab.GetComponent<RectTransform>() == null
            || linePrefab.GetComponent<HorizontalLayoutGroup>() == null)
        {
            Debug.LogError("catalogueManager : Line Prefab doit avoir un RectTransform et un HorizontalLayoutGroup sur sa racine", this);
            return;
        }

        if (squishySlotPrefab.GetComponent<RectTransform>() == null
            || squishySlotPrefab.GetComponent<SquishySlot>() == null)
        {
            Debug.LogError("catalogueManager : Squishy Slot Prefab doit avoir un RectTransform et un SquishySlot sur sa racine", this);
            return;
        }

        if (linePrefab.transform.childCount != 0)
        {
            Debug.LogError("catalogueManager : Line Prefab doit etre vide, sans slots enfants", this);
            return;
        }

        if (content.childCount != 0)
        {
            Debug.LogError("catalogueManager : Content doit etre vide avant la generation", this);
            return;
        }

        initialized = true;
        // La liste sérialisée reste intacte. Une seule fiche par SaveId, même en cas de doublon.
        var series = new SortedDictionary<int, List<Squishy>>();
        var added = new HashSet<Squishy>();
        foreach (CatalogueEntry entry in squishys)
        {
            Squishy item = entry?.Squishy;
            if (item == null || !catalogueIds.ContainsKey(item) || !added.Add(item)) continue;
            if (!series.TryGetValue(item.SeriesId, out List<Squishy> group))
            {
                group = new List<Squishy>();
                series.Add(item.SeriesId, group);
            }
            group.Add(item);
        }

        int lineNumber = 0;
        RectTransform reference = null;
        foreach (List<Squishy> group in series.Values)
        {
            // Le séparateur n'existe qu'entre deux séries effectivement présentes.
            if (reference != null)
            {
                Transform gap = CreateLine(++lineNumber);
                AddEmptyCell(gap, reference);
                AddEmptyCell(gap, reference);
            }

            for (int i = 0; i < group.Count; i += 2)
            {
                Transform line = CreateLine(++lineNumber);
                reference = CreateSlot(line, group[i]);
                if (i + 1 < group.Count) CreateSlot(line, group[i + 1]);
                else AddEmptyCell(line, reference);
            }
        }

        LayoutRebuilder.MarkLayoutForRebuild(content);
    }

    private Transform CreateLine(int number)
    {
        GameObject line = Instantiate(linePrefab, content, false);
        line.name = $"Line {number}";
        line.SetActive(true);
        return line.transform;
    }

    private RectTransform CreateSlot(Transform line, Squishy item)
    {
        var slot = Instantiate(squishySlotPrefab, line, false).GetComponent<SquishySlot>();
        slot.name = $"Slot - {item.SquishyName}";
        slotsBySquishy.Add(item, slot);
        SaveSystem.TryGetState(catalogueIds[item], out bool locked, out bool favorite,
            out int quantity, out bool isNew);
        slot.Initialize(this, item, locked, favorite, quantity, isNew);
        slot.gameObject.SetActive(true);
        return (RectTransform)slot.transform;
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

    public void RefreshCatalogue()
    {
        InitializeCatalogue();
        RefreshExistingSlots();
    }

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

        foreach (KeyValuePair<Squishy, SquishySlot> entry in slotsBySquishy)
        {
            if (entry.Value == null || !catalogueIds.TryGetValue(entry.Key, out string id))
                continue;

            SaveSystem.TryGetState(id, out bool locked, out bool favorite, out int quantity, out bool isNew);
            entry.Value.ApplyState(locked, favorite, quantity, isNew);
        }
    }

    internal bool CanUseSlot(SquishySlot slot)
    {
        return slot != null && slot.Squishy != null && !slot.IsLocked
            && slotsBySquishy.TryGetValue(slot.Squishy, out SquishySlot registeredSlot)
            && registeredSlot == slot && (sellMenu == null || !sellMenu.IsOpen);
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

    private static void AddEmptyCell(Transform parent, RectTransform reference)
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
        // Certains prefabs n'ont qu'une taille fixe sur le RectTransform.
        if (layout.preferredWidth <= 0f && layout.flexibleWidth <= 0f)
            layout.preferredWidth = Mathf.Max(0f, reference.rect.width);
        if (layout.preferredHeight <= 0f && layout.flexibleHeight <= 0f)
            layout.preferredHeight = Mathf.Max(0f, reference.rect.height);
    }
}

// Les textes de face et leurs ombres partagent la même chaîne.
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
