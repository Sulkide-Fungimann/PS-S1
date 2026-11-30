using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class LootManager : MonoBehaviour
{

    
    

    [Serializable]
    public class GatshaBallOnScreen
    {
        public GameObject ball;
        public int nb;
        
    }
    
    public int selectedBallIndex = -1;
    public Squishy selectedSquishy;
    
    [Header("Ui")]
    
    public List<TMP_Text> tokenTexts  = new List<TMP_Text>();
    public List<TMP_Text> scoreTexts  = new List<TMP_Text>();

    public Transform ballCointainer;

    public GameObject revealContainer;
    
    public List<TMP_Text> squishyName  = new List<TMP_Text>();
    public Image squishyIcon;
    public GameObject rarityPrefab;
    public Button nextButton;
    public Button finishButton;
    public Transform rarityContainer;
    public GameObject noLootContainer;
    
    private int _currentScore;

    public int currentScore
    {
        get
        {
            return _currentScore;
        }
        set
        {
            _currentScore = Mathf.Max(0, value);
            foreach (TMP_Text text in scoreTexts)
            {
                if (text != null) text.text = "Score : " + _currentScore.ToString("D5");
            }
        }
    }

    private int _currentToken;

    public int currentToken
    {
        get
        {
            return _currentToken;
        }
        set
        {
            _currentToken = Mathf.Max(0, value);
            foreach (TMP_Text text in tokenTexts)
            {
                if (text != null) text.text = "Token : " + _currentToken.ToString();
            }
            RefreshLootButtons();
        }
    }
    
    public List<GatshaBallOnScreen> AllGatshaBallObtien = new List<GatshaBallOnScreen>();

    private int currentTotalOfBallState => AllGatshaBallObtien.Count;

    private int currentRarityLevelMax = 4;

    private int currentRarityStep;

    private int selectedRarity;
    
    private Animator ballRevealAnimation;
    private GameObject spawnedLootBall;
    private bool awaitingReveal;
    private bool revealSaved;
    
    
    [Header("Assets")]
    public Animator animator;
    
    public List<Squishy> allSquishies = new List<Squishy>();

    [Header("Event")]
    public List<Button> allButtons = new List<Button>();

    private int _currentEventStep = 0;
    public int currentEventStep
    {
        get 
        {
            return _currentEventStep;
        }
        set
        {
            _currentEventStep = value;

            foreach (Button button in allButtons)
            {
                if (button != null) button.gameObject.SetActive(false);
            }

            if (animator != null) animator.SetInteger("EventStep", value);
            
            if (value >= 0 && value < allButtons.Count && allButtons[value] != null)
            {
                allButtons[value].gameObject.SetActive(true);
            }

            SetReveal(value >= allButtons.Count);
            
        }
    }
    
    private void Start()
    {

        LoadSavedGameResults();
        

        
    }

    public void LoadSavedGameResults()
    {
        int[] counts = SaveSystem.CurrentBallCounts;
        int count = AllGatshaBallObtien == null ? 0 : AllGatshaBallObtien.Count;
        if (counts.Length > 0 && counts.Length != count)
            Debug.LogWarning("LootManager : Ball States et All Gatsha Ball Obtien doivent avoir la meme taille et le meme ordre.", this);

        for (int i = 0; i < count; i++)
        {
            if (AllGatshaBallObtien[i] != null)
                AllGatshaBallObtien[i].nb = i < counts.Length ? counts[i] : 0;
        }

        awaitingReveal = false;
        revealSaved = false;
        selectedBallIndex = -1;
        selectedSquishy = null;
        ballRevealAnimation = null;
        if (spawnedLootBall != null) Destroy(spawnedLootBall);
        spawnedLootBall = null;
        SetReveal(false);
        currentScore = SaveSystem.CurrentScore;
        currentToken = SaveSystem.CurrentToken;

        if (currentToken == 0)
        {
            noLootContainer.SetActive(true);

            foreach (Button button in allButtons)
            {
                button.gameObject.SetActive(false);
            }
            
            return;
        }
        else
        {
            noLootContainer.SetActive(false);
        }
        
        SetEventStep(0);
        
        RefreshRaritySteps();
    }

    private bool HasBallToDraw()
    {
        if (AllGatshaBallObtien == null) return false;
        foreach (GatshaBallOnScreen entry in AllGatshaBallObtien)
            if (entry != null && entry.nb > 0) return true;
        return false;
    }

    private void RefreshLootButtons()
    {
        bool canDraw = currentToken > 0 && HasBallToDraw();
        if (nextButton != null) nextButton.gameObject.SetActive(canDraw);
        if (finishButton != null) finishButton.gameObject.SetActive(!canDraw);
    }

    [ContextMenu("tirage test 01")]
    public void Reroll(int atStep)
    {
        // Une revelation doit etre terminee et sauvegardee avant un autre tirage.
        if (awaitingReveal) return;
        if (currentToken <= 0 || !HasBallToDraw())
        {
            RefreshLootButtons();
            return;
        }

        TryGetRandomBall();
        if (selectedBallIndex < 0 || selectedSquishy == null)
            return;

        GameObject prefab = AllGatshaBallObtien[selectedBallIndex].ball;
        if (prefab == null || ballCointainer == null)
        {
            Debug.LogWarning("LootManager : prefab de balle ou Ball Cointainer manquant.", this);
            return;
        }

        if (spawnedLootBall != null) Destroy(spawnedLootBall);
        spawnedLootBall = Instantiate(prefab, ballCointainer.position, Quaternion.identity, ballCointainer);
        ballRevealAnimation = spawnedLootBall.GetComponent<Animator>();
        if (ballRevealAnimation != null) ballRevealAnimation.enabled = false;

        revealSaved = false;
        awaitingReveal = true;
        currentToken--;
        SetEventStep(atStep);
    }

    public void SetEventStep(int step)
    {
        currentEventStep = step;
    }

    public void SetReveal(bool value)
    {
        if (!value)
        {
            if (revealContainer != null) revealContainer.SetActive(false);
            return;
        }

        if (selectedSquishy == null) return;

        // Une seule sauvegarde par tirage, meme si l'animation rappelle SetReveal(true).
        if (!revealSaved)
        {
            if (!SaveSystem.SaveLootReveal(selectedSquishy, currentToken))
            {
                Debug.LogError("LootManager : revelation non sauvegardee. Rappeler SetReveal(true) pour reessayer.", this);
                return;
            }
            revealSaved = true;
            awaitingReveal = false;
        }

        if (revealContainer != null) revealContainer.SetActive(true);
        if (rarityContainer != null)
        {
            foreach (Transform child in rarityContainer)
                Destroy(child.gameObject);
        }

        foreach (TMP_Text text in squishyName)
        {
            if (text != null) text.text = selectedSquishy.SquishyName;
        }
        if (squishyIcon != null) squishyIcon.sprite = selectedSquishy.iconUnlocked;
        if (ballRevealAnimation != null) ballRevealAnimation.enabled = true;

        if (rarityContainer != null && rarityPrefab != null)
        {
            for (int i = 0; i < selectedSquishy.RarityLevel; i++)
                Instantiate(rarityPrefab, rarityContainer);
        }
    }

    public void TryGetRandomBall()
    {
        selectedBallIndex = -1;
        selectedSquishy = null;

        if (AllGatshaBallObtien == null)
            return;

        int totalWeight = 0;

        foreach (GatshaBallOnScreen entry in AllGatshaBallObtien)
        {
            if (entry == null || entry.nb <= 0)
                continue;

            totalWeight += entry.nb;
        }

        if (totalWeight == 0)
            return;

        int randomWeight = UnityEngine.Random.Range(0, totalWeight);

        for (int i = 0; i < AllGatshaBallObtien.Count; i++)
        {
            GatshaBallOnScreen entry = AllGatshaBallObtien[i];

            if (entry == null || entry.nb <= 0)
                continue;

            if (randomWeight < entry.nb)
            {
                selectedBallIndex = i;
                
                
                GetRandomSquishyFromSelectedBall();
                return;
            }

            randomWeight -= entry.nb;
        }
    }
    public void RefreshRaritySteps()
    {
        currentRarityLevelMax = 0;
        currentRarityStep = 0;

        if (allSquishies == null)
            return;

        foreach (Squishy squishy in allSquishies)
        {
            if (squishy == null)
                continue;

            currentRarityLevelMax = Mathf.Max(
                currentRarityLevelMax,
                squishy.RarityLevel
            );
        }

        if (currentRarityLevelMax <= 0 || AllGatshaBallObtien == null)
            return;

        currentRarityStep = Mathf.CeilToInt(
            (float)AllGatshaBallObtien.Count / currentRarityLevelMax
        );
    }

    public void GetRandomSquishyFromSelectedBall()
    {
        selectedSquishy = null;
        selectedRarity = 0;


        RefreshRaritySteps();

        if (currentRarityStep <= 0 ||
            AllGatshaBallObtien == null ||
            selectedBallIndex < 0 ||
            selectedBallIndex >= AllGatshaBallObtien.Count)
        {
            return;
        }
        
        selectedRarity = Mathf.Clamp(
            selectedBallIndex / currentRarityStep + 1,
            1,
            currentRarityLevelMax
        );

        int matchingCount = 0;

        foreach (Squishy squishy in allSquishies)
        {
            if (squishy != null && squishy.RarityLevel == selectedRarity)
                matchingCount++;
        }

        if (matchingCount == 0)
        {
            Debug.LogWarning(
                $"Aucun Squishy disponible pour la rareté {selectedRarity}.",
                this
            );
            return;
        }

        int randomIndex = UnityEngine.Random.Range(0, matchingCount);

        foreach (Squishy squishy in allSquishies)
        {
            if (squishy == null || squishy.RarityLevel != selectedRarity)
                continue;

            if (randomIndex == 0)
            {
                selectedSquishy = squishy;
                return;
            }

            randomIndex--;
        }
    }
    
    
    
}

