using UnityEngine;

/// <summary>Designer-authored inputs. Role is descriptive, not an implicit importance multiplier.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(NPCIdentity))]
public sealed class NPCImportanceSettings : MonoBehaviour
{
    public enum Role { Civilian, Merchant, Guard, QuestContact }
    [SerializeField] private Role role = Role.Civilian;
    [SerializeField, Range(0f, 1f)] private float characterImportance = 0.2f;
    [Tooltip("Allows PlayerGreetingCoordinator to propose a first-meeting greeting; E is still required for dialogue.")]
    [SerializeField] private bool allowProactiveGreeting;
    public Role CharacterRole => role;
    public float CharacterImportance => Mathf.Clamp01(characterImportance);
    public bool AllowProactiveGreeting => allowProactiveGreeting;
}
