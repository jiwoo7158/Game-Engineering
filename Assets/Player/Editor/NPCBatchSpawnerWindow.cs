using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using GameEngineering.ImpactIntegration;
using GameEngineering.Perception.AudioSaliency.Integration;
using Object = UnityEngine.Object;

namespace GameEngineering.PlayerTools.Editor
{
    public sealed class NPCBatchSpawnerWindow : EditorWindow
    {
        private NPCIdentity template;
        private int targetCount = 10;
        private float spacing = 5f;
        private float patrolLength = 4f;
        private float importance = 0.2f;
        private bool greeting = true;
        private string report = "정상 NPC 루트를 선택한 뒤 검사하세요.";
        private readonly List<Vector3> starts = new();
        private readonly List<Vector3> ends = new();
        private Vector2 scroll;
        private static readonly string[] Names = { "Taylor", "Casey", "Riley", "Jordan", "Avery", "Quinn", "Robin", "Sam", "Drew", "Blake" };

        [MenuItem("Tools/GameEngineering/NPC Batch Spawner")]
        private static void Open()
        {
            var window = GetWindow<NPCBatchSpawnerWindow>("NPC Batch Spawner");
            window.template = Selection.activeGameObject != null ? Selection.activeGameObject.GetComponentInParent<NPCIdentity>() : null;
        }

        private static SerializedProperty Required(SerializedObject data, string name)
        {
            return data.FindProperty(name) ?? throw new InvalidOperationException($"{data.targetObject.GetType().Name}.{name} 필드가 변경되었습니다. 생성 중단.");
        }

        private List<NPCIdentity> SceneNpcs() => Object.FindObjectsByType<NPCIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Where(n => n.gameObject.scene == template.gameObject.scene).ToList();

        private void ValidateTemplate()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Play 종료 후 사용하세요.");
            if (template == null || EditorUtility.IsPersistent(template) || !template.gameObject.scene.isLoaded ||
                PrefabStageUtility.GetPrefabStage(template.gameObject) != null) throw new InvalidOperationException("열린 씬의 NPC 루트를 지정하세요.");
            if (!template.gameObject.activeInHierarchy || template.GetComponentsInChildren<NPCIdentity>(true).Length != 1)
                throw new InvalidOperationException("활성 상태이며 Identity가 하나인 NPC를 선택하세요.");
            Type[] required = { typeof(NavMeshAgent), typeof(NavMeshPingPongPatrol), typeof(NPCInteraction), typeof(NPCHearingSensor),
                typeof(NPCEmotionUI), typeof(NPCLevelController), typeof(NPCLevel1Behaviour), typeof(NPCLevel2Behaviour), typeof(NPCLevel3Behaviour),
                typeof(NPCImportanceSettings), typeof(NPCMemoryStore), typeof(NPCImpactRelay) };
            foreach (Type type in required)
            {
                var c = template.GetComponent(type);
                if (c == null || (c is Behaviour b && !b.enabled)) throw new InvalidOperationException($"원본 {type.Name} 누락 또는 비활성.");
            }
            foreach (var t in template.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject) > 0) throw new InvalidOperationException("원본에 Missing Script가 있습니다.");
            var animator = template.GetComponentInChildren<Animator>();
            if (animator == null || animator.runtimeAnimatorController == null) throw new InvalidOperationException("Animator/Controller 누락.");
            if (!template.GetComponentsInChildren<Collider>().Any(c => c.enabled && !c.isTrigger)) throw new InvalidOperationException("상호작용 Collider 누락.");
            foreach (var p in Object.FindObjectsByType<PlayerInteraction>(FindObjectsSortMode.None))
                if (p.gameObject.scene == template.gameObject.scene && !template.GetComponentsInChildren<Collider>().Any(c => c.enabled && !c.isTrigger && p.IsNpcInteractionLayer(c.gameObject.layer)))
                    throw new InvalidOperationException("원본 Collider 레이어가 PlayerInteraction의 NPC Layers에 없습니다.");
            var allIds = Object.FindObjectsByType<NPCIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in allIds)
                if (string.IsNullOrWhiteSpace(n.Id) || !used.Add(n.Id)) throw new InvalidOperationException("열린 씬에 빈 ID/중복 ID가 있습니다: " + n.name + " / " + n.Id);
            var emotion = new SerializedObject(template.GetComponent<NPCEmotionUI>());
            foreach (string field in new[] { "emotionCanvas", "emotionText" })
                if (Required(emotion, field).objectReferenceValue == null) throw new InvalidOperationException("감정 UI 연결 누락: " + field);
            AuditReferences(template.gameObject, true);
        }

        private static void AuditReferences(GameObject npc, bool allowPatrol)
        {
            foreach (var component in npc.GetComponentsInChildren<Component>(true))
            {
                if (component == null) throw new InvalidOperationException("Missing Component");
                var serialized = new SerializedObject(component);
                var it = serialized.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var value = it.objectReferenceValue;
                    if (value == null || EditorUtility.IsPersistent(value)) continue;
                    Transform t = value is GameObject go ? go.transform : value is Component c ? c.transform : null;
                    if (t == null || t == npc.transform || t.IsChildOf(npc.transform)) continue;
                    if (component is Transform) continue; // Parent hierarchy is intentionally external.
                    if (component is NavMeshPingPongPatrol && (it.propertyPath == "pointA" || it.propertyPath == "pointB")) continue;
                    if (value is Camera) continue; // The scene camera is shared, not cloned.
                    throw new InvalidOperationException($"외부 씬 참조를 검토해야 합니다: {component.GetType().Name}.{it.propertyPath} → {value.name}");
                }
            }
        }

        private bool BuildPlan()
        {
            starts.Clear(); ends.Clear();
            try
            {
                ValidateTemplate();
                int needed = Mathf.Max(0, Mathf.Clamp(targetCount, 1, 50) - SceneNpcs().Count);
                if (needed == 0) { report = "이미 목표 NPC 수 이상입니다. 추가하지 않습니다."; return true; }
                var agent = template.GetComponent<NavMeshAgent>();
                var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask & (1 << NavMesh.GetAreaFromName("Walkable")) };
                if (!NavMesh.SamplePosition(template.transform.position, out var anchor, 2f, filter)) throw new InvalidOperationException("원본 NPC 근처에 해당 Agent Type의 Walkable NavMesh가 없습니다.");
                var occupied = SceneNpcs().Select(n => n.transform.position).ToList();
                float separation = Mathf.Max(spacing, agent.radius * 2 + 0.5f);
                var path = new NavMeshPath();
                for (int i = 1; i <= 800 && starts.Count < needed; i++)
                {
                    float angle = i * 2.399963f;
                    float radius = separation * Mathf.Sqrt(i);
                    Vector3 guess = anchor.position + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
                    if (!NavMesh.SamplePosition(guess, out var hit, 2f, filter) || Mathf.Abs(hit.position.y - anchor.position.y) > 3f) continue;
                    if (occupied.Any(p => Vector3.Distance(p, hit.position) < separation)) continue;
                    if (!NavMesh.CalculatePath(anchor.position, hit.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                    float r = Mathf.Max(.1f, agent.radius);
                    if (Physics.CheckCapsule(hit.position + Vector3.up * (r + .1f), hit.position + Vector3.up * Mathf.Max(r + .1f, agent.height - r), r, ~0, QueryTriggerInteraction.Ignore)) continue;
                    bool foundEnd = false; Vector3 end = default;
                    for (int k = 0; k < 12; k++)
                    {
                        float a = k * Mathf.PI / 6;
                        Vector3 destination = hit.position + new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a)) * patrolLength;
                        if (!NavMesh.SamplePosition(destination, out var b, 1f, filter) || Vector3.Distance(b.position, hit.position) < 2f) continue;
                        if (!NavMesh.CalculatePath(hit.position, b.position, filter, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                        end = b.position; foundEnd = true; break;
                    }
                    if (!foundEnd) continue;
                    starts.Add(hit.position); ends.Add(end); occupied.Add(hit.position);
                }
                if (starts.Count != needed) throw new InvalidOperationException($"필요 {needed}명 중 배치 가능 {starts.Count}명. 원본 위치/간격/NavMesh를 조정하세요. 부분 생성하지 않습니다.");
                report = $"현재 {SceneNpcs().Count}명 → {needed}명 추가 → 총 {targetCount}명. 경로 검사 통과.\n원본 성격·외형·레이어·감지 설정 유지 / 새 ID·독립 A-B 순찰 / 기억 비움 / 강제 Level3 해제.";
                SceneView.RepaintAll(); return true;
            }
            catch (Exception e) { starts.Clear(); ends.Clear(); report = e.Message; return false; }
        }

        private void Generate()
        {
            if (!BuildPlan() || starts.Count == 0) return;
            Undo.IncrementCurrentGroup(); int group = Undo.GetCurrentGroup(); Undo.SetCurrentGroupName("Generate independent NPC batch");
            try
            {
                var scene = template.gameObject.scene;
                var ids = new HashSet<string>(Object.FindObjectsByType<NPCIdentity>(FindObjectsInactive.Include, FindObjectsSortMode.None).Select(n => n.Id));
                var listeners = Object.FindObjectsByType<SaliencyListener>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                foreach (var listener in listeners) { string value = Required(new SerializedObject(listener), "overrideId").stringValue; if (!string.IsNullOrWhiteSpace(value)) ids.Add(value); }
                var batch = new GameObject("Generated NPCs"); SceneManager.MoveGameObjectToScene(batch, scene); Undo.RegisterCreatedObjectUndo(batch, "Create NPC batch");
                for (int i = 0; i < starts.Count; i++)
                {
                    int number = 1; while (ids.Contains($"npc_{number:000}")) number++;
                    string id = $"npc_{number:000}"; ids.Add(id);
                    string display = Names[i % Names.Length] + " " + number.ToString("00");
                    var npc = Object.Instantiate(template.gameObject, starts[i], template.transform.rotation, batch.transform);
                    Undo.RegisterCreatedObjectUndo(npc, "Create NPC"); npc.name = display;
                    // Preserve source world scale even if its parent is scaled.
                    npc.transform.localScale = template.transform.lossyScale;
                    var identity = new SerializedObject(npc.GetComponent<NPCIdentity>());
                    Required(identity,"npcId").stringValue = id; Required(identity,"displayName").stringValue = display; identity.ApplyModifiedPropertiesWithoutUndo();
                    var memory = new SerializedObject(npc.GetComponent<NPCMemoryStore>()); Required(memory,"memories").ClearArray(); memory.ApplyModifiedPropertiesWithoutUndo();
                    var level = new SerializedObject(npc.GetComponent<NPCLevelController>());
                    Required(level,"forceLevel3ForTesting").boolValue = false;
                    foreach(string f in new[]{"currentLevel","distanceLevel","processingLevel"}) Required(level,f).enumValueIndex = 0;
                    level.ApplyModifiedPropertiesWithoutUndo();
                    var settings = new SerializedObject(npc.GetComponent<NPCImportanceSettings>());
                    Required(settings,"characterImportance").floatValue = importance; Required(settings,"allowProactiveGreeting").boolValue = greeting; settings.ApplyModifiedPropertiesWithoutUndo();
                    var listener = npc.GetComponent<SaliencyListener>(); if(listener == null) listener = Undo.AddComponent<SaliencyListener>(npc);
                    var sound = new SerializedObject(listener); Required(sound,"overrideId").stringValue = ""; Required(sound,"overrideName").stringValue = ""; sound.ApplyModifiedPropertiesWithoutUndo();
                    listener.enabled = true;
                    var patrol = new SerializedObject(npc.GetComponent<NavMeshPingPongPatrol>());
                    var route = new GameObject(id + " Patrol"); route.transform.SetParent(batch.transform, false); Undo.RegisterCreatedObjectUndo(route,"Create route");
                    foreach (string key in new[] { "pointA", "pointB" })
                    {
                        var point = new GameObject(key); point.transform.SetParent(route.transform, false); point.transform.position = key == "pointA" ? starts[i] : ends[i];
                        Undo.RegisterCreatedObjectUndo(point,"Create patrol point"); Required(patrol,key).objectReferenceValue = point.transform;
                    }
                    patrol.ApplyModifiedPropertiesWithoutUndo();
                    var emotionState = npc.GetComponent<NPCEmotionState>();
                    if (emotionState != null) { var state = new SerializedObject(emotionState); foreach(string field in new[]{"fear","sadness","happiness","anger"}) Required(state,"values."+field).floatValue=0; state.ApplyModifiedPropertiesWithoutUndo(); }
                    AuditReferences(npc, false);
                }
                EditorSceneManager.MarkSceneDirty(scene); Selection.activeGameObject = batch;
                Undo.CollapseUndoOperations(group);
                report = $"{starts.Count}명 생성 완료. 총 {SceneNpcs().Count}명. Ctrl+Z로 전체 취소 가능. 씬은 자동 저장하지 않습니다.";
                starts.Clear(); ends.Clear(); Debug.Log("[NPCBatch] " + report, batch);
            }
            catch(Exception e) { Undo.RevertAllDownToGroup(group); report="생성 취소·원복: " + e.Message; Debug.LogException(e); }
        }

        private void OnEnable() => SceneView.duringSceneGui += DrawPreview;
        private void OnDisable() => SceneView.duringSceneGui -= DrawPreview;
        private void DrawPreview(SceneView view)
        {
            Handles.color = Color.cyan;
            for(int i=0;i<starts.Count;i++) { Handles.DrawWireDisc(starts[i],Vector3.up,.5f); Handles.DrawDottedLine(starts[i],ends[i],5); Handles.Label(starts[i],"New NPC " + (i+1)); }
        }
        private void OnGUI()
        {
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
            {
                EditorGUI.BeginChangeCheck();
                template=(NPCIdentity)EditorGUILayout.ObjectField("원본 NPC",template,typeof(NPCIdentity),true);
                targetCount=EditorGUILayout.IntSlider("목표 총 NPC 수",targetCount,1,50);
                spacing=EditorGUILayout.Slider("배치 간격 (m)",spacing,2,15);
                patrolLength=EditorGUILayout.Slider("순찰 거리 (m)",patrolLength,2,12);
                importance=EditorGUILayout.Slider("새 NPC 중요도",importance,0,1);
                greeting=EditorGUILayout.Toggle("새 NPC 인사 허용",greeting);
                if(EditorGUI.EndChangeCheck()) { starts.Clear(); ends.Clear(); }
                EditorGUILayout.HelpBox("원본 주변의 연결된 Walkable NavMesh에 배치합니다. 원본과 기존 NPC는 수정하지 않습니다. 새 NPC의 역할·성격·외형은 원본을 따릅니다.",MessageType.Info);
                if(GUILayout.Button("1. 검사 및 배치 미리보기")) BuildPlan();
                using(new EditorGUI.DisabledScope(starts.Count==0)) if(GUILayout.Button("2. 부족한 NPC 생성")) Generate();
                scroll=EditorGUILayout.BeginScrollView(scroll); EditorGUILayout.HelpBox(report,MessageType.None); EditorGUILayout.EndScrollView();
            }
        }
    }
}
