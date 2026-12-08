# 플레이어 소란 이벤트 — 김건우 담당

N 키로 1초짜리 합성 경적을 재생하고 기존 SaliencySound.Play API에 사건을 전달한다.
화남을 유발하는 상황을 만드는 입력이며 감정/행동/LOD/기억 정책은 변경하지 않는다.

## 설치 및 실행

1. Play를 종료하고 TEST_AITest_Saliency 씬을 연다.
2. Hierarchy에서 PlayerInteraction과 PlayerThrow가 붙어 있는 플레이어 루트(PlayerArmature)를 선택한다.
3. Add Component > Player Noise Event를 추가한다.
4. Noise Clip에 같은 폴더의 PlayerNoise_Horn.wav를 드래그한다.
5. Profile은 비워 둔다. 기본 소란 프로필이 실행 중에만 생성된다.
6. Trigger Key=N, Cooldown=2, Volume=0.6을 유지한다.
7. Play 후 Game 뷰에서 플레이어를 조작하며 N을 누른다.

씬은 자동으로 수정하지 않았다. 기존 AudioSaliency 구성과 NPC SaliencyListener를 사용한다.
이미 컴포넌트가 있으면 중복 추가하지 않는다.

## 확인할 내용

- 소리가 나고 [PlayerNoise] Event=... PerceivedBy=... 로그가 나타난다.
- NPC별 로그의 동일 Event ID와 Perceived=True/False를 확인한다. 인지자가 0명일 수도 있다.
- E로 대화 중일 때 N은 이벤트를 만들지 않는다. 대화를 닫으면 다시 동작한다.

이 입력은 기존 ThrowableImpact를 위조하지 않는다. 따라서 충돌 전용 Ledger,
NPCHearingSensor, Level2 충돌 반응에 기록되거나 전달되는 것은 기대하지 않는다.
Sound Saliency 쪽의 NPC별 인지 기록과 기존 대화 소리 문맥 연결을 사용한다.
실제 화남 표정/행동 및 장기 기억 저장은 이번 변경에 포함하지 않는다.

## 팀원 연결

AudioSaliency.OnSoundPerceived의 listener ID와 SaliencyResult.Sound를 사용해 해당 NPC만 처리한다.
기본 profile 이름은 PlayerNoise, 소리 설명은 '짧고 큰 경적 소리'다.
이름이나 발생 위치만으로 NPC가 플레이어의 고의성을 안다고 가정하지 않는다.
행동/감정 담당자는 사건을 해석하는 기존 정책 및 필요한 추가 의미 데이터 API를 확인해야 한다.
소리 인지 자체로 LLM을 호출하지 않는다.

## 기본값과 제한

- 거리/인지/습관화 계산은 팀원 Sound Saliency 구현을 그대로 호출한다.
- 3D 로그 감쇠: 최소 거리 1m, 최대 거리 설정 30m. 이는 청각의 고정 감지 반경이 아니다.
- 기본 프로필: AutoFromAudio, 수동 fallback 90dB, 돌발성 0.8, 희귀도 0.6,
  습관화율 0.5, 위험도 0, 호기심 0.2. 시연용 초기값이며 감정 확률이 아니다.
- 음원이 없으면 경고 후 재생과 사건 발행을 모두 생략한다.
- 키를 누른 프레임에만 실행하며 대화/포커스 상실/일시정지/커서 잠금 해제 시 입력을 막는다.
- 실시간 인스펙터 Profile 변경은 재시작 후 적용한다.
- 경적 WAV는 외부 음원을 사용하지 않은 1초 모노 합성음이다.

## 검증 범위

Unity 6000.3.9f1 Roslyn과 프로젝트 Library의 실제 어셈블리를 참조한 단독 컴파일 통과.
Inspector 할당 필드 2개의 CS0649 경고만 발생했다.
이는 Unity 전체 재컴파일/PlayMode 실행 확인을 대신하지 않는다.
Unity VCS 상태 조회는 격리 실행 환경에서 client.conf를 찾지 못해 실패했다.
기존 파일/씬/프리팹/메타/팀원 코드를 변경하지 않으며 체크인은 수행하지 않는다.
