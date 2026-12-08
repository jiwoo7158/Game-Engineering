using UnityEngine;
using NPCLevel = INPCLevelBehaviour.NPCLevel;

public sealed class NPCLevelController : MonoBehaviour
{
    [SerializeField] private NPCLevel currentLevel;
    [SerializeField] private NPCLevel distanceLevel;
    [SerializeField] private NPCLevel processingLevel;

    [Header("Testing only")]
    [Tooltip("Forces Level3 and may run autonomous LLM decisions. Bypasses normal L1/L2 allocation. Keep OFF for normal gameplay and budget tests.")]
    [SerializeField] private bool forceLevel3ForTesting = false;

    [Header("Level Materials")]
    [SerializeField] private Material level1Material;
    [SerializeField] private Material level2Material;
    [SerializeField] private Material level3Material;

    private NPCLevel1Behaviour _level1;
    private NPCLevel2Behaviour _level2;
    private NPCLevel3Behaviour _level3;
    private INPCLevelBehaviour _currentBehaviour;
    private NPCInteraction _interaction;
    private Renderer[] _renderers;
    private bool _conversationActive;
    private NPCLevel? _fixedProcessingLevel;
    private bool _previousTestOverride;
    private bool _testWarningShown;

    public NPCLevel CurrentLevel => currentLevel;
    public NPCLevel DistanceLevel => distanceLevel;
    public NPCLevel ProcessingLevel => processingLevel;
    public bool IsLevel3TestOverride => forceLevel3ForTesting;

    private void Awake()
    {
        processingLevel = distanceLevel;
        _previousTestOverride = forceLevel3ForTesting;
        _level1 = GetComponent<NPCLevel1Behaviour>();
        _level2 = GetComponent<NPCLevel2Behaviour>();
        _level3 = GetComponent<NPCLevel3Behaviour>();
        _interaction = GetComponent<NPCInteraction>();
        _renderers = GetComponentsInChildren<Renderer>(true);
    }

    private void Start()
    {
        SetLevel(currentLevel);
    }

    private void Update()
    {
        bool conversationActive = _interaction != null && _interaction.IsTalking;
        if (_conversationActive != conversationActive || _previousTestOverride != forceLevel3ForTesting)
        {
            _previousTestOverride = forceLevel3ForTesting;
            SetConversationActive(conversationActive);
        }

        _currentBehaviour?.Tick();
    }

    // Compatibility for existing distance-only callers.
    public void SetDistanceLevel(NPCLevel newLevel) => SetProcessingLevel(newLevel, newLevel);

    public void SetProcessingLevel(NPCLevel newLevel, NPCLevel distanceBaseline)
    {
        // The allocator provides the background L1/L2 level during dialogue.
        distanceLevel = distanceBaseline == NPCLevel.Level1 ? NPCLevel.Level1 : NPCLevel.Level2;
        processingLevel = newLevel == NPCLevel.Level1 ? NPCLevel.Level1 : NPCLevel.Level2;
        _conversationActive = _interaction != null && _interaction.IsTalking;
        ApplyProcessingLevel();
    }

    public void SetConversationActive(bool active)
    {
        _conversationActive = active;
        ApplyProcessingLevel();
    }

    internal void SetFixedProcessingLevel(NPCLevel? level)
    {
        if (_fixedProcessingLevel == level)
            return;

        _fixedProcessingLevel = level;
        _conversationActive = _interaction != null && _interaction.IsTalking;
        ApplyProcessingLevel();
    }

    private void ApplyProcessingLevel()
    {
        SetLevel(_conversationActive ? NPCLevel.Level3 : (_fixedProcessingLevel ?? processingLevel));
    }

    public void SetLevel(NPCLevel newLevel)
    {
        // newLevel = NPCLevel.Level3; // 레벨3테스트용
        if (forceLevel3ForTesting)
        {
            newLevel = NPCLevel.Level3;
            if (!_testWarningShown)
            {
                Debug.LogWarning($"[NPCLevel] {name}: Force Level3 For Testing is ON. Normal allocation is overridden; autonomous LLM decisions may run.", this);
                _testWarningShown = true;
            }
        }
        else
        {
            _testWarningShown = false;
        }
        if (_currentBehaviour != null && currentLevel == newLevel)
            return;

        _currentBehaviour?.Exit();
        currentLevel = newLevel;
        ApplyLevelMaterial(newLevel);

        _currentBehaviour = newLevel switch
        {
            NPCLevel.Level1 => _level1,
            NPCLevel.Level2 => _level2,
            NPCLevel.Level3 => _level3,
            _ => null
        };

        _currentBehaviour?.Enter();
    }

    private void ApplyLevelMaterial(NPCLevel level)
    {
        Material material = level switch
        {
            NPCLevel.Level1 => level1Material,
            NPCLevel.Level2 => level2Material,
            NPCLevel.Level3 => level3Material,
            _ => null
        };

        if (material == null)
            return;

        foreach (Renderer renderer in _renderers)
        {
            Material[] materials = renderer.sharedMaterials;
            for (int index = 0; index < materials.Length; index++)
            {
                materials[index] = material;
            }

            renderer.sharedMaterials = materials;
        }
    }
}
