# NPC 정책 비교와 배정 기록 — 김건우 담당

## 범위

레벨 후보 선정/배정과 그 결과의 관측만 담당한다. 팀원 AI·행동·메모리·DemoEval·AIMetrics 코드는 변경하지 않는다.
이 기록은 LLM 비용/사건 인지/기억 저장/행동 완료 측정이 아니다.

## 모드

- Distance Only (기존 값 0): 기존 거리 영역 판정, 인원 제한 없음. 기존 씬 동작 보존.
- Distance Character Event (기존 값 1): 최신 복합 점수·사건·유지 보너스 정책. Limit Level2 Count를 켜야 상한 적용.
- Distance Only Budgeted (신규 값 2): 같은 거리 영역 안의 후보 중 가까운 최대 N명. Max Level2 NPCs를 항상 적용한다. 캐릭터 중요도/인지 사건/인사 요청/기존 L2 유지 보너스를 순위에 반영하지 않는다.
- 새 거리 순위는 1/(1+거리)이며, 20m에서 0으로 포화하는 distance_score와 다르다. 동점은 NPC ID 순, 그다음 인스턴스 ID 순이다.
- 대화 NPC는 기존대로 L3이며 L2 슬롯을 차지하지 않는다. Max Level2 NPCs=0은 비대화 NPC에 L2 슬롯을 주지 않는다.
- 두 조건의 상한이 같아도 후보 수는 달라 실제 L2 인원은 다를 수 있다. 이것은 정책 전체 비교이며 가중치 하나의 효과만 분리한 실험은 아니다.

## Unity 설치 (씬은 자동 변경/저장하지 않음)

1. Play를 끄고 DEMO_EventSurvey_NewMap 씬을 연다.
2. Tools > GameEngineering > NPC Allocation > Install Recorder In Active Scene 실행.
3. 선택된 플레이어 루트의 NPC Allocation Recorder에서 Condition Label을 예: distant-event-distance로 설정한다.
4. Experiment Notes에 체크인 번호, 모델, 사건 배치 등 팀 성능 실험과 연결할 정보를 적는다.
5. Player Distance Level Controller > Selection Mode = Distance Only Budgeted, Max Level2 NPCs = 2.
6. 정책 비교에서는 Player Greeting Coordinator를 양쪽 조건에서 동일하게 비활성화한다. 인사 기능 검증은 별도로 한다.
7. 씬 저장 후 Play. Console의 [NPCAllocation] 로그에서 CSV 경로를 확인한다.
8. 다음 조건은 Play를 종료하고 Selection Mode = Distance Character Event, Limit Level2 Count = On, Max Level2 NPCs = 2로 바꾸며 Label도 바꾼다. 배치/사건/모델/동선/관찰 시간을 같게 유지한다.

Inspector에서 플레이어에 NPC Allocation Recorder를 직접 Add Component해도 된다. 이미 있으면 중복 추가하지 않는다.
기존 씬의 모드/가중치/인사 설정은 코드 설치만으로 변경되지 않는다. 테스트 후 사용할 정상 인사 설정을 복구한다.

## 출력과 수명

- Editor: 프로젝트/Logs/NPCAllocation/NPCAllocation_<run_id>_allocations.csv 및 _settings.json.
- 빌드: Application.persistentDataPath/Logs/NPCAllocation/. 실제 경로는 Console 로그/Recorder Csv Path 필드에 표시.
- 모든 NPC Apply가 끝난 평가마다 CSV를 즉시 직렬화한다. 비활성/파괴된 NPC는 제외한다.
- 후보가 없어도 active NPC의 L1 행을 기록하며, 활성 NPC가 0명이면 empty 행을 기록한다.
- 정책/설정/인사 컴포넌트 활성 여부/실험 라벨/설명/씬 경로 변경 시 다음 평가에서 새 run_id와 파일로 나눈다.
- Recorder의 Start New Recording Run 컨텍스트 메뉴도 다음 평가부터 파일을 나눈다. NPC 기억이나 정책 유지 상태를 초기화하는 기능이 아니다.
- Recorder 또는 allocator 비활성화/Play 종료 시 닫고, 주기적으로 flush한다. 파일 오류는 기록만 중단하고 배정은 계속한다. 재활성화 또는 Start New Recording Run으로 재시도한다.
- CSV는 UTF-8 BOM, 소수점은 로케일과 무관하게 점(.), 쉼표/따옴표/줄바꿈 텍스트는 CSV 인용 처리한다.
- 프로젝트 ignore.conf 및 체크인 항목을 확인하고 측정 파일을 소스 코드와 무심코 함께 체크인하지 않는다.

## 열 해석

- evaluation_sequence: 컨트롤러 평가 번호. 같은 번호의 여러 NPC 행은 한 번의 평가다.
- effective_limit: -1이면 무제한. allocated_l2는 배정 슬롯 수, actual_l2/actual_l3는 그 평가 직후 실제 레벨 수다.
- selected_priority_event_id: 최근 인지 사건 중 이번 점수 계산에 가장 크게 기여한 한 건. 전체 인지 사건 목록이나 처리 완료 사건이 아니다. DemoEval event_seq와 같은 식별자가 아니다.
- combined_score: 기존 D/C/E 종합 점수(거리 비교에서는 참고값). allocation_priority가 실제 순위에 사용한 값이다. 비후보/대화 NPC는 0.
- budget_deferred: L2를 요청했지만 인원 상한 때문에 배정되지 않음. 실제 행동 수신/완료 여부는 기록하지 않는다.
- force_level3_test가 True면 정상 상한 실험 대상에서 제외해야 한다. ids_valid=False면 빈 ID/중복 ID를 먼저 정리한다.
- run_end 행은 종료 시각이며 배정 샘플로 세지 않는다.
- 이벤트가 들어오면 평가 주기가 짧아질 수 있다. CSV 행 수를 처리 시간이나 비용으로 해석하지 않는다. L2 NPC·초가 필요하면 평가별 game_time 차이로 적분해 일시정지 시간을 제외하되, 이는 배정량의 대리 지표이며 CPU/GPU/LLM 절감량이 아니다.

## 비교 절차와 한계

각 조건은 새 Play에서 시작한다. 파일 분리는 기억/인사/유지 시간 초기화를 뜻하지 않는다.
동일 위치·동일 사건으로 게임 처리 구간을 먼저 측정하고, 모든 NPC에게 질문하는 DemoEval 구간은 별도로 측정한다.
질문마다 AI를 호출하므로 전체 설문 호출 수를 평상시 정책 비용에 섞지 않는다.
이 Recorder는 Actual Level을 배정 직후 관측한다. 이후 다른 스크립트가 강제로 바꾼 레벨은 다음 평가까지 추적하지 못한다.
이 기록은 레벨 배정만 확인하며, 최신 팀원 코드의 사건 반응·AI 행동 성공 여부는 별도 실행 검증이 필요하다.
방송/다리/신호등의 직접 기억 추가는 Saliency 사건 점수 경로와 별개다.

## 짧은 실행 확인

1. 거리 영역 안 NPC 3명을 서로 다른 거리에 두고 거리 비교 cap=2: 가까운 2명만 배정.
2. 먼 NPC의 Character Importance를 높이거나 인지 사건이 생겨도 거리 비교 순위는 그대로(실제 거리/후보 조건이 같을 때).
3. cap=0: 비대화 NPC L1. E 대화 중 NPC는 L3 유지.
4. 복합 모드+cap=2에서 캐릭터/사건 점수에 따른 선택 차이 확인.
5. Recorder 토글/정책 변경 시 파일 분리, empty/중복ID 진단, CSV와 Inspector Decisions 일치 확인.
6. 실제 AI 비용·기억·답변 정확도는 팀원의 별도 측정으로 확인한다.

## 이번 구현 검사 (2026-11-30)

- 설치된 소스의 Unity 엔진/패키지 참조 사전 컴파일 통과.
- 기존 정책/상한 20개와 신규 비교/기록 20개, 총 40개 독립 실행 검사 통과. 실제 수정 소스를 사용하되 Unity 서비스와 주변 NPC 컨트롤러는 stub이므로 Unity PlayMode 검증과 다르다.
- 기존 파일 해시 대조: PlayerDistanceLevelController.cs, NPCLevelBudget.cs만 변경. 팀원 스크립트/씬/기존 .meta 유지.
- Unity Editor 실제 import/PlayMode, 실제 씬 기록기 설치 및 사건/대화 동작은 아직 실행하지 않음.

## 2026-12-07 최신 dev 병합 호환

- 팀원의 수동 레벨 고정 경로와 인사 기반 배정 제거를 유지한다. 이전 인사 요청 API를 복원하지 않는다.
- CSV의 greeting_requested는 기존 46열 형식 호환을 위한 예약 열이며 항상 False이다. 실제 인사 실행 여부를 의미하지 않는다.
- 수동 레벨 고정 모드에 들어가면 정책 배정 기록을 종료한다. AI LOD로 돌아오면 다음 배정에서 새 실행 파일을 시작한다.
- DEMO_EventSurvey_NewMap의 로컬 시험 설정(거리 비교 모드, 인사 OFF, distance_run01)과 대화 성능 HUD 연결을 보존한다. 최신 dev의 NPC 이름 수정과 팀원 씬 변경도 유지한다.
- FinalScene 및 FinalScene_Test는 수정하지 않는다.
- 검증: 최신 소스 115개/7개 어셈블리 Unity 참조 컴파일 통과, 정책·기록 독립 검사 43개 통과(주변 Unity 서비스는 stub). 씬 fileID·NPC ID·순찰점 참조 검사 통과. 병합본의 Unity import/Play 검증은 별도이다.
