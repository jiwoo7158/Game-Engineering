# AI NPC 프로젝트 최종 정리

> 발표 자료 작성을 위한 구현 정리  
> 기준은 2026-12-06 프로젝트 코드·에셋·씬 직렬화 설정이다. 이전 실측 자료는 측정 당시 조건과 함께 제시한다.  
> 최종 빌드 대상 씬은 `FinalScene`, 현재 활성 모델은 `Qwen3-4B-Q4_K_M.gguf`다.

## 1. 프로젝트 개요

NPC의 처리 수준을 나눠 모든 NPC가 매 순간 생성형 AI를 호출할 필요를 줄이는 프로젝트다. 자동 배정은 플레이어와의 거리, NPC별 캐릭터 중요도, NPC가 인지한 최근 사건을 기준으로 Level 1과 2를 고른다. 직접 대화하는 NPC는 Level 3으로 전환되고, 테스트에서 Level 3으로 고정한 NPC는 대화 외에도 Qwen으로 행동 목적을 선택한다.

| 레벨 | 이동과 사건 반응 | Qwen 사용 |
|---|---|---|
| Level 1 | 두 지점 순찰 유지, 누적 감정에 맞는 애니메이션 | 레벨 행동 자체에서는 사용하지 않음 |
| Level 2 | 변화가 있는 순찰, 사건 종류와 감정에 따른 정지·관찰·후퇴, 플레이어 인사 | 선택적으로 사건 생각과 인사말 생성 |
| Level 3 | 직접 대화 또는 순찰·사건·만남에 따른 행동 결정과 실행 | 대화 답변 또는 행동·생각·말 생성 |

레벨과 별도로 NPC는 자기가 인지한 사건과 나눈 대화를 세션 기억에 저장한다. 기억 정리와 플레이어 인상 생성은 공통 저장소 기능이다. `FinalScene` 탑뷰 사진(A-1번)으로 NPC 배치와 시연 조작을, 한 NPC의 Inspector 사진(A-2번)으로 구성 요소를 소개한다.

---

## 2. 전체 실행 구조

~~~text
FinalScene 시작 → 추론 장치 선택 → LocalQwen 모델 로드 → 시뮬레이션 시작
  ├─ 플레이어 거리 · NPC 역할 · 인지 사건 → 처리 레벨 배정 → NPCLevelController
  ├─ 사건 발생 → 공 청취 센서 / Audio Saliency / 맵 관측
  │                ├─ NPCEmotionState → Animator
  │                ├─ NPCMemoryStore → 나중에 대화·행동의 단서
  │                └─ 현재 레벨에 맞는 반응
  ├─ E 대화 → DialogueUI → LocalQwenDialogueReplyProvider → LocalQwen
  │                             └─ 답변 표시 · 감정 연출 · 대화 기억 저장
  ├─ 대화 외 Level 3 → DecideActionAsync(...) → Unity가 위치·동작·표현 실행
  └─ 실험 → 설문·대화 맥락 CSV / AI 성능 기록 / 실시간 진단
~~~

씬 진입점은 `DemoEvalController`다. `FinalScene`은 탑뷰 사건 시연과 3인칭 플레이를 F4로 오갈 수 있다. 탑뷰에서는 선택한 사건을 맵 클릭으로 발생시키고 NPC에게 자동 또는 수동으로 질문한다. 3인칭에서는 직접 움직이며 NPC에게 다가가 E로 대화한다. 레벨 고정 중에도 플레이어는 활성 상태이고, 대화 중 NPC에는 Level 3이 우선한다. `DEMO_EventSurvey_NewMap`은 사건 설문용 탑뷰와 기존 모델 자동 로드 경로를 사용한다.

테스트 조작과 성능 패널은 넓은 탑뷰에서는 좌우, 좁은 탑뷰에서는 탭으로 표시한다. 조작과 상세 진단은 세로 스크롤을 지원한다. 통합 시연은 탑뷰 사진(A-1번)과 3인칭 사진(A-3번)을 짝으로 제시한다.

---

## 3. 플레이어와 거리 기반 NPC 레벨

### 3.1 플레이어 기능

- Starter Assets 3인칭 컨트롤러가 이동과 시점을 담당한다.
- `PlayerInteraction`은 화면 중앙 Raycast와 차단 검사를 수행한다. 유효한 인사 제안이 있으면 그 대상을 먼저 확인하고, E 입력으로 `BeginDialogue(...)`를 실행한다. 주요 상태는 `IsTalking`, `CurrentTarget`이다.
- `PlayerThrow`와 `ThrowableImpact`는 플레이어의 공 투척과 충돌을 처리한다. 탑뷰 공 낙하는 시연용 사건 에셋에서 시작한다.
- `PlayerDistanceLevelController`와 `NPCDistanceZone`은 Trigger의 추가·이탈을 추적한다. 숫자 1 키로 `level1Radius`~`level3Radius`에 해당하는 세 영역을 표시한다(B-1번).

### 3.2 거리 기준과 실제 배정

거리 기준은 Level 1·2다. Level 2·3용 원에 들어오면 거리 기준은 Level 2이고, 씬에 영역 연결이 없으면 실제 거리로 판정한다. 초록 원은 가까운 거리 구역을 보여준다. 자동 배정 결과와 현재 레벨은 별도로 관리한다.

| 상태 | 의미 |
|---|---|
| `DistanceLevel` | Trigger 또는 거리로 계산한 기준 |
| `ProcessingLevel` | 거리 또는 중요도 모드에서 배정된 기본 Level 1·2 |
| `CurrentLevel` | 대화·테스트 고정 조건까지 반영해 실제 실행하는 레벨 |

`DistanceOnly` 모드와 `DistanceCharacterEvent` 모드가 있다. `FinalScene`은 중요도 모드로 설정되어 있다. `NPCImportancePolicy`는 거리 점수를 0~1로 만들고, `NPCImportanceSettings.CharacterImportance` 및 NPC가 인지한 최근 Saliency 결과와 결합한다. FinalScene 씬 값은 거리 0.55, 캐릭터 0.25, 사건 0.20이며, 사건 점수는 시간이 지나면 낮아진다.

승격·하락 임계값과 Level 2 최소 유지 시간이 있다. `NPCLevelBudget.Select(...)`는 FinalScene에서 Level 2를 최대 2명에 배정한다. 대화 중인 NPC는 이 예산을 쓰지 않는다. 후보는 주기적으로 다시 수집되며, 청각 인지 콜백은 다음 Update에서 배정을 다시 계산하도록 표시한다. 거리·배정·실제 레벨과 선택 이유는 `PlayerDistanceLevelController.Decisions`와 전환 로그에서 확인한다(B-3번). 빨강·노랑·초록은 실제 동작 레벨을 표시한다(B-2번).

---

## 4. NPC 레벨과 행동 분리

### 4.1 공통 인터페이스와 컨트롤러

`INPCLevelBehaviour`의 `Enter()`, `Exit()`, `Tick()`을 레벨별 행동이 구현한다. `NPCLevelController.SetLevel(...)`은 기존 행동을 종료하고 레벨 머티리얼을 바꾼 뒤 새 행동에 진입한다. `SetProcessingLevel(newLevel, distanceBaseline)`은 자동 배정을 반영한다. `SetConversationActive(...)`는 대화 동안 Level 3을 우선하며, 종료에는 기본 배정 또는 고정 레벨로 복귀시킨다.

### 4.2 Level 1 — 기본 순찰

`NPCLevel1Behaviour`는 `NavMeshPingPongPatrol`을 사용해 `pointA`와 `pointB`를 왕복한다. `waitTime`과 `arrivalThreshold`로 도착 대기를 조절한다. 사건을 인지하면 공통 감정 상태와 기억은 바뀔 수 있으며, 순찰 경로는 유지한다. 실제 NavMesh와 두 순찰 지점은 사진(B-4번)에 담는다.

### 4.3 Level 2 — 변화가 있는 순찰과 규칙 기반 반응

지점 도착 시 1·2·3초 중 하나를 고르고, 편도마다 25% 확률로 경로 중간에서 1초 정지한다. `NPCLevel2Behaviour`는 사건이 들어오면 순찰을 일시 중지하거나 NavMesh로 후퇴시킨 뒤 순찰에 복귀시킨다. 감정 상태는 움직임과 함께 Animator에 반영된다.

- 공 충돌은 설정 시간 동안 충돌 지점을 바라본다. 경적은 현재 우세 감정이 화남이면 약 1초 바라보고, 그 외에는 가능한 경로로 약 1초 후퇴한다.
- 폭죽으로 오른 공포가 20 이하면 우세 감정이 공포일 때만 약 1초 멈춘다. 우세 감정이 공포이고 증가량이 20 초과·30 미만이면 약 1초 후퇴 후 약 1초간 폭죽 방향을 보고, 30 이상이면 약 2초 후퇴 후 약 1초 정지한다. 증가량이 20을 넘었어도 다른 감정이 우세하면 1초간 사건 쪽을 보며 멈춘다.
- 안내 방송·다리 통행 재개·신호등 고장은 약 1초 멈춘 뒤 순찰을 재개한다.
- `GenerateEventThoughtAsync(...)`는 옵션이 켜진 경우 `LocalQwen.GenerateThoughtAsync(...)`로 짧은 생각을 만들어 머리 위에 표시한다. 같은 옵션이 Level 2 AI 인사말도 제어한다.

공 충돌 관찰과 폭죽 후퇴는 별개의 장면으로 촬영한다(C-1번, C-3번).

### 4.4 Level 3 — 직접 대화와 자율 행동

대화 중에는 순찰을 멈추고 상대를 바라본다. `PlayReply(emotion, duration)`로 감정에 맞는 말하기 애니메이션과 머리 위 UI를 출력한 뒤, 대화가 이어지면 해당 감정의 Idle로 돌아간다(D-3번).

대화 외에는 순찰을 이어가면서 지점 도착, 주변에 기억된 관심 위치, 새 사건, 플레이어 만남을 판단한다. 기본 주기 설정은 `decisionIntervalSeconds` 10초다. 새 사건은 `RequestEventDecision(...)`으로 별도 요청할 수 있다. 이미 처리한 사건 ID, 요청 유효 시간, 대화 시작 여부 등을 검사해 늦거나 상황이 바뀐 응답을 적용하지 않는다.

| 상황 | 후보와 Unity 실행 |
|---|---|
| 평소 순찰 / 지점 도착 | 순찰 계속, 잠깐 주위를 살피거나 대기. 근처 관심 위치가 있으면 관찰 또는 탐색 |
| 공 충돌 / 다리 / 일반 거리 신호등 | 순찰 계속, 제자리 관찰 또는 안전한 거리의 NavMesh 지점으로 이동해 확인 |
| 경적 / 폭죽 / 근거리 신호등 | 사건 거리·강도·위협·공포 증가·경적 반복에 따라 관찰·후퇴·순찰 후보를 제한. 가까운 고위험 조건은 후퇴·관찰 우선 |
| 마을 안내 방송 | 순찰 계속 또는 잠깐 멈춰 듣기 |
| 플레이어 만남 | 순찰 계속, 제자리 인사, 조건을 만족할 때 플레이어 근처까지 다가가 인사 |

`RequestDecisionAsync(...)`는 상황 설명과 거리, 감정값, 현재 행동·직전 목적, 순찰 지점, 관련 기억(최대 3개) 및 현재 가능한 행동 후보를 보낸다. 재방문 만남에는 최근 플레이어 관련 기억을 최대 2개 사용한다. 반환값은 `NPCAIActionDecision`의 행동·감정·이유·표현 종류·문장이다. Unity의 `ApplyDecision(...)`이 실제 경로와 자세를 제어한다. 표현이 생각이면 머리 위 텍스트, 말이면 Talk 애니메이션과 문장을 표시한다. 이 Level 3 표현은 결정 응답에 포함되므로 별도 생각 호출이 필요하지 않다(C-5번).

---

## 5. 사건과 NPC 인지 흐름

### 5.1 공 충돌

플레이어가 던진 공과 시연용으로 떨어뜨린 공은 충돌 후 `ThrowableImpact.ImpactOccurred`를 사용한다. `ImpactInfo`에는 `EventId`, `Owner`, `HitCollider`, `Position`, `RelativeSpeed`, `ImpulseMagnitude`, `TimeStamp` 등이 있다. `ThrowableImpactAudio`는 충돌음을 재생하고, `NPCHearingSensor`는 자기 반경 안의 충돌에 `ImpactHeard`를 발생시킨다. `NPCImpactRelay`는 같은 NPC 내 중복 사건을 걸러 `INPCImpactReceiver.ReceiveImpact(...)`로 전달한다. `NPCImpactLedger`는 감지 로그에 사용한다.

### 5.2 여섯 가지 시연 사건

| 사건 | 인지 기준 | 사건에 따른 감정 |
|---|---|---|
| 공 낙하 | 실제 충돌 지점과 NPC별 청취 반경. 표시 원은 가장 큰 센서 반경 | 충돌 거리·상대 속도에 비례해 공포 증가. 최대 24 |
| 폭죽 | `AudioSaliency`의 청취자별 인지 판정 | 실제 인지 강도에 따라 공포 증가. 최대 45 |
| 소음·경적 | `AudioSaliency`의 청취자별 인지 판정 | 처음은 공포. 8초 이내 다른 경적을 다시 인지하면 화남. 최대 32 |
| 마을 전체 안내 방송 | 활성 NPC 대상 전역 공지. 마을 창고가 오후 6시에 문을 닫는다는 내용 | 감정 증가 없음 |
| 다리 통행 재개 | `Bridge` 기준 수평 반경 18m 안의 NPC | 다리에 가까울수록 기쁨 증가. 최대 25 |
| 신호등 고장 | `Traffic Light` 오브젝트 기준 수평 반경 12m 안의 NPC | 4m 안에서 가까울수록 공포 증가. 최대 25 |

`SaliencyCalculator`는 음원과 청취 위치, 거리 감쇠, 장소별 소음, 프로필과 익숙함을 이용한다. 폭죽·경적의 화면 원은 여러 방향에 가상 청취자를 두고 계산한 추정 범위다. 실제 `Perceived`는 NPC별 청각 상태에서도 영향을 받는다. 다리와 신호등의 기준점은 클릭 좌표가 아니라 대상 오브젝트이며, 현재 관측은 거리 규칙을 사용한다. 반경과 결과를 보여줄 때 청취 센서 그림(C-2번)과 설문 결과(C-4번)를 함께 사용한다.

### 5.3 반응·감정·기억으로 분기

공 충돌은 청취 센서에서, 폭죽·경적은 `AudioSaliency.OnSoundPerceived`에서, 안내 방송·다리·신호등은 `MapMemoryDemoEvent`에서 분기한다. 폭죽·경적에 대한 `NPCEmotionState.OnSoundPerceived(...)`는 자신의 청취자 ID와 실제 인지 여부를 확인한 후 사건을 저장한다. 맵 사건도 관측 기준을 충족한 NPC에 직접 저장한다.

기억은 자동 질문을 꺼도 남는다. 같은 사건에서의 감정 계산은 NPC 레벨에 관계없이 같은 규칙을 사용한다. 이후 수행하는 순찰 유지·규칙 반응·AI 행동 판단은 해당 NPC의 레벨에 따라 달라진다.

---

## 6. NPC 기억과 Memory Retrieval

### 6.1 기억 저장 구조

NPC별 `NPCMemoryStore.Memories`가 `NPCMemoryEntry` 목록을 제공한다. 기억은 세션 내에서 유지되고 레벨이 바뀌어도 같은 NPC에 남는다.

- 주요 필드는 `memoryId`, `type`, `content`, `relatedEntityId`, `eventId`, `createdUtcTicks`, `importance`, `sentiment`, `hasPosition`, `position`, `tags`다.
- `NPCMemoryType`에는 `Dialogue`, `Impact`, `PlayerAction`, `Fact`, `Sound`, `DialogueSummary`가 있다. 일반 대화는 `StoreDialogue(...)`, 공 충돌은 `ReceiveImpact(...)`, 폭죽·경적과 맵 사건은 `AddEventWithEmotionChange(...)`로 들어온다.
- `CalculateImportanceFromEmotion(baseImportance, emotionChange)`는 기본 중요도에 실제 감정 변화량의 절댓값을 0~1로 환산해 보너스를 더한다. 보너스 상한 기본값은 0.4다. 일반 대화 경로는 감정 태그를 `sentiment`로 기록하고, 중요도 계산에는 플레이어 발언 기준을 사용한다.

기억 종류와 값은 NPC Inspector에서 확인한다(E-1번).

### 6.2 검색과 캐시

`Retrieve(string query, int maxResults = -1)`는 질문에 맞는 후보만 남긴 후 관련성·중요도·최근성 점수를 합산한다. 세 가중치의 기본 비율은 0.5/0.3/0.2다. 최근 사건을 묻거나 중요성을 묻는 등 질문의 성격에 따라 합산 비율을 조정한다. 사건 질문에는 일반 대화문을 증거로 넣지 않고, 검색에는 과거 NPC 답변보다 플레이어 발언을 사용한다.

기본 반환량은 최대 5개다. 검색 캐시는 기억 버전·질문·요청 개수·10초 시간 구간을 기준으로 재사용한다. 기억이 바뀌면 무효화하며, 대화 이력과 중복을 제거하려고 제외 ID를 지정한 검색은 캐시를 우회한다.

`SaliencyPromptBridge.DescribeFor(...)`는 소리 관련 질문에 최근 청각 자료를 보조로 사용한다. 기본 창은 60초, 최대 두 항목이다. 이 시간은 검색 범위이며, 60초가 지나도 저장된 사건 기억은 그대로 남을 수 있다.

### 6.3 Qwen 프롬프트 연결과 대화 맥락

`LocalQwenDialogueReplyProvider.BuildSystemPrompt(...)`는 NPC의 이름과 출력 규칙, 캐릭터 설정, 생성된 플레이어 인상, 질문 관련 기억, 필요한 소리 단서와 현재 문답을 구분한다. 기억은 사건 관측, 과거 대화 인용, 대화 요약, 출처 미확인으로 나눈다. 현재 사용자의 발언은 별도 User Prompt다.

- 현재 세션에서 최근 3턴까지 관리한다. 후속 질문이면 최근 문답을 시간순으로, 새 주제면 최근 턴의 플레이어 자기소개성 정보만 선별해 전달한다.
- 포함된 문답이 NPC 저장소에도 있으면 중복 검색 결과를 제외한다. 일반 대화가 모델 컨텍스트를 초과하면 낮은 순위의 기억부터, 이후에는 오래된 문답부터 줄여 재시도한다.
- 이전 NPC 발언이나 대화 요약은 관측 사실로 쓰지 않고, 관측 근거가 모자라면 모른다고 답하도록 요청한다.

대화 맥락을 확인할 때 첫 질문과 후속 질문, 포함한 프롬프트를 같이 제시한다(E-2번).

### 6.4 오래된 일상 대화 압축과 플레이어 인상 갱신

기억 수가 기본 10개를 넘으면 압축을 예약하고, 대화 중에는 압축 시작과 교체를 미룬다. 기본값 기준으로 최근 3개를 보호하고, 5분 이상 지났으며 중요도가 0.6 이하인 일상 대화 중 3~5개를 고른다. 목표 개수는 8개이며 조건에 맞는 대상이 부족하면 해당 시점에는 압축하지 않는다. 따라서 수가 10개를 넘었다는 사실만으로 즉시 요약되지 않는다.

`LocalQwen.CompressMemoriesAsync(...)`가 `DialogueSummary`를 반환하고 원본이 모두 남아 있으면 그 원본만 하나의 요약으로 교체한다. `maxMemories` 기본값 100은 별도의 하드 상한이다. 압축 대상을 고르는 조건과 교체 전후 사례는 사진(E-3번)으로 제시한다.

대화 종료 이벤트인 `NPCInteraction.ConversationEnded`는 플레이어 인상 갱신도 예약한다. `GeneratePersonaAsync(...)`는 플레이어 행동과 실제 플레이어 발언 위주로 짧은 인상을 생성한다. 결과는 `NPCMemoryStore.GeneratedPlayerImpression`에 저장하고 `NPCInteraction.SetCharacterPrompt(...)`에도 반영한다. 일반 대화 프롬프트에서는 원래 캐릭터 설정과 플레이어에 대한 추정 인상을 분리해 표기한다.

---

## 7. 대화 UI와 로컬 AI 호출

### 7.1 상호작용에서 답변 출력까지

~~~text
PlayerInteraction.BeginDialogue(...)
  → NPCInteraction.StartConversation(...) → DialogueUI.Open(...)
  → LocalQwenDialogueReplyProvider.RequestReply(...)
  → BuildSystemPrompt(...) → LocalQwen.GenerateAsync(...)
  → ParseReply(...) → 대화 UI / NPCMemoryStore / NPCLevel3Behaviour.PlayReply(...)
~~~

`DialogueUI`는 NPC 표시 이름, 대화 기록, 입력창, 전송 버튼, 상태와 닫기 버튼을 담당한다. E로 열고 Escape나 닫기 버튼으로 종료한다. 대화 중에는 플레이어 이동·시점과 NPC 순찰을 멈춘다. 실제 응답에는 `LocalQwenDialogueReplyProvider`, UI용 대체 응답에는 `MockDialogueReplyProvider`를 사용할 수 있다(D-1번, D-2번).

### 7.2 감정 파싱과 Unity 표현

`ParseReply(...)`는 `[감정:화남]`, `감정:화남`, 공백이 포함된 변형 등을 읽어 `NPCEmotion`으로 바꾸고 답변 본문에서 감정 표기를 제거한다. 일반 대화의 감정 태그는 머리 위 감정 UI와 Talk 애니메이션에 함께 적용된다. 태그가 인식되지 않으면 기본 감정을 사용한다. 설문 답변은 씬 설정으로 말하기 연출을 비활성화한다.

### 7.3 NPC가 먼저 건네는 인사

`PlayerGreetingCoordinator`는 거리, NPC 정면, 카메라 노출, 장애물, 최근 사건, 재방문 기록을 확인해 인사 후보를 고른다. Level 2는 자기 레벨을 유지하며 기본 인사를 띄운다. AI 인사말이 켜져 있으면 첫 표시로부터 최소 1초 뒤, 생성에 성공했고 아직 인사가 유효할 때 문장을 바꾼다. 이미 Level 3인 NPC는 행동 결정 결과에 따라 인사할 수 있다. `NPCGreetingBubble`에 인사와 E 제안을 표시하고, E를 눌렀을 때 직접 대화가 시작된다(D-4번).

---

## 8. NPC 애니메이션과 감정 UI

### 8.1 감정 및 행동 조합

| 감정 | Idle | 이동 | 대화 |
|---|---|---|---|
| 기본 | `Default_Idle` | `Default_Walk` | `Default_Talk` |
| 공포 | `Fear_Idle` | `Fear_Run` | `Fear_Talk` |
| 슬픔 | `Sad_Idle` | `Sad_Walk` | `Sad_Talk` |
| 기쁨 | `Happy_Idle` | `Happy_Walk` | `Happy_Talk` |
| 화남 | `Angry_Idle` | `Angry_Walk` | `Angry_Talk` |

`NPCEmotionState`는 공포·슬픔·기쁨·화남 값을 0~100으로 유지한다. 우세 감정이 기본 임계값 20 미만이면 기본으로 판정한다. 평소에는 감정이 서서히 감쇠하며, 직접 대화 중에는 감쇠를 멈췄다가 종료 후 재개한다. `NPCLevel3Behaviour.PlayReply(...)`는 기본 설정 기준으로 대화 감정을 30 더한다.

`NavMeshPingPongPatrol`과 `NPCLevel3Behaviour`는 이동과 말하기 상태를 `Speed`, `Emotion`, `Talking` 파라미터에 연결한다. 공포 이동은 `Fear_Run`을 사용하며, 기본 순찰 제어에서는 이때만 Agent 속도를 4로 바꿨다가 복원한다. Animator 전체 상태는 사진(F-1번)으로 제시한다.

### 8.2 애니메이션 에셋 정리

추가 감정 애니메이션은 `RemyAvatar`를 사용하는 Humanoid로 재임포트한 클립을 사용한다. 지면과 어긋나는 현상을 줄이기 위해 Root Transform Position Y의 Bake와 Feet 기준을 지정했고, NavMesh로 이동하는 Walk·Run에는 Position XZ도 Bake했다. 반복이 필요한 Idle·Walk·Run과 한 번 재생하는 Talk을 구분한다(F-2번).

### 8.3 머리 위 감정 UI

`NPCEmotionUI.ShowEmotion(string emotion, float duration = -1)`과 `HideEmotion()`이 카메라를 향하는 머리 위 텍스트를 관리한다. 사용처는 대화 감정, Level 2 사건 생각, Level 3 행동 결과의 생각·말이다. 인사 말풍선은 `NPCGreetingBubble`이 표시한다.

---

## 9. Unity 내부 LocalQwen 구성

### 9.1 실행 계층

~~~text
Unity C# → P/Invoke → LocalQwen.dll → llama.cpp / GGML → Qwen GGUF
        ← 호출자가 제공한 UTF-8 버퍼 ←
~~~

Unity 프로세스 안에서 모델을 열고 추론한다. Windows x86_64 플러그인 폴더에는 `LocalQwen.dll`, `llama.dll`, `ggml.dll`, `ggml-base.dll`, `ggml-cpu.dll`, `ggml-vulkan.dll`이 있다(G-1번, G-2번). `Native/LocalQwen/CMakeLists.txt`는 공유 라이브러리와 동적 GGML 백엔드를 빌드한다. llama.cpp 고정 버전은 `LLAMA_CPP_COMMIT.txt`에 기록돼 있다. Vulkan 바이너리는 포함되어 있으며 CUDA는 현재 CMake 기본값과 플러그인 배포에서 빠져 있다.

### 9.2 C# API와 장치 선택

| 선언 | 역할 |
|---|---|
| `InitializeAsync()`, `InitializeAsync(deviceMode, preferredBackend, gpuLayerCount, fallbackToCPU)` | 모델·컨텍스트 초기화 |
| `GenerateAsync(systemPrompt, characterPrompt, userPrompt, maxTokens = 128, requestContext = null)` | 문자열 생성. 캐릭터 문자열이 있으면 C#에서 시스템 입력과 조합 |
| `DecideActionAsync(memories, emotions, characterPrompt, situation, allowedActions, requestContext)` | 행동 목적·감정·표현을 `NPCAIActionDecision`으로 반환 |
| `GenerateThoughtAsync(memories, emotions, currentAction, characterPrompt, requestContext)` | 짧은 생각 문자열 반환 |
| `CompressMemoriesAsync(memories, requestContext)`, `GeneratePersonaAsync(memories, requestContext)` | 기억 요약 엔트리 또는 플레이어 인상 반환 |
| `Shutdown()` | 모델·컨텍스트·샘플러 해제 |

`SemaphoreSlim`이 공유 모델의 네이티브 호출을 한 번에 하나만 허용한다. 실제 초기화와 추론은 작업 스레드에 맡긴다. Qwen 요청이 겹치면 대기 시간과 실제 추론 시간을 구분할 수 있다.

`FinalScene`은 첫 로드를 지연시키고 설정 화면을 표시한다(G-3번). 자동·CPU·GPU 모드, GPU 백엔드, 레이어 수, CPU 대체 실행을 모델 로드 전에 선택한다. GPU 레이어 `-1`은 전체, 양수는 지정 개수다. CPU 모드는 GPU 레이어 0을 사용한다. `FinalScene`의 초기 표시값은 GPU, Vulkan, 전체 레이어, CPU 대체 끔이다. 로드 후 장치를 바꾸려면 Play Mode 또는 실행 프로그램을 다시 시작한다.

### 9.3 Native Plugin과 배포 경로

C ABI는 `qwen_initialize(...)`, `qwen_generate(...)`, `qwen_shutdown()`, `qwen_get_last_error()`, `qwen_get_runtime_info()`를 제공한다. `llama_model_chat_template`과 `llama_chat_apply_template`로 GGUF 템플릿을 적용한 뒤 빈 Thinking 블록을 assistant prefill에 붙인다. 샘플러 값은 Temperature 0.7, Top-P 0.8, Top-K 20, Min-P 0이다. 생성은 EOG/EOS 또는 최대 토큰 수에서 종료된다. 생성 결과와 토큰 수는 C#에 반환된다.

`ModelFileName`은 `Qwen3-4B-Q4_K_M.gguf`로 설정되어 있고 0.6B 파일도 프로젝트에 남아 있다. Editor의 모델 경로는 `Assets/AI/Qwen`이며, Windows 64비트 빌드에서는 `LocalQwenBuildPostprocessor`가 지정 모델을 실행 파일 옆 `AI/Qwen`으로 복사한다. 배포용 모델을 교체할 때는 GGUF 템플릿과 현재 Thinking prefill의 호환도 확인해야 한다.

---

## 10. AI 및 하드웨어 측정

### 10.1 실시간 상태와 성능 CSV

`DemoDiagnosticsPanel`은 모델 로드 상태·실제 백엔드, AI 요청의 NPC·작업, 대기 건수와 시간, 현재 실행과 최근 결과를 표시한다. `QwenDiagnostics`가 요청의 진행 상태를 제공하고, `AIMetricsRecorder`가 CPU·GPU 샘플을 제공한다. 실시간 패널의 Unity 프로세스 사용률에는 렌더링과 Qwen 부하가 함께 포함된다(H-2번).

`AIMetricsRecorder.StartRecording()` 또는 `StartAutomaticDialogueMeasurement()`로 필요할 때만 CSV 측정을 시작한다. 자동 측정은 지정 NPC 한 명에게 질문 목록·횟수·간격을 적용한다. 질문은 현재 대화 공급자의 `RequestMeasuredReply(...)`를 거쳐 기억 검색과 답변 저장을 사용한다. 대상과 공급자 할당이 필요하며, `FinalScene`의 기본 Recorder에는 자동 측정 대상이 지정되어 있지 않다(H-1번).

`LocalQwen.GenerateAsync(...)`는 `BeginRequest()`와 `EndRequest(...)`로 요청별 토큰·성공 여부·응답 시간을 남긴다. CSV의 `Idle`·`Request`·`Summary`는 실제 요청 구간별 성능과 요약을 확인하는 데 쓴다. 첫 요청을 워밍업으로 제외하는 옵션이 있다. Unity 프로세스 CPU, Windows GPU Engine, FPS, 평균·P95 Frame Time, CPU·GPU Frame Timing을 기록한다. Editor는 `Assets/AI/Metrics`, Standalone은 실행 파일 옆 `AI_Metrics`가 목적지다(H-3번).

한 NPC의 새 대화 기억을 시간순으로 CSV 성공 요청 행에 짝지어 `Memory`, `RelatedEntityId`, `Importance`, `Sentiment`, `Tags`를 붙인다. 다른 AI 작업이 같이 실행되는 조건에서는 이 기억 열만으로 개별 요청의 NPC나 작업을 확정할 수 없다.

### 10.2 사건 설문과 실제 대화 맥락 평가

| 실험 | 실행과 기록 |
|---|---|
| 탑뷰 사건 설문 | `NpcSurveyRunner.RunSurvey(...)`가 사건 종료 후 활성 NPC에게 질문을 순차 실행한다. 수동 질문과 사건 후 자동 질문을 지원한다. `DemoSessionLog`는 기대·실제 인지, 사건 전후 기억, 답변 근거, 답변 지연과 프롬프트를 `Logs/DemoEval`의 사건·답변 CSV와 보고서로 기록한다. |
| 3인칭 대화 맥락 | `FinalScene`의 **3인칭 대화 맥락 테스트**에서 NPC, 사건, 선행 문답 유무를 지정한다. 조건마다 새 Play 세션에서 준비한 뒤, 사건이 끝나면 F4로 전환하고 대상과 E로 대화한다. `DialogueContextEvaluation`은 `Logs/DialogueEval`에 세션·턴, 질문, 프롬프트, 포함 문답·기억 수, 답변, 상태, 소요 시간을 기록한다. |

`FinalScene`과 `DEMO_EventSurvey_NewMap`의 설문 결과 수집은 답변 연출과 새 대화 기억 저장 없이 진행된다. 결과창에서 사건 인지 여부, 새 기억 수, 근거, 지연 시간을 확인할 수 있으며 NPC 이름은 굵게 표시된다(C-4번). 답변의 지어냄·누락 표시는 키워드 및 근거 유무에 따른 의심 표시다. 3인칭 평가는 실제 플레이어 대화 경로를 확인하는 별도 절차다(E-2번, H-4번).

### 10.3 중간 측정 참조 — Qwen3-4B CPU 대화 5회

중간정리의 수치는 당시 한 NPC와 CPU로 대화한 결과다. 원본 자료는 현재 `Assets/AI/Metrics/1_AI_Metrics_20261103_205900.csv`에 있다. 5회가 모두 성공했고 첫 요청을 제외한 4회가 Summary의 기반이다.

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

평균 응답은 약 12.7초였고, 프로세스 CPU 사용률 평균은 95.3%였다. 표본이 4회이므로 P95는 당시 가장 느린 요청의 영향을 크게 받는다. Idle의 비정상 GPU Frame Time 표본은 해석에서 제외했다. 이 수치는 현재 FinalScene GPU 성능 또는 AI LOD로 절감된 비용을 보여주는 비교 실험값으로 사용하지 않는다.

---

## 11. 현재 구현 범위와 중간정리 이후 변경점

| 구분 | 최종 구현에서 확인한 내용 |
|---|---|
| 변경 | 거리 중심 배정에 역할·인지 사건·Level 2 예산을 연결했다. 레벨 표현은 거리 기준과 실제 실행 상태를 나눠 보여준다. |
| 변경 | Level 2는 무작위 순찰 대기·중간 정지와 사건별 규칙을 사용한다. 직접 공포 상태를 덮어쓰던 설명은 누적 감정 상태에서 애니메이션을 선택하는 흐름으로 교체했다. |
| 변경 | 대화 입력은 질문별 기억, 필요한 현재 문답, 플레이어 인상, 실제 관측 근거를 구분한다. 과거 NPC 답변을 모든 새 질문에 반복 제공하는 흐름은 사용하지 않는다. |
| 추가 | 여섯 사건의 인지·기억·반응, Level 3 자율 행동과 생각·말, 먼저 건네는 인사, 기억 압축과 플레이어 인상 갱신을 연결했다. |
| 교체 | CPU 전용 정적 링크 설명은 공유 DLL과 CPU·Vulkan 선택 구조로 바뀌었다. |
| 추가 | FinalScene에 모델 시작 설정, 탑뷰·3인칭, 반응형 진단 UI, 사건 설문과 직접 대화 맥락 평가가 있다. 설문에서만 답변 연출과 새 대화 기억 저장을 제외한다. |

남은 범위는 세션 밖의 기억 영구 저장, 의미 벡터 검색, 정식 관계 기반 점수·행동, 물리적 벽 차폐나 시야 기반 관측 확대다. 자동 배정은 Level 1·2를 대상으로 하며, Level 3 자율 행동의 독립 시연에는 고정 레벨이 필요하다. 코드의 구현과 별도로 Windows Standalone에서 모델의 자동 복사·로딩, 보고서 및 CSV 저장, 동일 조건에서의 CPU/GPU·AI LOD 성능 비교는 실행 결과로 확인해야 한다.

---

## 12. 발표에서 강조할 핵심

1. **레벨에 따라 NPC가 쓰는 연산이 달라진다.** 배정 예산을 두고, Level 2의 규칙 반응과 Level 3의 상황별 AI 결정을 비교한다(B-2번, C-3번, C-5번).
2. **같은 사건도 NPC가 인지한 내용만 기억된다.** 사건 표시 원, 실제 인지 결과, NPC별 저장 내용을 차례로 제시한다(C-2번, C-4번, E-1번).
3. **대화와 자율 행동은 저장 기억을 다른 방식으로 사용한다.** 대화에서는 질문과 문답을 선택하고, 행동에서는 현재 상황과 허용 행동을 함께 준다(E-2번, C-5번).
4. **로컬 Qwen과 Unity가 역할을 나눈다.** 모델은 문장과 제한된 행동 목적을 반환하고, Unity는 NavMesh 이동과 애니메이션·UI를 실행한다(D-3번, G-3번).
5. **진단과 평가에서 무엇을 측정했는지 구분한다.** 프로세스 사용률, AI 대기·추론 시간, 사건 설문, 3인칭 대화 맥락은 서로 다른 종류의 근거다(H-2~4번).

---

## 13. 주요 클래스와 선언 요약

| 영역 | 클래스·형식 | 주요 함수·변수 | 연결 대상 |
|---|---|---|---|
| 레벨 | `INPCLevelBehaviour`, `NPCLevelController` | `Enter()`, `Exit()`, `Tick()`, `DistanceLevel`, `ProcessingLevel`, `CurrentLevel`, `SetProcessingLevel(...)`, `SetConversationActive(...)` | NPC 레벨별 행동과 머티리얼 |
| 배정 | `PlayerDistanceLevelController`, `NPCImportancePolicy`, `NPCImportanceSettings`, `NPCLevelBudget` | `Evaluate(...)`, `Decisions`, `DistanceScore(...)`, `Score(...)`, `CharacterImportance`, `Select(...)` | 거리·역할·사건·처리 예산 |
| 이동 | `NPCLevel1Behaviour`, `NavMeshPingPongPatrol` | `pointA`, `pointB`, `waitTime`, `SetLevel2Patrol(...)`, `SetExternalControl(...)`, `SetAnimationState(...)` | NavMeshAgent, Animator |
| 규칙 행동 | `NPCLevel2Behaviour` | `OnImpactHeard(...)`, `ReactToMapEvent(...)`, `ReactToHorn(...)`, `ReactToFirecracker(...)` | 사건별 관찰·후퇴, 선택적 생각 |
| AI 행동 | `NPCLevel3Behaviour`, `NPCAIActionDecision` | `RequestEventDecision(...)`, `RequestPlayerEncounter(...)`, `RequestDecisionAsync(...)`, `ApplyDecision(...)`, `PlayReply(...)` / `Action`, `Emotion`, `Expression`, `Line` | 사건·만남·순찰 목적과 표현 |
| 상호작용 | `PlayerInteraction`, `NPCInteraction`, `PlayerGreetingCoordinator` | `BeginDialogue(...)`, `SetConversationOffer(...)`, `EndDialogue()`, `StartConversation(...)`, `ConversationEnded`, `CharacterPrompt`, `EnableLevel2AiThoughts` | NPC 선택, 인사·대화 상태 |
| 사건 | `ThrowableImpact`, `NPCHearingSensor`, `NPCImpactRelay`, `AudioSaliencySystem`, `MapMemoryDemoEvent` | `ImpactOccurred`, `ImpactHeard`, `ReceiveImpact(...)`, `SoundPerceived`, `Trigger(...)` | 사건 인지·감정·기억 |
| 감정·UI | `NPCEmotionState`, `NPCEmotionUI`, `NPCGreetingBubble` | `CurrentEmotion`, `AddEventEmotion(...)`, `PauseDecay()`, `ResumeDecay()`, `ShowEmotion(...)` | Animator, 월드 공간 텍스트 |
| 기억 | `NPCMemoryEntry`, `NPCMemoryStore` | `Memories`, `Retrieve(...)`, `StoreDialogue(...)`, `AddEventWithEmotionChange(...)`, `SelectCompressionCandidates()`, `GeneratedPlayerImpression` | AI 프롬프트와 세션 기억 |
| 답변 | `DialogueUI`, `LocalQwenDialogueReplyProvider` | `RequestReply(npc, message, onReply)`, `RequestSurveyReply(...)`, `RequestMeasuredReply(...)`, `BuildSystemPrompt(...)`, `ParseReply(...)` | 상호작용·설문·측정 |
| 모델 | `LocalQwen`, `LocalQwenBuildPostprocessor` | `ModelFileName`, `InitializeAsync(...)`, `GenerateAsync(...)`, `Shutdown()`, `OnPostprocessBuild(...)` | GGUF, 네이티브 추론, 빌드 복사 |
| 시연 | `DemoEvalController`, `NpcSurveyRunner`, `DemoSessionLog`, `DialogueContextEvaluation` | `TriggerSelectedEvent(...)`, `SetThirdPersonView(...)`, `StartSurvey(...)`, `EvaluateEvent(...)`, `ExportReport()`, `Begin(...)` | 조작·설문·대화 평가 기록 |
| 성능 | `AIMetricsRecorder`, `DemoDiagnosticsPanel`, `QwenDiagnostics` | `StartRecording()`, `StartAutomaticDialogueMeasurement()`, `StopRecordingAndSave()`, `BeginRequest()`, `EndRequest(...)`, `Snapshot(...)` | 성능 CSV와 실시간 진단 |

---

## 14. 발표용 사진 목록

중간정리의 A~H 분류를 유지했다. 기존 촬영 보조인 `MiddleCaptureStageController`는 테스트 씬의 통제된 장면에 사용할 수 있다. 최종 통합 기능은 `FinalScene` 실제 UI와 실행 상태를 캡처한다. 각 장면에서 레벨 고정 등 테스트 설정을 사용했다면 캡션에 함께 적는다.

### A. 전체 프로젝트 및 통합 구조

- **A-1번 — 탑뷰 전체 구성**  
  FinalScene 탑뷰에서 NPC와 맵, 사건 선택, 자동·고정 레벨 버튼, 오른쪽 성능 패널을 담는다.
- **A-2번 — NPC 한 명의 구성**  
  NPC 루트 Inspector에서 `NPCIdentity`, 레벨 컨트롤러와 행동, `NavMeshPingPongPatrol`, `NPCEmotionState`, `NPCMemoryStore`가 보이게 한다.
- **A-3번 — 3인칭 통합 실행**  
  F4 전환 후 3인칭에서 NPC와 대화하는 장면에 플레이어, 대화 UI, NPC 감정과 말하기 자세를 담는다.

### B. 거리와 AI LOD

- **B-1번 — 세 거리 영역**  
  숫자 1로 렌더러를 켜고 플레이어 중심의 빨강·노랑·초록 반경을 위에서 보이게 한다.
- **B-2번 — 레벨별 머티리얼**  
  Level 1·2·3의 색을 각각 보여준다. 자동 배정 상태라면 대화 중 Level 3과 주변 NPC를 함께 담는다.
- **B-3번 — 거리 기준과 배정 근거**  
  NPC의 `DistanceLevel`, `ProcessingLevel`, `CurrentLevel`과 플레이어 배정기의 `Decisions`를 함께 캡처한다. 역할·사건·점수·예산 보류가 나온 사례를 사용한다.
- **B-4번 — NavMesh 순찰**  
  Scene View에서 순찰 지점 A/B와 Agent, 이동 가능 영역을 담는다. Level 2 중간 정지는 같은 구도에서 연속 캡처로 추가한다.

### C. 사건 감지와 레벨별 반응

- **C-1번 — Level 2 공 충돌 관찰**  
  공이 떨어진 곳과 충돌 방향을 바라보는 NPC를 함께 캡처한다. 생각 토글을 켰다면 실제 문장이 표시된 프레임을 추가한다.
- **C-2번 — 인지 범위의 차이**  
  반경 안팎에 NPC를 둔 뒤 공 충돌 센서 Gizmo 또는 폭죽·경적의 탑뷰 추정 원을 찍는다. 어떤 표시인지 캡션에 명시한다.
- **C-3번 — Level 2 폭죽 후퇴**  
  강하게 인지한 Level 2 NPC가 반대 방향으로 이동한 직전·직후를 같은 카메라에서 찍는다.
- **C-4번 — 사건 설문 결과**  
  실제 결과창에서 인지 기대·실제값, 굵은 NPC 이름, 응답·근거를 보이게 한다. 같은 사건의 인지 여부가 다른 두 행을 잡는다.
- **C-5번 — Level 3 사건 판단과 실행**  
  Level 3 고정에서 새 사건을 일으켜 AI 패널의 작업명과 완료된 목적, NPC가 실제 취한 위치 또는 머리 위 표현을 연속 촬영한다.

### D. 상호작용, 대화, 감정

- **D-1번 — E 상호작용 시작**  
  3인칭에서 NPC를 바라보고 E 상호작용 안내가 뜨는 순간을 담는다.
- **D-2번 — Qwen 한국어 답변**  
  대화 UI의 NPC 이름, 사용자 입력, 실제 한국어 답변이 보이게 한다.
- **D-3번 — 대화 감정 동기화**  
  같은 시점의 머리 위 감정 UI, Talk 애니메이션, 대화 내용을 담는다.
- **D-4번 — NPC가 건네는 인사**  
  Level 2에서 기본 인사와 AI 문장 표시를 두 프레임으로 담는다. 인사 단계에 Level 2 색이 유지되는 모습과 E 제안을 함께 잡는다.

### E. NPC 기억

- **E-1번 — NPCMemoryStore의 대화·사건 기억**  
  Play 세션에서 NPC의 `memories`를 펼쳐 대화와 인지한 사건의 타입, 내용, 중요도, 시각을 보여준다.
- **E-2번 — 기억을 반영한 후속 대화**  
  3인칭 맥락 테스트의 질문과 후속 답변을 찍고 같은 세션 CSV의 `prior_turn_count`, `memory_count`, `prompt`를 함께 사용한다.
- **E-3번 — 기억 압축 전후**  
  최근 기억 보호와 후보 조건을 Inspector에서 보여준다. 실제 압축 결과를 촬영할 때는 조건을 충족한 테스트 세션의 원본과 `DialogueSummary`를 한 쌍으로 제시한다.

### F. 애니메이션 구성

- **F-1번 — Animator 전체 상태**  
  `NPC_Animator.controller`에서 15개 감정별 Idle·이동·Talk와 `Speed`, `Emotion`, `Talking` 파라미터를 담는다.
- **F-2번 — Humanoid와 Root Transform**  
  감정용 이동 FBX의 Rig 탭에서 Humanoid와 `RemyAvatar`, Animation 탭에서 Y와 XZ Bake 설정을 담는다.

### G. LocalQwen 내장 구조

- **G-1번 — GGUF와 Native Plugin 배치**  
  Project 창에 4B GGUF와 `Plugins/x86_64` 아래 Qwen·GGML DLL이 보이게 한다.
- **G-2번 — DLL Import 설정**  
  `LocalQwen.dll`의 Windows x86_64 Import Inspector를 담는다.
- **G-3번 — 시작 시 추론 장치 선택**  
  FinalScene 시작 화면에서 모델 파일명, 실행 장치, 백엔드, 레이어 수, CPU 대체 옵션과 로드 버튼이 함께 보이게 한다.

### H. 성능 측정과 평가

- **H-1번 — 측정 컴포넌트 설정**  
  자동 측정 대상·질문 횟수·간격이 연결된 테스트 씬의 `AIMetricsRecorder` Inspector를 담는다.
- **H-2번 — 실시간 성능·AI 상태**  
  Qwen 실행 중 프로세스 CPU·GPU 그래프, 실제 백엔드, 실행 주체와 대기 작업을 표시한다. 좁은 창의 탭 전환은 필요하면 함께 캡처한다.
- **H-3번 — 통합 성능 CSV**  
  `Idle`·`Request`·`Summary`의 토큰, 시간, FPS와 하드웨어 열을 담는다. 과거 CPU 측정이면 측정 날짜와 장치를 표시한다.
- **H-4번 — 평가 조건과 문답 기록**  
  FinalScene의 3인칭 대화 맥락 테스트에서 대상, 사건, 앞선 문답 조건을 보여준다. 이어서 CSV의 세션, 턴, 프롬프트, 답변과 결과 상태를 담는다.
