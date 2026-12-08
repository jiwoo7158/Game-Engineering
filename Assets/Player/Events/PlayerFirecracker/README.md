# 플레이어 폭죽 이벤트 — 김건우 담당

F 키로 작은 주황색 구체를 카메라 방향으로 던진다. 1.2초 뒤 해당 위치에서
불꽃 16개, 짧은 섬광, 합성 폭발음을 내고 Sound Saliency 사건을 한 번 전달한다.
공포를 유발할 수 있는 사건 입력이며 NPC 감정/행동/LOD 정책은 변경하지 않는다.

## Inspector 설치

1. Play 종료. AudioSaliency Bootstrap이 설치된 현재 테스트 씬을 사용한다.
2. PlayerInteraction이 붙은 플레이어 루트 선택.
3. Add Component > Player Firecracker Event 추가.
4. Explosion Clip: 같은 폴더의 Firecracker_Pop.wav.
5. Feedback Font: Assets/TextMesh Pro/Fonts/Pretendard-Black SDF.
6. Aim Camera와 Profile은 비워도 된다. Camera.main과 동봉 Resources 프로필을 사용한다.
7. 기본 Trigger Key F, Fuse Seconds 1.2, Cooldown 2.5, Volume 0.7 유지.
8. Play 후 F. 프리팹이나 폭죽 오브젝트를 직접 만들 필요는 없다.

## 표시와 사건

- 투척 성공 시 머리 위 0.8m에 '폭죽!' (한글 폰트가 없으면 BOOM!)을 표시한다.
- 기존 소란 표시의 크기/애니메이션/위치를 재사용한다. 기존 Show 호출도 유지된다.
- 대화 중, 일시정지, 포커스/커서 잠금 해제 시 새 투척을 차단한다.
- 플레이어 충돌 제외. 생성 위치와 그 앞 경로에 장애물이 있으면 투척하지 않는다.
- 이미 던진 폭죽은 대화 시작 후에도 도화선이 끝나면 터진다.
- 충돌 자체는 ThrowableImpact 사건을 발생시키지 않는다. 폭발 때만 새 사건을 발행한다.
- NPC별 Perceived 판정과 주목도 계산은 팀원 구현에 맡긴다.
- [PlayerFirecracker] Event=... Position=... PerceivedBy=... 및 NPC별 로그를 남긴다.
- 기존 충돌 Ledger/NPCHearingSensor 반경 로그에 기록되는 사건은 아니다.
- NPC에게 플레이어의 신원이나 의도, 감정 결론을 전달하지 않는다. 피해/AI 호출 없음.

## 팀원에게 전달할 내용

SoundProfile.DisplayName은 PlayerFirecracker, promptDescription은 '갑작스럽고 날카로운 폭죽 폭발음'.
AudioSaliency.OnSoundPerceived에서 listener ID와 결과를 받아 기존 감정/행동 정책으로 처리한다.
Threat 0.7은 초기 사건 의미 설정값이며 공포 확률이나 행동 명령이 아니다.
실제 기억 저장과 공포 반응은 별도 팀원 연결이 필요하다.

## 파일과 검증 범위

새 파일: PlayerFirecrackerEvent.cs, PlayerFirecrackerProjectile.cs, Firecracker_Pop.wav,
Resources/PlayerEvents/Sound_Firecracker.asset 및 이 안내.
기존 김건우 파일 PlayerNoiseFeedback.cs는 표시 문자열 선택 인자만 추가했다.
팀원 코드, 기존 .meta, 씬, 프리팹은 수정하지 않았다.

Unity 6000.3.9f1 Roslyn으로 실제 프로젝트 어셈블리를 참조한 단독 컴파일 통과.
이미 빌드된 표시 클래스와의 CS0436, Inspector 필드의 CS0649 경고가 발생했다.
별도 확인 어셈블리는 Assets에 설치하지 않는다.
음원은 22,050Hz 모노 PCM16, 약 0.75초의 직접 합성한 효과음이다.
Unity 전체 재컴파일, Inspector 연결, 실제 시각 효과와 PlayMode 동작은 미검증이다.
확인은 F 투척/폭발/인지 로그와 대화 중 F 차단까지만 하면 된다.
