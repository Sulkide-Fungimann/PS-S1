using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;

public class AddPointText : MonoBehaviour
{
    
    public List<TMP_Text> allTexts = new List<TMP_Text>();
    public Animator animator;

    public float spawnZPosition = 50f;
    
    public int minScoreAnimation = 0;
    public int maxScoreAnimation = 100;
    
    private int _displayedScoreValue = 0;
    private int currentScore = 0;
    private float _scoreAnimationElapsed;
    private float _scoreAnimationDuration;
    private int _scoreAnimationStart;
    private Vector3 _initialScale;

    private void Awake()
    {
        _initialScale = transform.localScale;
        Destroy(gameObject, 3);
        
        transform.localPosition = new Vector3(transform.localPosition.x, transform.localPosition.y, spawnZPosition);
    }

    void Update()
    {
        UpdateDisplayedScore(Time.unscaledDeltaTime);
    }
    
    private void UpdateDisplayedScore(float deltaTime)
    {
        if (_displayedScoreValue == currentScore || deltaTime <= 0f) return;

        _scoreAnimationElapsed += deltaTime;
        float progress = _scoreAnimationDuration > 0f
            ? Mathf.Clamp01(_scoreAnimationElapsed / _scoreAnimationDuration)
            : 1f;
        
        int nextValue = progress >= 1f ? currentScore : _scoreAnimationStart + Mathf.FloorToInt((currentScore - _scoreAnimationStart) * progress);

        if (nextValue == _displayedScoreValue) return;
        _displayedScoreValue = nextValue;
        PlaySquish(nextValue);
        RefreshScoreText();
    }
    
    
    private void RefreshScoreText()
    {
        foreach (TMP_Text text in allTexts)
        {
            text.text ="+ " + _displayedScoreValue.ToString();
        }
    }

    [ContextMenu("test")]
    public void test()
    {
        Init(100);
    }
    
    
    public void Init(int scoreValue)
    {
        currentScore = scoreValue;
    }
    
    public void PlaySquish(float squashAmount, float duration = 0.4f)
    {
        float amount = Mathf.InverseLerp(minScoreAnimation, maxScoreAnimation,  squashAmount);
        
        float newScale = 1 + amount;

        animator.SetFloat("mult", newScale);
            
        squashAmount = Mathf.Lerp(0.1f, 0.99f, amount);
        
        transform.DOKill();
        transform.localScale = (_initialScale * newScale);
   
        float yScale = 1f - squashAmount;
        float xzScale = 1f / Mathf.Sqrt(yScale);

        Sequence seq = DOTween.Sequence();
        seq.Append(transform.DOScale(new Vector3(xzScale*2, yScale, xzScale), duration * 0.4f).SetEase(Ease.OutQuad));
        seq.Append(transform.DOScale((_initialScale * newScale), duration * 0.6f).SetEase(Ease.OutElastic));
        
        
    }
}
