# 병합 후 Level3 통합 — 일반 실행 복구

## 이번 적용

NPCLevelController.SetLevel의 무조건 Level3 강제를 기본 꺼짐인
Force Level3 For Testing Inspector 옵션으로 분리했다.

- 꺼짐: 기존 거리/중요도/인원 제한에 따라 Level1·2를 적용하며, 대화 중에만 정상 배정 경로가 Level3를 적용한다.
- 켜짐: 해당 NPC의 요청 레벨을 Level3로 강제한다. Console에 테스트 강제 경고를 1회 출력한다.
- 실행 중 옵션을 끄면 현재 대화 상태와 ProcessingLevel에 맞춰 레벨을 복원한다.
  이미 시작한 추론을 취소하는 기능은 아니며 테스트를 전환할 때는 Play 종료 후 설정하는 편이 명확하다.
- SetLevel 직접 호출 API는 기존 테스트 도구 호환을 위해 남아 있다. 외부 스크립트의 직접 Level3 요청까지 차단하는 정책은 아니다.
- 기존 .meta/직렬화 필드/씬/프리팹은 보존한다. 팀원 NPCLevel3Behaviour·LocalQwen은 수정하지 않았다.

## Unity에서 확인

1. Play 종료 후 Alex/Jamie/Morgan 루트의 NPC Level Controller를 각각 선택한다.
2. Testing Only > Force Level3 For Testing이 꺼져 있는지 확인한다. 새 필드의 기본값은 false다.
3. Play에서 NPCPriority 로그의 Requested/Base와 Actual이 정상 레벨로 반영되는지 확인한다.
4. 인사 조건을 충족한 NPC가 Level2를 배정받으면 기존 인사 경로가 실행될 수 있다.
   시야/가림/재방문 조건은 그대로 유지하므로 이 변경이 모든 인사를 무조건 허용하지는 않는다.
5. E 대화 중 Level3, 종료 후 배정된 기본 레벨로 돌아오는지 확인한다.

## 자율 Level3 연결은 보류

사용자가 팀원 파일 수정 금지를 재확인했으므로 자율 판단 슬롯 배정은 연결하지 않았다.
새 Main의 NPCLevel3Behaviour에는 자율 행동 생성·이동 제어가 있으나,
이번 변경은 이를 별도의 스케줄러로 우회하거나 중복 구현하지 않는다.

### 팀원에게 필요한 계약

파일: Assets/Scripts/NPC/NPCLevel3Behaviour.cs
관련 메서드: RequestDecisionAsync / CompleteDecisionIfReady / Exit

현재 IsDecisionPending은 추론 중일 때만 true이며, 완료됐지만 아직 적용되지 않은
_decisionTask가 남아 있는 경우는 false다. Exit에서도 _decisionTask를 비우거나 취소하지 않는다.
따라서 자율 Level3를 외부에서 강등한 뒤 재승격하면 이전 판단이 뒤늦게 적용될 가능성이 있다.

필요한 상태/API (아래는 제안이며 현재 존재하는 API가 아님):

- 추론 중이거나 완료 결과가 아직 처리되지 않은 상태를 확인하는 읽기 전용 HasOutstandingDecision.
- 레벨 회수 시 결과를 끝까지 적용할지, 오래된 결과를 폐기할지 명확한 수명 정책.
- 비활성화/대화 전환/새로운 사건 이후 결과를 적용해도 되는지 검증할 요청 버전 또는 사건 기준.
- 취소 미지원이라면 슬롯을 유지한 채 완료를 기다리고, 안전한 회수 가능 상태를 알리는 경로.
- 대화 요청과 자율 판단이 공유하는 LocalQwen Gate에서의 우선순위/대기 정책.

상태 속성 하나만으로 네이티브 추론 취소나 최신성 검증이 구현되는 것은 아니다.
계약 확정 후에만 소수의 허용 NPC를 자율 Level3로 배정하고, 대화용 Level3와 별도 집계할 예정이다.
당장은 모든 NPC를 상시 Level3로 두고 성능을 비교하면 LOD 자원 배분 실험이 되지 않는다.

## 검증 범위

현재 병합된 프로젝트 소스와 수정 컨트롤러를 함께 사전 컴파일해 통과했다.
Unity PlayMode, 실제 인사/대화 전환 및 자율 판단 실행은 이번에 검증하지 않았다.
체크인·병합·푸시는 수행하지 않는다.
