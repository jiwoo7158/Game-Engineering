# 첫 만남·재방문 능동 인사 — 김건우 담당

## 동작

플레이어가 아무 키도 누르지 않아도, 인사가 허용된 NPC가 플레이어를 발견하면
Level2 슬롯을 요청하고 배정받은 뒤 머리 위 0.8m에 인사와 E 대화 안내를 표시한다.
한 번에 한 명만 표시하며 E를 눌러야 기존 대화창이 열린다. 플레이어 이동을 강제로 막지 않는다.
순찰·회전·감정·LLM 호출은 이 기능이 제어하지 않는다. 인사 중에도 기존 순찰은 계속된다.
바라보기 애니메이션/순찰 일시 정지는 팀원 행동 수신 API가 없어 이번에 구현하지 않았다.

## Inspector 설치

1. Play 종료. PlayerInteraction과 PlayerDistanceLevelController가 있는 플레이어 루트를 선택한다.
2. Add Component > Player Greeting Coordinator 추가.
3. Greeting Font에 Assets/TextMesh Pro/Fonts/Pretendard-Black SDF를 지정한다.
4. View Camera는 비워도 Camera.main을 사용한다.
5. Greeting Distance=5, Npc Field Of View=120, Greeting Duration=4,
   Gap Between Greetings=6, Admission Timeout=1.5를 유지한다.
6. Obstruction Mask는 기본 Everything. 가상 Trigger는 검사에서 제외된다.
   벽 등 실제 장애물을 제외하면 벽 너머 인사가 가능해지므로 환경 레이어를 포함한다.
7. 각 NPCIdentity가 있는 루트의 NPC Importance Settings > Allow Proactive Greeting 체크.
8. 기존 Player Distance Level Controller는 Distance Character Event 모드,
   Limit Level2 Count 켬, Max Level2 NPCs 1~2로 시작한다.
9. NPC 루트에 기존 NPCInteraction, NavMeshAgent, NPCLevelController가 활성화되어 있어야 한다.
   NPC가 NavMesh 위에 있어야 하며 기존 NPC Layers에 해당하는 비-Trigger Collider가 필요하다.

기존 씬/프리팹은 자동 수정하지 않는다. 팀원 NPC 행동 코드와 DialogueUI도 수정하지 않는다.

## 발견과 실행

- 가벼운 후보 검색은 0.2초마다 수행하며 allocator의 NPC 목록을 재사용한다.
- 기본 5m 이내, NPC 앞쪽 120도, NPC 눈→플레이어 눈 사이 장애물 없음,
  플레이어 카메라 화면 안 및 카메라→NPC 사이 장애물 없음을 확인한다.
- NPC 루트 +1.6m, 플레이어 루트 +1.3m를 시야 검사 기준점으로 사용한다.
  인사 UI는 humanoid 머리 본 +0.8m를 사용하고 본이 없으면 루트 +2.4m를 사용한다.
- ID가 비어 있거나 후보 목록에서 중복된 NPC는 제외한다.
- 캐릭터 중요도 60% + 가까운 정도 40%로 인사 후보 한 명을 선택한다.
- L1도 발견 판정은 가능하다. 복합 모드에서 요청 시 L2 후보가 되며
  배정 우선순위는 max(기존 합산 점수, 0.55)를 사용한다. 기존 인원 제한을 우회하지 않는다.
- 1.5초 안에 L2를 배정받지 못하면 요청 취소 후 해당 NPC는 3초 뒤 다시 시도한다.
- 거리 모드에서는 별도 강제 승격 없이 기존 거리 배정을 따른다.
- 중요한 최근 인지 사건(기본 중요도 0.15 이상, 최근 3초)이 있으면 인사를 미룬다.
  인사 중 사건을 인지하면 취소한다. 이는 인사 우선순위 규칙이며 폭죽 대응 행동을 대신하지 않는다.
- 대화, 일시정지, 포커스 상실, 커서 잠금 해제, NPC 비활성화, 거리/가림 변경,
  L2 배정 회수, 제안 만료 시 인사와 E 제안을 취소한다.
- 인사 중에는 E가 인사한 NPC를 우선 대상으로 선택한다. E를 누르지 않으면 대화는 시작되지 않는다.
- 인사를 실제 표시했을 때만 인사 이력을 기록한다. 이미 대화한 NPC는 재방문 조건을 만족한 뒤 재인사한다.
- 이력은 NPC ID별 단일 플레이어 Play 세션 상태다. NPC 비활성화나 씬 재로드로 초기화하지 않는다.
  Play 재시작 시 초기화하며 파일 영구 저장/LLM 기억 저장소와는 다르다.

## 확인할 세 가지

1. NPC가 플레이어를 바라보는 쪽에서 접근한다. 키를 누르지 않아도 한 NPC가 먼저 인사한다.
2. E를 누르면 그 NPC와 기존 대화창이 열리고 ESC로 종료된다. 바로 돌아오면 인사하지 않고 재방문 조건을 충족해야 다시 인사한다.
3. 여러 NPC가 가까이 있어도 인사는 한 명씩. 벽 뒤나 폭죽 인지 직후에는 인사하지 않는다.

Player Greeting Coordinator의 State/Offered Npc Id와 [NPCGreeting] 로그에서 진행을 확인한다.
인사 후보 요청은 allocator Decisions의 Greeting Requested/Reason에 나타난다.
최초 인사 문구는 규칙 기반 고정 문구이며 생성형 AI가 자율적으로 결정한 발언이라고 설명하지 않는다.

## 검증과 한계

재방문 순수 상태 시나리오 14개 및 프로젝트 소스 사전 컴파일을 통과했다.
Unity PlayMode, 카메라별 시각 배치, 실제 NavMesh 및 UI 상태 연결은 실행 검증이 필요하다.
벽 내부에서 시작하는 ray, 비표준 키 매핑/멀티플레이, 도메인 리로드를 끈 Editor 설정의 전체 통합은 미검증이다.
실제 CPU/GPU 비용 절감이나 장기 기억 정확도 검증을 대신하지 않는다.


## 재방문 조건

Player Greeting Coordinator의 새 Inspector 필드:

- Revisit Cooldown = 60: 마지막 인사 표시 또는 마지막 대화 관측 이후 게임 시간 기준 대기 초.
- Departure Distance = 7: 이 거리 이상으로 떨어져야 이탈 후보. Greeting Distance보다 최소 0.5m 크게 적용한다.
- Minimum Away Seconds = 2: 이탈 거리 밖에 연속으로 머물러야 하는 시간.
- 기존 Greeting Distance = 5: 이 거리 안으로 돌아와야 재방문 판정.

시간 경과만으로 인사하지 않는다. 7m 이상에서 2초 이상 떨어져 있다가 5m 안으로 돌아오는 시점에
60초 대기가 끝났어야 한다. 너무 일찍 돌아온 뒤 근처에서 기다리면 뒤늦게 인사가 발생하지 않는다.
다시 유효한 이탈 후 접근해야 한다. NPC 순찰에 따른 상대 거리 변화도 이탈/재접근으로 판단한다.

재방문 이후에도 기존 시야·장애물·Level2 배정·사건 우선권 검사를 통과해야 실제 인사를 한다.
배정 실패나 가림 때문에 표시하지 못했다면 그 재방문 기회는 표시될 때까지 소비하지 않는다.
인사를 표시하면 다시 이탈과 대기 조건을 충족해야 한다. 대화 중에는 기준 시각을 갱신하므로
대화가 끝난 직후 반복 인사하지 않는다. 문구는 최초 '안녕하세요!', 재방문 '다시 오셨네요!'이다.

NPC ID별 이력은 기존처럼 Play 세션 동안 유지한다. NPC/코디네이터 비활성화 또는 포커스 상실 등으로
관측이 끊긴 시간은 연속 이탈 시간으로 인정하지 않는다. 다시 관측한 뒤 유효한 이탈이 필요하다.
일시정지는 게임 시간이 멈추므로 대기시간에 포함되지 않는다.

빠른 확인은 Revisit Cooldown만 임시로 10초로 설정하고 실행한다.
한 번 인사 후 계속 곁에 있어도 반복되지 않는지, 7m 밖에서 2초 이상 지내고 대기 종료 후
5m 안으로 돌아오면 재인사하는지 확인한다. 확인 후 60초로 복구한다.
머리 위 0.8m 위치 및 E 대화 수락 경로는 유지했다. 팀원 행동 코드는 수정하지 않았다.
