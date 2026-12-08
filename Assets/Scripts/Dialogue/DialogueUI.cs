using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 항상 활성화된 DialogueCanvas에 부착합니다.
// 이 스크립트가 숨기는 DialoguePanel에는 붙이지 않습니다.
[DisallowMultipleComponent]
public sealed class DialogueUI : MonoBehaviour
{
    [Header("Existing player and reply adapter")]
    [SerializeField] private PlayerInteraction player;
    [SerializeField] private DialogueReplyProvider replyProvider;

    [Header("UI references")]
    [SerializeField] private GameObject panel;
    [SerializeField] private TMP_Text interactionHint;
    [SerializeField] private TMP_Text npcName;
    [SerializeField] private TMP_Text historyText;
    [SerializeField] private TMP_Text statusText;
    [SerializeField] private TMP_InputField messageInput;
    [SerializeField] private Button sendButton;
    [SerializeField] private Button closeButton;
    [SerializeField] private ScrollRect historyScroll;

    [Header("Limits")]
    [SerializeField, Min(1f)] private float timeoutSeconds = 15f;
    [SerializeField, Min(2)] private int maxHistoryEntries = 100;
    [SerializeField, Min(1)] private int maxMessageCharacters = 500;

    private readonly List<string> _history = new();

    private NPCInteraction _npc;
    private bool _open;
    private bool _waiting;
    private bool _ready;
    private int _requestVersion;
    private float _deadline;
    private Coroutine _replyRoutine;
    private Coroutine _focusRoutine;
    private bool _scrollToBottom;

    private void Awake()
    {
        _ready =
            player != null &&
            panel != null &&
            npcName != null &&
            historyText != null &&
            statusText != null &&
            messageInput != null &&
            sendButton != null &&
            closeButton != null &&
            historyScroll != null &&
            panel != gameObject &&
            !transform.IsChildOf(panel.transform);

        if (!_ready)
        {
            Debug.LogError(
                "DialogueUI: Assign all required references and attach " +
                "this script outside DialoguePanel.",
                this
            );

            enabled = false;
            return;
        }

        // 사용자 입력과 AI 응답을 TMP 태그로 해석하지 않습니다.
        historyText.richText = false;
        npcName.richText = false;
        messageInput.richText = false;

        messageInput.lineType = TMP_InputField.LineType.SingleLine;
        messageInput.characterLimit = Mathf.Max(1, maxMessageCharacters);

        panel.SetActive(false);
        SetHint(false);
    }

    private void OnEnable()
    {
        if (!_ready) return;

        sendButton.onClick.AddListener(Submit);
        closeButton.onClick.AddListener(Close);
        messageInput.onSubmit.AddListener(OnInputSubmit);
        messageInput.onValueChanged.AddListener(OnInputChanged);
    }

    private void Update()
    {
        if (!_ready) return;

        if (player == null || !player.IsTalking)
        {
            if (_open) Hide();

            SetHint(
                player != null &&
                player.isActiveAndEnabled &&
                player.CurrentTarget != null &&
                player.CurrentTarget.GetComponentInParent<NPCInteraction>() != null
            );

            return;
        }

        SetHint(false);

        NPCInteraction target = player.CurrentTarget != null
            ? player.CurrentTarget.GetComponentInParent<NPCInteraction>()
            : null;

        if (target == null)
        {
            Close();
            return;
        }

        if (!_open || target != _npc)
        {
            Open(target);
        }

        if (_waiting && Time.unscaledTime >= _deadline)
        {
            CancelRequest();
            statusText.text = "응답 시간이 초과됐어요. 다시 전송할 수 있어요.";
            QueueFocus();
        }
    }

    private void LateUpdate()
    {
        if (!_open || !_scrollToBottom) return;

        _scrollToBottom = false;

        Canvas.ForceUpdateCanvases();
        historyScroll.verticalNormalizedPosition = 0f;
    }

    // NPCIdentity가 없으면 기존 오브젝트 이름을 사용합니다.
    private static string GetNpcDisplayName(NPCInteraction npc)
    {
        if (npc == null) return "NPC";

        return npc.TryGetComponent<NPCIdentity>(out var identity)
            ? identity.DisplayName
            : npc.name;
    }

    private void Open(NPCInteraction npc)
    {
        Hide();

        _open = true;
        _npc = npc;

        panel.SetActive(true);

        // 대화창 제목: Alex / Jamie / Morgan
        npcName.text = GetNpcDisplayName(npc);

        _history.Clear();
        historyText.text = string.Empty;
        ClearMessageInput();
        statusText.text = "메시지를 입력하세요.";

        SetWaiting(false);
        QueueFocus();
    }

    private void OnInputSubmit(string _) => Submit();

    private void OnInputChanged(string _) => RefreshSendButton();

    private void Submit()
    {
        if (!_open ||
            _waiting ||
            player == null ||
            !player.IsTalking ||
            _npc == null)
        {
            return;
        }

        string message = messageInput.text.Trim();

        if (message.Length == 0) return;

        if (replyProvider == null || !replyProvider.isActiveAndEnabled)
        {
            statusText.text = "응답 제공자가 연결되지 않았어요.";
            return;
        }

        Append("나", message);
        ClearMessageInput();

        SetWaiting(true);
        statusText.text = "응답 기다리는 중…";

        _deadline = Time.unscaledTime + Mathf.Max(1f, timeoutSeconds);

        int version = ++_requestVersion;
        NPCInteraction requestNpc = _npc;

        _replyRoutine = StartCoroutine(
            RunRequest(version, requestNpc, message)
        );
    }

    private IEnumerator RunRequest(
        int version,
        NPCInteraction npc,
        string message)
    {
        // 즉시 응답하는 제공자여도 코루틴 참조가 먼저 저장되도록 합니다.
        yield return null;

        IEnumerator request;

        try
        {
            request = replyProvider.RequestReply(
                npc,
                message,
                reply => ReceiveReply(version, npc, reply)
            );
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, this);
            request = null;
        }

        if (request != null)
        {
            yield return request;
        }

        if (version != _requestVersion) yield break;

        _replyRoutine = null;

        if (_waiting)
        {
            ++_requestVersion;
            SetWaiting(false);
            statusText.text = "응답을 받지 못했어요. 다시 전송할 수 있어요.";
            QueueFocus();
        }
    }

    private void ReceiveReply(
        int version,
        NPCInteraction npc,
        string reply)
    {
        // 종료된 대화의 응답이나 늦게 도착한 중복 응답은 무시합니다.
        if (version != _requestVersion ||
            !_open ||
            !_waiting ||
            _npc != npc ||
            player == null ||
            !player.IsTalking ||
            npc == null ||
            !npc.IsTalking)
        {
            return;
        }

        ++_requestVersion;

        // 응답 작성자도 NPCIdentity의 표시 이름을 사용합니다.
        Append(
            GetNpcDisplayName(npc),
            string.IsNullOrWhiteSpace(reply) ? "(빈 응답)" : reply
        );

        SetWaiting(false);
        statusText.text = "Enter: 전송 / ESC: 닫기";
        QueueFocus();
    }

    private void Append(string speaker, string message)
    {
        _history.Add($"{speaker}: {message}");

        while (_history.Count > Mathf.Max(2, maxHistoryEntries))
        {
            _history.RemoveAt(0);
        }

        historyText.text = string.Join("\n\n", _history);
        _scrollToBottom = true;
    }

    private void SetWaiting(bool waiting)
    {
        _waiting = waiting;
        messageInput.interactable = !waiting;
        RefreshSendButton();
    }

    private void RefreshSendButton()
    {
        sendButton.interactable =
            _open &&
            !_waiting &&
            !string.IsNullOrWhiteSpace(messageInput.text);
    }

    private void ClearMessageInput()
    {
        messageInput.SetTextWithoutNotify(string.Empty);
        messageInput.caretPosition = 0;
        messageInput.selectionAnchorPosition = 0;
        messageInput.selectionFocusPosition = 0;
    }

    private void CancelRequest()
    {
        ++_requestVersion;

        if (_replyRoutine != null)
        {
            StopCoroutine(_replyRoutine);
        }

        _replyRoutine = null;
        SetWaiting(false);
    }

    private void QueueFocus()
    {
        if (_focusRoutine != null)
        {
            StopCoroutine(_focusRoutine);
        }

        _focusRoutine = StartCoroutine(FocusNextFrame());
    }

    private IEnumerator FocusNextFrame()
    {
        // 대화를 연 E 또는 전송한 Enter 입력을 재사용하지 않습니다.
        yield return null;

        if (_open && !_waiting)
        {
            messageInput.Select();
            messageInput.ActivateInputField();
        }

        _focusRoutine = null;
    }

    public void Close()
    {
        if (player != null)
        {
            player.EndDialogue();
        }

        Hide();
    }

    private void Hide()
    {
        CancelRequest();

        if (_focusRoutine != null)
        {
            StopCoroutine(_focusRoutine);
        }

        _focusRoutine = null;
        _open = false;
        _npc = null;

        panel.SetActive(false);
    }

    private void SetHint(bool visible)
    {
        if (interactionHint == null) return;

        interactionHint.text = "E 대화하기";

        if (interactionHint.gameObject.activeSelf != visible)
        {
            interactionHint.gameObject.SetActive(visible);
        }
    }

    private void OnDisable()
    {
        if (!_ready) return;

        sendButton.onClick.RemoveListener(Submit);
        closeButton.onClick.RemoveListener(Close);
        messageInput.onSubmit.RemoveListener(OnInputSubmit);
        messageInput.onValueChanged.RemoveListener(OnInputChanged);

        if (_open && player != null)
        {
            player.EndDialogue();
        }

        Hide();
        SetHint(false);
    }
}
