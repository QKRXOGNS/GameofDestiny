// ============================================================================
// NpcChatUI.cs
// NPC 대화를 위한 하단 채팅창 UI (런타임 생성)
// - 씬 YAML 수정 없이 코드만으로 Canvas/버블/입력란을 모두 생성한다.
// - TMP 미사용 환경(uGUI 레거시 Text/InputField) 기준.
// - 한글 표시를 위해 OS 동적 폰트(Font.CreateDynamicFontFromOSFont)를 사용한다.
// ============================================================================

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class NpcChatUI : MonoBehaviour
{
    // CanvasScaler 기준 해상도 (UI 배치 계산의 기준 단위)
    private const float referenceWidth = 1920f;
    private const float referenceHeight = 1080f;

    // 전송 버튼 폭 (입력란 우측 여백으로 확보)
    private const float sendButtonWidth = 110f;

    // ========================================================================
    // 설정
    // ========================================================================
    [Header("Font")]
    [Tooltip("사용할 동적 폰트 이름 목록(앞에서부터 탐색). 비어 있으면 OS 기본 한글 폰트를 자동 선택한다.")]
    [SerializeField] private string[] preferredFontNames = { "AppleGothic", "NanumGothic", "NanumBarunPen", "Malgun Gothic", "Noto Sans CJK KR", "Arial Unicode MS" };
    [SerializeField] private int fontSize = 24;
    [SerializeField] private int nameFontSize = 26;

    [Header("Layout")]
    [Tooltip("채팅창 화면 하단 기준 높이 (Canvas 기준 해상도 1080px 대비 비율)")]
    [SerializeField] private float panelHeightRatio = 0.42f;
    [Tooltip("버블 최대 너비(Canvas 기준 픽셀)")]
    [SerializeField] private float bubbleMaxWidth = 900f;
    [Tooltip("버블 좌우 여백(픽셀)")]
    [SerializeField] private float bubbleSideMargin = 40f;
    [Tooltip("버블 텍스트 안쪽 여백(픽셀)")]
    [SerializeField] private float bubblePadding = 18f;
    [Tooltip("버블 사이 간격(픽셀)")]
    [SerializeField] private float bubbleSpacing = 12f;

    [Header("Colors")]
    [SerializeField] private Color panelColor = new Color(0.05f, 0.05f, 0.08f, 0.92f);
    [SerializeField] private Color playerBubbleColor = new Color(0.16f, 0.32f, 0.52f, 1f);
    [SerializeField] private Color npcBubbleColor = new Color(0.22f, 0.22f, 0.26f, 1f);
    [SerializeField] private Color textColor = Color.white;

    // ========================================================================
    // 런타임 상태
    // ========================================================================
    private Font font;
    private Canvas canvas;
    private RectTransform panelRect;
    private Text nameText;
    private Text thinkingText;
    private Text hintText;
    private ScrollRect scrollRect;
    private RectTransform contentRect;
    private InputField inputField;
    private Text inputText;
    private GameObject inputRoot;

    private readonly List<ChatBubble> bubbles = new List<ChatBubble>();
    private bool isOpen;
    private bool inputLocked;

    /// <summary>채팅창이 열려 있는지 여부</summary>
    public bool IsOpen => isOpen;

    /// <summary>입력 잠금 여부(LLM 응답 생성 중)</summary>
    public bool InputLocked => inputLocked;

    /// <summary>입력 제출 이벤트(플레이어 발화)</summary>
    public event Action<string> OnSubmit;

    /// <summary>닫기 버튼/ESC로 창을 닫았을 때 발생</summary>
    public event Action OnClose;

    /// <summary>하나의 메시지 버블</summary>
    private class ChatBubble
    {
        public RectTransform rect;
        public Text label;
        public bool isPlayer;
    }

    // ========================================================================
    // 초기화
    // ========================================================================
    private void Awake()
    {
        font = ResolveFont();
        BuildCanvas();
        BuildPanel();
        BuildMessages();
        BuildInputArea();
        BuildHint();
        SetVisible(false);
    }

    /// <summary>
    /// 한글 표시가 가능한 동적 폰트를 찾는다. 없으면 Unity 기본 폰트로 대체한다.
    /// </summary>
    private Font ResolveFont()
    {
        string[] installed = Font.GetOSInstalledFontNames();

        if (preferredFontNames != null)
        {
            foreach (string name in preferredFontNames)
            {
                if (string.IsNullOrEmpty(name)) continue;

                foreach (string installedName in installed)
                {
                    if (installedName == name)
                    {
                        Font dynamicFont = Font.CreateDynamicFontFromOSFont(name, fontSize);
                        if (dynamicFont != null) return dynamicFont;
                    }
                }
            }
        }

        // 시스템 기본 동적 폰트 (macOS: Apple SD Gothic Neo 등)
        foreach (string installedName in installed)
        {
            if (installedName.IndexOf("Gothic", StringComparison.OrdinalIgnoreCase) >= 0 ||
                installedName.IndexOf("Nanum", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Font osFont = Font.CreateDynamicFontFromOSFont(installedName, fontSize);
                if (osFont != null) return osFont;
            }
        }

        // 마지막으로 기본 동적 폰트 -> 내장 폰트 순으로 대체한다.
        Font fallback = Font.CreateDynamicFontFromOSFont("Arial", fontSize);
        if (fallback != null) return fallback;

        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    /// <summary>
    /// 화면 전체를 덮는 Screen Space Overlay Canvas를 생성한다.
    /// </summary>
    private void BuildCanvas()
    {
        GameObject canvasGo = new GameObject("NpcChatCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(transform, false);

        canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        CanvasScaler scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(referenceWidth, referenceHeight);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        EnsureEventSystem();
    }

    /// <summary>
    /// uGUI 입력을 처리할 EventSystem이 없으면 생성한다(새 Input System 기준).
    /// </summary>
    private void EnsureEventSystem()
    {
        if (EventSystem.current != null) return;
        if (FindAnyObjectByType<EventSystem>() != null) return;

        GameObject eventSystemGo = new GameObject("EventSystem", typeof(EventSystem));
        eventSystemGo.transform.SetParent(transform, false);

        // 새 Input System이 활성화된 상태이므로 InputSystemUIInputModule을 사용한다.
        Type moduleType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (moduleType != null)
        {
            eventSystemGo.AddComponent(moduleType);
        }
    }

    /// <summary>
    /// 하단 채팅창 패널(배경, NPC 이름, 닫기 버튼)을 생성한다.
    /// </summary>
    private void BuildPanel()
    {
        GameObject panelGo = new GameObject("ChatPanel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvas.transform, false);

        panelRect = panelGo.GetComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0f, 0f);
        panelRect.anchorMax = new Vector2(1f, 0f);
        panelRect.pivot = new Vector2(0.5f, 0f);
        panelRect.offsetMin = Vector2.zero;
        // CanvasScaler 기준 해상도(1080) 대비 비율로 높이를 계산한다.
        panelRect.offsetMax = new Vector2(0f, referenceHeight * panelHeightRatio);

        Image panelImage = panelGo.GetComponent<Image>();
        panelImage.color = panelColor;

        // NPC 이름
        nameText = CreateText("NpcName", panelRect, font, nameFontSize, TextAnchor.UpperLeft, textColor);
        RectTransform nameRect = nameText.rectTransform;
        nameRect.anchorMin = new Vector2(0f, 1f);
        nameRect.anchorMax = new Vector2(0f, 1f);
        nameRect.pivot = new Vector2(0f, 1f);
        nameRect.anchoredPosition = new Vector2(bubbleSideMargin, -12f);
        nameRect.sizeDelta = new Vector2(600f, 36f);

        // 닫기 버튼
        GameObject closeGo = new GameObject("CloseButton", typeof(RectTransform), typeof(Image), typeof(Button));
        closeGo.transform.SetParent(panelRect, false);

        RectTransform closeRect = closeGo.GetComponent<RectTransform>();
        closeRect.anchorMin = new Vector2(1f, 1f);
        closeRect.anchorMax = new Vector2(1f, 1f);
        closeRect.pivot = new Vector2(1f, 1f);
        closeRect.anchoredPosition = new Vector2(-bubbleSideMargin, -12f);
        closeRect.sizeDelta = new Vector2(100f, 36f);

        Image closeImage = closeGo.GetComponent<Image>();
        closeImage.color = new Color(0.35f, 0.12f, 0.12f, 1f);

        Button closeButton = closeGo.GetComponent<Button>();
        closeButton.targetGraphic = closeImage;
        closeButton.onClick.AddListener(HandleCloseClicked);

        Text closeLabel = CreateText("Label", closeGo.transform, font, fontSize, TextAnchor.MiddleCenter, textColor);
        Stretch(closeLabel.rectTransform, 0f);

        // "생성 중..." 표시 (NPC 응답 대기)
        thinkingText = CreateText("Thinking", panelRect, font, fontSize, TextAnchor.LowerLeft, new Color(1f, 0.85f, 0.4f, 1f));
        RectTransform thinkingRect = thinkingText.rectTransform;
        thinkingRect.anchorMin = new Vector2(0f, 0f);
        thinkingRect.anchorMax = new Vector2(0f, 0f);
        thinkingRect.pivot = new Vector2(0f, 0f);
        thinkingRect.anchoredPosition = new Vector2(bubbleSideMargin, 74f);
        thinkingRect.sizeDelta = new Vector2(600f, 28f);
        thinkingText.text = "";
    }

    /// <summary>
    /// 스크롤 가능한 메시지 영역을 생성한다.
    /// </summary>
    private void BuildMessages()
    {
        GameObject scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(ScrollRect));
        scrollGo.transform.SetParent(panelRect, false);

        RectTransform scrollRectTransform = scrollGo.GetComponent<RectTransform>();
        scrollRectTransform.anchorMin = new Vector2(0f, 0f);
        scrollRectTransform.anchorMax = new Vector2(1f, 1f);
        scrollRectTransform.offsetMin = new Vector2(bubbleSideMargin, 108f);
        scrollRectTransform.offsetMax = new Vector2(-bubbleSideMargin, -54f);

        scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = 30f;

        // Viewport (마스크 역할)
        GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);
        Stretch(viewportGo.GetComponent<RectTransform>(), 0f);
        viewportGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f);

        // Content (버블들을 담는 컨테이너)
        GameObject contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewportGo.transform, false);

        contentRect = contentGo.GetComponent<RectTransform>();
        // 상단(앵커 y=1)에 고정하고 아래로 늘어나도록 설정한다.
        // 하단 앵커(y=0)를 쓰면 버블이 뷰포트 위쪽(숨겨진 영역)으로 배치된다.
        contentRect.anchorMin = new Vector2(0f, 1f);
        contentRect.anchorMax = new Vector2(1f, 1f);
        contentRect.pivot = new Vector2(0.5f, 1f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;

        scrollRect.viewport = viewportGo.GetComponent<RectTransform>();
        scrollRect.content = contentRect;
    }

    /// <summary>
    /// 하단 입력란(InputField + 전송 버튼)을 생성한다.
    /// </summary>
    private void BuildInputArea()
    {
        inputRoot = new GameObject("InputArea", typeof(RectTransform));
        inputRoot.transform.SetParent(panelRect, false);

        RectTransform inputRootRect = inputRoot.GetComponent<RectTransform>();
        inputRootRect.anchorMin = new Vector2(0f, 0f);
        inputRootRect.anchorMax = new Vector2(1f, 0f);
        inputRootRect.pivot = new Vector2(0.5f, 0f);
        inputRootRect.anchoredPosition = new Vector2(0f, 16f);
        inputRootRect.sizeDelta = new Vector2(-bubbleSideMargin * 2f, 56f);

        // 입력 배경 (전송 버튼 영역을 제외한 왼쪽 부분)
        GameObject bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bgGo.transform.SetParent(inputRoot.transform, false);

        RectTransform bgRect = bgGo.GetComponent<RectTransform>();
        bgRect.anchorMin = new Vector2(0f, 0f);
        bgRect.anchorMax = new Vector2(1f, 1f);
        bgRect.offsetMin = Vector2.zero;
        bgRect.offsetMax = new Vector2(-sendButtonWidth, 0f);
        bgGo.GetComponent<Image>().color = new Color(0.12f, 0.12f, 0.15f, 1f);

        // 입력 텍스트
        inputText = CreateText("Text", inputRoot.transform, font, fontSize, TextAnchor.MiddleLeft, textColor);
        Stretch(inputText.rectTransform, 0f);
        inputText.rectTransform.offsetMin = new Vector2(16f, 0f);
        inputText.rectTransform.offsetMax = new Vector2(-sendButtonWidth - 16f, 0f);
        inputText.supportRichText = false;

        // 플레이스홀더
        Text placeholder = CreateText("Placeholder", inputRoot.transform, font, fontSize, TextAnchor.MiddleLeft, new Color(1f, 1f, 1f, 0.4f));
        Stretch(placeholder.rectTransform, 0f);
        placeholder.rectTransform.offsetMin = new Vector2(16f, 0f);
        placeholder.rectTransform.offsetMax = new Vector2(-sendButtonWidth - 16f, 0f);
        placeholder.text = "메시지를 입력하세요...";

        // InputField
        GameObject fieldGo = new GameObject("InputField", typeof(RectTransform), typeof(InputField));
        fieldGo.transform.SetParent(inputRoot.transform, false);

        RectTransform fieldRect = fieldGo.GetComponent<RectTransform>();
        fieldRect.anchorMin = new Vector2(0f, 0f);
        fieldRect.anchorMax = new Vector2(1f, 1f);
        fieldRect.offsetMin = Vector2.zero;
        fieldRect.offsetMax = new Vector2(-sendButtonWidth, 0f);

        inputField = fieldGo.GetComponent<InputField>();
        inputField.textComponent = inputText;
        inputField.placeholder = placeholder;
        inputField.lineType = InputField.LineType.SingleLine;
        inputField.contentType = InputField.ContentType.Standard;
        inputField.characterLimit = 200;
        inputField.onSubmit.AddListener(HandleSubmit);
        inputField.onEndEdit.AddListener(HandleEndEdit);

        // 전송 버튼
        GameObject sendGo = new GameObject("SendButton", typeof(RectTransform), typeof(Image), typeof(Button));
        sendGo.transform.SetParent(inputRoot.transform, false);

        RectTransform sendRect = sendGo.GetComponent<RectTransform>();
        sendRect.anchorMin = new Vector2(1f, 0f);
        sendRect.anchorMax = new Vector2(1f, 1f);
        sendRect.pivot = new Vector2(1f, 0.5f);
        sendRect.anchoredPosition = Vector2.zero;
        sendRect.sizeDelta = new Vector2(sendButtonWidth, 0f);

        Image sendImage = sendGo.GetComponent<Image>();
        sendImage.color = new Color(0.2f, 0.4f, 0.28f, 1f);

        Button sendButton = sendGo.GetComponent<Button>();
        sendButton.targetGraphic = sendImage;
        sendButton.onClick.AddListener(HandleSendClicked);

        Text sendLabel = CreateText("Label", sendGo.transform, font, fontSize, TextAnchor.MiddleCenter, textColor);
        Stretch(sendLabel.rectTransform, 0f);
        sendLabel.text = "전송";
    }

    /// <summary>
    /// 화면 중앙에 표시되는 상호작용 안내 문구("[F] 대화하기")를 생성한다.
    /// </summary>
    private void BuildHint()
    {
        hintText = CreateText("InteractHint", canvas.transform, font, fontSize + 2, TextAnchor.MiddleCenter, new Color(1f, 0.92f, 0.6f, 1f));

        RectTransform hintRect = hintText.rectTransform;
        hintRect.anchorMin = new Vector2(0.5f, 0.5f);
        hintRect.anchorMax = new Vector2(0.5f, 0.5f);
        hintRect.pivot = new Vector2(0.5f, 0.5f);
        hintRect.anchoredPosition = Vector2.zero;
        hintRect.sizeDelta = new Vector2(600f, 40f);
    }

    /// <summary>
    /// Text 컴포넌트를 생성한다.
    /// </summary>
    private Text CreateText(string objectName, Transform parent, Font usedFont, int usedSize, TextAnchor alignment, Color usedColor)    {
        GameObject go = new GameObject(objectName, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);

        Text text = go.GetComponent<Text>();
        text.font = usedFont;
        text.fontSize = usedSize;
        text.alignment = alignment;
        text.color = usedColor;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.raycastTarget = false;

        return text;
    }

    /// <summary>
    /// 자식 RectTransform을 부모에 가득 채운다.
    /// </summary>
    private static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(1f, 1f);
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    // ========================================================================
    // 공개 API
    // ========================================================================
    /// <summary>
    /// 채팅창을 열고 NPC 이름을 표시한다.
    /// </summary>
    public void Open(string npcName)
    {
        isOpen = true;
        SetVisible(true);

        if (!string.IsNullOrEmpty(npcName))
        {
            nameText.text = npcName;
        }

        ClearMessages();
        SetInputLocked(false);
        SetThinking(false);
    }

    /// <summary>
    /// 채팅창을 닫는다.
    /// </summary>
    public void Close()
    {
        isOpen = false;
        SetVisible(false);
        ClearMessages();
        SetThinking(false);
        SetInputLocked(false);

        if (inputField != null)
        {
            inputField.text = "";
        }
    }

    /// <summary>
    /// 플레이어 메시지 버블을 추가한다.
    /// </summary>
    public void AppendPlayer(string message)
    {
        AppendBubble(message, true);
    }

    /// <summary>
    /// NPC 메시지 버블을 추가한다.
    /// </summary>
    public void AppendNpc(string message)
    {
        AppendBubble(message, false);
    }

    /// <summary>
    /// 가장 최근 NPC 버블의 텍스트를 갱신한다(스트리밍 대응).
    /// </summary>
    public void AppendNpcStream(string message)
    {
        if (bubbles.Count == 0)
        {
            AppendNpc(message);
            return;
        }

        ChatBubble bubble = bubbles[bubbles.Count - 1];
        if (bubble.isPlayer)
        {
            AppendNpc(message);
            return;
        }

        bubble.label.text = message;
        LayoutBubbles();
    }

    /// <summary>
    /// "생성 중..." 표시를 켜고 끈다.
    /// </summary>
    public void SetThinking(bool thinking)
    {
        if (thinkingText != null)
        {
            thinkingText.text = thinking ? "..." : "";
        }
    }

    /// <summary>
    /// 입력 잠금 상태를 설정한다(LLM 응답 생성 중 입력 차단).
    /// </summary>
    public void SetInputLocked(bool locked)
    {
        inputLocked = locked;

        if (inputField != null)
        {
            inputField.interactable = !locked;
        }
    }

    /// <summary>
    /// 입력란에 포커스를 준다.
    /// </summary>
    public void FocusInput()
    {
        if (inputField == null || inputLocked) return;

        inputField.ActivateInputField();
    }

    /// <summary>
    /// NPC 근접 시 화면에 표시되는 상호작용 안내 문구를 제어한다.
    /// </summary>
    public void SetInteractHint(bool visible, string message)
    {
        if (hintText == null) return;

        hintText.gameObject.SetActive(visible);

        if (visible && !string.IsNullOrEmpty(message))
        {
            hintText.text = message;
        }
    }

    // ========================================================================
    // 내부 처리
    // ========================================================================
    private void AppendBubble(string message, bool isPlayer)
    {
        if (string.IsNullOrEmpty(message)) return;

        GameObject bubbleGo = new GameObject(isPlayer ? "PlayerBubble" : "NpcBubble", typeof(RectTransform), typeof(Image));
        bubbleGo.transform.SetParent(contentRect, false);

        RectTransform bubbleRect = bubbleGo.GetComponent<RectTransform>();
        bubbleRect.pivot = new Vector2(isPlayer ? 1f : 0f, 1f);
        bubbleRect.anchorMin = new Vector2(isPlayer ? 1f : 0f, 1f);
        bubbleRect.anchorMax = new Vector2(isPlayer ? 1f : 0f, 1f);
        bubbleRect.anchoredPosition = Vector2.zero;
        bubbleRect.sizeDelta = new Vector2(bubbleMaxWidth, 40f);

        Image bubbleImage = bubbleGo.GetComponent<Image>();
        bubbleImage.color = isPlayer ? playerBubbleColor : npcBubbleColor;
        bubbleImage.raycastTarget = false;

        Text label = CreateText("Label", bubbleGo.transform, font, fontSize, isPlayer ? TextAnchor.UpperRight : TextAnchor.UpperLeft, textColor);
        RectTransform labelRect = label.rectTransform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = new Vector2(bubblePadding, bubblePadding);
        labelRect.offsetMax = new Vector2(-bubblePadding, -bubblePadding);
        label.text = message;

        bubbles.Add(new ChatBubble { rect = bubbleRect, label = label, isPlayer = isPlayer });

        LayoutBubbles();
    }

    /// <summary>
    /// 버블들을 위에서부터 세로로 쌓고, 스크롤을 맨 아래로 이동한다.
    /// </summary>
    private void LayoutBubbles()
    {
        float y = 0f;
        float contentWidth = GetContentWidth();
        float maxBubbleWidth = Mathf.Min(bubbleMaxWidth, contentWidth - bubbleSideMargin * 2f);

        foreach (ChatBubble bubble in bubbles)
        {
            // 라벨에 줄바꿈이 적용되도록 폭을 먼저 고정하고 높이를 계산한다.
            bubble.rect.sizeDelta = new Vector2(maxBubbleWidth, 10f);
            bubble.label.rectTransform.offsetMin = new Vector2(bubblePadding, bubblePadding);
            bubble.label.rectTransform.offsetMax = new Vector2(-bubblePadding, -bubblePadding);

            float height = bubble.label.preferredHeight + bubblePadding * 2f;
            bubble.rect.sizeDelta = new Vector2(maxBubbleWidth, height);
            bubble.rect.anchoredPosition = new Vector2(bubble.isPlayer ? -bubbleSideMargin : bubbleSideMargin, -y);

            y += height + bubbleSpacing;
        }

        if (contentRect != null)
        {
            contentRect.offsetMin = new Vector2(0f, -y);
            contentRect.offsetMax = new Vector2(0f, 0f);
        }

        ScrollToBottom();
    }

    /// <summary>
    /// 메시지 영역의 가용 폭을 계산한다.
    /// </summary>
    private float GetContentWidth()
    {
        if (scrollRect != null && scrollRect.viewport != null)
        {
            float width = scrollRect.viewport.rect.width;
            if (width > 1f) return width;
        }

        return bubbleMaxWidth;
    }

    /// <summary>
    /// 메시지 영역을 맨 아래로 스크롤한다.
    /// </summary>
    private void ScrollToBottom()
    {
        if (scrollRect == null) return;

        Canvas.ForceUpdateCanvases();
        scrollRect.verticalNormalizedPosition = 0f;
    }

    /// <summary>
    /// 생성된 메시지 버블을 모두 제거한다.
    /// </summary>
    public void ClearMessages()
    {
        foreach (ChatBubble bubble in bubbles)
        {
            if (bubble.rect != null)
            {
                Destroy(bubble.rect.gameObject);
            }
        }

        bubbles.Clear();

        if (contentRect != null)
        {
            contentRect.offsetMin = Vector2.zero;
            contentRect.offsetMax = Vector2.zero;
        }
    }

    /// <summary>
    /// 채팅창 패널의 표시 여부를 전환한다.
    /// Canvas는 항상 활성 상태를 유지하여 안내 문구("[F] 대화하기")를 표시한다.
    /// </summary>
    private void SetVisible(bool visible)
    {
        if (panelRect != null)
        {
            panelRect.gameObject.SetActive(visible);
        }
    }

    private void HandleSendClicked()
    {
        SubmitCurrentText();
    }

    private void HandleSubmit(string text)
    {
        SubmitCurrentText();
    }

    /// <summary>
    /// 입력된 텍스트를 제출하고 입력란을 비운다.
    /// </summary>
    private void SubmitCurrentText()
    {
        if (inputField == null || inputLocked) return;

        string message = inputField.text;
        if (string.IsNullOrWhiteSpace(message)) return;

        inputField.text = "";
        OnSubmit?.Invoke(message);
    }

    private void HandleEndEdit(string text)
    {
        // Enter 입력 시 onSubmit과 onEndEdit가 함께 발생할 수 있으므로 중복 제출 방지
        if (string.IsNullOrWhiteSpace(text)) return;
    }

    private void HandleCloseClicked()
    {
        OnClose?.Invoke();
    }

    private void OnDestroy()
    {
        if (inputField != null)
        {
            inputField.onSubmit.RemoveListener(HandleSubmit);
            inputField.onEndEdit.RemoveListener(HandleEndEdit);
        }
    }
}
