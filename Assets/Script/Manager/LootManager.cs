using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.Serialization;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class LootManager : MonoBehaviour
{
    public enum ShopPhase
    {
        Idle, Inserting, Crank, Dropping,
        AwaitZoom, Zooming, AwaitReveal, Revealing, Reveal
    }

    [Header("Machine")]
    [Min(1)] public int drawPrice = 1;
    public List<Squishy> allSquishies = new List<Squishy>();
    [Tooltip("Objet à tourner directement après la dernière pièce. Le Drop se lance au dernier tour.")]
    public LootCrank crank;

    [Header("Boutons (On Click laissé vide)")]
    public Button buyButton;
    public Button zoomButton;
    public Button revealButton;
    public Button rerollButton;
    public Button finishButton;
    [Tooltip("Si décoché, Reroll prépare la capsule et attend un clic sur Reveal.")]
    public bool autoRevealOnReroll = true;
    public Color disabledRerollColor = new Color(0.52f, 0.52f, 0.52f, 0.85f);

    [Header("Capsules par rareté (une seule instance par tirage)")]
    [FormerlySerializedAs("ballCointainer")] public Transform ballContainer;
    public List<GameObject> rarity1Balls = new List<GameObject>();
    public List<GameObject> rarity2Balls = new List<GameObject>();
    public List<GameObject> rarity3Balls = new List<GameObject>();
    public List<GameObject> rarity4Balls = new List<GameObject>();

    [Header("Animator de la machine • chemins complets des états")]
    public Animator animator;
    [FormerlySerializedAs("insertionLayer"), Min(0)] public int animationLayer;
    public string idleStateName = "Base Layer.Idle";
    public string insertionStateName = "Base Layer.InsertToken";
    public string dropStateName = "Base Layer.BallDrop";
    public string zoomStateName = "Base Layer.Zoom";
    [FormerlySerializedAs("insertionTimeout"), Min(1f)] public float animationTimeout = 30f;
    public bool useUnscaledAnimationTime = true;
    [Range(0.15f, 0.6f)] public float doubleTapWindow = 0.32f;

    [Header("UI")]
    [Tooltip("Message affiché uniquement après une tentative d'achat sans assez de jetons.")]
    public GameObject noLootContainer;
    public GameObject revealContainer;
    public List<TMP_Text> tokenTexts = new List<TMP_Text>();
    public List<TMP_Text> priceTexts = new List<TMP_Text>();
    public List<TMP_Text> insertedTokensTexts = new List<TMP_Text>();
    public List<TMP_Text> ownedCountTexts = new List<TMP_Text>();
    public List<TMP_Text> errorTexts = new List<TMP_Text>();
    public List<TMP_Text> squishyName = new List<TMP_Text>();
    public Image squishyIcon;
    public GameObject rarityPrefab;
    public Transform rarityContainer;

    [Header("Retour visuel en cas de solde insuffisant")]
    public bool animateInsufficientTokens = true;
    public Color insufficientColor = Color.red;
    [Min(0.05f)] public float flashDuration = 0.12f;
    [Min(1)] public int flashCount = 3;
    [Min(0f)] public float shakeStrength = 8f;

    [Header("Événements facultatifs • effets visuels et sonores uniquement")]
    public UnityEvent onTokenInserted = new UnityEvent();
    public UnityEvent onReveal = new UnityEvent();
    public UnityEvent onReturnedToStart = new UnityEvent();

    public ShopPhase Phase { get; private set; }

    public int CurrentStep => Phase switch
    {
        ShopPhase.Idle or ShopPhase.Inserting => 1,
        ShopPhase.Crank or ShopPhase.Dropping => 2,
        ShopPhase.AwaitZoom or ShopPhase.Zooming => 3,
        ShopPhase.AwaitReveal or ShopPhase.Revealing => 4,
        ShopPhase.Reveal => 5,
        _ => throw new InvalidOperationException("Phase de boutique inconnue.")
    };

    public Squishy selectedSquishy { get; private set; }
    public int currentToken => SaveSystem.CurrentToken;
    public int InsertedTokens { get; private set; }

    private readonly LootDoubleTap doubleTap = new LootDoubleTap();
    private readonly List<Squishy> candidates = new List<Squishy>();
    private readonly HashSet<string> candidateIds = new HashSet<string>(StringComparer.Ordinal);
    private readonly List<GameObject> rarityIcons = new List<GameObject>(4);
    private readonly List<Feedback> feedbacks = new List<Feedback>();
    private readonly Button[] buttons = new Button[5];
    private int activePrice, phaseFrame, animationHash;
    private float deadline;
    private bool purchasing, showInsufficient;
    private GameObject chosenBall, spawnedBall;
    private static readonly int StartAnimationReveal = Animator.StringToHash("StartAnimationReveal");
    private Animator ballAnimator;
    private int closedStateHash, revealStateHash;
    private int nextVfxIndex = -1;
    private double lastVfxTime;
    private bool unscaledVfx;

    private double VfxTime => unscaledVfx ? Time.unscaledTimeAsDouble : Time.timeAsDouble;

    private sealed class Feedback
    {
        public TMP_Text Text;
        public Color Color;
        public Vector2 Position;
        public Sequence Tween;
    }

    private void OnEnable()
    {
        EnhancedTouchSupport.Enable();
        SaveSystem.EnsureLoaded();
        SaveSystem.Changed += OnSaveChanged;
        if (buyButton != null) buyButton.onClick.AddListener(Buy);
        if (zoomButton != null) zoomButton.onClick.AddListener(Zoom);
        if (revealButton != null) revealButton.onClick.AddListener(Reveal);
        if (finishButton != null) finishButton.onClick.AddListener(Quit);
        if (rerollButton != null)
        {
            rerollButton.onClick.AddListener(Reroll);
            ColorBlock colors = rerollButton.colors;
            colors.disabledColor = disabledRerollColor;
            rerollButton.colors = colors;
            rerollButton.transition = Selectable.Transition.ColorTint;
        }
        if (crank != null) crank.Completed += OnCrankCompleted;
        ResetMachine();
    }

    private void OnDisable()
    {
        EnhancedTouchSupport.Disable();
        SaveSystem.Changed -= OnSaveChanged;
        if (buyButton != null) buyButton.onClick.RemoveListener(Buy);
        if (zoomButton != null) zoomButton.onClick.RemoveListener(Zoom);
        if (revealButton != null) revealButton.onClick.RemoveListener(Reveal);
        if (rerollButton != null) rerollButton.onClick.RemoveListener(Reroll);
        if (finishButton != null) finishButton.onClick.RemoveListener(Quit);
        if (crank != null)
        {
            crank.Completed -= OnCrankCompleted;
            crank.SetInteractable(false);
        }
        StopFeedback();
        ClearBall();
        doubleTap.Reset();
    }

    private void OnApplicationFocus(bool focused) { if (!focused) doubleTap.Reset(); }
    private void OnApplicationPause(bool paused) { if (paused) doubleTap.Reset(); }
    private void OnSaveChanged() { if (!purchasing) RefreshUI(); }

    private bool CanPress(ShopPhase expected) =>
        isActiveAndEnabled && !purchasing && Phase == expected && Time.frameCount != phaseFrame;

    private void Enter(ShopPhase next)
    {
        Phase = next;
        phaseFrame = Time.frameCount;
        doubleTap.Reset();

        if (crank != null)
        {
            if (next == ShopPhase.Crank) crank.ResetCrank(true);
            else crank.SetInteractable(false);
        }
        RefreshUI();
    }

    public void Buy()
    {
        if (CanPress(ShopPhase.Idle)) Purchase(false);
    }

    public void Reroll()
    {
        if (CanPress(ShopPhase.Reveal)) Purchase(true);
    }

    private void Purchase(bool reroll)
    {
        if (!SaveSystem.IsSaveAvailable)
        {
            ShowError("Sauvegarde illisible. Le fichier a été conservé et aucun achat n'a été effectué.");
            return;
        }
        if (currentToken < drawPrice)
        {
            if (!reroll) ShowInsufficientTokens();
            else RefreshUI();
            return;
        }

        if (!ValidateSetup() || !BuildPool(out double total)) return;
        Squishy picked = PickSquishy(total);
        GameObject prefab = PickBall(BallsFor(picked.RarityLevel));
        int price = drawPrice;

        purchasing = true;
        try
        {
            if (!SaveSystem.TryPurchaseShopDraw(picked, price))
            {
                ShowError("Achat refusé. Vérifie la sauvegarde et le solde de jetons.");
                return;
            }
            if (!isActiveAndEnabled) return;
            if (useUnscaledAnimationTime) animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            selectedSquishy = picked;
            chosenBall = prefab;
            activePrice = price;
            InsertedTokens = reroll ? price : 0;
            showInsufficient = false;
            StopFeedback();
            ClearBall();
            SetTexts(errorTexts, "");
            crank.ResetCrank(false);

            if (!reroll)
            {
                PlayStage(ShopPhase.Inserting, insertionStateName);
                return;
            }

            SamplePose(zoomStateName, 1f);
            SpawnBall();
            if (autoRevealOnReroll) BeginReveal();
            else Enter(ShopPhase.AwaitReveal);
        }
        finally { purchasing = false; }
    }

    private void OnCrankCompleted()
    {
        if (crank != null && crank.IsComplete) BeginDrop();
    }

    private void BeginDrop()
    {
        if (!isActiveAndEnabled || Phase != ShopPhase.Crank) return;
        SpawnBall();
        PlayStage(ShopPhase.Dropping, dropStateName);
    }

    public void Zoom()
    {
        if (CanPress(ShopPhase.AwaitZoom)) PlayStage(ShopPhase.Zooming, zoomStateName);
    }

    public void Reveal()
    {
        if (CanPress(ShopPhase.AwaitReveal)) BeginReveal();
    }

    private void BeginReveal()
    {
        Enter(ShopPhase.Revealing);
        deadline = Time.unscaledTime + Mathf.Max(1f, animationTimeout);
        if (spawnedBall == null || !spawnedBall.TryGetComponent(out ballAnimator) ||
            ballAnimator.runtimeAnimatorController == null)
        {
            SkipBrokenAnimation("Animator ou contrôleur absent sur la capsule.");
            return;
        }

        if (useUnscaledAnimationTime) ballAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
        ballAnimator.enabled = true;
        if (!ballAnimator.isActiveAndEnabled || ballAnimator.layerCount == 0 || !HasRevealBool())
        {
            SkipBrokenAnimation("Vérifie la capsule et le bool StartAnimationReveal de son Animator.");
            return;
        }

        ballAnimator.Update(0f);
        closedStateHash = ballAnimator.GetCurrentAnimatorStateInfo(0).fullPathHash;
        revealStateHash = 0;
        ballAnimator.SetBool(StartAnimationReveal, true);

        unscaledVfx = ballAnimator.updateMode == AnimatorUpdateMode.UnscaledTime;
        lastVfxTime = VfxTime;
        nextVfxIndex = 0;
        UpdateRevealVfx();
    }

    private bool HasRevealBool()
    {
        for (int i = 0; i < ballAnimator.parameterCount; i++)
        {
            var parameter = ballAnimator.GetParameter(i);
            if (parameter.nameHash == StartAnimationReveal)
                return parameter.type == AnimatorControllerParameterType.Bool;
        }
        return false;
    }

    private void UpdateRevealVfx()
    {
        var timings = selectedSquishy != null ? selectedSquishy.VFXTiming : null;
        if (timings == null || spawnedBall == null)
        {
            nextVfxIndex = -1;
            return;
        }

        double now = VfxTime;
        while (nextVfxIndex >= 0 && nextVfxIndex < timings.Count)
        {
            var entry = timings[nextVfxIndex];
            if (entry == null || entry.VXFPrefab == null)
            {
                nextVfxIndex++;
                continue;
            }

            float delay = entry.Timer;
            if (!(delay > 0f) || float.IsInfinity(delay)) delay = 0f;
            if (now < lastVfxTime + delay) return;
            lastVfxTime += delay;
            nextVfxIndex++;

            Transform parent = squishyIcon.transform;
            GameObject effect = Instantiate(entry.VXFPrefab, parent.position, Quaternion.identity, parent);
            effect.transform.localPosition = Vector3.zero;
            effect.SetActive(true);
        }
        nextVfxIndex = -1;
    }

    private void UpdateBallReveal(bool skip)
    {
        if (ballAnimator == null || !ballAnimator.isActiveAndEnabled ||
            ballAnimator.runtimeAnimatorController == null)
        {
            SkipBrokenAnimation("Animator de la capsule indisponible.");
            return;
        }

        AnimatorStateInfo state = ballAnimator.GetCurrentAnimatorStateInfo(0);
        if (revealStateHash == 0 && state.fullPathHash != closedStateHash)
            revealStateHash = state.fullPathHash;

        if (skip)
        {
            int target = revealStateHash;
            if (target == 0 && ballAnimator.IsInTransition(0))
                target = ballAnimator.GetNextAnimatorStateInfo(0).fullPathHash;
            if (target != 0)
            {
                ballAnimator.Play(target, 0, 1f);
                ballAnimator.Update(0f);
            }
            FinishStage(true);
            return;
        }

        if (revealStateHash != 0 && (state.fullPathHash != revealStateHash || state.normalizedTime >= 1f))
            FinishStage(false);
        else if (Time.unscaledTime >= deadline)
            SkipBrokenAnimation("Vérifie la transition StartAnimationReveal et la durée du reveal de la capsule.");
    }

    public void Quit()
    {
        if (!CanPress(ShopPhase.Reveal)) return;
        ResetMachine();
        InvokeSafely(onReturnedToStart);
    }

    private void ResetMachine()
    {
        StopFeedback();
        ClearBall();
        selectedSquishy = null;
        chosenBall = null;
        activePrice = InsertedTokens = 0;
        showInsufficient = false;
        if (crank != null) crank.ResetCrank(false);
        SetTexts(errorTexts, "");
        Enter(ShopPhase.Idle);
        if (HasState(idleStateName)) SamplePose(idleStateName, 0f);
    }

    private void LateUpdate()
    {
        if (phaseFrame == Time.frameCount || purchasing) return;
        if (nextVfxIndex >= 0) UpdateRevealVfx();
        bool rotating = Phase == ShopPhase.Crank;
        if (!rotating && Phase != ShopPhase.Inserting && Phase != ShopPhase.Dropping &&
            Phase != ShopPhase.Zooming && Phase != ShopPhase.Revealing) return;

        if (rotating && crank != null && crank.IsDragging)
        {
            doubleTap.Reset();
            return;
        }

        bool skip = doubleTap.Poll(doubleTapWindow);
        if (rotating)
        {
            if (!skip) return;
            if (crank != null && crank.isActiveAndEnabled && crank.Interactable)
                crank.SkipRotation();
            else
                BeginDrop();
            return;
        }
        if (Phase == ShopPhase.Revealing)
        {
            UpdateBallReveal(skip);
            return;
        }
        if (!AnimatorReady())
        {
            SkipBrokenAnimation("Animator indisponible.");
            return;
        }
        if (skip)
        {
            animator.Play(animationHash, animationLayer, 1f);
            animator.Update(0f);
            FinishStage(true);
            return;
        }

        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(animationLayer);
        bool leftState = state.fullPathHash != animationHash;
        if (leftState || state.normalizedTime >= 1f)
        {
            if (leftState)
                Debug.LogWarning("LootManager : l'Animator a quitté le clip. Vérifie ses transitions de sortie.", this);
            FinishStage(false);
        }
        else if (Time.unscaledTime >= deadline)
            SkipBrokenAnimation("Animation bloquée ou trop longue. Vérifie sa vitesse et Animation Timeout.");
    }

    private void PlayStage(ShopPhase phase, string stateName)
    {
        Enter(phase);
        if (!HasState(stateName))
        {
            SkipBrokenAnimation("État d'animation indisponible : " + stateName);
            return;
        }
        PlayClip(Animator.StringToHash(stateName));
    }

    private void PlayClip(int hash)
    {
        animationHash = hash;
        deadline = Time.unscaledTime + Mathf.Max(1f, animationTimeout);
        animator.Play(hash, animationLayer, 0f);
        animator.Update(0f);
    }

    private void SamplePose(string stateName, float time)
    {
        animator.Play(Animator.StringToHash(stateName), animationLayer, time);
        animator.Update(0f);
    }

    private void FinishStage(bool skipped)
    {
        switch (Phase)
        {
            case ShopPhase.Inserting:
                InsertedTokens = skipped ? activePrice : InsertedTokens + 1;
                if (!skipped) InvokeSafely(onTokenInserted);
                if (!isActiveAndEnabled || Phase != ShopPhase.Inserting) return;
                if (InsertedTokens < activePrice)
                {
                    RefreshInsertedTokens();
                    PlayClip(animationHash);
                }
                else
                {
                    Enter(ShopPhase.Crank);
                    if (crank == null || !crank.isActiveAndEnabled)
                        ShowError("Manivelle indisponible. Double appui hors de la machine pour lancer la chute.");
                }
                break;
            case ShopPhase.Dropping:
                Enter(ShopPhase.AwaitZoom);
                break;
            case ShopPhase.Zooming:
                Enter(ShopPhase.AwaitReveal);
                break;
            case ShopPhase.Revealing:
                PresentResult();
                break;
        }
    }

    private void SkipBrokenAnimation(string reason)
    {
        Debug.LogWarning("LootManager : " + reason + " Fin de l'animation en cours.", this);
        FinishStage(true);
    }

    private void PresentResult()
    {
        if (selectedSquishy == null) return;
        InsertedTokens = activePrice;
        if (squishyIcon != null) squishyIcon.sprite = selectedSquishy.iconUnlocked;
        if (rarityPrefab != null && rarityContainer != null)
        {
            int count = selectedSquishy.RarityLevel;
            while (rarityIcons.Count < count)
                rarityIcons.Add(Instantiate(rarityPrefab, rarityContainer));
            for (int i = 0; i < rarityIcons.Count; i++)
                rarityIcons[i].SetActive(i < count);
        }
        Enter(ShopPhase.Reveal);
        InvokeSafely(onReveal);
    }

    private void SpawnBall()
    {
        if (chosenBall == null || ballContainer == null) return;
        spawnedBall = Instantiate(chosenBall, ballContainer, false);
        spawnedBall.transform.localPosition = Vector3.zero;
        spawnedBall.SetActive(true);
    }

    private void ClearBall()
    {
        nextVfxIndex = -1;
        if (spawnedBall != null)
        {
            spawnedBall.SetActive(false);
            Destroy(spawnedBall);
        }
        spawnedBall = null;
        ballAnimator = null;
    }

    private bool AnimatorReady() =>
        animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null &&
        animationLayer >= 0 && animationLayer < animator.layerCount;

    private bool HasState(string stateName) =>
        AnimatorReady() && !string.IsNullOrWhiteSpace(stateName) &&
        animator.HasState(animationLayer, Animator.StringToHash(stateName));

    [ContextMenu("Vérifier la boutique sans acheter (Play Mode)")]
    private void CheckConfiguration()
    {
        if (!Application.isPlaying)
        {
            Debug.LogWarning("Lance la scène pour vérifier les états de l'Animator.", this);
            return;
        }
        SetTexts(errorTexts, "");
        if (noLootContainer == null)
            Debug.LogWarning("Assigne No Loot Container pour afficher le message de solde insuffisant.", this);
        if (!SaveSystem.IsSaveAvailable)
        {
            ShowError("La sauvegarde n'a pas pu être lue.");
            return;
        }
        if (ValidateSetup() && BuildPool(out _))
            Debug.Log($"Boutique prête. {candidates.Count} Squishy(s) disponibles. Aucun jeton dépensé.", this);
    }

    private bool ValidateSetup()
    {
        if (drawPrice < 1) return ShowError("Le prix doit être supérieur à zéro.");
        if (crank == null || !crank.isActiveAndEnabled || ballContainer == null)
            return ShowError("Assigne une manivelle active et le point d'ancrage Ball Container.");
        if (buyButton == null || zoomButton == null || revealButton == null ||
            rerollButton == null || finishButton == null || revealContainer == null)
            return ShowError("Assigne les boutons Buy, Zoom, Reveal, Reroll, Quitter et le panneau de résultat.");
        if (!ValidateControls()) return false;
        if (!AnimatorReady()) return ShowError("Assigne un Animator actif, son contrôleur et le bon layer.");
        return CheckState(idleStateName) && CheckState(insertionStateName) && CheckState(dropStateName)
            && CheckState(zoomStateName);
    }

    private bool CheckState(string stateName) =>
        HasState(stateName) || ShowError($"État introuvable « {stateName} » sur le layer {animationLayer}. Vérifie le chemin complet.");

    private bool ValidateControls()
    {
        buttons[0] = buyButton;
        buttons[1] = zoomButton;
        buttons[2] = revealButton;
        buttons[3] = rerollButton;
        buttons[4] = finishButton;
        if (ContainsMachine(revealContainer.transform) ||
            (noLootContainer != null && ContainsMachine(noLootContainer.transform)))
            return ShowError("Ne place pas la machine dans un panneau d'interface masqué entre les étapes.");

        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == null) continue;
            Transform current = buttons[i].transform;
            if (ContainsMachine(current) || revealContainer.transform.IsChildOf(current) ||
                (i < 3 && current.IsChildOf(revealContainer.transform)) ||
                (noLootContainer != null && current.IsChildOf(noLootContainer.transform)))
                return ShowError("Le bouton " + buttons[i].gameObject.name + " est mal placé dans la hiérarchie.");
            for (int j = 0; j < i; j++)
            {
                if (buttons[j] == null) continue;
                Transform other = buttons[j].transform;
                if (current.IsChildOf(other) || other.IsChildOf(current))
                    return ShowError("Utilise des boutons distincts, sans les imbriquer les uns dans les autres.");
            }
        }
        return true;
    }

    private bool BuildPool(out double total)
    {
        candidates.Clear();
        candidateIds.Clear();
        total = 0d;
        int checkedRarities = 0;
        if (allSquishies != null)
        {
            foreach (Squishy item in allSquishies)
            {
                if (item == null || !(item.DropRate > 0f) || float.IsInfinity(item.DropRate) ||
                    string.IsNullOrWhiteSpace(item.SaveId) || !candidateIds.Add(item.SaveId)) continue;

                List<GameObject> balls = BallsFor(item.RarityLevel);
                if (balls == null) return ShowError("La rareté doit être comprise entre 1 et 4.");
                int bit = 1 << (item.RarityLevel - 1);
                if ((checkedRarities & bit) == 0)
                {
                    bool found = false;
                    foreach (GameObject prefab in balls)
                    {
                        if (prefab == null) continue;
                        if (!prefab.TryGetComponent<Animator>(out var controller) || controller.runtimeAnimatorController == null)
                            return ShowError("Assigne un Animator et un contrôleur à la racine de " + prefab.name + ".");
                        found = true;
                    }
                    if (!found) return ShowError("Il manque une capsule pour la rareté " + item.RarityLevel + ".");
                    checkedRarities |= bit;
                }
                candidates.Add(item);
                total += Mathf.Min(100f, item.DropRate);
            }
        }
        return candidates.Count > 0 || ShowError("Aucun Squishy avec un SaveId valide et un DropRate positif.");
    }

    private Squishy PickSquishy(double total)
    {
        double value = UnityEngine.Random.value * total;
        foreach (Squishy item in candidates)
        {
            value -= Mathf.Min(100f, item.DropRate);
            if (value < 0d) return item;
        }
        return candidates[candidates.Count - 1];
    }

    private List<GameObject> BallsFor(int rarity)
    {
        switch (rarity)
        {
            case 1: return rarity1Balls;
            case 2: return rarity2Balls;
            case 3: return rarity3Balls;
            case 4: return rarity4Balls;
            default: return null;
        }
    }

    private static GameObject PickBall(List<GameObject> prefabs)
    {
        int count = 0;
        foreach (var prefab in prefabs) if (prefab != null) count++;
        int index = UnityEngine.Random.Range(0, count);
        foreach (var prefab in prefabs)
            if (prefab != null && index-- == 0) return prefab;
        return null;
    }

    public void LoadSavedGameResults() => RefreshUI();

    public void RefreshUI()
    {
        int balance = currentToken;
        bool result = Phase == ShopPhase.Reveal && selectedSquishy != null;
        if (balance >= drawPrice) showInsufficient = false;
        SetTexts(tokenTexts, "Tokens : " + balance);
        SetTexts(priceTexts, "Prix : " + drawPrice);
        RefreshInsertedTokens();
        SetTexts(squishyName, result ? selectedSquishy.SquishyName : "");
        SetTexts(ownedCountTexts, result ? "" + SaveSystem.GetSquishyCount(selectedSquishy) : "");
        if (!result && squishyIcon != null) squishyIcon.sprite = null;

        SetVisible(noLootContainer, Phase == ShopPhase.Idle && showInsufficient);
        SetVisible(revealContainer, result);
        SetButton(buyButton, Phase == ShopPhase.Idle);
        SetButton(zoomButton, Phase == ShopPhase.AwaitZoom);
        SetButton(revealButton, Phase == ShopPhase.AwaitReveal);
        SetButton(rerollButton, result, balance >= drawPrice);
        SetButton(finishButton, result);
    }

    private void RefreshInsertedTokens() =>
        SetTexts(insertedTokensTexts, InsertedTokens + " / " + (activePrice > 0 ? activePrice : drawPrice));

    private void SetButton(Button button, bool visible, bool interactable = true)
    {
        if (button == null) return;
        button.interactable = visible && interactable;
        SetVisible(button.gameObject, visible);
    }

    private bool ContainsMachine(Transform root) =>
        transform.IsChildOf(root) || (animator != null && animator.transform.IsChildOf(root)) ||
        (crank != null && crank.transform.IsChildOf(root)) ||
        (ballContainer != null && ballContainer.IsChildOf(root));

    private void SetVisible(GameObject item, bool visible)
    {
        if (item == null || item.activeSelf == visible) return;
        if (!visible && ContainsMachine(item.transform))
        {
            ShowError(item.name + " contient un élément permanent de la machine. Sépare-le des boutons et panneaux.");
            return;
        }
        item.SetActive(visible);
    }

    public void HideInsufficientTokens()
    {
        showInsufficient = false;
        SetVisible(noLootContainer, false);
    }

    public void ShowInsufficientTokens()
    {
        if (Phase != ShopPhase.Idle || currentToken >= drawPrice) return;
        showInsufficient = true;
        SetTexts(errorTexts, noLootContainer == null ? "Pas assez de jetons." : "");
        SetVisible(noLootContainer, true);
        StopFeedback();
        if (!animateInsufficientTokens || tokenTexts == null) return;
        foreach (TMP_Text text in tokenTexts)
        {
            if (text == null) continue;
            if (feedbacks.Exists(f => f.Text == text)) continue;
            var feedback = new Feedback { Text = text, Color = text.color, Position = text.rectTransform.anchoredPosition };
            feedbacks.Add(feedback);
            Sequence sequence = DOTween.Sequence().SetUpdate(true);
            feedback.Tween = sequence;
            sequence.Append(DOTween.To(() => text.color, value => text.color = value, insufficientColor,
                Mathf.Max(0.05f, flashDuration)).SetLoops(Mathf.Max(1, flashCount) * 2, LoopType.Yoyo));
            sequence.Join(text.rectTransform.DOShakeAnchorPos(Mathf.Max(0.05f, flashDuration) * Mathf.Max(1, flashCount) * 2,
                Mathf.Max(0f, shakeStrength), 18, 90f, false, true));
            sequence.OnComplete(() => RestoreFeedback(feedback));
        }
    }

    private static void RestoreFeedback(Feedback feedback)
    {
        if (feedback.Text == null) return;
        feedback.Text.color = feedback.Color;
        feedback.Text.rectTransform.anchoredPosition = feedback.Position;
    }

    private void StopFeedback()
    {
        foreach (Feedback feedback in feedbacks)
        {
            feedback.Tween?.Kill();
            RestoreFeedback(feedback);
        }
        feedbacks.Clear();
    }

    private bool ShowError(string message)
    {
        SetTexts(errorTexts, message);
        Debug.LogError("LootManager : " + message, this);
        return false;
    }

    private static void InvokeSafely(UnityEvent callback)
    {
        try { callback?.Invoke(); }
        catch (Exception exception) { Debug.LogException(exception); }
    }

    private static void SetTexts(List<TMP_Text> texts, string value)
    {
        if (texts == null) return;
        for (int i = 0; i < texts.Count; i++)
            if (texts[i] != null) texts[i].text = value;
    }
}
