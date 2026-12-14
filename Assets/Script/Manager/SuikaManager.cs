using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Events;
using UnityEngine.UI;
using TMPro;

public class SuikaManager : MonoBehaviour
{
    private static SuikaManager _instance;
    // Les zones actives oublient les anciennes boules avant leur réutilisation.
    internal static event Action<SuikaManager> RoundResetting;
    private int _outScreenLayer = -1;
    public static SuikaManager Instance
    {
        get
        {
            return _instance;
        }
    }

    [Serializable]
    public class GatshaBallState
    {
        public GameObject ModelPrefab;
        [Min(0)] public int Score;
        [Min(0.001f)] public float Scale = 1f;
        [Min(0.001f)] public float Mass = 1f;
        public float Radius
        {
            get
            {
                return Scale / 2 ;
            }
        }
    }

    [Header("Score")]
    public const int MaxScore = 99999;
    [SerializeField, Range(0, MaxScore)] private int currentScore;
    public int CurrentScore => currentScore;

    [Min(0f)] public float DisplayedScoreSpeedToNewValue = 1f;
    [SerializeField] private string displayedScore = "Score : 00000";
    public string DisplayedScore => displayedScore;

    [Header("Score Scale Animation")]

    [Min(0f)] public float ScoreScaleIncrement = 0.2f;
    [Min(1f)] public float ScoreMaxScale = 1.8f;

    [Min(0.01f)] public float ScoreGrowDuration = 0.3f;
    [Min(0.01f)] public float ScoreShrinkDuration = 0.6f;
    [Min(0f)] public float ScoreShrinkDelay = 0.8f;

    private Vector3 _scoreBaseScale;
    private float _scoreScaleMultiplier = 1f;

    private Sequence _scoreScaleSequence;

    public GameObject canvasRefs;

    public GameObject addPointPrefabs;
    public GameObject addTokenRefs;
    public GameObject addScoreRefs;

    private int _displayedScoreValue;
    private int _scoreAnimationStart;
    private float _scoreAnimationElapsed;
    private float _scoreAnimationDuration;

    [Header("Tokens")]
    [Range(1, MaxScore)] public int BaseTokenStart = 1000;
    [Min(1f)] public float MultTokenStart = 2f;
    [Min(0)] public int MultTokenStep = 100;
    public Slider TokenSlider;

    [SerializeField, Min(0)] private int token;
    [SerializeField] private int currentTokenThreshold;
    [SerializeField] private int nextTokenThreshold;
    [SerializeField] private bool isTokenProgressComplete;

    public int Token => token;
    public int CurrentTokenThreshold => currentTokenThreshold;
    public int NextTokenThreshold => nextTokenThreshold;
    public bool IsTokenProgressComplete => isTokenProgressComplete;
    public float TokenProgress => isTokenProgressComplete ? 1f
        : Mathf.InverseLerp(currentTokenThreshold, nextTokenThreshold, currentScore);

    [Header("Game Over conditions")]
    [Space(25)]
    public bool UseGameTimer;
    [Min(0.01f)] public float GameDuration = 120f;
    public Slider TimerSlider;
    [SerializeField, Min(0f)] private float remainingGameTime;
    private float _initialGameDuration;

    [Serializable]
    public class CountdownAnimationSettings
    {
        [Min(0.01f)] public float FadeInDuration = 0.25f;
        [Min(0f)] public float HoldDuration = 0.5f;
        [Min(0.01f)] public float FadeOutDuration = 0.25f;
        [Min(1f)] public float InitialScaleMultiplier = 2f;
        [Range(0f, 1f)] public float FinalScaleMultiplier = 0f;
        public Ease AppearEase = Ease.OutQuad;
        public Ease DisappearEase = Ease.InQuad;

        public float Duration => Mathf.Max(0.01f, FadeInDuration)
            + Mathf.Max(0f, HoldDuration) + Mathf.Max(0.01f, FadeOutDuration);
    }

    [Header("animation start/restart")]
    [SerializeField, Tooltip("Lance StartGame et son decompte automatiquement au premier Start et apres reactivation.")]
    private bool startAutomatically = true;
    public bool AnimateStartRestart = true;
    [Min(0f), Tooltip("Attente en secondes avant le decompte d'une nouvelle partie. Aucune attente supplementaire apres une pause.")]
    public float InitialCountdownDelay = 0f;
    public GameObject CountdownRoot;
    public GameObject Go3;
    public GameObject Go2;
    public GameObject Go1;
    public GameObject GoStart;
    public CountdownAnimationSettings StartRestartAnimation = new CountdownAnimationSettings();

    [Header("animation end")]
    public bool AnimateEnd = true;
    public GameObject GoEnd;
    public CountdownAnimationSettings EndAnimation = new CountdownAnimationSettings();

    [Header("Résultats de la partie")]
    public RectTransform ResultsPopup;
    public RectTransform PointA;
    public RectTransform PointZ;
    public GameObject NewOne;
    public List<TMP_Text> ResultScoreTexts = new List<TMP_Text>();
    public List<TMP_Text> BestScoreTexts = new List<TMP_Text>();
    public List<TMP_Text> SavedTokenTexts = new List<TMP_Text>();
    public List<TMP_Text> EarnedTokenTexts = new List<TMP_Text>();
    [Min(0.01f)] public float PopupMoveDuration = 0.55f;
    [Min(0.01f)] public float TokenTransferDuration = 1.2f;

    private Sequence _resultsSequence;
    private int _tokensBeforeResult;
    private bool _resultsSaved;
    private bool _newRecord;

    public bool IsStartCountdownPlaying => _startCountdownSequence != null;
    public bool IsEnding => _isEnding;

    private sealed class CountdownVisual
    {
        public GameObject Target;
        public CanvasGroup Group;
        public Vector3 BaseScale;
    }

    private readonly Dictionary<GameObject, CountdownVisual> _countdownVisuals
        = new Dictionary<GameObject, CountdownVisual>(5);
    private Sequence _startCountdownSequence;
    private Sequence _endDigitSequence;
    private Sequence _endAnimationSequence;
    private CountdownVisual _endDigitVisual;
    private int _endDigitIndex = -1;
    private bool _pauseRequested;
    private bool _startPending;
    private bool _isEnding;
    private PhysicsManager _gamePhysics;
    private PhysicsManager _suspendedPhysics;
    private bool _physicsWasEnabled;
    private bool _spawningAfterCountdown;
    private bool _startRequested;
    private bool _resetRequested;

    [Header("Timer Animation")]
    public bool AnimateTimer = true;
    public RectTransform TimerShakeTarget;
    public Graphic TimerFlashTarget;
    [Min(0f)] public float TimerShakeMaxStrength = 6f;
    [Min(0.1f)] public float TimerShakeStartFrequency = 2f;
    [Min(0.1f)] public float TimerShakeEndFrequency = 12f;
    [Range(0f, 0.99f)] public float TimerFlashStartProgress = 0.75f;
    public Color TimerWarningColor = Color.red;
    [Min(0.1f)] public float TimerFlashStartFrequency = 1f;
    [Min(0.1f)] public float TimerFlashEndFrequency = 4f;

    private Sequence _timerShakeSequence;
    private Sequence _timerFlashSequence;
    private RectTransform _timerShakeRect;
    private Graphic _timerFlashGraphic;
    private Vector2 _timerBasePosition;
    private Color _timerBaseColor;
    private float _timerShakePhase;
    private float _timerShakeClock;
    private float _timerFlashClock;
    private float _timerShakeStrength;

    [Space (25)]
    public bool UseLifeSystem;
    public float RemainingGameTime => remainingGameTime;
    public float GameTimerProgress => _initialGameDuration > 0f
        ? Mathf.Clamp01(remainingGameTime / _initialGameDuration) : 0f;

    [Min(1)] public int PlayerMaxLife = 3;
    [SerializeField] private int playerCurrentLife;

    public int PlayerCurrentLife
    {
        get => playerCurrentLife;
        set => SetPlayerLife(value);
    }

    [Min(0.01f)] public float LifeRegenerationTimer = 10f;
    [Min(0f)] public float MultRegenerationTimer = 15f;
    [Min(0.01f)] public float MultRegenerationValue = 2f;
    [Min(0f)] public float TimerCooldown = 3f;

    [SerializeField, Range(0f, 1f)] private float regenerationProgress;
    [SerializeField] private float regenerationCooldownRemaining;
    [SerializeField] private float timeWithoutDamage;

    public float RegenerationProgress => regenerationProgress;
    public float RegenerationCooldownRemaining => regenerationCooldownRemaining;
    public float TimeWithoutDamage => timeWithoutDamage;
    public bool IsDefeated { get; private set; }
    public bool IsRegenerationBoosted => UseLifeSystem && timeWithoutDamage >= Mathf.Max(0f, MultRegenerationTimer);

    [Serializable] public class LifeEvent : UnityEvent<int> { }
    [Serializable] public class RegenerationEvent : UnityEvent<float> { }

    public List<GameObject> HeartUiByOrderList = new List<GameObject>();

    private Image[] _heartImages = Array.Empty<Image>();

    [Header("Gatsha Ball Settings")]
    public GatshaBallEntity BaseEntity;
    [SerializeField] private List<GatshaBallState> ballStates = new List<GatshaBallState>();

    public int LevelCount
    {
        get
        {
            if (ballStates == null)
            {
                return 0;
            }
            else
            {
                return ballStates.Count;
            }
        }
    }

    [Header("Gatsha Actions")]
    [SerializeField] private List<GatshaActions> gatshaActions = new List<GatshaActions>();
    [SerializeField] private Camera gameplayCamera;
    [SerializeField] private Transform ballParent;
    [SerializeField, Min(0f)] private float startDelay;

    [Header("Delai entre deux sequences")]
    [Min(0.01f)] public float NextActionTimer = 2f;
    [Min(0f)] public float NextActionDecrement = 0.1f;
    [Min(1)] public int NextActionEvery = 10;
    [Min(0)] public int NextActionLimit = 100;
    [SerializeField, Min(0.01f)] private float minimumNextActionTimer = 0.2f;

    [Header("Reutilisation des balles")]
    [SerializeField] private bool usePooling = true;
    [SerializeField, Min(0)] private int prewarmCount = 16;
    [SerializeField, Min(0)] private int maximumPooledBalls = 64;

    [Header("Etat de la partie (lecture pendant Play)")]
    [SerializeField] private long completedActions;
    [SerializeField] private float gameTime;
    [SerializeField] private float currentNextActionTimer;
    [SerializeField] private float actionCountdown;

    public long CompletedActions => completedActions;
    public float GameTime => gameTime;
    public float CurrentNextActionTimer => currentNextActionTimer;
    public bool IsGameRunning { get; private set; }
    public bool IsSpawning { get; private set; }
    public bool IsPaused { get; private set; }

    private GatshaActions _currentActions;
    private int _currentActionIndex;
    private bool _hasStarted;
    private bool _restartAfterReload;
    private Transform _poolRoot;
    private readonly Stack<GatshaBallEntity> _pool = new Stack<GatshaBallEntity>();
    private readonly List<GatshaBallEntity> _liveBalls = new List<GatshaBallEntity>(64);
    private readonly List<GatshaBallEntity> _retiredBalls = new List<GatshaBallEntity>(32);
    private readonly Plane[] _frustumPlanes = new Plane[6];

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            enabled = false;
            Destroy(gameObject);
            return;
        }

        _instance = this;
        _outScreenLayer = LayerMask.NameToLayer("OutScreenEntity");
        if (_outScreenLayer < 0)
            Debug.LogError("SuikaManager : le layer OutScreenEntity est introuvable.", this);

        if (ResultsPopup != null && (!ResultsPopup.gameObject.scene.IsValid() || transform.IsChildOf(ResultsPopup)))
        {
            Debug.LogError("SuikaManager : assigne un panneau de la scène qui ne contient pas le manager.", this);
            ResultsPopup = null;
        }
        HideResults();

        if (addScoreRefs != null)
            _scoreBaseScale = addScoreRefs.transform.localScale;

        ResetScore();

        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void Start()
    {
        _hasStarted = true;

        if (_startPending || IsGameRunning || IsDefeated) return;
        if (startAutomatically || _startRequested)
        {
            _startRequested = false;
            StartGame();
        }
        else
        {
            InitializeCountdownVisuals();
            ResetPlayerLife();
            ResetGameTimer();
            if (AnimateStartRestart)
                Debug.LogWarning("SuikaManager : Start Automatically est decoche. Appeler StartGame() pour lancer la partie et son decompte.", this);
        }
    }

    private void OnEnable()
    {
        if (_instance == this && _hasStarted && startAutomatically
            && !_startPending && !IsGameRunning && !IsDefeated)
            StartGame();
    }

    // Bouton « Rejouer » ou « Recommencer ». Seule la partie en cours est remise à zéro.
    public void ResetGame()
    {
        if (!isActiveAndEnabled) return;

        // StartGame conserve la demande si Unity n'a pas encore appelé Start().
        _resetRequested = true;
        StartGame();
    }

    public void StartGame()
    {
        if (!isActiveAndEnabled) return;

        if (!_hasStarted)
        {
            _startRequested = true;
            return;
        }

        // Une reprise après pause peut déjà avoir lancé un décompte.
        // Un reset explicite doit pouvoir l'interrompre et repartir à zéro.
        if (_startPending && !_pauseRequested && !_resetRequested) return;
        bool clearBoard = _resetRequested || IsDefeated;
        _resetRequested = false;
        StopGame();
        InitializeCountdownVisuals();

        // Inclut aussi les boules déjà recyclées juste avant la fin de partie.
        if (clearBoard) RoundResetting?.Invoke(this);

        // Recycle aussi les boules hors séquence, même avant la fin de la partie.
        for (int i = _liveBalls.Count - 1; i >= 0; i--)
        {
            GatshaBallEntity ball = _liveBalls[i];
            if (ball == null) _liveBalls.RemoveAt(i);
            else if (clearBoard || ball.IsActionBall) RecycleBall(ball);
        }

        // Ces valeurs ne servent qu'à l'affichage du résultat précédent.
        _tokensBeforeResult = 0;
        _resultsSaved = false;
        _newRecord = false;
        completedActions = 0;
        gameTime = 0f;
        ResetScore();
        IsDefeated = false;
        ResetPlayerLife();
        ResetGameTimer();
        UpdateNextActionTimer();
        actionCountdown = Mathf.Max(0f, startDelay);
        _startPending = true;
        _gamePhysics = PhysicsManager.Instance;

        if (gameplayCamera == null) gameplayCamera = Camera.main;
        if (BaseEntity == null || gameplayCamera == null || _gamePhysics == null)
        {
            StopSpawning("aucun Base Entity, une camera et un PhysicsManager avant StartGame");
        }
        else
        {
            PreparePool();
            _spawningAfterCountdown = true;
        }

        if (TimerSlider != null) TimerSlider.gameObject.SetActive(UseGameTimer);

        foreach (var heart in HeartUiByOrderList)
        {
            if (heart != null && heart.transform.parent != null)
                heart.transform.parent.gameObject.SetActive(UseLifeSystem);
        }

        BeginStartCountdown(InitialCountdownDelay);
    }

    public void StopGame()
    {
        CancelCountdownAnimations();
        HideResults();
        _pauseRequested = false;
        _startPending = false;
        _spawningAfterCountdown = false;
        _isEnding = false;
        ApplyPauseState(false);
        StopTimerAnimation();
        IsGameRunning = false;
        IsSpawning = false;
        _currentActions = null;
        _currentActionIndex = 0;
    }

    public void SetPause(bool value)
    {
        if (IsDefeated || _isEnding || !isActiveAndEnabled) return;
        if (value)
        {
            _pauseRequested = true;
            HoldGameplay();
            CancelCountdownAnimations();
            return;
        }

        if (!_pauseRequested) return;
        _pauseRequested = false;
        if (IsGameRunning || _startPending) BeginStartCountdown();
        else ApplyPauseState(false);
    }

    private void ApplyPauseState(bool value)
    {
        IsPaused = value;
        if (value) SuspendGameplayPhysics();
        else ReleaseGameplayPhysics();
        if (_scoreScaleSequence != null && _scoreScaleSequence.IsActive())
        {
            if (value) _scoreScaleSequence.Pause();
            else _scoreScaleSequence.Play();
        }
    }

    private void HoldGameplay()
    {
        if (IsGameRunning)
        {
            _spawningAfterCountdown = IsSpawning;
            _startPending = true;
        }
        IsGameRunning = false;
        IsSpawning = false;
        ApplyPauseState(true);
    }

    private void SuspendGameplayPhysics()
    {
        if (_gamePhysics == null) _gamePhysics = PhysicsManager.Instance;
        if (_gamePhysics == null) return;
        if (_suspendedPhysics != _gamePhysics)
        {
            ReleaseGameplayPhysics();
            _suspendedPhysics = _gamePhysics;
            _physicsWasEnabled = _gamePhysics.enabled;
        }

        _suspendedPhysics.SetPause(true);

        _suspendedPhysics.enabled = false;
    }

    private void ReleaseGameplayPhysics()
    {
        if (_suspendedPhysics != null)
        {
            _suspendedPhysics.SetPause(false);
            _suspendedPhysics.enabled = _physicsWasEnabled;
        }
        _suspendedPhysics = null;
    }

    private void InitializeCountdownVisuals()
    {
        GetCountdownVisual(Go3);
        GetCountdownVisual(Go2);
        GetCountdownVisual(Go1);
        GetCountdownVisual(GoStart);
        GetCountdownVisual(GoEnd);
        HideCountdownVisuals();
    }

    private CountdownVisual GetCountdownVisual(GameObject target)
    {
        if (target == null) return null;

        if (!target.scene.IsValid()) return null;
        if (_countdownVisuals.TryGetValue(target, out CountdownVisual visual)) return visual;
        if (target == gameObject || transform.IsChildOf(target.transform))
        {
            Debug.LogWarning("SuikaManager : un visuel de decompte ne doit pas contenir le manager.", target);
            return null;
        }

        CanvasGroup group = target.GetComponent<CanvasGroup>();
        if (group == null) group = target.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        visual = new CountdownVisual
        {
            Target = target,
            Group = group,
            BaseScale = target.transform.localScale
        };
        _countdownVisuals.Add(target, visual);
        return visual;
    }

    private void ShowCountdownVisual(CountdownVisual visual, float initialScale)
    {
        if (visual == null || visual.Target == null || visual.Group == null) return;
        if (CountdownRoot != null)
        {
            CountdownRoot.SetActive(true);
            CanvasGroup rootGroup = CountdownRoot.GetComponent<CanvasGroup>();
            if (rootGroup != null) rootGroup.alpha = 1f;
        }
        visual.Group.alpha = 0f;
        visual.Target.transform.localScale = visual.BaseScale * initialScale;
        visual.Target.SetActive(true);
        if (!visual.Target.activeInHierarchy)
            Debug.LogWarning("SuikaManager : " + visual.Target.name
                + " est cache par un parent desactive. Activer son conteneur ou renseigner Countdown Root.", visual.Target);
    }

    private static void HideCountdownVisual(CountdownVisual visual)
    {
        if (visual == null || visual.Target == null) return;
        if (visual.Group != null) visual.Group.alpha = 0f;
        visual.Target.transform.localScale = visual.BaseScale;
        visual.Target.SetActive(false);
    }

    private void HideCountdownVisuals()
    {
        foreach (CountdownVisual visual in _countdownVisuals.Values)
            HideCountdownVisual(visual);
    }

    private void AppendCountdownVisual(Sequence sequence, CountdownVisual visual,
        CountdownAnimationSettings settings, bool visibilityCallbacks = true)
    {
        if (visual == null || visual.Target == null || visual.Group == null)
        {
            sequence.AppendInterval(settings.Duration);
            return;
        }

        float fadeIn = Mathf.Max(0.01f, settings.FadeInDuration);
        float fadeOut = Mathf.Max(0.01f, settings.FadeOutDuration);
        float initialScale = Mathf.Max(1f, settings.InitialScaleMultiplier);
        Vector3 finalScale = visual.BaseScale * Mathf.Clamp01(settings.FinalScaleMultiplier);

        if (visibilityCallbacks)
            sequence.AppendCallback(() => ShowCountdownVisual(visual, initialScale));
        sequence.Append(visual.Target.transform.DOScale(visual.BaseScale, fadeIn)
            .From(visual.BaseScale * initialScale, false).SetEase(settings.AppearEase));
        sequence.Join(visual.Group.DOFade(1f, fadeIn).From(0f, false).SetEase(Ease.Linear));
        sequence.AppendInterval(Mathf.Max(0f, settings.HoldDuration));
        sequence.Append(visual.Target.transform.DOScale(finalScale, fadeOut)
            .From(visual.BaseScale, false).SetEase(settings.DisappearEase));
        sequence.Join(visual.Group.DOFade(0f, fadeOut).From(1f, false).SetEase(Ease.Linear));
        if (visibilityCallbacks)
            sequence.AppendCallback(() => HideCountdownVisual(visual));
    }

    private void BeginStartCountdown(float initialDelay = 0f)
    {
        HoldGameplay();
        CancelCountdownAnimations();
        initialDelay = IsPositiveFinite(initialDelay) ? initialDelay : 0f;
        if (!AnimateStartRestart && initialDelay <= 0f)
        {
            CompleteStartCountdown();
            return;
        }

        if (AnimateStartRestart && !ValidateStartCountdown())
        {
            _pauseRequested = true;
            return;
        }

        if (StartRestartAnimation == null) StartRestartAnimation = new CountdownAnimationSettings();
        Sequence sequence = DOTween.Sequence();
        _startCountdownSequence = sequence;
        sequence.SetUpdate(true).SetAutoKill(true).SetRecyclable(false).SetEase(Ease.Linear).Pause();

        if (initialDelay > 0f) sequence.AppendInterval(initialDelay);
        if (AnimateStartRestart)
        {
            AppendCountdownVisual(sequence, GetCountdownVisual(Go3), StartRestartAnimation);
            AppendCountdownVisual(sequence, GetCountdownVisual(Go2), StartRestartAnimation);
            AppendCountdownVisual(sequence, GetCountdownVisual(Go1), StartRestartAnimation);
            AppendCountdownVisual(sequence, GetCountdownVisual(GoStart), StartRestartAnimation);
        }
        sequence.OnComplete(() =>
        {
            if (_startCountdownSequence != sequence) return;
            _startCountdownSequence = null;
            CompleteStartCountdown();
        });
        sequence.Play();
    }

    private bool ValidateStartCountdown()
    {
        bool valid = ValidateCountdownObject(Go3, nameof(Go3))
            & ValidateCountdownObject(Go2, nameof(Go2))
            & ValidateCountdownObject(Go1, nameof(Go1))
            & ValidateCountdownObject(GoStart, nameof(GoStart));
        return valid;
    }

    private bool ValidateCountdownObject(GameObject target, string fieldName)
    {
        if (target == null)
        {
            Debug.LogError("SuikaManager : renseigner " + fieldName
                + " dans animation start/restart. La partie reste en attente.", this);
            return false;
        }
        if (!target.scene.IsValid())
        {
            Debug.LogError("SuikaManager : " + fieldName
                + " doit etre un objet UI de la Hierarchy, pas un prefab du Project.", this);
            return false;
        }
        if (GetCountdownVisual(target) == null) return false;
        if (target.GetComponentInParent<Canvas>(true) == null)
        {
            Debug.LogError("SuikaManager : placer " + fieldName + " sous un Canvas.", target);
            return false;
        }
        return true;
    }

    private void CompleteStartCountdown()
    {
        if (_pauseRequested || IsDefeated || !isActiveAndEnabled) return;
        _startPending = false;
        IsGameRunning = true;
        IsSpawning = _spawningAfterCountdown;
        _spawningAfterCountdown = false;
        ApplyPauseState(false);

        UpdateEndCountdown();
    }

    private void UpdateEndCountdown()
    {
        if (!AnimateEnd || !UseGameTimer || IsPaused || IsDefeated)
        {
            CancelEndDigit();
            return;
        }

        if (EndAnimation == null) EndAnimation = new CountdownAnimationSettings();
        float stepDuration = EndAnimation.Duration;
        float elapsed = stepDuration * 3f - remainingGameTime;
        if (elapsed < 0f || remainingGameTime <= 0f)
        {
            CancelEndDigit();
            return;
        }

        int index = Mathf.Clamp(Mathf.FloorToInt(elapsed / stepDuration), 0, 2);
        if (_endDigitIndex != index)
        {
            CancelEndDigit();
            _endDigitIndex = index;
            GameObject target = index == 0 ? Go3 : index == 1 ? Go2 : Go1;
            _endDigitVisual = GetCountdownVisual(target);
            if (_endDigitVisual != null)
            {
                ShowCountdownVisual(_endDigitVisual, Mathf.Max(1f, EndAnimation.InitialScaleMultiplier));
                _endDigitSequence = DOTween.Sequence();
                _endDigitSequence.SetAutoKill(false).SetRecyclable(false).SetEase(Ease.Linear).Pause();

                AppendCountdownVisual(_endDigitSequence, _endDigitVisual, EndAnimation, false);
            }
        }

        if (_endDigitSequence != null)
            _endDigitSequence.Goto(elapsed - index * stepDuration, false);
    }

    private void CancelEndDigit()
    {
        _endDigitSequence?.Kill();
        _endDigitSequence = null;
        HideCountdownVisual(_endDigitVisual);
        _endDigitVisual = null;
        _endDigitIndex = -1;
    }

    private void CancelCountdownAnimations()
    {
        _startCountdownSequence?.Kill();
        _startCountdownSequence = null;
        _endAnimationSequence?.Kill();
        _endAnimationSequence = null;
        CancelEndDigit();
        HideCountdownVisuals();
    }

    private void PlayEndAnimation()
    {
        CountdownVisual visual = AnimateEnd ? GetCountdownVisual(GoEnd) : null;
        if (visual == null)
        {
            TransitionToScore();
            return;
        }

        if (EndAnimation == null) EndAnimation = new CountdownAnimationSettings();
        _endAnimationSequence = DOTween.Sequence();
        _endAnimationSequence.SetUpdate(true).SetAutoKill(true).SetRecyclable(false).SetEase(Ease.Linear).Pause();
        AppendCountdownVisual(_endAnimationSequence, visual, EndAnimation);
        _endAnimationSequence.OnComplete(() =>
        {
            _endAnimationSequence = null;
            TransitionToScore();
        });
        _endAnimationSequence.Play();
    }

    public void TransitionToScore()
    {
        // Un ancien UnityEvent ne doit ni sauter Finish ! ni rejouer le transfert.
        if (!IsDefeated || !_isEnding || _endAnimationSequence != null || !isActiveAndEnabled) return;
        _isEnding = false;
        if (ResultsPopup == null)
        {
            Debug.LogError("SuikaManager : assigne Results Popup dans la scène de jeu.", this);
            return;
        }

        SetResultText(ResultScoreTexts, currentScore.ToString("D5"));
        SetResultText(BestScoreTexts, SaveSystem.BestScore.ToString("D5"));
        if (NewOne != null) NewOne.SetActive(_newRecord);
        DisplayResultTokens(0);

        // On utilise les pivots des repères, même si leurs ancres UI sont différentes.
        // Sans Point Z, on conserve la position définie dans le Canvas comme arrivée.
        Vector3 destination = PointZ != null ? PointZ.position : ResultsPopup.position;
        if (PointA != null) ResultsPopup.position = PointA.position;
        ResultsPopup.gameObject.SetActive(true);

        Sequence sequence = DOTween.Sequence();
        _resultsSequence = sequence;
        sequence.SetUpdate(true).SetAutoKill(true).SetRecyclable(false).SetEase(Ease.Linear).Pause();
        sequence.Append(ResultsPopup.DOMove(destination, Mathf.Max(0.01f, PopupMoveDuration))
            .SetEase(Ease.OutCubic));

        // Le crédit est déjà enregistré. Les deux compteurs suivent un seul entier.
        if (_resultsSaved && token > 0)
        {
            int transferred = 0;
            sequence.Append(DOTween.To(() => transferred, value =>
            {
                if (value == transferred) return;
                transferred = value;
                DisplayResultTokens(value);
            }, token, Mathf.Max(0.01f, TokenTransferDuration)).SetEase(Ease.Linear));
        }
        sequence.OnComplete(() => _resultsSequence = null);
        sequence.Play();
    }

    private static void SetResultText(List<TMP_Text> texts, string value)
    {
        foreach (TMP_Text label in texts)
            if (label != null) label.text = value;
    }

    private void DisplayResultTokens(int transferred)
    {
        int remaining = token - transferred;
        SetResultText(SavedTokenTexts, (_tokensBeforeResult + transferred).ToString("D3"));
        string gain = remaining > 0 ? "+" + remaining : "0";
        if (!_resultsSaved) gain += " (non enregistré)";
        foreach (TMP_Text label in EarnedTokenTexts)
        {
            if (label == null) continue;
            label.text = gain;
            label.gameObject.SetActive(remaining > 0 || !_resultsSaved);
        }
    }

    private void HideResults()
    {
        _resultsSequence?.Kill();
        _resultsSequence = null;
        if (ResultsPopup != null) ResultsPopup.gameObject.SetActive(false);
        if (NewOne != null) NewOne.SetActive(false);
    }

    private void Update()
    {
        if (IsPaused || _startPending || _startCountdownSequence != null) return;
        UpdateDisplayedScore(Time.unscaledDeltaTime);
        if (!IsGameRunning || Time.deltaTime <= 0f) return;
        gameTime += Time.deltaTime;
        UpdateGameTimer(Time.deltaTime);
        if (!IsGameRunning) return;
        UpdateLifeRegeneration(Time.deltaTime);
        if (!IsSpawning) return;

        actionCountdown -= Time.deltaTime;
        if (actionCountdown > 0f) return;

        if (_currentActions == null)
        {
            _currentActions = PickNextActions();
            if (_currentActions == null)
            {
                StopSpawning("Aucun GatshaActions disponible au compteur " + completedActions);
                return;
            }
            _currentActionIndex = 0;
            actionCountdown = GetActionDelay();
            if (!IsSpawning || actionCountdown > 0f) return;
        }

        if (!_currentActions.CanExecute(completedActions))
        {
            FinishSequence();
            return;
        }

        GatshaAction action = _currentActions.Actions[_currentActionIndex];
        if (!TryLaunchAction(action))
        {
            StopSpawning("Action " + (_currentActionIndex + 1) + " de " + _currentActions.name + " impossible ! verifier les reglage indiques dans la Consol");
            return;
        }

        completedActions++;
        UpdateNextActionTimer();
        _currentActionIndex++;
        if (_currentActionIndex >= _currentActions.Actions.Count || !_currentActions.CanExecute(completedActions))
            FinishSequence();
        else
            actionCountdown = GetActionDelay();
    }

    private void ResetGameTimer()
    {
        StopTimerAnimation();
        _initialGameDuration = IsPositiveFinite(GameDuration)
            ? Mathf.Max(0.01f, GameDuration) : 120f;
        remainingGameTime = _initialGameDuration;
        if (TimerSlider != null)
        {
            TimerSlider.gameObject.SetActive(UseGameTimer);
            TimerSlider.interactable = false;
            TimerSlider.wholeNumbers = false;
            TimerSlider.minValue = 0f;
            TimerSlider.maxValue = 1f;
        }
        RefreshTimerSlider();
    }

    private void UpdateGameTimer(float deltaTime)
    {
        if (!UseGameTimer || IsDefeated)
        {
            StopTimerAnimation();
            CancelEndDigit();
            return;
        }
        remainingGameTime = Mathf.Max(0f, remainingGameTime - deltaTime);
        RefreshTimerSlider();
        if (remainingGameTime <= 0f) EndGame();
        else
        {
            UpdateTimerAnimation(deltaTime);
            UpdateEndCountdown();
        }
    }

    public void RefreshTimerSlider()
    {
        if (TimerSlider != null)
            TimerSlider.SetValueWithoutNotify(GameTimerProgress);
    }

    private void UpdateTimerAnimation(float deltaTime)
    {
        if (!AnimateTimer || TimerSlider == null || !TimerSlider.gameObject.activeInHierarchy)
        {
            StopTimerAnimation();
            return;
        }

        if (_timerShakeSequence == null)
        {
            _timerShakeRect = TimerShakeTarget != null
                ? TimerShakeTarget : TimerSlider.transform as RectTransform;
            if (_timerShakeRect == null) return;
            _timerBasePosition = _timerShakeRect.anchoredPosition;
            _timerFlashGraphic = TimerFlashTarget;
            if (_timerFlashGraphic == null && TimerSlider.fillRect != null)
                _timerFlashGraphic = TimerSlider.fillRect.GetComponent<Graphic>();
            if (_timerFlashGraphic != null) _timerBaseColor = _timerFlashGraphic.color;

            _timerShakePhase = 0f;
            _timerShakeSequence = DOTween.Sequence();
            _timerShakeSequence.SetAutoKill(false).SetRecyclable(false).Pause();
            _timerShakeSequence.Append(DOTween.To(
                () => _timerShakePhase, ApplyTimerShake, 1f, 1f).SetEase(Ease.Linear));
            _timerShakeSequence.SetEase(Ease.Linear);
        }

        float elapsedProgress = 1f - GameTimerProgress;
        _timerShakeStrength = Mathf.Max(0f, TimerShakeMaxStrength) * elapsedProgress * elapsedProgress;
        float shakeHz = Mathf.Lerp(Mathf.Max(0.1f, TimerShakeStartFrequency),
            Mathf.Max(TimerShakeStartFrequency, TimerShakeEndFrequency), elapsedProgress);
        _timerShakeClock = Mathf.Repeat(_timerShakeClock + deltaTime * shakeHz, 1f);
        _timerShakeSequence.Goto(_timerShakeClock, false);

        float flashStart = Mathf.Clamp(TimerFlashStartProgress, 0f, 0.99f);
        if (elapsedProgress < flashStart || _timerFlashGraphic == null)
        {
            _timerFlashClock = 0f;
            if (_timerFlashGraphic != null) _timerFlashGraphic.color = _timerBaseColor;
            return;
        }

        if (_timerFlashSequence == null)
        {
            Color warningColor = TimerWarningColor;
            warningColor.a = _timerBaseColor.a;
            _timerFlashSequence = DOTween.Sequence();
            _timerFlashSequence.SetAutoKill(false).SetRecyclable(false).Pause();
            _timerFlashSequence.Append(_timerFlashGraphic.DOColor(warningColor, 0.5f)
                .SetEase(Ease.InOutSine));
            _timerFlashSequence.Append(_timerFlashGraphic.DOColor(_timerBaseColor, 0.5f)
                .SetEase(Ease.InOutSine));
            _timerFlashSequence.SetEase(Ease.Linear);
        }

        float urgency = Mathf.InverseLerp(flashStart, 1f, elapsedProgress);
        float flashHz = Mathf.Lerp(Mathf.Max(0.1f, TimerFlashStartFrequency),
            Mathf.Max(TimerFlashStartFrequency, TimerFlashEndFrequency), urgency);
        float flashDelta = Mathf.Min(deltaTime,
            Mathf.Max(0f, (elapsedProgress - flashStart) * _initialGameDuration));
        _timerFlashClock = Mathf.Repeat(_timerFlashClock + flashDelta * flashHz, 1f);
        _timerFlashSequence.Goto(_timerFlashClock, false);
    }

    private void ApplyTimerShake(float phase)
    {
        _timerShakePhase = phase;
        if (_timerShakeRect == null) return;
        float angle = phase * Mathf.PI * 2f;
        Vector2 offset = new Vector2(Mathf.Sin(angle), Mathf.Sin(angle * 2f) * 0.45f);
        _timerShakeRect.anchoredPosition = _timerBasePosition + offset * _timerShakeStrength;
    }

    private void StopTimerAnimation()
    {
        _timerShakeSequence?.Kill();
        _timerFlashSequence?.Kill();
        _timerShakeSequence = null;
        _timerFlashSequence = null;
        if (_timerShakeRect != null) _timerShakeRect.anchoredPosition = _timerBasePosition;
        if (_timerFlashGraphic != null) _timerFlashGraphic.color = _timerBaseColor;
        _timerShakeRect = null;
        _timerFlashGraphic = null;
        _timerShakeClock = 0f;
        _timerFlashClock = 0f;
        _timerShakePhase = 0f;
        _timerShakeStrength = 0f;
    }

    private void EndGame()
    {
        if (IsDefeated || _isEnding) return;
        IsDefeated = true;
        regenerationCooldownRemaining = 0f;
        regenerationProgress = 0f;
        StopGame();
        ApplyPauseState(true);

        // Une fusion à la dernière seconde peut avoir laissé le score du HUD en retard.
        _displayedScoreValue = currentScore;
        RefreshScoreText();
        _tokensBeforeResult = SaveSystem.CurrentToken;
        int previousBest = SaveSystem.BestScore;
        _resultsSaved = SaveSystem.SaveGameResults(currentScore, token);
        _newRecord = _resultsSaved && currentScore > previousBest;
        if (!_resultsSaved)
            Debug.LogError("SuikaManager : résultats non enregistrés, solde et record inchangés.", this);
        if (!IsDefeated || !isActiveAndEnabled) return;
        UpdateHeartUI();
        _isEnding = true;
        PlayEndAnimation();
    }

    public int[] GetBallCountsOnScreen()
    {
        int[] counts = new int[LevelCount];
        if (gameplayCamera == null) gameplayCamera = Camera.main;
        bool checkCamera = gameplayCamera != null;
        if (checkCamera)
            GeometryUtility.CalculateFrustumPlanes(gameplayCamera, _frustumPlanes);
        else
            Debug.LogWarning("SuikaManager : camera absente, comptage de toutes les balles actives.", this);

        foreach (GatshaBallEntity ball in _liveBalls)
        {
            if (ball == null || ball.IsInPool || !ball.gameObject.activeInHierarchy)
                continue;
            int index = ball.Level - 1;
            if (index < 0 || index >= counts.Length) continue;

            if (checkCamera)
            {
                GatshaBallState state = ballStates[index];
                if (state == null) continue;

                Bounds bounds = new Bounds(ball.transform.position, Vector3.one * state.Scale);
                if (!GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds)) continue;
            }

            counts[index]++;
        }
        return counts;
    }

    private void ResetScore()
    {
        currentScore = 0;
        _displayedScoreValue = 0;
        _scoreAnimationStart = 0;
        _scoreAnimationElapsed = 0f;
        _scoreAnimationDuration = 0f;
        _scoreScaleSequence?.Kill();
        _scoreScaleSequence = null;

        _scoreScaleMultiplier = 1f;

        if (addScoreRefs != null) addScoreRefs.transform.localScale = _scoreBaseScale;

        RefreshScoreText();
        ResetTokens();
    }

    private void AddScore(int points)
    {
        if (IsPaused || points <= 0 || currentScore >= MaxScore)
            return;

        currentScore += Mathf.Min(points, MaxScore - currentScore);

        UpdateTokensFromScore();

        _scoreAnimationStart = _displayedScoreValue;
        _scoreAnimationElapsed = 0f;
        _scoreAnimationDuration = DisplayedScoreSpeedToNewValue;

        if (!IsPositiveFinite(_scoreAnimationDuration))
        {
            _displayedScoreValue = currentScore;
            _scoreAnimationDuration = 0f;
            RefreshScoreText();
        }

        AnimateScoreScale();
    }

    private void ResetTokens()
    {
        token = 0;
        currentTokenThreshold = 0;
        nextTokenThreshold = Mathf.Clamp(BaseTokenStart, 1, MaxScore);
        isTokenProgressComplete = false;
        RefreshTokenSlider();
    }

    private void AnimateScoreScale()
    {
        if (addScoreRefs == null) return;

        _scoreScaleSequence?.Kill();

        _scoreScaleMultiplier = Mathf.Min(
            _scoreScaleMultiplier + ScoreScaleIncrement,
            ScoreMaxScale
        );

        Transform scoreTransform = addScoreRefs.transform;

        Vector3 targetScale = _scoreBaseScale * _scoreScaleMultiplier;

        _scoreScaleSequence = DOTween.Sequence();
        _scoreScaleSequence.SetUpdate(true);
        _scoreScaleSequence.SetLink(gameObject);

        _scoreScaleSequence.Append(
            scoreTransform
                .DOScale(targetScale, ScoreGrowDuration)
                .SetEase(Ease.OutElastic)
        );

        float delay = Mathf.Max(
            0f,
            _scoreAnimationDuration - ScoreGrowDuration
        ) + ScoreShrinkDelay;

        _scoreScaleSequence.AppendInterval(delay);

        _scoreScaleSequence.Append(
            DOTween.To(
                () => _scoreScaleMultiplier,
                value =>
                {
                    _scoreScaleMultiplier = value;

                    scoreTransform.localScale =
                        _scoreBaseScale * value;
                },
                1f,
                ScoreShrinkDuration
            ).SetEase(Ease.InOutSine)
        );
    }

    private void UpdateTokensFromScore()
    {
        while (!isTokenProgressComplete && currentScore >= nextTokenThreshold)
        {
            token++;

            // Le gain reste compté même si l'icône de tokens du HUD est absente.
            if (addTokenRefs != null)
            {
                Transform icon = addTokenRefs.transform;
                icon.DOKill();
                icon.localScale = Vector3.one;
                const float duration = 0.25f;
                const float yScale = 0.7f;
                float xzScale = 1f / Mathf.Sqrt(yScale);
                Sequence seq = DOTween.Sequence().SetTarget(icon);
                seq.Append(icon.DOScale(new Vector3(xzScale * 2f, yScale, xzScale), duration * 0.4f).SetEase(Ease.OutQuad));
                seq.Append(icon.DOScale(Vector3.one, duration * 0.6f).SetEase(Ease.OutElastic));
            }

            if (nextTokenThreshold == MaxScore)
            {
                isTokenProgressComplete = true;
                break;
            }

            currentTokenThreshold = nextTokenThreshold;
            nextTokenThreshold = CalculateNextTokenThreshold(currentTokenThreshold);

        }

        RefreshTokenSlider();
    }

    private int CalculateNextTokenThreshold(int previousThreshold)
    {
        double multiplier = IsPositiveFinite(MultTokenStart)
            ? Math.Max(1d, MultTokenStart) : 1d;
        double threshold = Math.Ceiling(
            previousThreshold * multiplier + Math.Max(0, MultTokenStep));

        return (int)Math.Min(MaxScore, Math.Max(previousThreshold + 1d, threshold));
    }

    public void RefreshTokenSlider()
    {
        if (TokenSlider == null) return;
        TokenSlider.interactable = false;
        TokenSlider.wholeNumbers = true;

        TokenSlider.minValue = 0f;
        TokenSlider.maxValue = nextTokenThreshold;
        TokenSlider.minValue = currentTokenThreshold;
        TokenSlider.SetValueWithoutNotify(currentScore);
    }

    [UnityEngine.Scripting.Preserve]
    public string GetTokenText()
    {
        return token.ToString();
    }

    public string GetCurrentScoreText()
    {
        return displayedScore;
    }

    private void UpdateDisplayedScore(float deltaTime)
    {
        if (_displayedScoreValue == currentScore || deltaTime <= 0f) return;

        _scoreAnimationElapsed += deltaTime;
        float progress = _scoreAnimationDuration > 0f
            ? Mathf.Clamp01(_scoreAnimationElapsed / _scoreAnimationDuration)
            : 1f;

        int nextValue = progress >= 1f
            ? currentScore
            : _scoreAnimationStart + Mathf.FloorToInt(
                (currentScore - _scoreAnimationStart) * progress);

        if (nextValue == _displayedScoreValue) return;
        _displayedScoreValue = nextValue;
        RefreshScoreText();
    }

    public void RefreshScoreText()
    {
        displayedScore = "Score : " + _displayedScoreValue.ToString("D5");
    }

    public void OnPlayerDamaged()
    {
        if (!UseLifeSystem || !IsGameRunning || IsDefeated) return;
        SetPlayerLife(playerCurrentLife - 1);
    }

    public void OnPlayerHeal()
    {
        if (!UseLifeSystem || !IsGameRunning || IsDefeated) return;
        SetPlayerLife(playerCurrentLife + 1);
    }

    private void ResetPlayerLife()
    {
        PlayerMaxLife = Mathf.Max(1, PlayerMaxLife);
        playerCurrentLife = PlayerMaxLife;
        regenerationProgress = 0f;
        regenerationCooldownRemaining = 0f;
        timeWithoutDamage = 0f;
        IsDefeated = false;
        RefreshHeartUIBindings();
    }

    private void SetPlayerLife(int value)
    {
        if (IsPaused || !UseLifeSystem || IsDefeated) return;
        value = Mathf.Clamp(value, 0, Mathf.Max(1, PlayerMaxLife));
        if (value == playerCurrentLife) return;

        bool lostLife = value < playerCurrentLife;
        playerCurrentLife = value;
        if (lostLife)
        {
            timeWithoutDamage = 0f;
            regenerationCooldownRemaining = Mathf.Max(0f, TimerCooldown);

        }

        bool defeated = playerCurrentLife == 0;
        if (defeated) EndGame();
        if (defeated || playerCurrentLife >= PlayerMaxLife) regenerationProgress = 0f;

        UpdateHeartUI();
    }

    private void UpdateLifeRegeneration(float deltaTime)
    {
        if (!UseLifeSystem || IsDefeated) return;

        float previousTimeWithoutDamage = timeWithoutDamage;
        timeWithoutDamage += deltaTime;

        float frozenTime = Mathf.Min(deltaTime, regenerationCooldownRemaining);
        regenerationCooldownRemaining = Mathf.Max(0f, regenerationCooldownRemaining - deltaTime);
        float activeTime = deltaTime - frozenTime;
        if (activeTime <= 0f || playerCurrentLife >= PlayerMaxLife) return;

        float normalTime = Mathf.Clamp(
            Mathf.Max(0f, MultRegenerationTimer) - (previousTimeWithoutDamage + frozenTime),
            0f, activeTime);
        float boostedTime = activeTime - normalTime;
        float progressToAdd = (normalTime + boostedTime * Mathf.Max(0.01f, MultRegenerationValue))
            / Mathf.Max(0.01f, LifeRegenerationTimer);

        while (progressToAdd > 0f && IsGameRunning && !IsDefeated && playerCurrentLife < PlayerMaxLife)
        {
            float needed = 1f - regenerationProgress;
            if (progressToAdd < needed)
            {
                regenerationProgress += progressToAdd;
                break;
            }

            progressToAdd -= needed;
            regenerationProgress = 0f;
            OnPlayerHeal();
            if (regenerationCooldownRemaining > 0f) break;
        }

        UpdateHeartUI();
    }

    public void RefreshHeartUIBindings()
    {
        int count = HeartUiByOrderList == null ? 0 : HeartUiByOrderList.Count;
        _heartImages = new Image[count];
        for (int i = 0; i < count; i++)
        {
            GameObject heart = HeartUiByOrderList[i];
            if (heart == null) continue;
            heart.SetActive(UseLifeSystem);
            Image heartImage = heart.GetComponent<Image>();
            _heartImages[i] = heartImage;
            if (heartImage == null)
            {
                Debug.LogWarning("Le coeur UI numero " + (i + 1) + " doit porter un composant Image", heart);
                continue;
            }
            heartImage.type = Image.Type.Filled;
            heartImage.fillMethod = Image.FillMethod.Horizontal;
            heartImage.fillOrigin = (int)Image.OriginHorizontal.Left;
        }
        UpdateHeartUI();
    }

    public float GetHeartFillAmount(int heartIndex)
    {
        if (!UseLifeSystem || heartIndex < 0 || heartIndex >= PlayerMaxLife) return 0f;
        if (heartIndex < playerCurrentLife) return 1f;
        if (heartIndex == playerCurrentLife && !IsDefeated) return regenerationProgress;
        return 0f;
    }

    private void UpdateHeartUI()
    {
        for (int i = 0; i < _heartImages.Length; i++)
        {
            Image heart = _heartImages[i];
            if (heart == null) continue;
            heart.fillAmount = GetHeartFillAmount(i);
        }
    }

    private GatshaActions PickNextActions()
    {
        GatshaActions selected = null;
        int eligibleCount = 0;
        if (gatshaActions == null) return null;
        for (int i = 0; i < gatshaActions.Count; i++)
        {
            GatshaActions candidate = gatshaActions[i];
            if (candidate == null || !candidate.CanExecute(completedActions)) continue;
            eligibleCount++;
            if (UnityEngine.Random.Range(0, eligibleCount) == 0) selected = candidate;
        }
        return selected;
    }

    private float GetActionDelay()
    {
        GatshaAction action = _currentActions.Actions[_currentActionIndex];
        if (action == null || action.DelayBefore == null)
        {
            StopSpawning("Une action ou son Delay Before est manquant dans " + _currentActions.name);
            return 0f;
        }
        return action.DelayBefore.Sample();
    }

    private void FinishSequence()
    {
        _currentActions = null;
        actionCountdown = currentNextActionTimer;
    }

    private void UpdateNextActionTimer()
    {
        currentNextActionTimer = GatshaLaunchUtility.GetNextDelay(NextActionTimer, minimumNextActionTimer, NextActionDecrement, NextActionEvery, NextActionLimit, completedActions);
    }

    private void StopSpawning(string reason)
    {
        IsSpawning = false;
        Debug.LogWarning(reason, this);
    }

    private bool TryLaunchAction(GatshaAction action)
    {
        if (action == null || action.InitialLevel == null || action.SpawnOffset == null || action.InertiaPoint == null)
            return false;

        PhysicsManager physics = PhysicsManager.Instance;
        if (physics == null) return false;
        if (gameplayCamera == null) gameplayCamera = Camera.main;
        int level = action.InitialLevel.Sample(LevelCount);
        if (!TryGetValidBallState(level, out GatshaBallState state)) return false;

        bool fromLeft = action.Side == GatshaSpawnSide.Left || (action.Side == GatshaSpawnSide.Random && UnityEngine.Random.Range(0, 2) == 0);
        float sideSign = fromLeft ? -1f : 1f;

        if (!GatshaLaunchUtility.TryGetSpawnPosition(gameplayCamera, _frustumPlanes, false, state.Radius, action.SpawnOffset.Sample(), out Vector3 start))
        {
            return false;
        }

        Vector2 apex = action.InertiaPoint.Sample();
        start.x *= sideSign;
        apex.x *= sideSign;

        if ((fromLeft ? apex.x <= start.x : apex.x >= start.x) || !GatshaLaunchUtility.TryGetLaunchVelocity(start, apex, physics.Gravity, physics.SubstepDeltaTime, out Vector3 velocity))
        {
            return false;
        }

        GatshaBallEntity ball = SpawnBall(level, start, ballParent);
        if (ball == null) return false;
        ball.IsActionBall = true;
        ball.Velocity = velocity;
        return true;
    }

    private void EnsurePoolRoot()
    {
        if (_poolRoot != null) return;
        GameObject root = new GameObject("Gatsha Ball Pool");
        root.SetActive(false);
        DontDestroyOnLoad(root);
        _poolRoot = root.transform;
    }

    private GatshaBallEntity CreateInactiveBall()
    {
        EnsurePoolRoot();
        GatshaBallEntity ball = Instantiate(BaseEntity, Vector3.zero, Quaternion.identity, _poolRoot);
        ball.gameObject.SetActive(false);
        return ball;
    }

    private void PreparePool()
    {
        if (!usePooling) return;
        // Réutilise les boules de la partie précédente sans recharger la scène.
        foreach (GatshaBallEntity retired in _retiredBalls)
        {
            if (retired != null) _pool.Push(retired);
        }
        _retiredBalls.Clear();
        int count = Mathf.Clamp(prewarmCount, 0, maximumPooledBalls);
        while (_pool.Count < count)
        {
            GatshaBallEntity ball = CreateInactiveBall();
            ball.IsInPool = true;
            _pool.Push(ball);
        }
    }

    private void ResetBallScreenState(GatshaBallEntity ball)
    {
        // Awake ne se rejoue pas quand la réserve fournit une ancienne boule.
        ball.IsContained = false;
        if (_outScreenLayer >= 0) ball.gameObject.layer = _outScreenLayer;
    }

    public void RecycleBall(GatshaBallEntity ball)
    {
        if (ball == null || ball.Owner != this || ball.IsInPool) return;
        ball.IsInPool = true;
        ball.SetMergePending(true);
        ball.Velocity = Vector3.zero;
        ball.gameObject.SetActive(false);
        ResetBallScreenState(ball);
        _liveBalls.Remove(ball);
        if (!usePooling || _pool.Count + _retiredBalls.Count >= maximumPooledBalls)
        {
            Destroy(ball.gameObject);
            return;
        }
        EnsurePoolRoot();
        ball.transform.SetParent(_poolRoot, true);
        _retiredBalls.Add(ball);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!_hasStarted || mode != LoadSceneMode.Single) return;
        StopGame();
        if (startAutomatically || _restartAfterReload) StartGame();
        _restartAfterReload = false;
    }

    private void OnDisable()
    {
        if (_instance == this) StopGame();
    }

    [Header("Debug")]
    public GameObject object1;
    public GameObject object2;

    public void ActivateObject1()
    {
        object1.SetActive(!object1.activeSelf);
    }

    public void ActivateObject2()
    {
        object2.SetActive(!object2.activeSelf);
    }

    public void ReloadCurrentScene()
    {
        _restartAfterReload = IsGameRunning || _startPending;
        StopGame();
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    public void QuitGame()
    {
        Application.Quit();
    }

    public void RegisterDebugObject1(GameObject gameObject)
    {
        object1 = gameObject;
    }

    public void RegisterDebugObject2(GameObject gameObject)
    {
        object2 = gameObject;
    }

    private void OnDestroy()
    {
        CancelCountdownAnimations();
        StopTimerAnimation();
        if (_instance != this) return;
        ReleaseGameplayPhysics();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (_poolRoot != null) Destroy(_poolRoot.gameObject);
        _instance = null;
    }

    public bool TryGetBallState(int level, out GatshaBallState state)
    {
        state = null;
        if (level < 1 || level > LevelCount) return false;
        state = ballStates[level - 1];
        return state != null;
    }

    internal bool TryGetValidBallState(int level, out GatshaBallState state)
    {
        if (!TryGetBallState(level, out state) || state.ModelPrefab == null || !IsPositiveFinite(state.Scale) || !IsPositiveFinite(state.Mass) || !IsPositiveFinite(state.Radius))
        {
            Debug.LogError("La gatshaBall de niveau " + level + " est invalide : verifier Model Prefab, Scale, Mass et Radius", this);
            return false;
        }

        return true;
    }

    private static bool IsPositiveFinite(float value)
    {
        return value > 0f && !float.IsInfinity(value);
    }

    public GatshaBallEntity SpawnBall(int level, Vector3 position, Transform parent)
    {
        if (IsPaused || _startPending || IsDefeated) return null;
        if (!TryGetValidBallState(level, out _)) return null;

        if (BaseEntity == null)
        {
            Debug.LogError("il faut renseigner Base Entity avec le GatshaBallEntity du prefab de base", this);
            return null;
        }

        GatshaBallEntity ball = null;
        if (usePooling)
            while (_pool.Count > 0 && ball == null) ball = _pool.Pop();
        if (ball == null) ball = CreateInactiveBall();
        GameObject instance = ball.gameObject;
        // Les composants doivent voir le bon layer dès leur réactivation.
        ResetBallScreenState(ball);
        if (!ball.Initialize(this, level))
        {
            instance.SetActive(false);
            Destroy(instance);
            return null;
        }

        ball.transform.SetParent(null, true); SceneManager.MoveGameObjectToScene(instance, parent != null ? parent.gameObject.scene : SceneManager.GetActiveScene());
        ball.transform.SetParent(parent, true);
        ball.transform.position = new Vector3(position.x, position.y, 0f);
        ball.transform.rotation = Quaternion.identity;
        ball.enabled = true;
        instance.SetActive(true);
        ball.Velocity = Vector3.zero;
        ball.SpawnedAt = Time.time;
        _liveBalls.Add(ball);

        return ball;
    }

    private void SpawnAddPointEffect(int score, Vector3 position)
    {
        if (score <= 0) return;

        if (addPointPrefabs == null || canvasRefs == null)
            return;

        GameObject scoreEffect = Instantiate(
            addPointPrefabs,
            position,
            Quaternion.identity,
            canvasRefs.transform
        );

        if (scoreEffect.TryGetComponent<AddPointText>(out var text))
        {
            text.Init(score);
        }
        else
        {
            Destroy(scoreEffect);
        }
    }

    public bool TryMerge(GatshaBallEntity first, GatshaBallEntity second, Vector3 contactPoint)
    {
        if (IsPaused || _startPending || IsDefeated) return false;
        if (first == null || second == null || first == second) return false;
        if (!first.CanMerge || !second.CanMerge) return false;
        if (first.Owner != this || second.Owner != this) return false;
        if (first.Level != second.Level || first.Level < 1 || first.Level > LevelCount) return false;

        if (!TryGetBallState(first.Level, out GatshaBallState sourceState)) return false;
        int mergeScore = sourceState.Score;
        int nextLevel = first.Level + 1;

        first.SetMergePending(true);
        second.SetMergePending(true);

        if (nextLevel <= LevelCount)
        {
            GatshaBallEntity merged = SpawnBall(nextLevel, contactPoint, first.gameObject.transform.parent);
            if (merged == null)
            {
                first.SetMergePending(false);
                second.SetMergePending(false);
                return false;
            }
            merged.IsActionBall = first.IsActionBall || second.IsActionBall;
            merged.IsContained = first.IsContained || second.IsContained;
            merged.Velocity = (first.Velocity * first.Mass + second.Velocity * second.Mass) / (first.Mass + second.Mass);

        }

        RecycleBall(first);
        RecycleBall(second);

        int previousScore = currentScore;

        AddScore(mergeScore);

        int earnedScore = currentScore - previousScore;

        SpawnAddPointEffect(earnedScore, contactPoint);

        return true;
    }
}
