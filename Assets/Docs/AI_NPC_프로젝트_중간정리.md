# AI NPC 프로젝트 중간 정리

> 발표 자료 작성을 위한 중간 정리 문서  
> 기준: 현재 프로젝트에 구현된 Unity 씬, C# 스크립트, LocalQwen 네이티브 플러그인  
> 현재 기본 모델: `Qwen3-4B-Q4_K_M.gguf`

## 1. 프로젝트 개요

이 프로젝트의 목적은 모든 NPC에게 항상 동일한 수준의 AI 연산을 적용하지 않고, 플레이어와의 거리와 상호작용 상태에 따라 NPC의 처리 수준을 나누는 것이다. 멀리 있는 NPC는 이동과 기본 애니메이션만 수행하고, 주변 사건을 감지한 NPC는 규칙 기반으로 반응하며, 플레이어와 직접 대화하는 NPC만 로컬 언어 모델과 기억 검색을 사용한다.

현재 구현의 핵심은 다음과 같다.

- Unity 프로세스 내부에서 Qwen GGUF 모델을 직접 실행한다.
- 플레이어 주변 거리를 기준으로 NPC의 기본 레벨을 결정한다.
- NPC 레벨에 따라 순찰, 사건 반응, 대화 및 감정 표현을 분리한다.
- 공 충돌 사건을 NPC가 거리 기반으로 감지하고 기억할 수 있다.
- NPC별 대화와 사건 기억을 검색해 Qwen 프롬프트에 포함한다.
- AI 호출과 Unity/하드웨어 성능을 한 CSV에서 함께 기록할 수 있다.

발표에서는 테스트 씬의 전체 구성 사진(A-1번)으로 플레이어, 여러 NPC, 맵, 대화 UI가 하나의 실행 환경에 통합되어 있다는 점을 먼저 보여줄 수 있다.

---

## 2. 전체 실행 구조

현재 프로젝트는 크게 플레이어 입력, NPC 레벨 및 행동, 사건 감지, 기억, 대화, 로컬 AI, 성능 기록으로 구성된다.

```text
플레이어 이동·상호작용·공 던지기
        │
        ├─ 거리 감지 ────────────────> NPCLevelController
        │                                │
        │                                ├─ Level 1: 순찰·기본 애니메이션
        │                                ├─ Level 2: 사건 감지·규칙 기반 반응
        │                                └─ Level 3: 직접 상호작용·대화
        │
        ├─ 공 충돌 ─> ThrowableImpact ─> NPCHearingSensor
        │                                  │
        │                                  ├─ NPCLevel2Behaviour 반응
        │                                  └─ NPCImpactRelay ─> NPCMemoryStore
        │
        └─ E 상호작용 ─> DialogueUI ─> LocalQwenDialogueReplyProvider
                                           │
                                           ├─ NPCMemoryStore.Retrieve(...)
                                           ├─ LocalQwen.GenerateAsync(...)
                                           └─ NPCLevel3Behaviour.PlayReply(...)
```

씬에서는 `Player`, `NPC_A`, `NPC_B`, `NPC_C`, `DialogueCanvas`, `ImpactAudioManager`, `NPCImpactLedger`, `AI Metrics`가 주요 실행 오브젝트다. NPC 한 명의 컴포넌트 구성을 펼쳐 놓은 에디터 사진(A-2번)은 각 기능이 한 NPC 루트에 어떻게 결합되는지 설명하는 데 적합하다.

---

## 3. 플레이어와 거리 기반 NPC 레벨

### 3.1 플레이어 기능

현재 테스트 씬의 플레이어는 기본 이동 및 카메라 제어에 Starter Assets의 3인칭 컨트롤러를 사용하고, 프로젝트 전용 기능을 별도 컴포넌트로 연결한다.

- `PlayerInteraction`
  - 화면 중앙 Raycast로 상호작용할 NPC를 찾는다.
  - `E` 입력 시 `BeginDialogue(...)`를 통해 대화를 시작한다.
  - 주요 상태: `IsTalking`, `CurrentTarget`
  - 대화 종료: `EndDialogue()`
- `PlayerThrow`
  - 좌클릭으로 공을 생성하고 던진다.
  - 대화 중이거나 UI 입력 중일 때는 투척을 막는다.
- `PlayerDistanceLevelController`
  - 플레이어를 중심으로 세 개의 거리 영역을 관리한다.
  - 주요 값: `level1Radius`, `level2Radius`, `level3Radius`
  - 숫자 `1` 키로 거리 영역의 시각화를 켜고 끈다.

빨강·노랑·초록 원기둥으로 표현되는 세 거리 영역은 거리 구조 사진(B-1번)으로 제시한다. 각 원기둥은 `NPCDistanceZone`을 가지며, Trigger에 들어온 NPC의 `NPCLevelController`를 추적한다.

### 3.2 거리 레벨 결정

`PlayerDistanceLevelController`는 각 NPC가 어느 영역 안에 있는지 확인하고 `SetDistanceLevel(NPCLevel level)`을 호출한다.

현재 거리만으로 사용하는 기본 레벨은 다음과 같다.

| 조건 | 저장되는 거리 레벨 | 의미 |
|---|---|---|
| 바깥쪽 영역 또는 먼 거리 | `NPCLevel.Level1` | 단순 이동과 기본 상태 |
| 중간·가까운 거리 영역 | `NPCLevel.Level2` | 사건을 감지하고 반응할 수 있는 상태 |
| 플레이어와 직접 대화 | `NPCLevel.Level3` | 대화와 로컬 AI를 사용하는 상태 |

가장 가까운 초록 영역 자체가 자동으로 3레벨을 부여하는 것은 아니다. 현재 구현에서 3레벨은 거리보다 직접 상호작용 여부가 우선하며, `NPCLevelController.SetConversationActive(true)`가 호출될 때 활성화된다. 따라서 거리 레벨과 실제 동작 레벨을 분리해, 가까이 있다는 이유만으로 모든 NPC가 Qwen을 호출하지 않도록 구성되어 있다.

NPC의 현재 레벨은 머티리얼 색상으로도 확인할 수 있다. Level 1·2·3의 파스텔 빨강·노랑·초록 머티리얼을 적용한 비교 사진(B-2번)을 사용하면 레벨 전환을 한 화면에서 설명할 수 있다.

---

## 4. NPC 레벨과 행동 분리

### 4.1 공통 인터페이스와 컨트롤러

`INPCLevelBehaviour`는 레벨 행동이 공통으로 가져야 할 최소 생명주기를 정의한다.

```csharp
void Enter();
void Exit();
void Tick();
```

같은 파일의 `NPCLevel` 열거형은 `Level1`, `Level2`, `Level3`을 정의한다.

각 NPC에 부착된 `NPCLevelController`는 다음 상태를 관리한다.

- `currentLevel`: 현재 실제 동작 레벨
- `distanceLevel`: 거리 영역에서 계산된 레벨
- `level1Behaviour`, `level2Behaviour`, `level3Behaviour`: 레벨별 행동 컴포넌트
- `level1Material`, `level2Material`, `level3Material`: 레벨 확인용 머티리얼

중요 함수는 `SetDistanceLevel(...)`, `SetConversationActive(...)`, `SetLevel(...)`이다. 레벨이 바뀌면 이전 행동의 `Exit()`를 호출하고, 새 행동의 `Enter()`를 호출한 뒤 머티리얼을 변경한다. 실행 중 NPC Inspector에서 현재 레벨과 연결된 행동을 확인하는 사진(B-3번)을 넣으면 컨트롤러와 개별 행동의 관계를 보여줄 수 있다.

### 4.2 Level 1: 기본 순찰

`NPCLevel1Behaviour`는 `Enter()`에서 `NavMeshPingPongPatrol`의 순찰을 재개하고 기본 감정 애니메이션으로 되돌린다. 현재 1레벨은 설계 의도대로 별도의 AI 판단 없이 이동, Idle, Walk 같은 기본 동작만 담당한다.

`NavMeshPingPongPatrol`은 두 지점 사이를 NavMesh로 왕복한다. 주요 설정은 `pointA`, `pointB`, `waitTime`, `arrivalThreshold`이며, 대화와 레벨 상태에 따라 이동을 잠시 멈출 수 있다.

주요 제어 함수는 다음과 같다.

- `SetConversationPaused(bool paused)`
- `SetLevelPaused(bool paused)`
- `SetAnimationState(NPCEmotion emotion, bool talking)`

NPC가 두 순찰 지점 사이를 이동하고 NavMesh Agent가 활성화된 장면은 순찰 사진(B-4번)으로 사용한다.

### 4.3 Level 2: 사건 감지와 규칙 기반 반응

`NPCLevel2Behaviour`는 활성화될 때 `NPCHearingSensor.ImpactHeard` 이벤트를 구독한다. 공 충돌을 들으면 다음 순서로 반응한다.

1. 순찰을 일시 정지한다.
2. 충돌 위치를 바라본다.
3. 감정을 `Fear`로 바꾸고 놀람 애니메이션을 재생한다.
4. `NPCEmotionUI`에 `놀람`을 표시한다.
5. `reactionDuration`이 지난 뒤 기본 상태로 돌아간다.

공이 충돌한 위치와 가까운 NPC만 놀람 UI와 애니메이션을 표시하는 장면(C-1번)은 거리 기반 사건 감지와 Level 2 반응을 동시에 보여준다.

### 4.4 Level 3: 직접 대화와 감정 표현

`NPCLevel3Behaviour`는 플레이어와 직접 상호작용하는 동안 사용된다. Qwen의 답변에서 파싱된 감정을 받아 다음 함수를 실행한다.

```csharp
PlayReply(NPCEmotion emotion, float duration)
```

이 함수는 `NavMeshPingPongPatrol.SetAnimationState(emotion, true)`로 감정별 말하기 애니메이션을 선택하고, `NPCEmotionUI.ShowEmotion(...)`으로 머리 위 감정 UI를 표시한다. 말하기 시간이 끝나면 같은 감정의 Idle 상태로 전환되며, 대화 자체가 종료되면 기본 상태로 돌아간다.

대화창의 감정 태그, 머리 위 감정 UI, NPC의 말하기 애니메이션이 일치하는 장면(D-3번)을 발표에서 제시하면 텍스트 결과가 Unity 행동으로 연결된다는 점을 보여줄 수 있다.

---

## 5. 충돌 사건과 NPC 감지 흐름

### 5.1 공 충돌 이벤트

던져진 공에는 `ThrowableImpact`가 붙어 있다. 충돌 시 `ImpactInfo`를 만들고 정적 이벤트 `ImpactOccurred`로 전달한다.

`ImpactInfo`에 포함되는 핵심 정보는 다음과 같다.

- `EventId`
- `Source`, `Owner`, `HitCollider`
- `Position`, `Normal`
- `RelativeSpeed`, `ImpulseMagnitude`
- `TimeStamp`

`ThrowableImpactAudio`도 같은 이벤트를 구독해 충돌 속도에 따른 3D 사운드를 재생한다. 즉 물리 충돌을 한 번 검출한 뒤, NPC 청각과 충돌음이 같은 사건 정보를 각각 소비한다.

### 5.2 NPC별 청각 센서

각 NPC의 `NPCHearingSensor`는 `ImpactOccurred`를 구독하고, 충돌 위치가 `hearingRadius` 안에 있는지 계산한다. 감지에 성공하면 NPC 정보와 거리가 추가된 `HeardImpact`를 만들어 `ImpactHeard` 이벤트를 발생시킨다.

`HeardImpact`의 주요 정보는 다음과 같다.

- `EventId`, `Impact`
- `ListenerId`, `ListenerName`
- `Position`, `Distance`, `HeardAt`

선택한 NPC의 청취 반경 Gizmo와 충돌 지점을 함께 보이게 한 사진(C-2번)은 동일한 사건이라도 NPC 위치에 따라 감지 결과가 달라진다는 설명에 적합하다.

### 5.3 반응과 기억으로의 분기

감지된 사건은 두 방향으로 전달된다.

```text
NPCHearingSensor.ImpactHeard
        ├─ NPCLevel2Behaviour  → 즉시 놀람 반응
        └─ NPCImpactRelay      → INPCImpactReceiver.ReceiveImpact(...)
                                  └─ NPCMemoryStore → 장기 사용 가능한 세션 기억
```

`NPCImpactRelay`는 `EventId`를 이용해 중복 사건을 걸러내고, 같은 NPC 오브젝트에 있는 `INPCImpactReceiver` 구현체로 전달한다. `NPCMemoryStore`가 이 인터페이스를 직접 구현하므로 기존 충돌 코드에 메모리 전용 의존성을 추가하지 않고 연결된다.

`NPCImpactLedger`는 여러 NPC가 사건을 들었는지 확인하기 위한 전역 디버그 기록이다. 실제 AI 기억은 NPC별 `NPCMemoryStore`가 담당하며 두 역할은 구분된다.

---

## 6. NPC 기억과 Memory Retrieval

### 6.1 기억 저장 구조

`NPCMemoryStore`는 각 NPC에 하나씩 부착되어 해당 NPC의 기억만 저장한다. 기억 한 건은 `NPCMemoryEntry`로 표현된다.

주요 필드는 다음과 같다.

- `memoryId`, `type`, `content`
- `relatedEntityId`, `eventId`
- `createdUtcTicks`
- `importance`, `sentiment`
- `hasPosition`, `position`, `tags`

현재 기억 유형 `NPCMemoryType`은 `Dialogue`, `Impact`, `PlayerAction`, `Fact`로 나뉜다. 실제로 연결된 저장 경로는 대화와 충돌 사건이다.

- `AddDialogue(string playerMessage, string npcReply, float sentiment = 0)`
- `ReceiveImpact(NPCHearingSensor.HeardImpact impact)`
- `AddFact(string content, string relatedEntityId = "", float importance = 0.5f, ...)`

실행 중 한 NPC의 `NPCMemoryStore`에 대화와 충돌 기억이 함께 쌓인 Inspector 사진(E-1번)을 사용하면 NPC별 기억이라는 점을 시각적으로 보여줄 수 있다.

### 6.2 기억 검색과 캐시

대화 전에 `Retrieve(string query, int maxResults = -1)`가 호출된다. 검색 점수는 다음 세 요소를 조합한다.

- 질문과 기억 내용의 단어 일치도인 관련성
- 저장 당시의 중요도
- 기억이 생성된 시점에 따른 최신성

현재 기본 가중치는 `relevanceWeight`, `importanceWeight`, `recencyWeight`로 관리되고, 기본 검색 수는 `defaultResultCount`이다. 같은 질문을 반복할 때 재계산을 줄이기 위해 작은 검색 Cache를 사용하며, 새 기억이 추가되면 `memoryVersion`을 증가시키고 기존 Cache를 무효화한다.

기억 개수가 `maxMemories`를 넘으면 중요도와 최신성을 기준으로 정리한다. 현재 기억은 플레이 세션 동안만 유지되며, 게임을 종료하거나 Play Mode를 다시 시작했을 때 복원하는 파일 저장 기능은 아직 연결하지 않았다.

### 6.3 Qwen 프롬프트 연결

`LocalQwenDialogueReplyProvider.BuildSystemPrompt(...)`는 NPC 이름과 `NPCMemoryStore.Retrieve(message)` 결과를 System Prompt에 포함한다. 플레이어가 실제로 입력한 말은 User Prompt로 별도 전달한다.

```text
System Prompt
  ├─ NPC 역할과 출력 규칙
  ├─ 현재 NPC의 표시 이름
  └─ 현재 질문과 관련된 기억 검색 결과

User Prompt
  └─ 플레이어가 입력한 실제 대사
```

따라서 모든 기억을 매번 모델에 넣지 않고, 현재 질문과 관련된 일부 기억만 전달한다. 사건을 먼저 발생시킨 뒤 그 사건에 대해 질문하고, Qwen 답변이 기억 내용을 반영한 장면(E-2번)을 발표용 사례로 사용할 수 있다.

---

## 7. 대화 UI와 로컬 AI 호출

### 7.1 상호작용에서 답변 출력까지

대화는 다음 흐름으로 진행된다.

```text
PlayerInteraction
    └─ E 입력 / NPCInteraction.StartConversation(...)
          └─ DialogueUI.Open(...)
                └─ 플레이어 메시지 입력
                      └─ LocalQwenDialogueReplyProvider.RequestReply(...)
                            ├─ System Prompt 구성 + 기억 검색
                            ├─ LocalQwen.GenerateAsync(...)
                            ├─ ParseReply(...)
                            ├─ NPCMemoryStore.AddDialogue(...)
                            └─ NPCLevel3Behaviour.PlayReply(...)
```

`DialogueUI`는 NPC 이름, 대화 기록, 입력창, 전송 버튼, 상태 표시, 닫기 버튼을 관리한다. `NPCIdentity.DisplayName`을 사용하므로 `NPC_A`, `NPC_B`, `NPC_C`가 서로 다른 표시 이름으로 대화할 수 있다. E 상호작용 안내와 NPC 이름이 보이는 대화 시작 장면(D-1번), 실제 Qwen 답변이 표시된 대화창 사진(D-2번)을 각각 사용한다.

답변 공급자는 `DialogueReplyProvider` 추상 클래스로 최소한만 분리되어 있다.

```csharp
IEnumerator RequestReply(
    NPCInteraction npc,
    string message,
    Action<string> onReply
);
```

실제 실행은 `LocalQwenDialogueReplyProvider`, 간단한 UI 확인은 `MockDialogueReplyProvider`가 담당할 수 있다. 현재 테스트 씬의 대화 UI는 LocalQwen 공급자와 연결되어 있다.

### 7.2 감정 파싱과 Unity 표현

System Prompt는 Qwen이 답변과 함께 감정 정보를 반환하도록 요청한다. `ParseReply(...)`는 다음과 같은 표기를 허용한다.

```text
[감정:화남]
[감정: 화남]
감정:화남
감정 : 화남
```

파서는 `공포`, `슬픔`, `기쁨`, `화남`, `기본`을 `NPCEmotion` 값으로 바꾸고 감정 표기는 실제 대화문에서 제거한다. 이후 같은 감정 값이 머리 위 UI와 Animator에 함께 전달되므로 두 표현이 일치한다.

---

## 8. NPC 애니메이션과 감정 UI

### 8.1 감정 및 행동 조합

`NPCEmotion`은 `Default`, `Fear`, `Sad`, `Happy`, `Angry`를 정의한다. Animator는 감정과 동작을 조합해 다음 상태를 가진다.

| 감정 | Idle | 이동 | 대화 |
|---|---|---|---|
| 기본 | `Default_Idle` | `Default_Walk` | `Default_Talk` |
| 공포 | `Fear_Idle` | `Fear_Run` | `Fear_Talk` |
| 슬픔 | `Sad_Idle` | `Sad_Walk` | `Sad_Talk` |
| 기쁨 | `Happy_Idle` | `Happy_Walk` | `Happy_Talk` |
| 화남 | `Angry_Idle` | `Angry_Walk` | `Angry_Talk` |

`NavMeshPingPongPatrol.SetAnimationState(...)`는 감정과 대화 여부를 Animator 파라미터로 전달하고, 평상시 이동 여부는 NavMesh Agent의 속도를 이용해 Idle과 이동 상태를 구분한다.

15개 상태와 Any State 전환이 보이는 Animator Controller 전체 화면은 애니메이션 구성 사진(F-1번)으로 사용한다.

### 8.2 애니메이션 에셋 정리

추가한 감정 애니메이션은 NPC와 같은 `RemyAvatar`를 사용하는 Humanoid로 통일했다. Root Transform Position Y는 `Bake Into Pose`, `Based Upon: Feet`를 사용하고, NavMesh가 실제 위치를 이동시키는 Walk/Run 클립은 Position XZ도 `Bake Into Pose`로 설정했다. Idle, Walk, Run 중 반복이 필요한 클립에만 Loop를 적용했다.

이 설정은 서로 다른 원본 FBX를 같은 NPC 리그에 안정적으로 적용하고, 감정 애니메이션 실행 시 캐릭터가 지면 아래로 내려가거나 애니메이션 자체가 위치를 이동시키는 문제를 방지한다. Rig와 Animation Import 설정을 나란히 보여주는 사진(F-2번)을 보조 자료로 사용할 수 있다.

### 8.3 머리 위 감정 UI

`NPCEmotionUI`는 NPC 머리 위 World Space Canvas와 TextMeshPro 텍스트를 관리한다.

- `ShowEmotion(string emotion, float duration = -1)`
- `HideEmotion()`

UI는 카메라를 향하도록 회전하며, 지정된 시간이 지나면 자동으로 숨길 수 있다. Level 2에서는 사건에 대한 `놀람`, Level 3에서는 Qwen 답변에서 추출한 감정을 표시한다.

---

## 9. Unity 내부 LocalQwen 구성

### 9.1 실행 계층

현재 Qwen은 Ollama, Python, llama-server, localhost 서버 또는 별도 실행 프로그램을 사용하지 않는다. Unity 애플리케이션 프로세스 안에서 Native Plugin을 통해 직접 실행한다.

```text
Unity C# 문자열
    ↓ LocalQwen.cs / P/Invoke
LocalQwen.dll
    ↓ 얇은 C ABI
llama.cpp
    ↓
Qwen3-4B-Q4_K_M.gguf
    ↓
UTF-8 결과 문자열
```

프로젝트 창에서 GGUF와 `LocalQwen.dll`의 배치가 보이는 사진(G-1번), DLL의 Windows x86_64 Plugin Import 설정 사진(G-2번)을 통해 별도 서버가 아닌 내장형 구조임을 설명할 수 있다.

### 9.2 C# API

`Assets/Scripts/AI/LocalQwen.cs`의 공개 API는 다음과 같이 최소화되어 있다.

```csharp
public static Task InitializeAsync();

public static Task<string> GenerateAsync(
    string systemPrompt,
    string userPrompt,
    int maxTokens = 128
);

public static void Shutdown();
```

- `InitializeAsync()`는 실제 GGUF 경로를 확인한 뒤 worker thread에서 모델과 추론 환경을 초기화한다.
- `GenerateAsync(...)`는 System/User 문자열을 UTF-8로 전달하고, worker thread에서 생성한 답변을 C# `string`으로 반환한다.
- `Shutdown()`은 모델, context, sampler 등 네이티브 리소스를 해제한다.
- `SemaphoreSlim`을 사용해 동시에 하나의 생성 요청만 처리한다.

현재 모델 파일명은 다음 상수 한 곳에서 지정한다.

```csharp
public const string ModelFileName = "Qwen3-4B-Q4_K_M.gguf";
```

Editor에서는 `Assets/AI/Qwen`의 GGUF를 직접 읽고, Windows Standalone Build 후에는 `LocalQwenBuildPostprocessor`가 빌드 결과의 `AI/Qwen` 폴더로 선택된 GGUF를 자동 복사한다.

### 9.3 Native Plugin

`Native/LocalQwen/local_qwen.cpp`가 제공하는 C ABI는 다음 네 함수다.

- `qwen_initialize(...)`
- `qwen_generate(...)`
- `qwen_shutdown()`
- `qwen_get_last_error()`

Native 코드는 `llama_model_chat_template`과 `llama_chat_apply_template`을 사용해 GGUF 내부 Chat Template을 적용한다. Qwen3의 Thinking 내용이 최종 답변에 생성되지 않도록 assistant generation 앞에 빈 `<think>...</think>` 상태를 prefill한다.

현재 sampler 값은 `temperature = 0.7`, `top_p = 0.8`, `top_k = 20`, `min_p = 0`이다. 생성은 EOG/EOS 또는 `maxTokens`에 도달하면 종료하며, 결과는 C#이 제공한 byte buffer에 UTF-8로 복사한다.

`CMakeLists.txt`는 현재 고정된 llama.cpp 소스를 CPU용으로 빌드하고 `LocalQwen.dll`에 정적으로 링크한다. `n_gpu_layers = 0`이므로 현재 Qwen 추론은 GPU 가속을 사용하지 않고 CPU에서 실행된다. GPU 사용률 지표는 현재 AI 추론량보다 Unity 렌더링 부하를 주로 나타낸다.

---

## 10. AI 및 하드웨어 측정

`AIMetricsRecorder`는 실험할 때만 수동으로 기록을 시작하고 종료하는 컴포넌트다. 일반적인 Play Mode 실행마다 CSV를 자동 생성하지 않는다.

주요 함수는 다음과 같다.

- `StartRecording()`
- `StopRecordingAndSave()`
- `BeginRequest()`
- `NotifyModelInitialized()`
- `EndRequest(requestId, success, promptTokens, generatedTokens, error)`

`LocalQwen.GenerateAsync(...)`가 요청 시작과 종료를 알리므로 AI 요청 데이터와 주기적인 하드웨어 데이터가 하나의 CSV에 기록된다. `requestId`를 이용해 요청 구간과 성능 샘플을 연결할 수 있다.

현재 측정 대상은 다음과 같다.

- AI 호출 성공·실패 및 호출 횟수
- Prompt/Generated Token 수
- 개별 응답 시간, 평균 응답 시간, P95 응답 시간
- FPS와 Frame Time
- 프로세스 CPU 사용률
- Windows GPU Engine 사용률
- Unity CPU/GPU Frame Timing
- 첫 요청을 Warm-up으로 제외하는 옵션

Editor에서는 `Assets/AI/Metrics`, Standalone에서는 실행 파일 옆 `AI_Metrics`에 `AI_Metrics_날짜_시간.csv` 형태로 저장한다. AI Metrics 컴포넌트의 기록 전 Inspector 사진(H-1번), 대화 생성 중 Unity Profiler 또는 Game View Stats 사진(H-2번), 생성된 CSV의 Request/Idle/Summary 행 사진(H-3.1번, H-3.2번)을 측정 파트에 사용할 수 있다.

### 10.1 Qwen3-4B 대화 5회 측정 결과

`AI_Metrics_20261103_205900.csv`는 한 NPC와 대화를 이어가며 기억 5개가 순차적으로 생성된 실행을 기록한 결과다. 총 5회의 Qwen 호출이 모두 성공했으며, 실패한 호출은 없다. 첫 호출은 모델 초기 상태의 영향을 분리하기 위한 Warm-up으로 표시되어 Summary 집계에서 제외됐다. 따라서 성능 대표값은 나머지 4회 호출을 기준으로 해석한다.

| 항목 | 측정 결과 |
|---|---:|
| 전체 AI 호출 | 5회 |
| Warm-up 제외 측정 호출 | 4회 |
| 측정 호출 성공 / 실패 | 4회 / 0회 |
| 평균 응답 시간 | 12.672초 |
| P95 응답 시간 | 15.852초 |
| 최소 / 최대 응답 시간 | 8.254초 / 15.852초 |
| 측정 Prompt Token 합계 | 718 Tokens |
| 측정 Output Token 합계 | 92 Tokens |
| 측정 전체 Token 합계 | 810 Tokens |
| 평균 FPS | 45.476 FPS |
| 평균 Frame Time | 21.990ms |
| P95 Frame Time | 38.810ms |
| 평균 프로세스 CPU 사용률 | 95.273% |
| 평균 GPU 사용률 | 11.524% |
| 평균 Unity CPU Frame Time | 21.861ms |
| 평균 Unity GPU Frame Time | 0.419ms |

#### 응답 시간과 대화 사용성

Warm-up을 제외한 개별 응답 시간은 약 8.3초에서 15.9초 사이이며 평균은 약 12.7초다. `GenerateAsync(...)`가 worker thread에서 실행되므로 생성 중에도 Unity 화면과 Main Thread는 계속 갱신되지만, NPC가 한 문장을 답할 때 사용자가 체감하는 대기 시간은 긴 편이다. 현재 Qwen3-4B CPU 추론에서 대화 지연이 가장 명확한 성능 제한으로 나타난다.

측정된 4회에서 생성된 92 Output Tokens를 총 응답 시간으로 단순 환산하면 약 1.82 Output Tokens/s다. 다만 `ResponseMs`에는 Prompt 처리와 답변 생성 시간이 모두 포함되므로 이 값은 순수한 token decode 속도가 아니라, 현재 대화 요청 전체를 기준으로 한 참고 처리량이다.

#### 기억 누적과 Prompt Token 변화

요청별 Prompt Tokens는 115 → 123 → 184 → 231 → 180으로 변했다. 대화 기억이 추가되면서 System Prompt에 포함되는 문맥이 증가해 중간 요청까지 입력량이 커졌지만, 마지막 요청에서는 다시 감소했다. 이는 `NPCMemoryStore`의 모든 기억을 항상 전달하지 않고 `Retrieve(...)`가 현재 질문과 관련성이 있거나 중요도가 높은 일부 기억만 선택하기 때문이다.

따라서 기억 개수가 늘어나는 것과 Prompt Token 증가가 항상 일대일로 비례하지는 않는다. 현재 구조에서는 기억 검색 결과의 개수와 각 기억의 길이, 질문과의 관련성이 실제 입력 Token 수를 결정한다. 이번 측정은 Memory Retrieval이 전체 대화 기록을 그대로 누적하는 방식보다 Prompt 크기를 제한할 수 있다는 사례다.

#### CPU·GPU 부하와 프레임 상태

평균 프로세스 CPU 사용률은 약 95.3%지만 평균 GPU 사용률은 약 11.5%다. 또한 Unity CPU Frame Time은 평균 21.861ms인 반면 GPU Frame Time은 0.419ms다. 현재 Native Plugin의 `n_gpu_layers = 0` 설정과 일치하며, Qwen 추론 및 현재 프레임 처리의 주요 부하는 GPU가 아니라 CPU에 있다.

측정 중 평균 FPS는 약 45.5이며 평균 Frame Time은 약 22.0ms다. P95 Frame Time은 38.810ms로, 느린 구간에서는 약 25.8 FPS에 해당하는 프레임 시간이 발생했다. 화면이 완전히 정지하지는 않았지만 일부 구간에서 프레임 지연이 커질 수 있음을 보여준다. 다만 이번 CSV에는 동일 장면에서 AI를 호출하지 않은 별도의 대조 실험이 없으므로, FPS와 Frame Time 변화 전체를 Qwen 추론만의 영향이라고 단정할 수는 없다.

#### 측정 해석 시 주의점

- 실제 분석 표본은 Warm-up을 제외하면 4회이므로 P95를 안정적인 장기 지표로 보기에는 수가 적다. 현재 P95 응답 시간은 표본 중 가장 느린 15.852초 요청의 영향을 크게 받는다.
- 첫 호출은 11.024초였으며 Warm-up으로만 분류했다. 첫 호출이 항상 이후 호출보다 가장 느리다는 의미는 아니다.
- Idle 행의 `AverageGPUFrameTimeMs`에 기록된 `8246799396.742ms`는 정상적인 프레임 값으로 볼 수 없는 비정상 표본이다. Summary의 GPU Frame Time 해석에는 사용하지 않고, 유효한 Request 측정과 Summary 값만 기준으로 삼는다.
- 현재 결과는 Qwen3-4B, CPU 추론, 한 NPC의 연속 대화라는 특정 조건의 중간 측정이다. 모델이나 장면, 기억 수, 답변 길이가 달라지면 별도의 반복 측정이 필요하다.

종합하면 로컬 Qwen 호출과 기억 전달, 응답 반환은 5회 모두 정상적으로 완료됐고 추론 중 Unity 화면도 계속 동작했다. 반면 평균 약 12.7초의 응답 지연과 높은 CPU 사용률이 확인됐으므로, 현재 단계의 핵심 성능 특성은 **정상 동작하는 CPU 내장 추론과 그에 따른 긴 대화 대기 시간**으로 정리할 수 있다.

---

## 11. 현재 구현 범위와 해석

### 11.1 현재까지 완전히 연결된 흐름

- 플레이어의 거리 영역이 NPC의 거리 레벨을 갱신한다.
- `NPCLevelController`가 레벨별 행동을 전환한다.
- 1레벨 NPC가 NavMesh 순찰과 기본 애니메이션을 수행한다.
- 공 충돌이 전역 사건으로 발생하고, 청취 반경 안의 NPC만 감지한다.
- 2레벨 NPC가 충돌 위치를 바라보고 놀람 UI와 공포 애니메이션을 출력한다.
- 감지한 충돌 사건이 NPC별 기억에 저장된다.
- E 상호작용 시 NPC가 3레벨로 전환되고 대화 UI가 열린다.
- 관련 기억이 검색되어 Qwen System Prompt에 포함된다.
- Qwen의 한국어 답변이 UI에 표시되고 대화 기억으로 저장된다.
- 답변 감정이 파싱되어 머리 위 UI와 말하기 애니메이션에 함께 적용된다.
- 필요할 때 AI 요청과 하드웨어 성능을 하나의 CSV로 기록한다.

이 전체 과정을 한 장에 담은 최종 통합 실행 사진(A-3번)은 발표 후반의 결과 요약에 사용한다.

### 11.2 현재 구현의 경계

발표에서는 다음 항목을 구현 완료로 과장하지 않고 현재 범위로 구분한다.

- 거리 외 시야, 역할, 최근 상호작용 등을 합산하는 종합 중요도 계산은 아직 없다.
- 감지 가능한 사건은 현재 공 충돌 중심이며 여러 사건 유형의 공통 시스템은 확장 전이다.
- Qwen이 이동 경로 변경 같은 행동 명령을 구조화해 반환하고 실행하는 기능은 아직 없다.
- 기억 검색은 단어 관련성, 중요도, 최신성을 이용하며 Embedding/Vector DB 기반 의미 검색은 아니다.
- NPC 기억은 현재 세션 동안 유지되며 저장·불러오기는 구현하지 않았다.
- 현재 Qwen은 CPU 추론이며 GPU backend는 연결하지 않았다.
- Windows Standalone용 복사 코드는 있으나 발표 전에 실제 빌드 실행 검증 결과를 별도로 확인해야 한다.

---

## 12. 발표에서 강조할 핵심

1. **AI LOD는 단순한 거리 색상 변경이 아니다.**  
   거리 레벨과 직접 상호작용을 구분하고, 각 단계에서 실행되는 행동과 AI 비용을 다르게 만든 구조다.

2. **사건이 반응과 기억으로 동시에 이어진다.**  
   하나의 공 충돌이 즉시 애니메이션 반응을 만들고, 이후 대화에서 사용할 NPC별 기억으로도 저장된다.

3. **로컬 AI의 문자열 결과가 실제 NPC 표현으로 연결된다.**  
   Qwen 답변을 UI에만 출력하는 데서 끝나지 않고 감정을 파싱해 애니메이션과 머리 위 UI를 함께 제어한다.

4. **로컬 AI가 Unity 프로세스 내부에서 실행된다.**  
   별도 서버나 Python 없이 C# → Native Plugin → llama.cpp → GGUF 흐름으로 오프라인 추론한다.

5. **실험 측정이 실제 요청과 연결되어 있다.**  
   AI 요청과 같은 시간대의 FPS, Frame Time, CPU/GPU 데이터를 하나의 CSV에서 비교할 수 있다.

---

## 13. 주요 클래스와 선언 요약

아래 표는 발표 준비 중 클래스 관계를 빠르게 확인하기 위한 목록이다. 함수 구현은 생략하고, 현재 연결에서 중요한 선언만 정리했다.

| 영역 | 클래스·형식 | 주요 함수·변수 | 연결 대상 |
|---|---|---|---|
| 레벨 | `INPCLevelBehaviour`, `NPCLevel` | `Enter()`, `Exit()`, `Tick()` / `Level1~3` | 모든 레벨 행동의 공통 형식 |
| 레벨 | `NPCLevelController` | `CurrentLevel`, `DistanceLevel`, `SetDistanceLevel(...)`, `SetConversationActive(...)`, `SetLevel(...)` | 거리 영역, 상호작용, 행동, 머티리얼 |
| 행동 | `NPCLevel1Behaviour` | `Enter()`, `Exit()`, `Tick()` | 순찰 및 기본 상태 |
| 행동 | `NPCLevel2Behaviour` | `reactionDuration`, `turnSpeed`, `OnImpactHeard(...)` | 청각 센서, 공포 애니메이션, 감정 UI |
| 행동 | `NPCLevel3Behaviour` | `PlayReply(NPCEmotion, float)` | 대화 답변, 감정 애니메이션, 감정 UI |
| 이동·애니메이션 | `NavMeshPingPongPatrol` | `pointA`, `pointB`, `SetConversationPaused(...)`, `SetLevelPaused(...)`, `SetAnimationState(...)` | NavMeshAgent, Animator |
| 플레이어 | `PlayerDistanceLevelController` | `level1Radius~level3Radius` | 세 `NPCDistanceZone` |
| 플레이어 | `PlayerInteraction` | `IsTalking`, `CurrentTarget`, `EndDialogue()` | `NPCInteraction`, `DialogueUI` |
| 플레이어 | `PlayerThrow` | `ballPrefab`, `throwSpeed`, `cooldown` | `ThrowableImpact` 생성 |
| 사건 | `ThrowableImpact`, `ImpactInfo` | `ImpactOccurred`, 충돌 위치·속도·충격량 등 | 사운드, NPC 청각 |
| 사건 | `NPCHearingSensor`, `HeardImpact` | `hearingRadius`, `ImpactHeard` | Level 2 반응, Impact Relay |
| 사건 | `NPCImpactRelay` | 사건 중복 제거, `INPCImpactReceiver.ReceiveImpact(...)` 호출 | NPC별 기억 저장소 |
| 기억 | `NPCMemoryEntry`, `NPCMemoryType` | 내용·대상·시간·중요도·감정·위치·태그 | 한 건의 기억 표현 |
| 기억 | `NPCMemoryStore` | `AddDialogue(...)`, `AddFact(...)`, `ReceiveImpact(...)`, `Retrieve(...)` | Impact Relay, Qwen Prompt |
| 대화 | `DialogueUI` | 대화 열기·입력·전송·기록·대기·`Close()` | PlayerInteraction, ReplyProvider |
| 대화 | `DialogueReplyProvider` | `RequestReply(NPCInteraction, string, Action<string>)` | Mock 또는 LocalQwen 구현 |
| 대화 | `LocalQwenDialogueReplyProvider` | `RequestReply(...)`, `BuildSystemPrompt(...)`, `ParseReply(...)` | MemoryStore, LocalQwen, Level 3 |
| AI | `LocalQwen` | `ModelFileName`, `InitializeAsync()`, `GenerateAsync(system, user, ...)`, `Shutdown()` | `LocalQwen.dll` |
| AI Native | `LocalQwen.dll` C ABI | `qwen_initialize`, `qwen_generate`, `qwen_shutdown`, `qwen_get_last_error` | llama.cpp와 GGUF |
| UI | `NPCEmotionUI` | `ShowEmotion(...)`, `HideEmotion()` | Level 2·3 행동 |
| 식별 | `NPCIdentity` | `Id`, `DisplayName` | 대화 이름, 기억, 사건 로그 |
| 측정 | `AIMetricsRecorder` | `StartRecording()`, `StopRecordingAndSave()`, `BeginRequest()`, `EndRequest(...)` | LocalQwen 요청, Unity/하드웨어 샘플 |

---

## 14. 발표용 사진 목록

사진은 발표 순서가 아니라 내용별 분류다. 같은 장면을 여러 기능 설명에 재사용할 수 있다. 실제 캡처 전에는 장면 구성용 스크립트로 카메라, NPC 위치, 레벨, 사건, UI 상태를 고정하면 반복 촬영이 쉽다.

### A. 전체 프로젝트 및 통합 구조

- **A-1번 — 테스트 씬 전체 구성**  
  `TEST_AITest` Game View에서 플레이어, NPC 3명, 맵, 대화 UI가 함께 보이는 넓은 구도. 프로젝트가 단일 기능이 아니라 하나의 플레이 가능한 씬으로 통합되어 있음을 보여준다.

- **A-2번 — NPC 한 명의 컴포넌트 구성**  
  Hierarchy에서 `NPC_A`를 선택하고 Inspector에 `NavMeshPingPongPatrol`, `NPCInteraction`, `NPCEmotionUI`, `NPCIdentity`, `NPCHearingSensor`, `NPCLevelController`, Level 1~3 Behaviour, `NPCImpactRelay`, `NPCMemoryStore`가 보이게 캡처한다.

- **A-3번 — 최종 통합 실행 결과**  
  가까운 NPC와 대화 중이며 감정 UI·감정 애니메이션·Qwen 답변이 보이고, 배경에는 다른 레벨의 NPC가 존재하는 장면. 발표의 결과 요약 슬라이드용이다.

### B. 거리와 AI LOD

- **B-1번 — 세 거리 영역 시각화**  
  숫자 `1` 시각화를 켠 상태에서 플레이어 중심의 빨강·노랑·초록 원기둥이 한 화면에 모두 보이도록 위쪽 사선 카메라로 촬영한다. 각 반지름의 차이가 명확해야 한다.

- **B-2번 — 레벨별 NPC 머티리얼 비교**  
  NPC 3명을 각각 Level 1·2·3 상태로 배치해 파스텔 빨강·노랑·초록 머티리얼이 동시에 보이게 한다. 거리와 직접 상호작용에 따른 레벨 차이를 설명한다.

- **B-3번 — 실행 중 NPCLevelController 상태**  
  Play Mode에서 NPC 하나를 선택하고 `Current Level`, `Distance Level`, 세 Behaviour와 세 Material 연결이 Inspector에 보이도록 캡처한다.

- **B-4번 — Level 1 NavMesh 순찰**  
  Scene View에서 순찰 지점 A/B, 선택된 NPC의 NavMesh Agent, 이동 가능한 NavMesh가 함께 보이게 한다. 가능하면 이동 경로가 이해되는 구도를 사용한다.

### C. 사건 감지와 Level 2 반응

- **C-1번 — 공 충돌에 대한 NPC 반응**  
  공의 충돌 지점, 가까운 NPC의 공포 애니메이션과 머리 위 `[놀람]` UI가 동시에 보이게 한다. 반경 밖 NPC는 기본 행동을 유지하도록 배치하면 거리 기반 감지가 더 명확하다.

- **C-2번 — NPC 청취 반경과 충돌 위치**  
  Scene View에서 NPC를 선택해 `NPCHearingSensor`의 청취 반경 Gizmo를 보이고, 충돌 지점과 반경 안팎의 NPC가 함께 보이도록 촬영한다.

### D. 상호작용, 대화, 감정

- **D-1번 — E 상호작용 시작**  
  플레이어가 NPC를 바라보고 있고 상호작용 안내, NPC 표시 이름, 대화 시작 직전 상태가 보이는 Game View.

- **D-2번 — 로컬 Qwen 한국어 답변**  
  Dialogue UI에 플레이어 입력과 실제 Qwen3-4B 한국어 답변이 함께 보이게 한다. NPC 이름과 대기 완료 상태도 포함한다.

- **D-3번 — 대화 감정 동기화**  
  대화창의 감정이 드러나는 답변, NPC 머리 위 감정 UI, 같은 감정의 Talk 애니메이션을 한 화면에 담는다. `화남`, `기쁨`처럼 시각적으로 구분되는 감정이 좋다.

### E. NPC 기억

- **E-1번 — NPCMemoryStore 런타임 내용**  
  Play Mode에서 대화와 공 충돌을 한 차례씩 발생시킨 뒤, NPC Inspector의 `memories` 목록을 펼쳐 `Dialogue`와 `Impact` 항목이 함께 보이게 한다. 내용, 중요도, 시간, 관련 대상이 확인되도록 한다.

- **E-2번 — 기억을 반영한 대화 사례**  
  먼저 NPC가 공 충돌을 듣게 한 뒤 플레이어가 그 사건을 질문하고, 답변이 해당 기억을 반영한 Dialogue UI 장면을 촬영한다. 필요하면 같은 슬라이드에 E-1번을 작은 보조 사진으로 배치한다.

### F. 애니메이션 구성

- **F-1번 — NPC Animator 전체 상태**  
  `NPC_Animator.controller`를 열어 Default/Fear/Sad/Happy/Angry의 Idle·Move·Talk 상태와 Any State 전환이 모두 보이도록 캡처한다.

- **F-2번 — Humanoid와 Root Transform 설정**  
  감정 FBX 하나의 Rig 탭에서 Humanoid와 `RemyAvatar`, Animation 탭에서 Position Y `Bake Into Pose`와 `Based Upon: Feet`가 보이게 한다. 이동 클립이라면 Position XZ Bake 설정도 포함한다. 필요하면 두 장을 하나의 슬라이드에 병합한다.

### G. LocalQwen 내장 구조

- **G-1번 — GGUF와 Native Plugin 배치**  
  Project 창에서 `Assets/AI/Qwen/Qwen3-4B-Q4_K_M.gguf`와 `Plugins/x86_64/LocalQwen.dll`이 한 구조 안에 보이도록 캡처한다.

- **G-2번 — LocalQwen.dll Import 설정**  
  `LocalQwen.dll`을 선택하고 Windows, x86_64용 Native Plugin 설정이 보이도록 Inspector를 캡처한다.

### H. 성능 측정

- **H-1번 — AI Metrics 기록 설정**  
  Hierarchy의 `AI Metrics` 오브젝트와 `AIMetricsRecorder` Inspector를 캡처한다. 하드웨어 샘플 주기와 Warm-up 제외 설정이 보이게 한다.

- **H-2번 — AI 생성 중 실시간 성능 화면**  
  Qwen 답변 생성 중 Game View와 Unity Profiler 또는 Stats를 함께 배치해 Main Thread가 계속 화면을 갱신하는 장면을 촬영한다.

- **H-3번 — 통합 CSV 결과**  
  한 번의 정식 측정을 마친 뒤 CSV를 표 형식으로 열어 `Idle`, `Request`, `Summary` 행과 응답 시간, Token, FPS, Frame Time, CPU/GPU 열이 보이게 한다. 평균과 P95 결과가 포함된 Summary 부분을 중심으로 촬영한다.

