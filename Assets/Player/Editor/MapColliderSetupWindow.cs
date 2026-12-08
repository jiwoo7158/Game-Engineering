using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace GameEngineering.PlayerTools.Editor
{
    public sealed class MapColliderSetupWindow : EditorWindow
    {
        private sealed class Candidate
        {
            public MeshFilter Filter;
            public bool Selected;
        }
        private GameObject root;
        private readonly List<Candidate> candidates = new();
        private Vector2 scroll;
        private string report = "그룹 선택 후 검사하세요.";

        [MenuItem("Tools/GameEngineering/Map Collider Setup")]
        private static void Open()
        {
            var window = GetWindow<MapColliderSetupWindow>("Map Colliders");
            window.root = Selection.activeGameObject;
        }

        private bool ValidRoot() => root != null && !EditorUtility.IsPersistent(root) &&
            root.scene.IsValid() && root.scene.isLoaded &&
            PrefabStageUtility.GetPrefabStage(root) == null;

        private bool Eligible(MeshFilter filter)
        {
            if (!ValidRoot() || filter == null || filter.sharedMesh == null ||
                !filter.gameObject.activeInHierarchy ||
                !(filter.transform == root.transform || filter.transform.IsChildOf(root.transform))) return false;
            var renderer = filter.GetComponent<MeshRenderer>();
            if (renderer == null || !renderer.enabled) return false;
            // Compound colliders, animated/dynamic objects and LODs need manual review.
            if (filter.GetComponentInChildren<Collider>(true) != null) return false;
            for (Transform t = filter.transform; t != null; t = t.parent)
                if (t.GetComponent<Collider>() != null || t.GetComponent<Rigidbody>() != null ||
                    t.GetComponent<ArticulationBody>() != null || t.GetComponent<LODGroup>() != null ||
                    t.GetComponent<Animator>() != null) return false;
            return true;
        }

        private void Scan()
        {
            candidates.Clear();
            if (!ValidRoot()) { report = "씬 안의 맵 그룹을 선택하세요. 프리팹 편집 모드는 제외됩니다."; return; }
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            foreach (var filter in filters)
                if (Eligible(filter)) candidates.Add(new Candidate { Filter = filter });
            report = $"Mesh Filter {filters.Length}개 / 추가 후보 {candidates.Count}개 / 제외 {filters.Length - candidates.Count}개";
        }

        private void AddSelected()
        {
            if (!ValidRoot() || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Add map mesh colliders");
            int added = 0;
            try
            {
                foreach (var row in candidates)
                {
                    if (!row.Selected || !Eligible(row.Filter)) continue;
                    var collider = Undo.AddComponent<MeshCollider>(row.Filter.gameObject);
                    collider.sharedMesh = row.Filter.sharedMesh;
                    collider.convex = false;
                    collider.isTrigger = false;
                    if (PrefabUtility.IsPartOfPrefabInstance(collider))
                        PrefabUtility.RecordPrefabInstancePropertyModifications(collider);
                    added++;
                }
                if (added > 0) EditorSceneManager.MarkSceneDirty(root.scene);
            }
            finally { Undo.CollapseUndoOperations(group); }
            Scan();
            report = $"{added}개 추가 완료. Ctrl+Z로 취소 가능. 씬은 자동 저장하지 않습니다.\n" + report;
            Debug.Log($"[MapColliderSetup] Root={root.name}, Added={added}", root);
        }

        private void OnGUI()
        {
            EditorGUILayout.HelpBox("WorldRoot 또는 바닥·건물 하위 그룹을 지정하세요. 장식·잎·작은 소품은 체크하지 마세요. 기존 Collider(부모/자식 포함), Rigidbody, Animator, LOD 대상은 제외됩니다.", MessageType.Info);
            using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();
                var nextRoot = (GameObject)EditorGUILayout.ObjectField("검사할 맵 그룹", root, typeof(GameObject), true);
                if (EditorGUI.EndChangeCheck()) { root = nextRoot; candidates.Clear(); report = "그룹 변경: 다시 검사하세요."; }
                if (GUILayout.Button("선택 그룹 검사 / 새로고침")) Scan();
                EditorGUILayout.HelpBox(report, MessageType.None);
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("후보 모두 체크")) foreach (var row in candidates) row.Selected = true;
                if (GUILayout.Button("모두 해제")) foreach (var row in candidates) row.Selected = false;
                EditorGUILayout.EndHorizontal();
                int selected = 0;
                scroll = EditorGUILayout.BeginScrollView(scroll);
                foreach (var row in candidates)
                {
                    if (row.Filter == null) continue;
                    EditorGUILayout.BeginHorizontal();
                    row.Selected = EditorGUILayout.Toggle(row.Selected, GUILayout.Width(20));
                    if (row.Selected) selected++;
                    string path = AnimationUtility.CalculateTransformPath(row.Filter.transform, root.transform);
                    if (GUILayout.Button(string.IsNullOrEmpty(path) ? root.name : path, EditorStyles.label))
                        EditorGUIUtility.PingObject(row.Filter.gameObject);
                    EditorGUILayout.EndHorizontal();
                }
                EditorGUILayout.EndScrollView();
                using (new EditorGUI.DisabledScope(selected == 0 || !ValidRoot()))
                    if (GUILayout.Button($"체크한 {selected}개에 Mesh Collider 추가")) AddSelected();
            }
        }
    }
}
