using TMPro;
using UnityEngine;

// Attach to the NPC root. Assign its child World Space canvas and TMP label.
[DisallowMultipleComponent]
[DefaultExecutionOrder(10000)]
public sealed class NPCEmotionUI : MonoBehaviour
{
    [SerializeField] private Canvas emotionCanvas;
    [SerializeField] private TMP_Text emotionText;
    [SerializeField] private Camera targetCamera;
    [SerializeField, Min(0.1f)] private float defaultDuration = 3f;

    private bool isShowing;
    private float hideAt;

    private void Awake()
    {
        if (emotionCanvas == null || emotionText == null)
        {
            Debug.LogError("NPCEmotionUI: Assign Emotion Canvas and Emotion Text.", this);
            HideEmotion();
            enabled = false;
            return;
        }

        emotionText.richText = false;
        emotionText.raycastTarget = false;
        if (targetCamera == null) targetCamera = Camera.main;
        HideEmotion();
    }

    // Call on Unity's main thread after receiving the AI result.
    public void ShowEmotion(string emotion, float duration = -1f)
    {
        if (!Application.isPlaying || !isActiveAndEnabled) return;
        if (emotionCanvas == null || emotionText == null) return;

        if (string.IsNullOrWhiteSpace(emotion))
        {
            HideEmotion();
            return;
        }

        float seconds = duration > 0f && !float.IsInfinity(duration)
            ? duration : defaultDuration;
        if (float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
            seconds = 3f;

        emotionText.text = "[" + emotion.Trim() + "]";
        hideAt = Time.unscaledTime + seconds;
        isShowing = true;
        FaceCamera();
        emotionCanvas.enabled = true;
    }

    public void HideEmotion()
    {
        isShowing = false;
        if (emotionCanvas != null) emotionCanvas.enabled = false;
    }

    private void LateUpdate()
    {
        if (!isShowing) return;
        if (Time.unscaledTime >= hideAt)
        {
            HideEmotion();
            return;
        }
        FaceCamera();
    }

    private void FaceCamera()
    {
        if (targetCamera == null) targetCamera = Camera.main;
        if (targetCamera != null && emotionCanvas != null)
            emotionCanvas.transform.rotation = targetCamera.transform.rotation;
    }

    private void OnDisable() => HideEmotion();

    [ContextMenu("Test/Show Happy (3 seconds)")]
    private void TestHappy() => ShowEmotion("기쁨", 3f);

    [ContextMenu("Test/Show Sad (3 seconds)")]
    private void TestSad() => ShowEmotion("슬픔", 3f);

    [ContextMenu("Test/Show Happy (10 seconds)")]
    private void TestLong() => ShowEmotion("기쁨", 10f);
}
