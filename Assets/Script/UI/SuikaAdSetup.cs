#if UNITY_EDITOR
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Installation depuis le menu du composant SuikaManager, hors mode Play.</summary>
public static class SuikaAdSetup
{
    [MenuItem("CONTEXT/SuikaManager/Configurer la publicité de reprise")]
    private static void Configure(MenuCommand command)
    {
        SuikaManager game = command.context as SuikaManager;
        if (game == null || Application.isPlaying || !game.gameObject.scene.IsValid()
            || EditorUtility.IsPersistent(game) || game.ResultsPopup == null
            || game.ResultsPopup.gameObject.scene != game.gameObject.scene)
        {
            Debug.LogWarning("Ouvrir la scène hors mode Play et renseigner Results Popup sur SuikaManager.", game);
            return;
        }

        AdManager ads = game.Ads != null ? game.Ads : game.GetComponent<AdManager>();
        if (ads != null && (ads.gameObject.scene != game.gameObject.scene ||
            ads.transform.IsChildOf(game.ResultsPopup)))
        {
            Debug.LogWarning("Placer AdManager dans la scène, hors du panneau de résultats.", game);
            return;
        }

        Sprite disc = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        if (disc == null && (ads == null || ads.AdCanvas == null))
        {
            Debug.LogError("Sprite circulaire de Unity introuvable. Configurer le canvas manuellement.", game);
            return;
        }

        const string operation = "Configurer la publicité de reprise";
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName(operation);
        if (ads == null) ads = Undo.AddComponent<AdManager>(game.gameObject);
        Undo.RecordObject(game, operation);
        Undo.RecordObject(ads, operation);
        game.Ads = ads;

        // Un second appel garde les références, les visuels personnalisés et la liste des pubs.
        if (ads.AdCanvas == null)
        {
            GameObject canvas = CreateCanvas(ads, disc);
            Undo.RegisterCreatedObjectUndo(canvas, operation);
        }
        if (game.ContinueAdButton == null)
        {
            GameObject offer = CreateOffer(game);
            Undo.RegisterCreatedObjectUndo(offer, operation);
        }

        PrefabUtility.RecordPrefabInstancePropertyModifications(game);
        PrefabUtility.RecordPrefabInstancePropertyModifications(ads);
        EditorUtility.SetDirty(ads);
        EditorUtility.SetDirty(game);
        EditorSceneManager.MarkSceneDirty(game.gameObject.scene);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = ads.gameObject;
        Debug.Log("Publicité configurée. Ajouter les médias dans AdManager > Ads et ajuster ContinueAd dans Results Popup.", ads);
    }

    private static GameObject CreateCanvas(AdManager ads, Sprite disc)
    {
        GameObject root = new GameObject("AdCanvas", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster));
        SceneManager.MoveGameObjectToScene(root, ads.gameObject.scene);
        int layer = LayerMask.NameToLayer("UI");
        if (layer >= 0) root.layer = layer;
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32760;
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080f, 1920f);
        scaler.matchWidthOrHeight = 0.5f;
        ads.AdCanvas = canvas;

        // Le fond opaque intercepte aussi les touchers dans les bandes autour du média.
        RectTransform parent = (RectTransform)root.transform;
        Picture("Fond", parent, null, Color.black).raycastTarget = true;
        ads.AdImage = Picture("AdImage", parent, null, Color.white);
        ads.AdImage.preserveAspect = true;
        ads.AdVideo = Child("AdVideo", parent).gameObject.AddComponent<RawImage>();
        ads.AdVideo.raycastTarget = false;
        ads.AdVideo.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.FitInParent;
        ads.AdVideo.enabled = false;

        ads.SafeArea = Child("SafeArea", parent);
        Image target = Picture("Skip", ads.SafeArea, disc, new Color32(70, 83, 101, 255));
        target.raycastTarget = true;
        RectTransform buttonRect = target.rectTransform;
        buttonRect.anchorMin = buttonRect.anchorMax = buttonRect.pivot = Vector2.one;
        buttonRect.sizeDelta = new Vector2(152f, 152f);
        buttonRect.anchoredPosition = new Vector2(-32f, -32f);
        ads.SkipButton = target.gameObject.AddComponent<Button>();
        ads.SkipButton.targetGraphic = target;
        ads.SkipButton.transition = Selectable.Transition.None;
        ads.SkipButton.interactable = false;

        Image ring = Picture("SkipFill", buttonRect, disc, new Color32(91, 246, 184, 255));
        ring.type = Image.Type.Filled;
        ring.fillMethod = Image.FillMethod.Radial360;
        ring.fillOrigin = (int)Image.Origin360.Top;
        ring.fillClockwise = true;
        ring.fillAmount = 0f;
        ads.SkipFill = ring;
        Image center = Picture("Centre", buttonRect, disc, new Color32(20, 29, 43, 255));
        center.rectTransform.sizeDelta = new Vector2(-24f, -24f);
        ads.SkipLabel = Label(center.rectTransform, "Skip", 34f);
        ads.SkipLabel.rectTransform.sizeDelta = new Vector2(-20f, -18f);
        root.SetActive(false);
        return root;
    }

    private static GameObject CreateOffer(SuikaManager game)
    {
        Sprite panel = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        Image bg = Picture("ContinueAd", game.ResultsPopup, panel, new Color32(0, 105, 88, 255));
        if (panel != null) bg.type = Image.Type.Sliced;
        bg.raycastTarget = true;
        RectTransform rect = bg.rectTransform;
        rect.anchorMin = new Vector2(0.13f, 0.04f);
        rect.anchorMax = new Vector2(0.87f, 0.16f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        LayoutElement layout = bg.gameObject.AddComponent<LayoutElement>();
        layout.preferredHeight = 100f;
        layout.preferredWidth = 500f;
        game.ContinueAdButton = bg.gameObject.AddComponent<Button>();
        game.ContinueAdButton.targetGraphic = bg;
        game.ContinueAdLabel = Label(rect, $"Voir une pub  +{game.AdBonusSeconds:0.##} s", 42f);
        game.ContinueAdLabel.rectTransform.anchorMin = new Vector2(0.04f, 0.08f);
        game.ContinueAdLabel.rectTransform.anchorMax = new Vector2(0.96f, 0.92f);
        return bg.gameObject;
    }

    private static RectTransform Child(string name, RectTransform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static Image Picture(string name, RectTransform parent, Sprite sprite, Color color)
    {
        Image image = Child(name, parent).gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text Label(RectTransform parent, string value, float maxSize)
    {
        TextMeshProUGUI label = Child("Texte", parent).gameObject.AddComponent<TextMeshProUGUI>();
        label.text = value;
        label.color = Color.white;
        label.fontStyle = FontStyles.Bold;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = 8f;
        label.fontSizeMax = maxSize;
        label.raycastTarget = false;
        return label;
    }
}
#endif
