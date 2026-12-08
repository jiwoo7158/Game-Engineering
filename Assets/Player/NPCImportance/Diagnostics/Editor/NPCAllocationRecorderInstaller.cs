using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class NPCAllocationRecorderInstaller
{
    [MenuItem("Tools/GameEngineering/NPC Allocation/Install Recorder In Active Scene")]
    private static void Install()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("[NPCAllocation] Stop Play before installing the recorder.");
            return;
        }
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        PlayerDistanceLevelController target = null;
        int count = 0;
        foreach (var candidate in Object.FindObjectsByType<PlayerDistanceLevelController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (candidate.gameObject.scene != scene) continue;
            target = candidate;
            count++;
        }
        if (count != 1)
        {
            Debug.LogWarning($"[NPCAllocation] Expected one player allocator in the active scene; found {count}. Add NPC Allocation Recorder to the intended player manually.");
            return;
        }
        var recorder = target.GetComponent<NPCAllocationRecorder>();
        if (recorder == null)
        {
            recorder = Undo.AddComponent<NPCAllocationRecorder>(target.gameObject);
            EditorSceneManager.MarkSceneDirty(scene);
        }
        Selection.activeGameObject = target.gameObject;
        EditorGUIUtility.PingObject(recorder);
        Debug.Log("[NPCAllocation] Recorder ready on player. Set Condition Label, then save the scene. Policy settings were preserved.", recorder);
    }
}
