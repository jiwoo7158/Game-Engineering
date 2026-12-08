using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>A non-interactive greeting label; never rotates/stops the NPC.</summary>
[DefaultExecutionOrder(11000)]
public sealed class NPCGreetingBubble : MonoBehaviour
{
    private Canvas canvas;
    private TMP_Text label;
    private Transform npc;
    private Transform head;
    private Camera viewCamera;

    public bool Show(Transform target, string displayName, TMP_FontAsset font, Camera camera, bool returning = false)
    {
        if (target == null || camera == null) return false;
        if (canvas == null) Build();
        npc = target;
        viewCamera = camera;
        head = null;
        var animator = target.GetComponentInChildren<Animator>();
        if (animator != null && animator.avatar != null && animator.avatar.isValid && animator.isHuman)
            head = animator.GetBoneTransform(HumanBodyBones.Head);
        label.font = font != null ? font : TMP_Settings.defaultFontAsset;
        if (label.font == null) { Hide(); return false; }
        string korean = displayName + (returning ? "\n다시 오셨네요!  [E] 대화" : "\n안녕하세요!  [E] 대화");
        label.text = label.font.HasCharacters(korean, out uint[] _, true, true)
            ? korean : (returning ? "Welcome back!\n[E] Talk" : "Hello!\n[E] Talk");
        canvas.enabled = true;
        FaceCamera();
        return true;
    }

    public void SetMessage(string displayName, string message)
    {
        if (canvas == null || label == null || string.IsNullOrWhiteSpace(message))
            return;

        label.text = $"{displayName}: {message.Trim()}\n[E] 대화";
    }

    private void Build()
    {
        var root = new GameObject("GreetingCanvas", typeof(RectTransform), typeof(Canvas));
        root.transform.SetParent(transform, false);
        var rect = root.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(380f, 100f);
        rect.localScale = Vector3.one * 0.004f;
        canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(root.transform, false);
        Stretch(background.GetComponent<RectTransform>());
        var image = background.GetComponent<Image>();
        image.color = new Color(0.03f, 0.08f, 0.12f, 0.9f);
        image.raycastTarget = false;
        var text = new GameObject("Greeting", typeof(RectTransform), typeof(TextMeshProUGUI));
        text.transform.SetParent(root.transform, false);
        Stretch(text.GetComponent<RectTransform>());
        label = text.GetComponent<TextMeshProUGUI>();
        label.fontSize = 28f;
        label.alignment = TextAlignmentOptions.Center;
        label.color = new Color(0.85f, 1f, 0.95f);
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
        if (npc == null || !npc.gameObject.activeInHierarchy || viewCamera == null) { Hide(); return; }
        FaceCamera();
    }

    private void FaceCamera()
    {
        transform.position = head != null ? head.position + Vector3.up * 0.8f : npc.position + Vector3.up * 2.4f;
        transform.rotation = viewCamera.transform.rotation;
    }

    public void Hide() { if (canvas != null) canvas.enabled = false; }
    private void OnDisable() => Hide();
}
