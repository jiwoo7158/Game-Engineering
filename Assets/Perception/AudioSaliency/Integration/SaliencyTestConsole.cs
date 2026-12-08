using System;
using GameEngineering.Perception.AudioSaliency;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 테스트용 키 입력: 화면 중앙(조준점)이 가리키는 위치에서 소리를 발생시킨다.
    /// 기본 키: 6 공 소리, 7 우당탕(공사·사고), 8 일상 소리, 0 습관화·주목도 초기화.
    /// </summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("Audio Saliency/Saliency Test Console")]
    public sealed class SaliencyTestConsole : MonoBehaviour
    {
        [Serializable]
        public struct Binding
        {
            public Key key;
            public SoundProfile profile;
        }

        [SerializeField] private Binding[] bindings = Array.Empty<Binding>();
        [SerializeField] private Key resetKey = Key.Digit0;

        [Header("Aim")]
        [SerializeField] private Camera viewCamera;
        [SerializeField, Min(1f)] private float maxRayDistance = 80f;
        [SerializeField, Min(0.5f)] private float fallbackDistance = 10f;
        [SerializeField] private LayerMask raycastMask = ~0;

        [Header("Playback")]
        [SerializeField] private bool playAudio = true;
        [SerializeField, Min(1f)] private float audioMaxDistance = 50f;

        private AudioSource _voice;
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        public Binding[] Bindings => bindings;
        public Key ResetKey => resetKey;
        public Vector3 LastEmitPosition { get; private set; }
        public float LastEmitTime { get; private set; } = float.NegativeInfinity;

        private void Awake()
        {
            var voiceObject = new GameObject("SaliencyConsoleVoice");
            voiceObject.transform.SetParent(transform, false);
            _voice = voiceObject.AddComponent<AudioSource>();
            _voice.playOnAwake = false;
            _voice.spatialBlend = 1f;
            _voice.rolloffMode = AudioRolloffMode.Logarithmic;
            _voice.minDistance = 1f;
            _voice.maxDistance = audioMaxDistance;
            _voice.dopplerLevel = 0f;
        }

        private void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null)
                return;

            if (resetKey != Key.None && keyboard[resetKey].wasPressedThisFrame)
            {
                AudioSaliency.ResetState();
                Debug.Log("[AudioSaliency] 모든 NPC의 습관화·주목도를 초기화했습니다.");
            }

            foreach (Binding binding in bindings)
            {
                if (binding.key == Key.None || binding.profile == null)
                    continue;
                if (keyboard[binding.key].wasPressedThisFrame)
                    EmitAt(AimPoint(), binding.profile);
            }
        }

        public void EmitAt(Vector3 position, SoundProfile profile)
        {
            if (profile == null)
                return;

            AudioClip clip = profile.PickClip();
            float scale = profile.PlaybackVolume;
            _voice.transform.position = position;
            if (playAudio && clip != null)
                _voice.PlayOneShot(clip, scale);

            LastEmitPosition = position;
            LastEmitTime = Time.time;
            AudioSaliency.Report(_voice, profile, clip, scale, "TestConsole");
        }

        private Vector3 AimPoint()
        {
            Camera cam = viewCamera != null ? viewCamera : Camera.main;
            if (cam == null)
                return transform.position;

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            int count = Physics.RaycastNonAlloc(ray, _hits, maxRayDistance, raycastMask, QueryTriggerInteraction.Ignore);

            float best = float.PositiveInfinity;
            Vector3 point = ray.GetPoint(fallbackDistance);
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _hits[i];
                if (hit.collider == null || hit.distance >= best || IsPlayer(hit.collider))
                    continue;
                best = hit.distance;
                point = hit.point;
            }
            return point;
        }

        private static bool IsPlayer(Collider collider)
        {
            return collider.GetComponentInParent<CharacterController>() != null ||
                   collider.GetComponentInParent<PlayerMovement>() != null;
        }
    }
}
