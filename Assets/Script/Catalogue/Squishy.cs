using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "Squishy", menuName = "Suika/Catalogue Item")]
public sealed class Squishy : ScriptableObject
{
    [SerializeField, HideInInspector] private string saveId;
    [InspectorName("Name")] public string SquishyName;
    public Sprite iconLocked;
    public Sprite iconUnlocked;

    [Header("Catalogue")]
    [Tooltip("Les séries sont classées par numéro croissant. L'ordre de la liste est conservé dans chaque série.")]
    public int SeriesId = 1;
    public Sprite SquishyBackground;
    public Sprite SquishyBackgroundLock;
    [Min(1), Tooltip("Jetons reçus pour un exemplaire vendu.")]
    public int squishyTokenValue = 1;

    [Header("Boutique")]
    [Range(1, 4)] public int RarityLevel = 1;
    [Range(0f, 100f), Tooltip("Taux de drop de 0 a 100, normalise selon la liste de la machine.")]
    public float DropRate = 1f;
    public GameObject SquishyPrefabCollection;
    public GameObject SquishyPrefabGarden;

    [System.Serializable]
    public sealed class VFXTimingEntry
    {
        [InspectorName("VXFPrefab")] public GameObject VXFPrefab;
        [Min(0f)] public float Timer;
    }

    [InspectorName("VFX Timing")]
    public List<VFXTimingEntry> VFXTiming = new List<VFXTimingEntry>();

    public string SaveId
    {
        get
        {
#if UNITY_EDITOR
            SynchronizeSaveId();
#endif
            return saveId;
        }
    }

    private void OnValidate()
    {
        squishyTokenValue = Mathf.Max(1, squishyTokenValue);
        RarityLevel = Mathf.Clamp(RarityLevel, 1, 4);
        if (float.IsNaN(DropRate) || float.IsInfinity(DropRate)) DropRate = 0f;
        DropRate = Mathf.Clamp(DropRate, 0f, 100f);
#if UNITY_EDITOR
        UnityEditor.EditorApplication.delayCall -= SynchronizeSaveId;
        UnityEditor.EditorApplication.delayCall += SynchronizeSaveId;
#endif
    }

#if UNITY_EDITOR
    private void SynchronizeSaveId()
    {
        if (this == null)
            return;

        string path = UnityEditor.AssetDatabase.GetAssetPath(this);

        if (string.IsNullOrEmpty(path))
            return;

        string id = UnityEditor.AssetDatabase.AssetPathToGUID(path);

        if (string.IsNullOrEmpty(id) || saveId == id)
            return;

        saveId = id;
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
