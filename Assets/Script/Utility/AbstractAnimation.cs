using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class AbstractAnimation : MonoBehaviour
{
    [Header("Assets")] 
    public GameObject animationPrefab;
    public Transform spawnPoint;
    public Button triggerButton;
    
    
    [Header("Runtime")] 
    
    public GameObject currentModel;
    public GameObject currentAnimationPrefab;
    public AnimationClip currentAnimationClip;
    private Transform _parent;
    private Animation _animation;

    private bool isAnimating;


    private void Awake()
    {

        if (spawnPoint == null)
        {
            spawnPoint = transform;
        }
    }


    public void LaunchAnimation(GameObject model, AnimationClip animationClip, bool waitForPreviousAnimationToComplete)
    {

        if (!waitForPreviousAnimationToComplete)
        {
            StopAnimation(currentAnimationPrefab);
        }
        else
        {
            StartCoroutine(WaitForAnimationToFinish());
        }

        
        
        currentModel =  model;
        currentAnimationClip = animationClip;
        
        
        currentAnimationPrefab = Instantiate(animationPrefab, spawnPoint.position, spawnPoint.rotation, spawnPoint);
        
        _animation =  currentAnimationPrefab.GetComponent<Animation>();
        _parent = currentAnimationPrefab.transform.GetChild(0).transform;
        
        Instantiate(model, _parent.position, Quaternion.identity, _parent);
        
        _animation.clip = currentAnimationClip;
        
        
        if (_animation.clip.isLooping)
        {
            
            _animation.Play();
            isAnimating = true;
            Debug.Log("Animation is looping,  waiting for override");
        }
        else
        {
            _animation.Play();
            isAnimating = true;
            float timeBeforeReset = _animation.clip.length;
            StartCoroutine(WaitForAnimationToReset(timeBeforeReset, currentAnimationPrefab));
        }
        
        
        
    }

    public IEnumerator WaitForAnimationToReset(float timer, GameObject model)
    {
        
        
        yield return new WaitForSeconds(timer);
        
        StopAnimation(model);
    }

    public IEnumerator WaitForAnimationToFinish()
    {
        yield return new WaitUntil(() => !isAnimating);
    }

    public void StopAnimation(GameObject model = null)
    {
        if (!isAnimating) return;
        
        isAnimating = false;

        currentModel = null;
        currentAnimationClip = null;
        _animation =  null;
        _parent = null;
        currentAnimationPrefab = null;

        if (model)
        {
            Destroy(model);
            return;
        }
        
        if (!model && currentAnimationPrefab)
        {
            Destroy(currentAnimationPrefab);
            return;
        }
        
        
    }
    
    
}
