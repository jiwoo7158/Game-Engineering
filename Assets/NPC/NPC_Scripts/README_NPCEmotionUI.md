# NPC 머리 위 감정표현 UI

NPC 머리 위에 `[기쁨]`, `[슬픔]` 같은 텍스트를 일정 시간 표시하는 컴포넌트입니다.
AI가 결정한 감정 문자열을 `ShowEmotion()`에 전달하면 됩니다.

## 구현 범위

- NPC 자식 Canvas를 사용해 NPC의 이동을 따라갑니다.
- 표시 중 Canvas의 회전을 카메라에 맞춰 글자를 읽을 수 있게 합니다.
- 지정 시간이 지나면 자동으로 숨깁니다. 기본 표시 시간은 3초입니다.
- 새 감정이 들어오면 기존 감정을 교체하고 표시 시간을 갱신합니다.
- NPC 또는 컴포넌트가 비활성화되면 표시를 초기화합니다.
- 감정 판단, AI 요청, 행동 실행은 AI 담당 코드에서 처리합니다. 이 컴포넌트는 텍스트 표시만 담당합니다.

## 필요한 파일과 오브젝트

- 스크립트: `NPCEmotionUI.cs`
- UI: Unity uGUI Canvas, TextMeshPro 텍스트, 한글 지원 TMP Font Asset

| 오브젝트 | 부모 | 역할 |
| --- | --- | --- |
| NPC_01 | 씬 | `NPCEmotionUI` 스크립트를 붙이는 NPC 루트 |
| EmotionCanvas | NPC_01 | World Space Canvas |
| EmotionText | EmotionCanvas | 감정 표시용 TextMeshPro - Text (UI) |

기존 NPC 대화창과 독립적으로 동작합니다. 대화 중이 아니어도 호출할 수 있습니다.

## Inspector 연결

`NPC_01`의 `NPCEmotionUI` 컴포넌트에 아래 항목을 연결합니다.

| 필드 | 연결 대상 / 설정 |
| --- | --- |
| Emotion Canvas | 해당 NPC의 `EmotionCanvas` |
| Emotion Text | 해당 Canvas 아래 `EmotionText` |
| Target Camera | 실제 Camera 컴포넌트가 있는 `MainCamera` |
| Default Duration | 기본값 `3`초 |

- NPC마다 자신의 Canvas와 Text를 연결합니다.
- Cinemachine의 가상 카메라 대신 실제 렌더링 Camera를 연결합니다.
- Target Camera가 비어 있으면 `Camera.main`을 사용합니다. 명시적으로 연결하는 것을 권장합니다.
- EmotionCanvas와 EmotionText 게임 오브젝트는 활성 상태로 둡니다. 스크립트가 Canvas 컴포넌트의 `enabled`로 표시 여부를 관리합니다.
- Emotion Canvas 또는 Emotion Text가 누락되면 오류를 출력하고 스크립트가 비활성화됩니다. Play를 종료한 뒤 연결하고 다시 실행합니다.

## 새 NPC에 UI를 만들 때

EmotionCanvas의 Render Mode를 `World Space`로 설정합니다.
다음 수치는 사람 크기이며 루트 스케일이 1인 NPC의 시작값입니다. 모델에 맞춰 높이와 크기를 조절합니다.

| 대상 | 항목 | 값 |
| --- | --- | --- |
| EmotionCanvas | 로컬 위치 | `(0, 2.2, 0)` |
| EmotionCanvas | Width / Height | `240 / 80` |
| EmotionCanvas | 로컬 Scale | `(0.01, 0.01, 0.01)` |
| EmotionText | 로컬 위치 | `(0, 0, 0)` |
| EmotionText | Width / Height | `240 / 80` |
| EmotionText | 로컬 Scale | `(1, 1, 1)` |
| EmotionText | Font Asset | 한글 지원 TMP 폰트 |
| EmotionText | Font Size | `36` |
| EmotionText | Alignment | 가로·세로 가운데 |
| EmotionText | Wrapping | 끔 |
| EmotionText | Overflow | Overflow |
| EmotionText | Raycast Target | 끔 |

## AI 코드에서 호출하기

AI 응답을 처리하는 기존 클래스에 참조 필드를 추가하고, Inspector에서 해당 NPC의 `NPCEmotionUI` 컴포넌트를 연결합니다.

```csharp
[SerializeField] private NPCEmotionUI emotionUI;
```

AI 응답에서 감정 문자열을 추출한 뒤 다음처럼 호출합니다.

```csharp
// Unity 메인 스레드에서 실행하는 기존 응답 처리 코드 안에 추가합니다.
if (emotionUI != null)
{
    emotionUI.ShowEmotion("기쁨", 3f);
}
```

실제 연동에서는 `"기쁨"`을 AI 응답에서 추출한 감정 문자열로 바꿉니다.
응답 JSON의 필드 이름과 파싱 방식은 AI 담당 코드에 맞춰 정하면 됩니다.

### 공개 함수

| 호출 | 동작 |
| --- | --- |
| `ShowEmotion("기쁨")` | Inspector의 Default Duration 동안 `[기쁨]` 표시 |
| `ShowEmotion("슬픔", 5f)` | `[슬픔]`을 5초 동안 표시 |
| `HideEmotion()` | 즉시 숨김 |
| `ShowEmotion("")` | 공백·빈 문자열·null은 숨김 처리 |

- 대괄호는 자동으로 붙습니다. `"[기쁨]"` 대신 `"기쁨"`을 전달합니다.
- 감정 종류는 제한하지 않습니다. `분노`, `놀람`, `당황` 등 짧은 문자열을 전달할 수 있습니다.
- 영문 감정 코드는 자동 번역하지 않습니다. AI가 `happy`를 반환하면 필요에 따라 호출 전에 `기쁨`으로 매핑합니다.
- 감정이 연속으로 도착하면 마지막 호출만 표시합니다. 대기열은 없습니다.
- 0 이하의 duration은 기본 표시 시간을 사용합니다. 즉시 숨길 때는 `HideEmotion()`을 사용합니다.

## 연동 시 주의사항

1. **Unity 메인 스레드에서 호출합니다.** 네트워크 응답이 백그라운드 스레드나 `Task.Run` 내부에서 처리된다면, 기존 프로젝트의 메인 스레드 전달 경로를 거친 뒤 호출합니다.
2. **대상 NPC를 확인합니다.** 여러 NPC가 동시에 요청한다면 응답을 보낸 NPC의 컴포넌트에 전달해야 합니다.
3. **이전 응답의 유효성은 AI 코드에서 확인합니다.** 이 UI는 요청 ID나 대화 세션을 검사하지 않습니다. 늦게 도착한 이전 응답을 무시할지는 호출하는 쪽에서 판단합니다.
4. **Play 중 활성화된 컴포넌트에서 동작합니다.** 비활성 NPC에 대한 호출은 무시되며, 다시 활성화해도 이전 감정을 복원하지 않습니다.
5. **시간은 `Time.unscaledTime` 기준입니다.** `Time.timeScale`이 0이어도 게임 프레임이 실행되면 표시 시간이 흐릅니다.

## 테스트 방법

1. Play를 시작합니다. 시작 시 감정 텍스트가 숨겨지면 정상입니다.
2. NPC를 선택하고 Inspector의 `NPC Emotion UI (Script)` 제목 오른쪽 메뉴를 엽니다.
3. `Test > Show Happy (3 seconds)`를 선택합니다.
4. `[기쁨]`이 나타나고 3초 후 사라지는지 확인합니다.
5. `Test > Show Happy (10 seconds)`를 선택하고 카메라를 움직여 방향 유지를 확인합니다.
6. 표시 중 `Test > Show Sad (3 seconds)`를 실행해 감정 교체와 시간 갱신을 확인합니다.

현재 사용자 프로젝트에서 기본 표시·숨김·카메라 회전 동작을 확인했습니다. 실제 AI 응답 연결은 별도 통합 테스트가 필요합니다.

## 공유할 변경 사항

`NPCEmotionUI.cs`, 이 README, UI를 추가한 씬 또는 NPC 프리팹, 새로 추가한 폰트 에셋과 관련 `.meta` 파일을 함께 체크인합니다.
