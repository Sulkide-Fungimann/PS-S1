using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

/// <summary>Affiche une publicité locale. SuikaManager décide du droit à la reprise.</summary>
[DisallowMultipleComponent]
public sealed class AdManager : MonoBehaviour
{
    [Serializable]
    public sealed class Ad
    {
        [Tooltip("Renseigner une image OU une vidéo, jamais les deux.")]
        public Sprite Image;
        public VideoClip Video;
        [Min(0.1f), Tooltip("Secondes de visionnage avant de pouvoir reprendre.")]
        public float SkipAfterSeconds = 5f;
    }

    [Header("Publicités locales")]
    public List<Ad> Ads = new List<Ad>();
    [Tooltip("Si décoché, il faut toucher Skip après le remplissage du cercle.")]
    public bool AutoReturn = true;

    [Header("Canvas plein écran indépendant du jeu")]
    public Canvas AdCanvas;
    public Image AdImage;
    public RawImage AdVideo;
    public Button SkipButton;
    public Image SkipFill;
    [Tooltip("Facultatif. Indique les secondes restantes dans le bouton.")]
    public TMP_Text SkipLabel;
    [Tooltip("Facultatif. Parent du bouton, directement sous le Canvas, en dehors des encoches.")]
    public RectTransform SafeArea;

    private const float VideoTimeout = 12f;
    private Action<bool> _onClosed;
    private VideoPlayer _player;
    private bool _isVideo;
    private bool _paused;
    private bool _focused = true;
    private bool _ignoreNextDelta;
    private float _elapsed;
    private float _delay;
    private float _waitingForVideo;
    private double _lastVideoTime;
    private int _displayedSeconds;
    private Rect _lastSafeArea;
    private Vector2Int _lastScreenSize;

    public bool IsShowing => _onClosed != null;

    public bool CanShow
    {
        get
        {
            if (!isActiveAndEnabled || IsShowing || Ads == null || !HasValidCanvas()) return false;
            foreach (Ad ad in Ads)
                if (IsPlayable(ad)) return true;
            return false;
        }
    }

    private bool HasValidCanvas()
    {
        return AdCanvas != null && AdCanvas.gameObject.scene.IsValid()
            && !transform.IsChildOf(AdCanvas.transform)
            && SkipButton != null && SkipButton.transform.IsChildOf(AdCanvas.transform)
            && SkipFill != null && SkipFill.sprite != null && SkipFill.transform.IsChildOf(AdCanvas.transform);
    }

    private bool IsPlayable(Ad ad)
    {
        if (ad == null || !(ad.SkipAfterSeconds > 0f) || float.IsInfinity(ad.SkipAfterSeconds))
            return false;
        if ((ad.Image != null) == (ad.Video != null)) return false;
        Graphic target = ad.Image != null ? (Graphic)AdImage : AdVideo;
        return target != null && target.transform.IsChildOf(AdCanvas.transform);
    }

    private void Awake()
    {
        if (AdCanvas != null && AdCanvas.gameObject.scene.IsValid() && !transform.IsChildOf(AdCanvas.transform))
            AdCanvas.gameObject.SetActive(false);

        if (Ads == null || Ads.Count == 0) return;
        if (!HasValidCanvas())
        {
            Debug.LogWarning("[AdManager] Vérifier AdCanvas, Skip Button et le sprite de Skip Fill.", this);
            return;
        }
        for (int i = 0; i < Ads.Count; i++)
            if (!IsPlayable(Ads[i]))
                Debug.LogWarning($"[AdManager] Pub {i} ignorée. Vérifier le média unique, son affichage et le délai.", this);
    }

    internal bool TryShow(Action<bool> onClosed)
    {
        if (onClosed == null || !CanShow) return false;

        // Tirage uniforme parmi les entrées utilisables, sans liste temporaire.
        Ad selected = null;
        int count = 0;
        foreach (Ad ad in Ads)
        {
            if (!IsPlayable(ad)) continue;
            count++;
            if (UnityEngine.Random.Range(0, count) == 0) selected = ad;
        }
        if (selected == null) return false;

        _onClosed = onClosed;
        _delay = selected.SkipAfterSeconds;
        _elapsed = 0f;
        _displayedSeconds = -1;
        _isVideo = selected.Video != null;
        _waitingForVideo = 0f;
        _lastVideoTime = -1d;
        _ignoreNextDelta = true;

        SkipButton.interactable = false;
        SkipButton.onClick.AddListener(Skip);
        SkipFill.type = Image.Type.Filled;
        SkipFill.fillMethod = Image.FillMethod.Radial360;
        SkipFill.fillOrigin = (int)Image.Origin360.Top;
        SkipFill.fillClockwise = true;
        SkipFill.fillAmount = 0f;
        if (SkipLabel != null) SkipLabel.text = "...";

        if (AdImage != null)
        {
            AdImage.gameObject.SetActive(!_isVideo);
            AdImage.sprite = selected.Image;
            AdImage.preserveAspect = true;
        }
        if (AdVideo != null)
        {
            AdVideo.gameObject.SetActive(_isVideo);
            AdVideo.enabled = false;
            AdVideo.texture = null;
        }

        AdCanvas.gameObject.SetActive(true);
        ApplySafeArea(true);
        if (!AdCanvas.isActiveAndEnabled || !SkipButton.isActiveAndEnabled ||
            (_isVideo ? !AdVideo.gameObject.activeInHierarchy : !AdImage.isActiveAndEnabled))
        {
            Abort("Le Canvas, le média ou le bouton Skip est désactivé.");
            return true;
        }

        if (!_isVideo)
        {
            RefreshProgress();
            return true;
        }

        // La texture décodée est directement affichée dans le RawImage.
        // Pas de RenderTexture supplémentaire ni de copie CPU par image.
        if (_player == null)
        {
            _player = AdCanvas.gameObject.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.source = VideoSource.VideoClip;
            _player.audioOutputMode = VideoAudioOutputMode.Direct;
            _player.timeUpdateMode = VideoTimeUpdateMode.UnscaledGameTime;
            _player.isLooping = true; // Respecter le délai même pour un clip court.
        }
        _player.clip = selected.Video;
        _player.errorReceived += OnVideoError;
        _player.Play();
        return true;
    }

    private void Update()
    {
        if (!IsShowing || _paused || !_focused) return;
        if (AdCanvas == null || !AdCanvas.isActiveAndEnabled || SkipButton == null ||
            !SkipButton.isActiveAndEnabled || SkipFill == null)
        {
            Abort("L'interface de la publicité a été interrompue.");
            return;
        }

        ApplySafeArea(false);
        if (_elapsed >= _delay) return; // Mode manuel, en attente du clic.
        float dt = _ignoreNextDelta ? 0f : Time.unscaledDeltaTime;
        _ignoreNextDelta = false;

        if (_isVideo)
        {
            if (!AdvanceVideo(dt)) return;
        }
        else
        {
            if (AdImage == null || !AdImage.isActiveAndEnabled || AdImage.sprite == null)
            {
                Abort("L'image de la publicité est indisponible.");
                return;
            }
            _elapsed += dt;
        }

        RefreshProgress();
        if (AutoReturn && _elapsed >= _delay) Skip();
    }

    private bool AdvanceVideo(float dt)
    {
        if (_player == null || AdVideo == null || !AdVideo.gameObject.activeInHierarchy)
        {
            Abort("Le lecteur vidéo est indisponible.");
            return false;
        }

        // Le chargement, l'absence de première image et un décodage bloqué ne rapportent rien.
        _waitingForVideo += dt;
        double now = _player.time;
        if (!_player.isPrepared || !_player.isPlaying || _player.frame < 0 || _player.texture == null ||
            !(now >= 0d) || double.IsInfinity(now) || now == _lastVideoTime)
        {
            if (_waitingForVideo >= VideoTimeout) Abort("Délai de lecture vidéo dépassé.");
            return false;
        }

        _waitingForVideo = 0f;
        if (AdVideo.texture != _player.texture)
        {
            Texture frame = _player.texture;
            AdVideo.texture = frame;
            AspectRatioFitter fitter = AdVideo.GetComponent<AspectRatioFitter>();
            if (fitter == null) fitter = AdVideo.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = (float)frame.width / Mathf.Max(1, frame.height);
            AdVideo.enabled = true;
        }

        // Avancer selon le temps du média, y compris au retour au début d'un clip en boucle.
        if (_lastVideoTime >= 0d)
        {
            double advance = now - _lastVideoTime;
            if (advance < 0d) advance += _player.length;
            if (advance > 0d && !double.IsInfinity(advance)) _elapsed += (float)advance;
        }
        _lastVideoTime = now;
        return true;
    }

    private void RefreshProgress()
    {
        SkipFill.fillAmount = Mathf.Clamp01(_elapsed / _delay);
        int seconds = Mathf.CeilToInt(Mathf.Max(0f, _delay - _elapsed));
        if (_displayedSeconds == seconds) return;
        _displayedSeconds = seconds;
        SkipButton.interactable = _elapsed >= _delay;
        if (SkipLabel != null)
            SkipLabel.text = seconds > 0 ? $"Skip\n{seconds}" : "Skip";
    }

    public void Skip()
    {
        // Même un appel direct depuis un UnityEvent ne peut pas anticiper la récompense.
        if (IsShowing && _focused && !_paused && _elapsed >= _delay) Close(true);
    }

    private void ApplySafeArea(bool force)
    {
        if (SafeArea == null) return;
        Rect area = Screen.safeArea;
        Vector2Int size = new Vector2Int(Screen.width, Screen.height);
        if (size.x <= 0 || size.y <= 0 || area.width <= 0f || area.height <= 0f) return;
        if (!force && area == _lastSafeArea && size == _lastScreenSize) return;
        _lastSafeArea = area;
        _lastScreenSize = size;
        SafeArea.anchorMin = new Vector2(area.xMin / size.x, area.yMin / size.y);
        SafeArea.anchorMax = new Vector2(area.xMax / size.x, area.yMax / size.y);
        SafeArea.offsetMin = SafeArea.offsetMax = Vector2.zero;
    }

    private void OnApplicationPause(bool paused)
    {
        _paused = paused;
        UpdateVisibility();
    }

    private void OnApplicationFocus(bool focused)
    {
        _focused = focused;
        UpdateVisibility();
    }

    private void UpdateVisibility()
    {
        if (!IsShowing) return;
        // Ne pas comptabiliser l'intervalle passé en arrière-plan sur mobile.
        _ignoreNextDelta = true;
        _lastVideoTime = -1d;
        if (!_isVideo || _player == null) return;
        if (_paused || !_focused) _player.Pause();
        else if (!_player.isPlaying) _player.Play();
    }

    private void OnVideoError(VideoPlayer source, string message)
    {
        if (_isVideo && source == _player) Abort(message);
    }

    private void Abort(string reason)
    {
        Debug.LogWarning("[AdManager] " + reason, this);
        Close(false);
    }

    // Supprimer le rappel lors d'un arrêt ou d'un reset pour ne pas relancer l'ancienne partie.
    internal void Cancel() => Close(false, false);

    private void OnDisable() => Close(false);

    private void Close(bool earned, bool notify = true)
    {
        if (!IsShowing) return;
        Action<bool> callback = _onClosed;
        _onClosed = null;
        if (SkipButton != null)
        {
            SkipButton.onClick.RemoveListener(Skip);
            SkipButton.interactable = false;
        }
        if (AdImage != null) AdImage.sprite = null;
        if (AdVideo != null) AdVideo.texture = null;
        if (_isVideo && _player != null)
        {
            _player.errorReceived -= OnVideoError;
            _player.Stop();
            _player.clip = null;
        }
        _isVideo = false;
        if (AdCanvas != null) AdCanvas.gameObject.SetActive(false);
        if (notify) callback(earned);
    }
}
