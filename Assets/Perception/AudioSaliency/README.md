# Audio Saliency 모듈

소리가 났을 때 각 NPC가 그 소리를 **얼마나 신경 쓸지**를 0~1 점수로 계산하는 **규칙 기반 모듈**입니다.
실제 오디오 신호를 분석하는 AI가 아니라, 재생한 AudioSource 정보·소리 종류·위치로 계산합니다.

## 계산 방식 (요약)

- **크기(dB)**: 재생한 AudioSource에서 자동 계산합니다.
  음원 파형에서 가장 큰 50ms 구간의 RMS(dBFS) + 볼륨(dB) + 보정값(`AudioSaliencyConfig.calibrationDb`, 기본 100).
  음원을 읽을 수 없거나 SoundProfile이 Manual이면 `sourceLevelDb`(수동 값)를 씁니다.
- **거리 감쇠**: 그 AudioSource의 3D 설정(Rolloff, Min/Max Distance, Spatial Blend)을 그대로 씁니다.
  플레이어가 듣는 감쇠와 NPC가 판단하는 감쇠가 같습니다. Max Distance 밖(Linear)은 NPC도 못 듣습니다.
- **점수** = (음량 0.45 + 예상 밖 정도 0.35 + 돌발성 0.20) × 습관화 계수
  - 음량: NPC 위치의 크기가 주변 소음보다 얼마나 큰지(30dB 이상이면 1). 주변보다 작으면 못 들음(0점)
  - 예상 밖 정도: 장소(AcousticZone)가 있으면 장소별 목록, **없으면 소리의 희귀도(rarity)**
  - 습관화: 같은 소리를 최근에 들었을수록 감소, 시간이 지나면 회복(1초 안 연속음은 1회로 셈)
- **현재 주목도**: 들은 직후 최대, 약 10초에 걸쳐 식음

장소는 선택 사항입니다. 없으면 주변 소음은 `defaultAmbientDb`(50), 예상 밖 정도는 소리의 희귀도를 씁니다.

## 이벤트에 소리 붙이기 (팀원용)

네임스페이스: `GameEngineering.Perception.AudioSaliency` (+ 컴포넌트는 `.Integration`)

```csharp
// 방식 A: 이벤트 오브젝트에 AudioSource + SaliencySound 컴포넌트를 붙이고
SaliencyReport report = GetComponent<SaliencySound>().Play();   // 재생 + 크기 자동 계산 + Saliency 계산

// 방식 B: 기존처럼 직접 재생하고 한 줄로 알림
audioSource.Play();
SaliencyReport report = AudioSaliency.Report(audioSource, soundProfile);

// 결과
report.Results;                    // 범위 안 NPC별 결과(못 들은 NPC 포함)
report.TryGet(npcId, out var r);   // r.Total, r.Perceived, r.Distance, r.Profile.Threat ...
```

- 소리 종류는 `Data/Sounds`에 SoundProfile 에셋으로 만듭니다(우클릭 → Create → Audio Saliency → Sound Profile).
  돌발성·희귀도·위험도(Threat)·호기심(Curiosity)·프롬프트 설명을 채웁니다.
- 이벤트 프리팹을 생성해서 쓰는 경우 SaliencySound의 `Play On Enable`을 켜면 생성과 동시에 재생·계산됩니다.
- 공 충돌(ThrowableImpact)은 자동 연결돼 있습니다(`ImpactSoundAdapter`). 결과의 `Sound.Payload`에 원본 ImpactInfo가 실립니다.

## 결과를 쓰는 쪽

```csharp
// 2레벨 행동: NPC가 소리를 '인지'했을 때만 호출됨. 반응(도망/가만히/다가오기) 결정은 행동 쪽에서.
AudioSaliency.OnSoundPerceived += (npcId, result) => { /* result.Total, result.Sound.Position, result.Profile.Threat */ };

// 중요도 계산: 현재 주목도(0~1, NPC 기준) / 자원 배분용 값(플레이어 관련성 0~1을 곱함)
float s = AudioSaliency.GetCurrentSaliency(npcId);
float importance = SaliencyInterpretation.EventImportance(result, playerRelevance);

// 3레벨 프롬프트: LocalQwenDialogueReplyProvider가 자동으로 붙임(아래)
```

### 3레벨 프롬프트 블록

`LocalQwenDialogueReplyProvider.BuildSystemPrompt()` 끝에서 `SaliencyPromptBridge.DescribeFor(npc, message)`를 호출합니다.
Saliency가 꺼진 씬이면 빈 문자열이라 **기존 프롬프트와 완전히 같습니다.** 켜진 씬에서는 아래 둘 중 하나가 붙습니다.

최근 60초 안에 인지한 소리가 있을 때(최대 2개, 기억 블록에 이미 있는 사건은 제외):

```
[주변 소리 (네가 직접 들은 것)]
- 약 10초 전, 조금 떨어진 곳(약 12m), 요란한 충돌음 (크게 놀람)
소리에 대해 물으면 이 내용만 근거로 네 말투로 짧게 답해라. 목록을 그대로 읽지 마라.
```

인지한 소리가 없을 때(환각 방지):

```
[주변 소리] 최근 1분 동안 특별히 들은 소리 없음. 지금 소리에 대해 물으면 아무 소리도 못 들었다고 답해라.
```

소리 정보는 프롬프트에만 일시적으로 들어가고 NPC 기억(NPCMemoryStore)에는 저장하지 않습니다.
기억은 앞으로 소리가 붙을 '이벤트' 단위로 저장하는 것을 전제로 합니다.

## 씬

| 씬 | 용도 |
| --- | --- |
| `Scenes/TEST_SaliencyBench.unity` | Saliency만 측정. 소리 원점에서 2/5/10/20/40m 거리의 더미 NPC 5명, 결과 표 |
| `Assets/Scenes/TEST_AITest_Saliency.unity` | `Assets/Scenes/TEST_AITest` 복사본 + Saliency 설정. 실제 NPC·대화와 함께 확인 (팀 씬 폴더에 위치) |

### 다른 씬에 붙이기: `Prefabs/AudioSaliency.prefab`

씬에 이 프리팹을 끌어다 놓기만 하면 Saliency가 켜집니다(팀원 씬 수정 없이 `TEST_AITest`를 복사해 써도, 직접 넣어도 됨).

| 오브젝트 | 내용 | 기본 |
| --- | --- | --- |
| `AudioSaliency` | Bootstrap(설정·NPC 귀 자동 부착) + 공 충돌 연결. 계산·이벤트·3레벨 프롬프트 블록에 필요 | 켜짐 |
| └ `SoundSaliency_DebugMode` | 머리 위 라벨·기록 화면(F1/F2), CSV 기록, 6/7/8 테스트 소리·조준점, 0 습관화 초기화 | **꺼짐** |

Hierarchy에서 `SoundSaliency_DebugMode`의 체크박스를 켜면 디버그 화면과 테스트 키가 동작합니다.
`TEST_AITest_Saliency` 씬도 같은 구성입니다(두 오브젝트가 나란히 있음).

**Bench 조작**: 1/2/3 소리 선택 · Space 원점에서 재생 · 바닥 클릭 그 지점에서 재생 · R 5회 반복 · 4 실제 공 떨어뜨리기 · Z 장소(도서관) 켜기/끄기 · `[` `]` 전역 주변 소음 ±5dB · 0 습관화 초기화 · F1 라벨 · F9 CSV

**AITest_Saliency 조작** (`SoundSaliency_DebugMode`를 켰을 때): 기존 조작 + 6/7/8 조준점에서 공·우당탕·일상 소리 · 0 습관화 초기화 · F1 표시 · F2 라벨 자세히 · F9 CSV

CSV는 프로젝트 폴더 `Logs/SaliencyLogs/`에 저장됩니다(UVCS ignore 대상).

## 음원 넣는 곳

`Resources/AudioSaliency/{BallImpact, Crash, Everyday}/`에 .wav/.ogg/.mp3를 넣으면 재생 시 무작위로 고릅니다.
자동 dB 계산에는 Load Type이 **Decompress On Load**(Unity 기본값)여야 합니다. 아니면 수동 dB를 쓰고 경고를 띄웁니다.
음원 파일들은 보통 비슷한 크기로 맞춰져 있으므로, 실제 크기 차이는 SoundProfile의 `Playback Volume`이나 AudioSource 볼륨으로 냅니다(예: 일상 소리 0.2).

## 알려진 제약

- 2레벨 반응과 기억 저장은 아직 기존 `NPCHearingSensor`(반경 8m)를 따릅니다. 2레벨 담당자가 `OnSoundPerceived`로 연결하면 통일됩니다.
- 1레벨 NPC를 소리로 2레벨로 올리는 것은 종합 중요도 계산 파트입니다.
- 공 충돌은 기존 팀 코드 경로(`NPCHearingSensor` → `NPCImpactRelay` → `NPCMemoryStore`)가 계속 기억으로 저장합니다. 이 모듈이 저장하는 것은 아닙니다.
- `LocalQwenDialogueReplyProvider.cs`가 이 모듈을 참조하므로, 모듈 폴더를 지우면 컴파일 오류가 납니다.
