# Game Engineering · AI LOD

## 프로젝트 소개

플레이어의 대화와 마을에서 일어나는 사건에 반응하는 NPC를 Unity로 구현했습니다. NPC마다 거리, 중요도, 최근 인지한 사건을 고려해 **AI LOD(Level of Detail)**를 배정합니다. 기본 순찰과 규칙 기반 반응은 Unity가 처리하고, 대화와 상황에 따른 행동 결정에는 Unity 프로세스 안에서 실행되는 Qwen 4B를 사용합니다.

![FinalScene의 마을과 NPC 배치를 위에서 본 화면](Assets/Docs/Images/A-1_cover_20261206_050646_404.png)

![FinalScene의 3인칭 시점에서 NPC Alex와 대화하는 화면](Assets/Docs/Images/A-2_20261206_050646_815.png)

![FinalScene의 탑뷰에서 테스트하는 데모 동영상](Assets/Docs/Images/게임공학_최종발표_데모동영상_처음10초_마지막30초.gif)

| 처리 레벨 | NPC 동작 |
| --- | --- |
| 1 | 정해진 경로를 순찰하고 현재 감정에 맞는 애니메이션을 재생합니다. |
| 2 | 공 충돌이나 폭죽 같은 사건에 규칙 기반으로 반응합니다. 설정에 따라 AI가 짧은 생각이나 인사말을 생성합니다. |
| 3 | 플레이어와 대화하거나, 상황과 기억을 바탕으로 다음 행동과 표현을 고릅니다. Unity가 이동과 애니메이션을 실행합니다. |

NPC는 자신이 인지한 사건과 플레이어와 나눈 대화를 세션 중에 기억합니다. 관련 기억은 이후 대화와 행동에 반영됩니다. `FinalScene`에서는 공 낙하, 폭죽, 경적, 마을 안내 방송, 다리 통행 재개, 신호등 고장에 대한 반응을 비교할 수 있습니다.

### Unity에서 실행

1. Git LFS를 설치한 뒤 저장소를 클론하고 `git lfs pull`로 Qwen GGUF 두 조각을 받습니다.
2. Unity `6000.3.9f1`로 프로젝트를 열고 [FinalScene](Assets/Scenes/FinalScene.unity)을 실행합니다.
3. 시작 화면에서 CPU 또는 Vulkan GPU 추론을 선택합니다.
4. `F4`로 탑뷰와 3인칭을 전환합니다. 탑뷰에서는 사건을 선택하고 맵을 클릭해 반응을 확인합니다. 3인칭에서는 NPC에게 가까이 가서 `E`로 대화합니다.

Windows x64 빌드는 `AI/Qwen`에 모델 두 조각을 자동으로 복사합니다. 실행 파일과 같은 위치에 이 폴더를 유지하면 별도의 AI 서버 없이 실행할 수 있습니다.

## 코드 구조

| 영역 | 흐름과 주요 코드 |
| --- | --- |
| 레벨 배정과 행동 | `PlayerDistanceLevelController`가 플레이어 주변 NPC를 감지합니다. `NPCLevelBudget`이 처리 레벨을 배정하면 `NPCLevelController`가 레벨별 행동을 실행합니다. [거리 감지](Assets/Player/Scripts/PlayerDistanceLevelController.cs) · [레벨 배정](Assets/Player/NPCImportance/NPCLevelBudget.cs) · [레벨 컨트롤러](Assets/Scripts/NPC/NPCLevelController.cs) |
| 사건과 감정 | 충돌 센서, 청각 인지, 맵 관측으로 NPC마다 인지할 사건을 판정합니다. `NPCEmotionState`가 감정을 갱신하고 행동 코드가 이동과 애니메이션을 반영합니다. [사건 정의](Assets/DemoEval/Scripts/Events) · [청각 인지](Assets/Perception/AudioSaliency) · [감정 상태](Assets/Scripts/NPC/NPCEmotionState.cs) |
| 기억과 대화 | `NPCMemoryStore`는 기억을 저장하고 관련성, 중요도, 최근성에 따라 검색합니다. `LocalQwenDialogueReplyProvider`가 질문과 관련 기억을 프롬프트로 구성합니다. 대화 종료 후에는 NPC가 기억하는 플레이어의 인상을 갱신할 수 있습니다. [기억 저장소](Assets/Scripts/Memory/NPCMemoryStore.cs) · [대화 공급자](Assets/Scripts/Dialogue/LocalQwenDialogueReplyProvider.cs) |
| AI 행동과 로컬 추론 | `NPCLevel3Behaviour`가 상황과 행동 후보를 `DecideActionAsync()`에 넘기고, 반환된 결정을 NavMesh 이동과 표현으로 실행합니다. `LocalQwen`은 P/Invoke로 네이티브 플러그인을 호출하며, llama.cpp가 GGUF 모델로 대화·행동·생각·기억 요약을 생성합니다. [레벨 3 행동](Assets/Scripts/NPC/NPCLevel3Behaviour.cs) · [C# 추론 API](Assets/Scripts/AI/LocalQwen.cs) · [네이티브 플러그인](Native/LocalQwen) |
| 시연과 측정 | `DemoEvalController`가 시점 전환과 사건 시연을 관리합니다. `NpcSurveyRunner`로 사건 이후의 NPC 답변을 수집하고, `AIMetricsRecorder`로 요청 시간, 토큰 수, 프레임과 하드웨어 지표를 기록할 수 있습니다. [시연 컨트롤러](Assets/DemoEval/Scripts/DemoEvalController.cs) · [사건 설문](Assets/DemoEval/Scripts/NpcSurveyRunner.cs) · [성능 측정](Assets/Scripts/AI/AIMetricsRecorder.cs) |

구현 세부 내용과 실험 결과는 [프로젝트 문서](Assets/Docs)에서 볼 수 있습니다.
