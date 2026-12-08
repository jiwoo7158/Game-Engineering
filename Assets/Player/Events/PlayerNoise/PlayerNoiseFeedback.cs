using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>Visual feedback for the player's action, not an NPC emotion.</summary>
[DefaultExecutionOrder(11000)]
public sealed class PlayerNoiseFeedback : MonoBehaviour
{
    private Canvas canvas;
    private CanvasGroup group;
    private RectTransform panel;
    private TMP_Text label;
    private Camera viewCamera;
    private float startedAt;
    private float duration;
    private Transform head;
    private CharacterController playerBody;
    private bool anchorResolved;

    public void Show(TMP_FontAsset font, Vector3 localPosition, float seconds, string message = "소란!", string fallbackText = "NOISE!")
    {
        if (canvas == null) Build();
        transform.localPosition = localPosition;
        if (!anchorResolved)
        {
            anchorResolved = true;
            var player = GetComponentInParent<PlayerInteraction>();
            if (player != null)
            {
                var animator = player.GetComponentInChildren<Animator>();
                if (animator != null && animator.isHuman && animator.avatar != null && animator.avatar.isValid)
                    head = animator.GetBoneTransform(HumanBodyBones.Head);
                playerBody = player.GetComponent<CharacterController>();
            }
        }
        label.font = font != null ? font : TMP_Settings.defaultFontAsset;
        // The project's default Latin font may not contain Korean glyphs.
        label.text = label.font != null && label.font.HasCharacters(message, out uint[] _, true, true)
            ? message : fallbackText;
        startedAt = Time.unscaledTime;
        duration = Mathf.Max(0.1f, seconds);
        canvas.enabled = true;
        group.alpha = 1f;
        Animate();
    }

    private void Build()
    {
        var root = new GameObject("NoiseBubble", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        root.transform.SetParent(transform, false);
        panel = root.GetComponent<RectTransform>();
        panel.sizeDelta = new Vector2(180f, 64f);
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        group = root.GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(root.transform, false);
        Stretch(background.GetComponent<RectTransform>());
        var image = background.GetComponent<Image>();
        image.color = new Color(0.08f, 0.06f, 0.02f, 0.9f);
        image.raycastTarget = false;

        var textObject = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(root.transform, false);
        Stretch(textObject.GetComponent<RectTransform>());
        label = textObject.GetComponent<TextMeshProUGUI>();
        label.fontSize = 36f;
        label.alignment = TextAlignmentOptions.Center;
        label.color = new Color(1f, 0.8f, 0.15f);
        label.richText = false;
        label.raycastTarget = false;
        canvas.enabled = false;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void LateUpdate()
    {
        if (canvas == null || !canvas.enabled) return;
        if (Time.unscaledTime - startedAt >= duration) { Hide(); return; }
        Animate();
    }

    private void Animate()
    {
        // Follow the animated head rather than the player's root-height setting.
        if (head != null) transform.position = head.position + Vector3.up * 0.80f;
        else if (playerBody != null)
            transform.position = playerBody.transform.TransformPoint(playerBody.center) +
                playerBody.transform.up * (playerBody.height * Mathf.Abs(playerBody.transform.lossyScale.y) * 0.5f + 0.15f);
        if (viewCamera == null || !viewCamera.isActiveAndEnabled) viewCamera = Camera.main;
        if (viewCamera != null) transform.rotation = viewCamera.transform.rotation;
        float elapsed = Time.unscaledTime - startedAt;
        float progress = Mathf.Clamp01(elapsed / duration);
        // A compact pop and fade; do not drift out of the gameplay camera.
        float pop = 1f + 0.18f * Mathf.Sin(Mathf.Clamp01(elapsed / 0.25f) * Mathf.PI);
        panel.localScale = Vector3.one * (0.0045f * pop);
        panel.localPosition = Vector3.zero;
        group.alpha = 1f - Mathf.InverseLerp(0.7f, 1f, progress);
    }

    public void Hide() { if (canvas != null) canvas.enabled = false; }
    private void OnDisable() => Hide();
}
