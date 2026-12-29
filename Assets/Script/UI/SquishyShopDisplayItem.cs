using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>À placer à la racine du prefab Display Squishy Container.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
public sealed class SquishyShopDisplayItem : MonoBehaviour
{
    [Header("Fiche du Squishy")]
    [SerializeField] private TMP_Text squishyNameText = null;
    [SerializeField] private TMP_Text dropRateText = null;
    [SerializeField] private Image squishyIcon = null;

    [Header("Rareté")]
    [Tooltip("Objet UI vide réservé aux icônes de rareté.")]
    [SerializeField] private GameObject spawnRarityLevel = null;
    [Tooltip("Prefab UI d'une seule icône de rareté.")]
    [SerializeField] private GameObject rarityLevelIconPrefab = null;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");
    private readonly GameObject[] icons = new GameObject[4];

    internal bool IsConfigured => squishyNameText != null && dropRateText != null &&
        squishyIcon != null && spawnRarityLevel != null && rarityLevelIconPrefab != null;

    // Le pourcentage fourni par la machine est déjà compris entre 0 et 100.
    internal void Bind(Squishy squishy, string displayName, double percentage)
    {
        squishyNameText.text = displayName;
        dropRateText.text = FormatPercentage(percentage);
        squishyIcon.sprite = squishy.iconUnlocked;
        squishyIcon.preserveAspect = true;
        squishyIcon.enabled = squishyIcon.sprite != null;
        ShowRarity(squishy.RarityLevel);
    }

    private static string FormatPercentage(double percentage)
    {
        if (percentage > 0d && percentage < 0.01d) return "< 0,01 %";
        if (percentage > 99.99d && percentage < 100d) return "> 99,99 %";
        return percentage.ToString("0.##", French) + " %";
    }

    private void ShowRarity(int level)
    {
        // Respecte le groupe configuré sur le prefab. Sinon, aligne les icônes au centre.
        if (icons[0] == null && !spawnRarityLevel.TryGetComponent<LayoutGroup>(out _))
        {
            var group = spawnRarityLevel.AddComponent<HorizontalLayoutGroup>();
            group.childAlignment = TextAnchor.MiddleCenter;
            group.childControlWidth = group.childControlHeight = false;
            group.childForceExpandWidth = group.childForceExpandHeight = false;
        }

        for (int i = 0; i < icons.Length; i++)
        {
            bool visible = i < level;
            if (visible && icons[i] == null)
                icons[i] = Instantiate(rarityLevelIconPrefab, spawnRarityLevel.transform, false);

            if (icons[i] != null && icons[i].activeSelf != visible)
                icons[i].SetActive(visible);
        }
    }
}
