using GameEngineering.Perception.AudioSaliency;
using UnityEngine;

namespace GameEngineering.Perception.AudioSaliency.Integration
{
    /// <summary>
    /// 씬에 하나. 설정 에셋을 적용하고, 원하면 씬의 모든 NPC(NPCIdentity)에 SaliencyListener를 자동으로 붙인다.
    /// 기존 NPC 프리팹을 수정하지 않기 위한 장치.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-200)]
    [AddComponentMenu("Audio Saliency/Audio Saliency Bootstrap")]
    public sealed class AudioSaliencyBootstrap : MonoBehaviour
    {
        [SerializeField] private AudioSaliencyConfig config;
        [SerializeField] private bool autoAttachListenersToNPCs = true;
        [SerializeField, Min(0f)] private float defaultEarHeight = 1.6f;

        private void Awake()
        {
            AudioSaliency.Configure(config);
        }

        private void Start()
        {
            if (!autoAttachListenersToNPCs)
                return;

            int attached = 0;
            foreach (NPCIdentity identity in FindObjectsByType<NPCIdentity>(FindObjectsSortMode.None))
            {
                if (identity.TryGetComponent(out SaliencyListener _))
                    continue;
                SaliencyListener listener = identity.gameObject.AddComponent<SaliencyListener>();
                listener.SetEarHeight(defaultEarHeight);
                attached++;
            }

            Debug.Log($"[AudioSaliency] 청취자 {AudioSaliency.Agents.Count}명 등록 (자동 부착 {attached}명).", this);
        }
    }
}
