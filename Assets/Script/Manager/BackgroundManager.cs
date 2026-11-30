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

    private Color currentColor = Color.white;
    private Color transitionStartColor;
    private Color transitionTargetColor;
    private float transitionDuration;
    private float transitionElapsed;
    private bool isTransitioning;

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
            if (backgroundPatternPrefabs != null &&
                backgroundPatternPrefabs.TryGetComponent(out Image initialImage))
            {
                currentColor = initialImage.color;
            }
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
                
                img.color = currentColor;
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
        if (backgroundSettings == null || indexScene < 0 || indexScene >= backgroundSettings.Count || backgroundSettings[indexScene] == null)
        {
            return;
        }


        transitionStartColor = currentColor;
        transitionTargetColor = backgroundSettings[indexScene].backgroundColor;
        transitionDuration = transistionTime;
        transitionElapsed = 0f;

        isTransitioning = transitionDuration > 0f;
        if (!isTransitioning)
            ApplyColor(transitionTargetColor);
    }

    private void Update()
    {
        if (!isTransitioning)
            return;
        
        transitionElapsed += Time.unscaledDeltaTime;
        float progress = Mathf.Clamp01(transitionElapsed / transitionDuration);
        float smoothProgress = Mathf.SmoothStep(0f, 1f, progress);

        ApplyColor(Color.Lerp(transitionStartColor, transitionTargetColor, smoothProgress));

        if (progress >= 1f)
            isTransitioning = false;
    }

    private void ApplyColor(Color color)
    {
        currentColor = color;
        foreach (Image pattern in backgroundPatternImages)
        {
            if (pattern != null)
                pattern.color = color;
        }
    }
}
