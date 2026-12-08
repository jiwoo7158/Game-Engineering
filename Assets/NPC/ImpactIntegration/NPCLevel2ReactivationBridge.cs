using System.Collections;
using UnityEngine;

namespace GameEngineering.ImpactIntegration
{
    // Compatibility bridge for deactivating/reactivating the whole NPC GameObject.
    [DisallowMultipleComponent, RequireComponent(typeof(NPCLevelController), typeof(NPCLevel2Behaviour))]
    public sealed class NPCLevel2ReactivationBridge : MonoBehaviour
    {
        private bool hasEnabled;
        private void OnEnable()
        {
            if (hasEnabled) StartCoroutine(Restore());
            hasEnabled = true;
        }
        private IEnumerator Restore()
        {
            yield return null;
            var controller = GetComponent<NPCLevelController>();
            var behaviour = GetComponent<NPCLevel2Behaviour>();
            if (isActiveAndEnabled && controller.isActiveAndEnabled && behaviour.isActiveAndEnabled &&
                controller.CurrentLevel == INPCLevelBehaviour.NPCLevel.Level2)
            {
                behaviour.Exit();
                behaviour.Enter();
            }
        }
        private void OnDisable() => StopAllCoroutines();
    }
}
