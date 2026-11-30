using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public class SuikaGameFonction : MonoBehaviour
{
    private SuikaManager currentSuikaManager;
    private PhysicsManager currentPhysicsManager;
    private SceneCameraTravel currentCameraTravel;
    private CatalogueManager currentCatalogueManager;
    private Squishy currentSquishy;
    private string _currentScene;

    public GameObject pauseMenuRef;
    
    [Header("Scene Camera")]
    public string sceneName;
    public string cameraPointName;
    
    [Header("Grabbed Entity")]
    public string GrabbedEntityLayer = "Grabbed";
    public string UngrabbedEntityLayer= "Entity";

    public bool CanOverrideZPosition;

    public float ZPositionWhileGrabbed;

    [Header("Detection for podium")] 
    public PodiumManager podiumManager;
    public float minTimeToValidate = 1.5f;
    
    
    [Header("Garden")]
    public List<Squishy> gardenCatalogue = new List<Squishy>();

    private bool _unclockSuika;
    private bool _unclockCamera;
    private bool _unclockPhysics;
    private SoftBodyEntity _currentSoftBodyEntity;
    private GatshaBallEntity _currentGatshaBallEntity;
    
    private SoftBodyGrabber _currentSoftBodyGrabber;
    private GatshaSlingshotController _currentGatshaSlingshotController;

    
    void Start()
    {
        currentSuikaManager = SuikaManager.Instance;
        currentCameraTravel = SceneCameraTravel.Instance;
        currentPhysicsManager = PhysicsManager.Instance;
        _currentScene = SceneManager.GetActiveScene().name;

        if (currentSuikaManager != null) _unclockSuika = true;
        if (currentCameraTravel != null) _unclockCamera = true;
        if (currentPhysicsManager != null) _unclockPhysics = true;


        
    }


    
    private void OnEnable()
    {
        currentSuikaManager = SuikaManager.Instance;
        currentCameraTravel = SceneCameraTravel.Instance;
        _currentScene = SceneManager.GetActiveScene().name;

        if (currentSuikaManager != null) _unclockSuika = true;
        if (currentCameraTravel != null) _unclockCamera = true;
        
    }

    private void OnDisable()
    {
        _unclockSuika = false;
    }

    

    private bool TryToFindCatalogueManager()
    {

        
        return false;
    }

    private bool TryToFindSquishy()
    {

        
        return false;
    }

    public void ChangeScene(string sceneName)
    {
        if (!_unclockSuika) return;
        SceneManager.LoadScene(sceneName);
    }

    public void ResetScene()
    {
        if (!_unclockSuika) return;
        SceneManager.LoadScene(_currentScene);
    }

    public void SwitchSceneTo()
    {
        if (!_unclockCamera)
        {
            return;
        }   

        if (string.IsNullOrEmpty(sceneName))
        {
            return;
        }
        
        if (_unclockPhysics) currentPhysicsManager.AutoDestruct();
        int index = SceneUtility.GetBuildIndexByScenePath("Assets/Scenes/" + sceneName +".unity");
        currentCameraTravel.TravelTo(sceneName, cameraPointName);
        
        BackgroundManager.Instance.ChangeBackgroundColor(index, 2);
    }

    public void ResetValueOnEndLoot()
    {
        if (!SaveSystem.ResetGameResults())
        {
            Debug.LogError("SuikaGameFonction : impossible de remettre les resultats du loot a zero.", this);
            return;
        }

        foreach (LootManager loot in FindObjectsByType<LootManager>(
            FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            loot.LoadSavedGameResults();
        }
    }

    public void PauseGame(bool value)
    {
        SetPause(value);
    }


    public void SetPause(bool value)
    {

        if (currentSuikaManager == null) currentSuikaManager = SuikaManager.Instance;
        if (currentPhysicsManager == null) currentPhysicsManager = PhysicsManager.Instance;

        if (currentSuikaManager != null) currentSuikaManager.SetPause(value);
        if (currentPhysicsManager != null) currentPhysicsManager.SetPause(value);
        if (pauseMenuRef != null) pauseMenuRef.SetActive(value);
    }

    public void SetFavoritStateByButton()
    {
        if (currentCatalogueManager == null)
        {
            if (TryToFindCatalogueManager() ==  false)
            {
                Debug.Log("No CatalogueManager found");
                return;
            }
        }
        
        if (currentSquishy == null)
        {
            if (TryToFindSquishy()==  false)
            {
                Debug.Log("No Squishy found");
                return;
            }
        }
        
        currentCatalogueManager.ReverseFavoritState(currentSquishy);
        
    }
    
    public void OnPlayerDamaged()
    {
        if (!_unclockSuika) return;
        currentSuikaManager.OnPlayerDamaged();
    }
    
    [UnityEngine.Scripting.Preserve]
    public string GetCurrentScoreText()
    {
        if (!_unclockSuika) return "Score : 00000";
        return currentSuikaManager != null ? currentSuikaManager.GetCurrentScoreText() : "Score : 00000";
    }

    [UnityEngine.Scripting.Preserve]
    public string GetNextTokenText()
    {
        if (!_unclockSuika) return "Token : 0";
        return "Token : " + currentSuikaManager.Token;
    }
    
    public void OnGrabSoftBodyDisplayMode(SoftBodyEntity currentSoftBodyEntity, SoftBodyGrabber currentSoftBodyGrabber)
    {
        if (currentSoftBodyEntity == null || currentSoftBodyGrabber == null) return;
        _currentSoftBodyEntity = currentSoftBodyEntity;
        _currentSoftBodyGrabber = currentSoftBodyGrabber;
        _currentSoftBodyEntity.ChangeLayer(GrabbedEntityLayer);
        if (CanOverrideZPosition)_currentSoftBodyGrabber.OnEntityBeenGrabbedOverridePos(ZPositionWhileGrabbed);
   

    }
    
    public void OnUnGrabSoftBodyDisplayMode(SoftBodyEntity currentSoftBodyEntity, SoftBodyGrabber currentSoftBodyGrabber)
    {
        if (currentSoftBodyEntity != null) _currentSoftBodyEntity.ChangeLayer(UngrabbedEntityLayer);
        _currentSoftBodyGrabber = null;
        _currentSoftBodyEntity = null;
        
    }
    
    public void OnGrabGatshaBallGameplayMode(GatshaBallEntity currentGatshaBallEntity, GatshaSlingshotController currentGatshaSlingshotController)
    {

        
    }

    public void OnUnGrabGatshaBallGameplayMode(GatshaBallEntity currentGatshaBallEntity, GatshaSlingshotController currentGatshaSlingshotController)
    {

        
    }
    
    public void SaveSquishyValueInCollection(SquishySlot slot)
    {
        
        var softBody = slot.Squishy.SquishyPrefabGarden;
        
        if (softBody == null)
            return;

        SquishyIdentity identity = softBody.GetComponentInParent<SquishyIdentity>(true);
        if (identity == null || identity.SourceSquishy == null || identity.SourceSquishy.SquishyPrefabCollection == null)
        {
            Debug.LogWarning("SuikaGameFonction : ajoute SquishyIdentity sur le prefab et renseigne Source Squishy.", softBody);
            return;
        }

        GameObject sourcePrefab = identity.SourceSquishy.SquishyPrefabCollection;
        Squishy match = null;
        if (gardenCatalogue != null)
        {
            foreach (Squishy candidate in gardenCatalogue)
            {
                if (candidate == null || candidate.SquishyPrefabCollection != sourcePrefab)
                    continue;
                
                if (match != null && match != candidate)
                {
                    Debug.LogWarning($"SuikaGameFonction : plusieurs Squishy utilisent le prefab '{sourcePrefab.name}'. Jardin inchange.", softBody);
                    return;
                }

                match = candidate;
            }
        }
        
        if (match == null || match != identity.SourceSquishy)
        {
            Debug.LogWarning("SuikaGameFonction : le Source Squishy doit etre present dans Garden Catalogue. Jardin inchange.", softBody);
            return;
        }

        SaveSystem.SetGardenSquishy(match);
        
        SwitchSceneTo();
    }

    public void SaveSquishyValueInGarden(AbstractEntity abstractEntity)
    {
        if (abstractEntity is not SoftBodyEntity) return;
        
        var softBody = abstractEntity.GetComponent<SoftBodyEntity>();
        
        if (softBody == null)
            return;

        SquishyIdentity identity = softBody.GetComponentInParent<SquishyIdentity>(true);
        if (identity == null || identity.SourceSquishy == null || identity.SourceSquishy.SquishyPrefabCollection == null)
        {
            Debug.LogWarning("SuikaGameFonction : ajoute SquishyIdentity sur le prefab et renseigne Source Squishy.", softBody);
            return;
        }

        GameObject sourcePrefab = identity.SourceSquishy.SquishyPrefabCollection;
        Squishy match = null;
        if (gardenCatalogue != null)
        {
            foreach (Squishy candidate in gardenCatalogue)
            {
                if (candidate == null || candidate.SquishyPrefabCollection != sourcePrefab)
                    continue;
                
                if (match != null && match != candidate)
                {
                    Debug.LogWarning($"SuikaGameFonction : plusieurs Squishy utilisent le prefab '{sourcePrefab.name}'. Jardin inchange.", softBody);
                    return;
                }

                match = candidate;
            }
        }

        if (match == null || match != identity.SourceSquishy)
        {
            Debug.LogWarning("SuikaGameFonction : le Source Squishy doit etre present dans Garden Catalogue. Jardin inchange.", softBody);
            return;
        }

        SaveSystem.SetGardenSquishy(match);
        
        SwitchSceneTo();
    }

    public Squishy GetSquishyValueInGarden()
    {
        return SaveSystem.GetGardenSquishy(gardenCatalogue);
    }

    public void OnValidateSoftBodyDetection(AbstractEntity currentAbstractEntity)
    {
        if (currentAbstractEntity == null || currentAbstractEntity is not SoftBodyEntity) return;

        _currentSoftBodyEntity = currentAbstractEntity.GetComponent<SoftBodyEntity>();

        if (_currentSoftBodyEntity.gameObject.layer == LayerMask.NameToLayer("Grabbed"))
        {
            StartCoroutine(WaitForValidation());
        }


    }

    private IEnumerator WaitForValidation()
    {
        float elapsed = 0f;
        while (true)
        {
            yield return null;
            if (_currentSoftBodyEntity == null) yield break;
            if ((currentPhysicsManager != null && currentPhysicsManager.IsPaused)
                || (currentSuikaManager != null && currentSuikaManager.IsPaused)) continue;
            elapsed += Time.deltaTime;
            if (elapsed >= Mathf.Max(0f, minTimeToValidate)) break;
        }

        if (_currentSoftBodyEntity)
        {
            podiumManager.ResetPodiumByEntity(_currentSoftBodyEntity);
            _currentSoftBodyEntity = null;
        }
    }

    public void OnInvalidateSoftBodyDetection(AbstractEntity currentAbstractEntity)
    {
        if (currentAbstractEntity == null || currentAbstractEntity is not SoftBodyEntity) return;

        if (_currentSoftBodyEntity == currentAbstractEntity)
        {
            _currentSoftBodyEntity = null;
        }
    }
    
}
