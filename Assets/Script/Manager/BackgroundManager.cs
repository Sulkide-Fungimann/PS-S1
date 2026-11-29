using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class BackgroundManager : MonoBehaviour
{
    private static BackgroundManager _instance;

    public static BackgroundManager Instance
    {
        get { return _instance; }
    }


    [Serializable]
    public class BackgroundSettings
    {
        public int sceneIndex;
        public Color backgroundColor;
    }

    [Header("Zone image")] public int lenght = 4;
    public int width = 4;

    public GameObject backgroundPatternPrefabs;
    private Image patternImage;
    private float lenghtOffset;
    private float widthOffset;

    [Header("Background settings")] public List<BackgroundSettings> backgroundSettings;

    
    private List<Image> backgroundPatternImages = new List<Image>();

    private Color currentColor;

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            enabled = false;
            Destroy(gameObject);
            return;
        }
        else
        {
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

    }


    private void Start()
    {
        GenerateBackgroundPattern();
    }

    public void GenerateBackgroundPattern()
    {
        patternImage = backgroundPatternPrefabs.GetComponent<Image>();
        

        RectTransform prefabRect = patternImage.rectTransform;
        Vector2 patternSize = prefabRect.rect.size;
        Vector3 patternScale = prefabRect.localScale;
        
        widthOffset = patternSize.x * Mathf.Abs(patternScale.x);
        lenghtOffset = patternSize.y * Mathf.Abs(patternScale.y);

        for (int i = 0; i < lenght; i++)
        {
            float revert = i % 2 == 0 ? 1f : -1f;

            for (int j = 0; j < width; j++)
            {
                GameObject obj = Instantiate(backgroundPatternPrefabs, transform, false);

                RectTransform rect = obj.GetComponent<RectTransform>();
                
                Image img = obj.GetComponent<Image>();
                
                backgroundPatternImages.Add(img);

                rect.anchorMin = new Vector2(0.5f, 0.5f);
                rect.anchorMax = new Vector2(0.5f, 0.5f);


                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.sizeDelta = patternSize;
                rect.localRotation = Quaternion.identity;

                rect.localScale = new Vector3(patternScale.x, Mathf.Abs(patternScale.y) * revert, patternScale.z);

                rect.anchoredPosition3D = new Vector3(j * widthOffset, i * lenghtOffset, 0f);
            }
        }
    }


    public void ChangeBackgroundColor(int indexScene, float transistionTime)
    {

        
        Color newColor = backgroundSettings[indexScene].backgroundColor;
        
        foreach (Image pattern in backgroundPatternImages)
        {
    
            pattern.color = newColor;
        }
        
        currentColor = newColor;
    }
    
}