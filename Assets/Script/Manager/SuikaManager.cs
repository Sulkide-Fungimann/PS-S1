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

    [Header("Tokens - paliers de score")]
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
    [SerializeField] private SuikaGameFonction suikaGameFonction;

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
    [SerializeField] private bool startAutomatically = true;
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
        
        if (addScoreRefs != null)
            _scoreBaseScale = addScoreRefs.transform.localScale;

        ResetScore();

        SceneManager.sceneLoaded += OnSceneLoaded;
    }  
    
    
    
    private void Start()
    {
        _hasStarted = true;
        if (startAutomatically) StartGame();
        else
        {
            ResetPlayerLife();
            ResetGameTimer();
        }
    }

    public void StartGame()
    {
        StopGame();
        for (int i = _liveBalls.Count - 1; i >= 0; i--)
        {
            if (_liveBalls[i] != null && _liveBalls[i].IsActionBall) RecycleBall(_liveBalls[i]);
        }

        completedActions = 0;
        gameTime = 0f;
        ResetScore();
        IsDefeated = false;
        ResetPlayerLife();
        ResetGameTimer();
        UpdateNextActionTimer();
        actionCountdown = Mathf.Max(0f, startDelay);
        IsGameRunning = true;

        if (gameplayCamera == null) gameplayCamera = Camera.main;
        if (BaseEntity == null || gameplayCamera == null || PhysicsManager.Instance == null)
        {
            StopSpawning("aucun Base Entity, une camera et un PhysicsManager avant StartGame");
            return;
        }

        PreparePool();
        IsSpawning = true;

        TimerSlider.gameObject.SetActive(UseGameTimer);

        foreach (var heart in HeartUiByOrderList)
        {
            heart.transform.parent.gameObject.SetActive(UseLifeSystem);
        }

    }

    public void StopGame()
    {
        IsGameRunning = false;
        IsSpawning = false;
        _currentActions = null;
        _currentActionIndex = 0;
    }
    
    public void SetPause(bool value)
    {
        IsPaused = value;

        if (_scoreScaleSequence != null && _scoreScaleSequence.IsActive())
        {
            if (value)
                _scoreScaleSequence.Pause();
            else
                _scoreScaleSequence.Play();
        }
    }

    private void Update()
    {
        if (IsPaused) return;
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
        if (!UseGameTimer || IsDefeated) return;
        remainingGameTime = Mathf.Max(0f, remainingGameTime - deltaTime);
        RefreshTimerSlider();
        if (remainingGameTime <= 0f) EndGame();
    }

    public void RefreshTimerSlider()
    {
        if (TimerSlider != null)
            TimerSlider.SetValueWithoutNotify(GameTimerProgress);
    }

    private void EndGame()
    {
        if (IsDefeated) return;
        IsDefeated = true;
        regenerationCooldownRemaining = 0f;
        regenerationProgress = 0f;
        StopGame();
        
        int[] ballCounts = GetBallCountsOnScreen();
        if (!SaveSystem.SaveGameResults(currentScore, token, ballCounts))
        {
            Debug.LogError("SuikaManager : resultats non sauvegardes, transition vers le loot annulee.", this);
            UpdateHeartUI();
            return;
        }
        UpdateHeartUI();
        TransitionToScore();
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
            
            transform.DOKill();
            transform.localScale = Vector3.one;

            float duration = 0.25f;
            float squashAmount = 0.3f;
            
            float yScale = 1f - squashAmount;
            float xzScale = 1f / Mathf.Sqrt(yScale);

            Sequence seq = DOTween.Sequence();
            seq.Append(addTokenRefs.transform.DOScale(new Vector3(xzScale*2, yScale, xzScale), duration * 0.4f).SetEase(Ease.OutQuad));
            seq.Append(addTokenRefs.transform.DOScale(Vector3.one, duration * 0.6f).SetEase(Ease.OutElastic));
            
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

    public void TransitionToScore()
    {
       suikaGameFonction.SwitchSceneTo();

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
        int count = Mathf.Clamp(prewarmCount, 0, maximumPooledBalls);
        while (_pool.Count < count)
        {
            GatshaBallEntity ball = CreateInactiveBall();
            ball.IsInPool = true;
            _pool.Push(ball);
        }
    }

    public void RecycleBall(GatshaBallEntity ball)
    {
        if (ball == null || ball.Owner != this || ball.IsInPool) return;
        ball.IsInPool = true;
        ball.SetMergePending(true);
        ball.Velocity = Vector3.zero;
        ball.gameObject.SetActive(false);
        _liveBalls.Remove(ball);
        if (!usePooling)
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
        StopGame();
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
        _restartAfterReload = IsGameRunning;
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
        if (_instance != this) return;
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
        if (IsPaused) return null;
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
        if (IsPaused || IsDefeated) return false;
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
