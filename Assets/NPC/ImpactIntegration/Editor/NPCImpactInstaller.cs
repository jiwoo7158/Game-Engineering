using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GameEngineering.ImpactIntegration.Editor
{
    public static class NPCImpactInstaller
    {
        [MenuItem("Tools/NPC/Install Impact Integration in Active Scene")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            if (!scene.IsValid() || !scene.isLoaded) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Install NPC Impact Integration");
            bool hasLedger = false;
            int count = 0;
            foreach (var root in scene.GetRootGameObjects())
            {
                hasLedger |= root.GetComponentInChildren<NPCImpactLedger>(true) != null;
                foreach (var sensor in root.GetComponentsInChildren<NPCHearingSensor>(true))
                {
                    if (!sensor.TryGetComponent<NPCImpactRelay>(out _))
                        Undo.AddComponent<NPCImpactRelay>(sensor.gameObject);
                    if (sensor.TryGetComponent<NPCLevelController>(out _) &&
                        sensor.TryGetComponent<NPCLevel2Behaviour>(out _) &&
                        !sensor.TryGetComponent<NPCLevel2ReactivationBridge>(out _))
                        Undo.AddComponent<NPCLevel2ReactivationBridge>(sensor.gameObject);
                    count++;
                }
            }
            if (!hasLedger)
            {
                var manager = new GameObject("NPCImpactLedger");
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(manager, scene);
                Undo.RegisterCreatedObjectUndo(manager, "Create impact ledger");
                Undo.AddComponent<NPCImpactLedger>(manager);
            }
            Undo.CollapseUndoOperations(group);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"Installed impact integration for {count} sensors. Review and save the scene.");
        }
    }
}
