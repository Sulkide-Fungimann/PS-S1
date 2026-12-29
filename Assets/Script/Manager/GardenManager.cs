using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class GardenManager : MonoBehaviour
{
    
    [Header("Squishy settings")]
    public Transform SoftBodySpawnPoint;

    public Squishy currentSquishy;

    public List<Squishy> gardenCatalogue = new List<Squishy>();

    public bool IsFav;
    
    [Header("Ui")]
    public List<TMP_Text> squishyNameText = new List<TMP_Text>();
    public GameObject squishyRarityLevelPrefab;
    private List<GameObject> squishyRarityLevel = new List<GameObject>();
    public Transform rarityLevelContainer;
    
    public Image squishyFavoritImageButton;
    public Sprite favoriteSprite;
    public Sprite unfavoriteSprite;

    public GameObject hideObjectContainer;
    public Image hideObjectImage;
    public Sprite hideSprite;
    public Sprite unhideSprite;
    

    private void Start()
    {
        ImportSquishyFromSave();
        InitUiByData();
    }

    private void ImportSquishyFromSave()
    {
        currentSquishy = SaveSystem.GetGardenSquishy(gardenCatalogue);

        if (currentSquishy == null && !string.IsNullOrEmpty(SaveSystem.GardenSquishyId))
        {
            Debug.LogWarning("gardenManager : le Squishy sauvegarde est introuvable ", this);
        }
    }

    public void InitUiByData()
    {
        foreach (TMP_Text name in squishyNameText)
        {
            name.text = currentSquishy.SquishyName;
        }

        for (int i = 1; i <= currentSquishy.RarityLevel; i++)
        {
            Instantiate(squishyRarityLevelPrefab, rarityLevelContainer);
        }
        
        if (SaveSystem.TryGetState(currentSquishy.SaveId, out bool locked, out bool isFavorit))
        {
            if (isFavorit)
            {
                squishyFavoritImageButton.sprite =  favoriteSprite;
            }
            else
            {
                squishyFavoritImageButton.sprite = unfavoriteSprite;
            }
        }
        
        Instantiate(currentSquishy.SquishyPrefabGarden, SoftBodySpawnPoint.position, Quaternion.identity, SoftBodySpawnPoint);
    }
    
    public void OnFavClick()
    {
        if (SaveSystem.TryGetState(currentSquishy.SaveId, out bool locked, out bool isFavorit))
        {
            
            SaveSystem.SetState(currentSquishy.SaveId, locked,  !isFavorit);
        }
        
        if (SaveSystem.TryGetState(currentSquishy.SaveId, out bool uncheckedlocked, out bool uncheckedisFavorit))
        {
            if (uncheckedisFavorit)
            {
                squishyFavoritImageButton.sprite =  favoriteSprite;
                IsFav =  true;
            }
            else
            {
                squishyFavoritImageButton.sprite = unfavoriteSprite;
                IsFav = false;
            }
        }
    }

    public void HideUi()
    {
        hideObjectContainer.SetActive(!hideObjectContainer.activeSelf);
        
        if (!hideObjectContainer.activeSelf)
        {
            hideObjectImage.sprite = hideSprite;
        }
        else
        {
            hideObjectImage.sprite = unhideSprite;
        }
    }
}