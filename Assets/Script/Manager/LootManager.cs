using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class LootManager : MonoBehaviour
{
    [Serializable]
    public class AnimationStep
    {
        public AbstractAnimation abstractAnimation;
        [Space(10)]
        public List<AnimationClip> animationClip;
        private AnimationClip choosenClip;
        public List<GameObject> modelPrefab;
        private GameObject choosenPrefab;
        
        public void ChooseAnimation(int index)
        {
            if (index <= animationClip.Count)
            {
                choosenClip = animationClip[index];
            }
        }
        
        public void ChooseModel(int index)
        {
            if (index <= modelPrefab.Count)
            {
                choosenPrefab = modelPrefab[index];
            }
        }

        public void LaunchAnimation(int animationIndex, int modelIndex, bool overrideCurrentAnimation)
        {
            ChooseAnimation(animationIndex);
            ChooseModel(modelIndex);
            
            abstractAnimation.LaunchAnimation(choosenPrefab, choosenClip, overrideCurrentAnimation);
        }
    }
    
    
    [Header("Ui")]
    
    public List<TMP_Text> ScoreTexts = new List<TMP_Text>();
    public List<TMP_Text> TokenTexts = new List<TMP_Text>();

    public GameObject RevealContainer;
    
    public List<TMP_Text> SquishyNameTexts = new List<TMP_Text>();
    public Button NextLootButton;
    public List<TMP_Text> NextLootButtonTexts = new List<TMP_Text>();

    public List<Button> AnimationStepButtonTrigger;

    [Header("Animations")]
    
    public List<AnimationStep> animationSteps = new List<AnimationStep>();
    


    
    
    private int currentAnimationStep = 0;
    private int CurrentAnimationStep
    {
        get
        {
            return currentAnimationStep;
        }
        set
        {
            currentAnimationStep = value;

            if (value == 0)
            {
                foreach (Button button in AnimationStepButtonTrigger)
                {
                    button.gameObject.SetActive(false);
                }

                foreach (AnimationStep anim in animationSteps)
                {
                    anim.abstractAnimation.StopAnimation();
                }
                
                AnimationStepButtonTrigger[0].gameObject.SetActive(true);
                
                return;
            }

            animationSteps[value-1].LaunchAnimation(0, 0, false);
            
            foreach (Button button in AnimationStepButtonTrigger)
            {
                button.gameObject.SetActive(false);
            }

            if (value < AnimationStepButtonTrigger.Count)
            {
                AnimationStepButtonTrigger[value].gameObject.SetActive(true);
            }
            
            
        }
    }
    
    
    private int currentScore;
    public int CurrentScore
    {
        get
        {
            return currentScore;
        }
        set
        {

            foreach (TMP_Text text in ScoreTexts)
            {
                text.text = "Score : " + value.ToString("D5");
            }
            
            currentScore = value;
            
            
        }
    }
    
    private int currentToken;
    public int CurrentToken
    {
        get
        {
            return currentToken;
        }
        set
        {

            foreach (TMP_Text text in ScoreTexts)
            {
                text.text = "Token : " + value.ToString();
            }
            
            currentToken = value;
            
            
        }
    }
    

    void Start()
    {
        CurrentScore = SaveSystem.CurrentScore;
        CurrentToken = SaveSystem.CurrentToken;
        
        foreach (AnimationStep animationStep in animationSteps)
        {
            AnimationStepButtonTrigger.Add(animationStep.abstractAnimation.triggerButton);
        }
        
        SetAnimationStep(0);
    }

    public void NextAnimationStep()
    {
        CurrentAnimationStep++;
    }

    public void SetAnimationStep(int step)
    {
        CurrentAnimationStep = step;
    }
    
    // Update is called once per frame
    void Update()
    {
        
    }
    
    
    
    
}
