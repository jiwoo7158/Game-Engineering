# NPC 충돌 인지 통합

## 변경 경계
- 기존 담당 코드 두 파일만 확장: `ThrowableImpact.cs`, `NPCHearingSensor.cs`.
- 팀원 행동·컨트롤러·Qwen·순찰 코드는 수정하지 않음.
- 기존 이벤트·필드·생성자 호출 유지. 새로운 HeardImpact 생성자가 원본 충돌 정보를 보존함.
- `ImpactInfo` 생성 시 Play 세션 내 증가하는 EventId 부여. 저장 파일용 영구 ID가 아님. 쿨다운·최소 속도로 걸러진 충돌에는 사건을 만들지 않음.
- 이벤트 소비자마다 예외를 기록하고 다음 소비자에게 전달. 물리 충돌 빈도에서만 invocation list를 할당함.

## 설치
1. Unity에서 사용할 씬을 열고 컴파일 완료를 기다린다.
2. `Tools > NPC > Install Impact Integration in Active Scene` 실행.
3. NPC의 NPCHearingSensor 옆에 NPCImpactRelay가 붙었는지 확인.
4. NPCLevelController와 NPCLevel2Behaviour가 함께 있으면 재활성화 브리지도 설치됨.
5. NPCImpactLedger 오브젝트 확인 후 씬 저장. 반복 실행해도 기존 컴포넌트를 중복 추가하지 않으며 Undo 지원.
6. 씬마다 설치한다. 프리팹 자산을 직접 수정하는 메뉴가 아니므로 런타임 생성 NPC는 프리팹에 Relay를 별도로 추가해야 함.

자동 씬 수정·자동 전역 부트스트랩은 사용하지 않음. 설치 전에는 기존 동작과 NPC별 ImpactHeard 이벤트가 그대로 유지됨.

## 팀원 연결 규약
`GameEngineering.ImpactIntegration.INPCImpactReceiver`를 구현한 MonoBehaviour를 센서와 같은 GameObject에 추가한다.

```csharp
using GameEngineering.ImpactIntegration;
using UnityEngine;

public sealed class TeamMemoryAdapter : MonoBehaviour, INPCImpactReceiver
{
    public void ReceiveImpact(NPCHearingSensor.HeardImpact impact)
    {
        // 팀원의 저장 API에 연결:
        // impact.ListenerId, impact.EventId, impact.Position,
        // impact.HeardAt, impact.Distance, impact.Impact.Owner 등.
        // 이 콜백은 Unity 메인 스레드에서 동기 실행. 모델 추론/디스크 I/O는 큐로 넘길 것.
    }
}
```

- 활성화된 어댑터만 호출. 최근 32건 안에서 같은 EventId 중복 전달 방지.
- `NPCImpactRelay.RecentImpacts`로 해당 NPC의 최근 인지 정보 조회 가능.
- 비활성화 중 사건 재전송 없음. 나중에 붙인 어댑터로 과거 사건 자동 재생 없음.
- NPC ID는 씬 내 고유 값이어야 함. NPCIdentity의 `Validate Scene NPC IDs` 사용.
- HeardImpact의 기존 생성자는 호환성 목적이며 EventId=0. 통합 파이프라인에는 새 생성자를 사용.
- Ledger는 전체 NPC를 보는 개발 기록이므로 NPC 추론 입력으로 직접 사용하지 말 것.
- 기억 저장/중요도/검색/Qwen 프롬프트는 팀원 소유. 이번 구현은 해당 계층을 대신하지 않음.

## Ledger
최근 100개 충돌과 사건별 NPC ID를 보관. 전역 충돌·NPC 청각 이벤트의 구독 순서에 관계없이 같은 ID로 합침. 인지 0명 사건도 기록.
Play 중 Ledger 컴포넌트의 `Log Recent Impact Summary` 컨텍스트 메뉴로 Console 출력.
런타임에 NPC를 생성했다면 Ledger의 `RefreshSensors()`를 호출해야 새 센서가 개발 기록에 등록됨. Relay 전달 자체는 독립적으로 작동.
기록은 메모리 내 데이터이며 Play 종료 시 사라짐. 비활성화 동안 사건은 기록하지 않음.

## Level2 호환 브리지 범위
NPC GameObject 전체를 비활성화했다 재활성화하면 다음 프레임에 현재 레벨을 확인하고 Level2의 공개 Exit/Enter로 구독을 복원함. private 필드 접근/리플렉션 없음.
다음 프레임까지 짧은 공백이 있음. 팀원 컨트롤러/행동 컴포넌트만 개별로 끄는 경우는 지원 범위 밖.
팀원이 수명 관리를 수정하면 이 브리지를 제거하고 재검증할 것. 원래부터 존재하는 순찰·대화 상태 경합까지 수정하지 않음.

## 검증
이 환경의 Roslyn 컴파일러 + 프로젝트의 실제 Unity/패키지 참조로 기존 Assembly-CSharp 소스와 새 런타임/에디터 코드를 컴파일: 오류 0.
Inspector 직렬화 필드에 대한 CS0649 경고 발생. 이는 실제 씬 참조 검증을 대신하지 않음.
Unity Editor 임포트/Play Mode 검증은 아직 수행하지 않음. 다음을 확인한 후 팀에 병합한다.

1. 가까운 NPC 2명과 먼 NPC 1명: 같은 EventId에 2명만 등록되고 각 로컬 수신은 한 번.
2. 모든 NPC 밖: HeardBy=0, 기존 충돌 소리 정상.
3. 여러 번 튕김: 쿨다운을 통과한 충돌마다 다른 EventId.
4. 테스트 수신기 하나가 예외를 던져도 다른 수신기/NPC/오디오 전달 계속.
5. NPC를 Level2에서 껐다 켜고 다음 프레임 이후 충돌: 반응 복구. L2→L3→L2도 확인.
6. 설치 메뉴 두 번 실행/Undo, 씬 저장·재열기, NPC ID 중복 검사.
7. 보관 한도 초과 시 오래된 사건 제거, 런타임 생성 후 RefreshSensors 확인.

## 공유
기존 두 파일, ImpactIntegration 폴더, Unity가 생성한 `.meta`, 설치 후 저장한 씬 변경을 함께 공유한다. 기존 파일의 `.meta`는 보존한다.
