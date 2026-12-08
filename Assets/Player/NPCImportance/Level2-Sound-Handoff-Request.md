# 팀원 요청: 인지 소리 사건을 Level2 행동에 인계

## 현재 상태

- PlayerDistanceLevelController가 NPC별 인지 사건 중요도를 평가해 Level2를 배정한다.
- 동시에 배정할 Level2 수는 기본 2명으로 제한하며, 배정되지 않은 NPC의 인지/기억은 삭제하지 않는다.
- NPCLevel2Behaviour는 NPCHearingSensor.ImpactHeard만 구독한다.
- 소란/폭죽은 Sound Saliency 사건이므로 Level2로 승격해도 기존 OnImpactHeard를 실행하지 않는다.
- 관련 위치: Assets/Scripts/NPC/NPCLevel2Behaviour.cs의 Enter / OnImpactHeard.
- 발생 조건: Level1 상태에서 폭죽을 인지하고 이후 Level2를 배정받거나, 기존 Level2가 폭죽을 인지할 때.
- 영향: 레벨 색상은 바뀌어도 폭죽 방향 바라보기 등 실제 행동으로 연결되지 않는다.

사용자 지시에 따라 이 팀원 파일은 수정하지 않았다. 아래 API는 제안이며 현재 코드에 존재하지 않는다.

## 요청할 수신 계약

예시: bool TryReceivePerceivedSound(SaliencyResult result)

이름은 팀원이 확정한다. 확정된 API에만 연결할 예정이며, reflection/SendMessage나 가짜 충돌로 우회하지 않는다.

받는 쪽 요구사항:

1. 자신의 NPC ID와 일치하는 Perceived=True 사건만 수락한다.
2. 실제 Level2이고 행동 컴포넌트가 활성화된 경우에만 처리한다. 대화 Level3를 끊지 않는다.
3. EventId 중복 처리를 막고, 오래된 사건을 뒤늦게 반응시키지 않도록 유효 시간을 합의한다.
4. 수락 여부를 반환한다. 배정 전에 수락되지 않은 사건은 전달 완료로 표시하지 않는다.
5. 기존 바라보기 반응을 재사용할지, 소리 종류별 다른 행동을 할지는 행동 담당이 결정한다.
6. Sound Saliency의 SuggestReaction은 디버그 미리보기이므로 그대로 행동 정책으로 사용하지 않는다.
7. 기존 물리 충돌 경로와 새 소리 경로가 같은 EventId를 전달하면 이중 반응하지 않는다.

보내는 쪽(김건우 담당) 후속 연결:

- 인지 당시 해당 NPC에만 전달 대기 상태를 두고, Level2 배정 및 Enter 이후에 전달한다.
- 수락한 EventId를 기록해 같은 사건으로 매 프레임 반응 타이머를 초기화하지 않는다.
- 제한 때문에 기다린 사건은 유효 기간이 지나면 행동 대기에서 제외한다. 기억 삭제와는 별개다.
- 복수 사건 중 최신/최고 중요도 중 무엇을 전달할지 팀원과 확정한다.
- Owner/SourceId를 근거로 NPC가 던진 사람의 신원을 안다고 처리하지 않는다.

이번 작업은 NPC 수 제한까지 적용했다. 수신 계약이 확정되기 전에는 행동 인계 어댑터를 연결하지 않는다.
