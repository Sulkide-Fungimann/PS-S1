using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

/// <summary>À placer sur le Content d'un Scroll View horizontal dédié à la machine.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter))]
public sealed class SquishyShopDisplay : MonoBehaviour
{
    [Header("Machine")]
    [SerializeField] private LootManager lootManager;

    [Header("Prefabs UI")]
    [Tooltip("Glisse ici le prefab UI complet. Le script cherche SquishyShopDisplayItem sur sa racine ou un enfant.")]
    [SerializeField] private GameObject displaySquishyContainer = null;
    [Tooltip("Racine UI vide, sans Layout Group. Sa largeur définit la largeur d'une colonne.")]
    [SerializeField] private RectTransform columnSquishyContainer = null;
    [Tooltip("Séparateur vertical entre deux colonnes.")]
    [SerializeField] private RectTransform barContainer = null;

    [Serializable]
    private sealed class FamilyOverride
    {
        public Squishy squishy = null;
        public string familyName = "";
    }

    [Header("Regroupement facultatif")]
    [Tooltip("Seulement si les variantes ont des noms différents. Par exemple, associe Souris dorée à Souris.")]
    [SerializeField] private List<FamilyOverride> familyOverrides = new List<FamilyOverride>();

    private const int Rows = 3;
    private const int Legendary = 4;
    private static readonly StringComparer FamilyComparer =
        StringComparer.Create(CultureInfo.GetCultureInfo("fr-FR"), true);
    private static readonly char[] Separators = { ' ', '_', '-', '.', '(' };

    private struct Entry
    {
        public Squishy Item;
        public string Name;
        public string Family;
        public int SourceIndex;
    }

    // On positionne le prefab entier, même si le composant est sur un enfant.
    private struct Card
    {
        public GameObject Root;
        public SquishyShopDisplayItem View;
    }

    // Une colonne et sa barre restent réutilisables à la réouverture de la boutique.
    private sealed class Column
    {
        public RectTransform Root;
        public RectTransform Bar;
        public readonly Entry[] Data = new Entry[Rows];
        public readonly Card[] Cards = new Card[Rows];
    }

    private readonly List<Column> columns = new List<Column>();
    private readonly List<Entry> entries = new List<Entry>();
    private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
    private readonly int[] nextColumn = new int[Rows];

    // Au premier ajout dans l'Inspector, prépare le Content du Scroll View.
    // Les réglages de défilement restent ensuite modifiables dans la scène.
    private void Reset()
    {
        var rect = (RectTransform)transform;
        var scroll = GetComponentInParent<ScrollRect>(true);
        if (scroll == null || scroll.content != rect) return;

        scroll.horizontal = true;
        scroll.vertical = false;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.sizeDelta = new Vector2(rect.sizeDelta.x, 0f);
        rect.anchoredPosition = Vector2.zero;
    }

    private void Awake()
    {
        // Les largeurs viennent des prefabs. La hauteur suit celle de la zone visible.
        var layout = GetComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = layout.childForceExpandWidth = false;
        layout.childControlHeight = layout.childForceExpandHeight = true;
        layout.reverseArrangement = false;

        var fitter = GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
    }

    private void OnEnable() => Refresh();

    public void SetLootManager(LootManager machine)
    {
        lootManager = machine;
        if (isActiveAndEnabled) Refresh();
    }

    [ContextMenu("Actualiser les Squishy en mode Play")]
    public void Refresh()
    {
        if (!Application.isPlaying) return;

        if (lootManager == null || displaySquishyContainer == null ||
            columnSquishyContainer == null || barContainer == null)
        {
            HideFrom(0);
            Debug.LogError("SquishyShopDisplay — Assigne le Loot Manager et les trois prefabs UI.", this);
            return;
        }
        if (!(displaySquishyContainer.transform is RectTransform))
        {
            HideFrom(0);
            Debug.LogError("Display Squishy Container doit être un prefab UI avec un RectTransform à la racine.", displaySquishyContainer);
            return;
        }

        var prefabView = displaySquishyContainer.GetComponentInChildren<SquishyShopDisplayItem>(true);
        if (prefabView == null)
        {
            HideFrom(0);
            Debug.LogError("Ajoute SquishyShopDisplayItem au prefab Display Squishy Container ou à l'un de ses enfants.", displaySquishyContainer);
            return;
        }
        if (!prefabView.IsConfigured)
        {
            HideFrom(0);
            Debug.LogError("Vérifie les deux textes TMP, l'image, le point de spawn et le prefab de rareté.", prefabView);
            return;
        }

        double total = ReadMachine();
        if (total <= 0d)
        {
            HideFrom(0);
            return;
        }

        entries.Sort(CompareEntries);
        int used = ArrangeColumns();
        for (int i = 0; i < used; i++)
            RenderColumn(columns[i], total);
        HideFrom(used);
    }

    private double ReadMachine()
    {
        entries.Clear();
        ids.Clear();
        double total = 0d;
        int legends = 0;
        List<Squishy> source = lootManager.allSquishies;
        int count = source == null ? 0 : source.Count;
        for (int i = 0; i < count; i++)
        {
            // Mêmes critères et même plafond que LootManager.BuildPool, dans l'ordre initial.
            Squishy item = source[i];
            if (item == null || !(item.DropRate > 0f) || float.IsInfinity(item.DropRate)) continue;
            string id = item.SaveId;
            if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) continue;

            if (item.RarityLevel < 1 || item.RarityLevel > Legendary)
            {
                Debug.LogError($"Rareté invalide pour {item.name}. La machine attend un niveau de 1 à 4.", item);
                return 0d;
            }

            string label = string.IsNullOrWhiteSpace(item.SquishyName) ? item.name : item.SquishyName.Trim();
            bool legendary = item.RarityLevel == Legendary;
            if (legendary) legends++;
            entries.Add(new Entry
            {
                Item = item,
                Name = label,
                Family = legendary ? label : GetFamily(item, label),
                SourceIndex = i
            });
            total += Mathf.Min(100f, item.DropRate);
        }

        if (entries.Count == 0)
            Debug.LogWarning("Aucun Squishy avec un SaveId valide et un DropRate positif sur cette machine.", lootManager);
        else if (legends != 1)
            Debug.LogWarning($"Cette machine contient {legends} Squishy(s) de rareté 4 disponibles. Un seul est prévu.", lootManager);
        return total;
    }

    private string GetFamily(Squishy item, string label)
    {
        foreach (var entry in familyOverrides)
            if (entry != null && entry.squishy == item && !string.IsNullOrWhiteSpace(entry.familyName))
                return entry.familyName.Trim();

        // « Souris », « Souris 2 », « Souris_2 » et « Souris (2) » partagent la même clé.
        // On conserve le nom complet sur la fiche et on ne retire que le niveau correspondant.
        int last = label.Length - 1;
        if (last > 0 && label[last] == ')') last--;
        if (last > 0 && label[last] == '0' + item.RarityLevel && !char.IsDigit(label[last - 1]))
        {
            string key = label.Substring(0, last).TrimEnd(Separators);
            if (key.Length > 0) return key;
        }
        return label;
    }

    private static int CompareEntries(Entry a, Entry b)
    {
        int order = (a.Item.RarityLevel == Legendary).CompareTo(b.Item.RarityLevel == Legendary);
        if (order != 0) return order;
        order = FamilyComparer.Compare(b.Family, a.Family); // Z vers A
        if (order != 0) return order;
        order = a.Item.RarityLevel.CompareTo(b.Item.RarityLevel);
        return order != 0 ? order : a.SourceIndex.CompareTo(b.SourceIndex);
    }

    private int ArrangeColumns()
    {
        int used = 0;
        string previous = null;
        foreach (Entry entry in entries)
        {
            bool legendary = entry.Item.RarityLevel == Legendary;
            if (legendary || !FamilyComparer.Equals(previous, entry.Family))
            {
                for (int i = 0; i < Rows; i++) nextColumn[i] = used;
                previous = entry.Family;
            }

            // Deux Squishy distincts de même famille et de même niveau restent visibles côte à côte.
            int row = legendary ? 1 : entry.Item.RarityLevel - 1;
            int index = nextColumn[row]++;
            if (index == used)
            {
                if (used == columns.Count) columns.Add(CreateColumn(used));
                Array.Clear(columns[used].Data, 0, Rows);
                used++;
            }
            columns[index].Data[row] = entry;
        }
        return used;
    }

    private Column CreateColumn(int index)
    {
        // La barre appartient à la colonne qui la suit. Aucune barre aux extrémités.
        var column = new Column();
        if (index > 0) column.Bar = Instantiate(barContainer, transform, false);
        column.Root = Instantiate(columnSquishyContainer, transform, false);
        return column;
    }

    private void RenderColumn(Column column, double total)
    {
        for (int row = 0; row < Rows; row++)
        {
            Entry entry = column.Data[row];
            var card = column.Cards[row];
            if (entry.Item == null)
            {
                if (card.Root != null) card.Root.SetActive(false);
                continue;
            }

            if (card.Root == null)
            {
                card.Root = Instantiate(displaySquishyContainer, column.Root, false);
                card.View = card.Root.GetComponentInChildren<SquishyShopDisplayItem>(true);
                column.Cards[row] = card;
                // Un tiers de hauteur par niveau. Une case absente ne décale jamais les autres.
                var rect = (RectTransform)card.Root.transform;
                rect.anchorMin = new Vector2(0f, (Rows - 1 - row) / (float)Rows);
                rect.anchorMax = new Vector2(1f, (Rows - row) / (float)Rows);
                rect.offsetMin = rect.offsetMax = Vector2.zero;
            }
            double percentage = 100d * Mathf.Min(100f, entry.Item.DropRate) / total;
            card.View.Bind(entry.Item, entry.Name, percentage);
            card.Root.SetActive(true);
        }
        column.Root.gameObject.SetActive(true);
        if (column.Bar != null) column.Bar.gameObject.SetActive(true);
    }

    private void HideFrom(int index)
    {
        for (int i = index; i < columns.Count; i++)
        {
            Column column = columns[i];
            column.Root.gameObject.SetActive(false);
            if (column.Bar != null) column.Bar.gameObject.SetActive(false);
            Array.Clear(column.Data, 0, Rows);
        }
    }
}
