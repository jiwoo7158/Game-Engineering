# NPC 중요도 기반 레벨 결정 — 첫 구현

## 적용 범위

김건우 담당: NPC별 중요도 입력, 거리·인지 사건 기반 L1/L2 결정, 결정 이유 진단.
수정 합의된 PlayerDistanceLevelController 및 NPCLevelController를 연결했다.
다른 AI·기억·Sound Saliency·행동 파일과 씬/프리팹/.meta는 변경하지 않는다.

## Unity 설정

1. Play를 종료한다.
2. 플레이어 루트의 기존 Player Distance Level Controller를 선택한다. 새 컨트롤러를 중복 추가하지 않는다.
3. Selection Mode를 Distance Character Event로 바꾼다. 기본값 Distance Only는 기존 거리 판정 비교용이다.
4. Alex/Jamie/Morgan 각각 NPCIdentity가 붙은 루트에 NPC Importance Settings를 추가한다.
5. Character Importance를 비교용으로 Alex=1.0, Jamie=0.5, Morgan=0.2로 설정한다.
   이는 테스트 입력이며 실제 캐릭터 중요도 확정값이 아니다.
6. Role은 역할 설명이다. Guard를 선택한다고 점수가 자동으로 높아지지는 않는다.
7. Allow Proactive Greeting은 Player Greeting Coordinator가 설치된 플레이어에게 최초 인사를 제안하도록 허용한다. 상세 설치는 ../NPCGreeting/README.md 참조.
8. 기존 AudioSaliency Bootstrap과 NPC 청취자 등록을 유지한다.
9. Play 중 플레이어 컨트롤러의 Decisions 목록에서 거리 점수, 캐릭터 중요도,
   사건 점수/EventId, 합산 점수, 기본 처리 레벨, 실제 레벨과 이유를 확인한다.

## 초기 정책 (실험으로 조정할 값)

- D = clamp01(1 - 플레이어와의 3D 거리 / 20m)
- C = NPC Importance Settings.Character Importance (미설정 NPC 기본 0.2)
- E = 해당 NPC의 최근 10초 인지 사건 중 가장 큰 감쇠 중요도
- 사건 초기 중요도는 팀원 SaliencyInterpretation.EventImportance(result)를 호출한다.
- E는 초기 중요도 × exp(-경과초/3)로 감소한다. 10초 이상 된 사건은 제외한다.
  이는 처리 우선순위의 임시 유효 기간이며 기억 삭제 정책이 아니다.
- 합산 S = (0.55D + 0.25C + 0.20E) / 가중치 합.
- L1에서 S >= 0.5 또는 E >= 0.4이면 L2로 승격한다.
- L2는 S >= 0.35 또는 E >= 0.25이면 유지한다. 그보다 낮아도 승격 후 최소 2초는 유지한다.
- 사건 기준은 플레이어 거리와 독립적이다. 먼 곳의 인지자도 중요한 사건이면 승격 가능하다.
- 대화 중에는 L3가 우선하며, 종료 시 최신 processingLevel로 돌아간다.
- 0.25초마다 계산한다. 인지 이벤트를 받으면 다음 Update에서 재계산한다.
- 활성 NPC 목록은 2초마다 갱신한다. 런타임 생성/재활성화 NPC는 최대 약 2초 뒤 등록될 수 있다.
- 순수 거리 모드의 영역과 반지름 직렬화 필드는 보존한다. 영역 참조가 없을 때만 실제 거리로 대체한다.
- DistanceLevel은 거리 기준 결과, ProcessingLevel은 복합 정책의 기본 결과,
  CurrentLevel은 대화 우선권을 포함한 실제 레벨이다.

## 짧은 확인 절차

1. NPC 둘을 플레이어에게서 약 8m에 놓고 중요도를 1.0/0.2로 달리한다.
   새 모드에서 최초 판정은 높은 중요도 NPC=L2, 낮은 중요도 NPC=L1을 기대한다.
   이미 L2였던 NPC는 강등 기준이 다르므로 비교 시 Play를 새로 시작한다.
2. 플레이어에게서 먼 NPC가 폭죽을 인지하도록 한다.
   E가 0.4 이상일 때 EventId와 함께 L2 승격, 시간이 지나 점수가 줄면 L1 복귀를 확인한다.
   Perceived=True만으로 E>=0.4가 보장되지는 않는다.
3. E 대화 중 L3 유지, 종료 후 계산된 ProcessingLevel로 복귀하는지 확인한다.
4. Distance Only로 전환하면 기존 거리 판정으로 돌아간다.

## 아직 구현하지 않은 부분과 팀원 연결

- 복합 모드의 Level2 인원 제한은 구현됐다. 실제 CPU/GPU 시간 예산이나 Level3/LLM 동시 요청 제한은 아직 없다.
- L2 행동은 아직 공 충돌 이벤트 기반이다. Sound Saliency 사건으로 승격했다고 폭죽 반응이 실행되지는 않는다.
- 이미 발생한 사건을 승격 후 행동 모듈에 전달하는 인계 API는 팀원과 협의해야 한다.
- 소란/폭죽 장기 기억 저장은 이번 변경에 없다. 저레벨 전환 시 기존 기억을 지우지 않는다.
- NPC 먼저 인사하기와 E 대화 수락은 PlayerGreetingCoordinator로 연결됐다. 회전·순찰 정지·LLM 문구 생성은 포함하지 않는다.
- 레벨 결정은 LLM 호출이나 순찰 업데이트 빈도를 직접 줄이지 않는다. 성능 개선은 별도 측정해야 한다.
- 기존 SetLevel 직접 호출 API는 호환을 위해 남아 있다. 테스트용 직접 설정은 다음 정책 계산에 덮어써질 수 있다.
- 기존 NPCDistanceZone의 다중 Collider 출입 집계, L2 컴포넌트 단독 비활성화/재활성화 문제는 이번 범위에서 수정하지 않았다.

## 검증

순수 정책 C# 시나리오 10개 통과: 같은 거리에서 중요도 차이, 먼 인지자 승격,
미인지자 유지, 승격/강등 경계, 사건 감쇠/만료, 가중치 정규화, 0 가중치, 거리 경계.
프로젝트 어셈블리 참조 사전 컴파일 통과. Unity PlayMode/Inspector 연결은 별도 확인 필요.
UVCS 체크인/병합/푸시는 수행하지 않는다.


## 추가: Level2 인원 제한

- 플레이어의 Player Distance Level Controller > Selection Mode = Distance Character Event.
- Limit Level2 Count = 켬, Max Level2 NPCs = 2가 기본값이다. 0이면 L2를 배정하지 않는다.
- Distance Only는 기존 무제한 거리 방식 비교용이다. 복합 모드에서도 Limit Level2 Count를 끄면 인원 제한 없이 비교할 수 있다.
- 먼저 임계값을 넘은 후보를 만들고 max(합산 점수, 사건 점수) 순으로 배정한다.
- 기존 L2 유지 후보는 0.05 보너스를 받아 작은 점수 차이로 교대하지 않는다.
- 동점은 NPC ID, 이후 인스턴스 ID 순으로 결정해 탐색 순서로 결과가 바뀌지 않게 한다.
- 제한은 최소 유지 시간보다 우선한다. 높은 우선순위 후보나 제한 축소 때문에 조기 강등될 수 있다.
- L3 대화 NPC는 L2 인원에 포함하지 않는다. Allocated Level2 Count와 Conversation Count를 별도로 본다.
- 대화 중에는 L2 슬롯을 예약하지 않는다. 대화 종료 직후 L1을 거쳐 다음 할당 시점(기본 최대 약 0.25초)에 다시 경쟁한다.
- 먼저 슬롯을 회수한 뒤 승격한다. 이 컨트롤러가 관리하는 정상 할당 경로에서 전환 중 L2 수 초과를 방지한다.
- Decisions의 Requested Level, Processing Level, Budget Deferred와 Reason에서 배정 거절 이유를 확인한다.
- 인지 기록/기억은 삭제하지 않는다. 아직 공정 순환 배정은 없으므로 낮은 우선순위 NPC가 계속 배정받지 못할 수 있다.
- 임의의 다른 스크립트가 SetLevel을 직접 호출해 강제 승격하면 그 호출까지 제한하는 전역 실행 예산은 아니다.

확인: 세 NPC를 가까이 두고 모두 Character Importance=1로 설정한 뒤, 복합 모드에서 Max Level2 NPCs=1로 두면
후보는 여러 명이어도 실제 L2 배정은 1명이어야 한다. 나머지의 Budget Deferred=True를 확인한다.
대화를 시작하면 해당 NPC는 L3가 되고 L2 슬롯은 다른 후보에 배정된다.

사건 인계는 팀원 파일 수정 금지 요청에 따라 연결하지 않았다.
Level2-Sound-Handoff-Request.md에 실제 API 부재와 수신 계약 제안을 정리했다.
새 인원 선택 정책 10개 시나리오 및 프로젝트 소스 사전 컴파일 통과. Unity PlayMode는 미검증이다.
