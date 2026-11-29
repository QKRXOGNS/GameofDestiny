// ============================================================================
// NpcDialogueController.cs
// NPC 대화 컨트롤러
// - 플레이어 거리 감지 → 근접 시 "[F] 대화하기" 안내 표시
// - F키로 대화 시작, ESC/닫기 버튼으로 종료
// - LLMUnity.LLMAgent를 통해 로컬 LLM과 스트리밍 대화
// ============================================================================

using System;
using System.Threading.Tasks;
using LLMUnity;
using UnityEngine;
using UnityEngine.InputSystem;

public class NpcDialogueController : MonoBehaviour
{
    // ========================================================================
    // 설정
    // ========================================================================
    [Header("Profile")]
    [Tooltip("NPC 프로필 JSON (TextAsset). 비어 있으면 아래 경로들에서 자동 탐색한다.")]
    [SerializeField] private TextAsset profileJson;

    [Tooltip("프로필 자동 탐색 경로 (Resources 기준)")]
    [SerializeField] private string profileResourcePath = "Ai/npc_commander_royal";

    [Tooltip("프로필 자동 탐색 경로 (Assets 기준, 에디터 전용)")]
    [SerializeField] private string profileAssetPath = "Assets/Ai/npc_commander_royal.json";

    [Header("LLM")]
    [Tooltip("대화에 사용할 LLMAgent 컴포넌트 (NPC 자식 오브젝트)")]
    [SerializeField] private LLMAgent llmAgent;

    [Header("Interaction")]
    [Tooltip("플레이어 Transform. 비어 있으면 태그 'Player'를 사용한다.")]
    [SerializeField] private Transform playerTransform;

    [Tooltip("대화를 시작할 수 있는 거리")]
    [SerializeField] private float interactDistance = 2.5f;

    [Tooltip("대화 가능 안내 문구")]
    [SerializeField] private string interactHintText = "[F] 대화하기";

    [Header("UI")]
    [Tooltip("채팅 UI 컴포넌트. 비어 있으면 런타임에 자동으로 생성한다.")]
    [SerializeField] private NpcChatUI chatUI;

    [Header("Debug")]
    [SerializeField] private bool verboseLogging = true;

    // ========================================================================
    // 런타임 상태
    // ========================================================================
    private NpcProfile profile;
    private bool isDialogueActive;
    private bool isResponding;
    private bool isAgentReady;
    private bool isWarmupDone;
    private string currentStreamBuffer = string.Empty;

    /// <summary>대화가 진행 중인지 여부</summary>
    public bool IsDialogueActive => isDialogueActive;

    /// <summary>LLM이 응답을 생성하는 중인지 여부</summary>
    public bool IsResponding => isResponding;

    // ========================================================================
    // 초기화
    // ========================================================================
    private void Awake()
    {
        ResolveLLMAgent();
        ResolvePlayer();
        LoadProfile();
    }

    private void Start()
    {
        EnsureChatUI();
        EnsureEventSystem();
    }

    private void Update()
    {
        if (chatUI == null) return;

        // LLM 에이전트가 준비되면 예열(warmup)을 1회 수행한다.
        // 4GB 모델 로딩은 수 초가 걸리므로 완료를 기다렸다가 예열한다.
        if (!isAgentReady)
        {
            isAgentReady = CheckAgentReady();
            if (isAgentReady)
            {
                llmAgent.Warmup(OnWarmupCompleted);
            }
            return;
        }

        bool nearPlayer = IsPlayerNear();

        if (isDialogueActive)
        {
            // 대화 중에는 접근 안내를 숨긴다.
            chatUI.SetInteractHint(false, interactHintText);

            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                CloseDialogue();
            }
            return;
        }

        // 근접 시 안내 문구 표시
        chatUI.SetInteractHint(nearPlayer, interactHintText);

        // F키로 대화 시작
        if (nearPlayer && Keyboard.current != null && Keyboard.current.fKey.wasPressedThisFrame)
        {
            OpenDialogue();
        }
    }

    /// <summary>
    /// 사용할 LLMAgent를 찾는다. NPC 자식 → 씬 전체 순서로 탐색한다.
    /// </summary>
    private void ResolveLLMAgent()
    {
        if (llmAgent != null) return;

        llmAgent = GetComponentInChildren<LLMAgent>(true);
        if (llmAgent == null)
        {
            llmAgent = FindAnyObjectByType<LLMAgent>();
        }

        if (llmAgent == null)
        {
            Debug.LogError($"[NpcDialogueController] '{name}' 오브젝트에 LLMAgent 컴포넌트를 찾을 수 없습니다.");
        }
    }

    /// <summary>
    /// 플레이어 Transform을 찾는다.
    /// </summary>
    private void ResolvePlayer()
    {
        if (playerTransform != null) return;

        GameObject player = GameObject.FindGameObjectWithTag("Player");
        if (player != null)
        {
            playerTransform = player.transform;
        }
    }

    /// <summary>
    /// NPC 프로필 JSON을 로드한다.
    /// </summary>
    private void LoadProfile()
    {
        TextAsset asset = profileJson;

        if (asset == null && !string.IsNullOrEmpty(profileResourcePath))
        {
            asset = Resources.Load<TextAsset>(profileResourcePath);
        }

#if UNITY_EDITOR
        if (asset == null && !string.IsNullOrEmpty(profileAssetPath))
        {
            asset = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(profileAssetPath);
        }
#endif

        if (asset == null)
        {
            Debug.LogError($"[NpcDialogueController] NPC 프로필을 찾을 수 없습니다. (Resources: {profileResourcePath}, Assets: {profileAssetPath})");
            return;
        }

        profile = NpcProfile.FromJson(asset);
        if (profile == null)
        {
            Debug.LogError("[NpcDialogueController] NPC 프로필 파싱에 실패했습니다.");
        }
    }

    /// <summary>
    /// 채팅 UI가 없다면 런타임에 생성한다.
    /// </summary>
    private void EnsureChatUI()
    {
        if (chatUI == null)
        {
            chatUI = FindAnyObjectByType<NpcChatUI>();
        }

        if (chatUI == null)
        {
            GameObject chatGo = new GameObject("NpcChatUI");
            chatGo.transform.SetParent(transform, false);
            chatUI = chatGo.AddComponent<NpcChatUI>();
        }

        chatUI.OnSubmit -= HandlePlayerMessage;
        chatUI.OnClose -= HandleCloseRequested;
        chatUI.OnSubmit += HandlePlayerMessage;
        chatUI.OnClose += HandleCloseRequested;
    }

    /// <summary>
    /// uGUI 입력 처리를 위한 EventSystem을 보장한다.
    /// </summary>
    private void EnsureEventSystem()
    {
        if (UnityEngine.EventSystems.EventSystem.current != null) return;
        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() != null) return;

        GameObject eventSystemGo = new GameObject("EventSystem", typeof(UnityEngine.EventSystems.EventSystem));
        eventSystemGo.transform.SetParent(transform, false);

        // 새 Input System이 활성화된 상태이므로 InputSystemUIInputModule을 사용한다.
        Type moduleType = Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
        if (moduleType != null)
        {
            eventSystemGo.AddComponent(moduleType);
        }
    }

    /// <summary>
    /// LLM 에이전트가 초기화(모델 로딩)되었는지 확인한다.
    /// </summary>
    private bool CheckAgentReady()
    {
        if (llmAgent == null) return false;

        // 내부 LlamaLib 에이전트가 만들어져야 실제 대화를 요청할 수 있다.
        return llmAgent.llmAgent != null;
    }

    // ========================================================================
    // 거리 감지
    // ========================================================================
    /// <summary>
    /// 플레이어가 대화 가능한 범위 안에 있는지 확인한다.
    /// </summary>
    private bool IsPlayerNear()
    {
        if (playerTransform == null) return false;

        Vector3 delta = playerTransform.position - transform.position;
        delta.y = 0f; // 수평 거리만 고려한다.

        return delta.magnitude <= interactDistance;
    }

    // ========================================================================
    // 대화 시작/종료
    // ========================================================================
    /// <summary>
    /// 대화를 시작한다. 프로필의 인사말을 먼저 표시한다.
    /// </summary>
    public void OpenDialogue()
    {
        if (isDialogueActive) return;

        if (profile == null)
        {
            Debug.LogWarning("[NpcDialogueController] 프로필이 없어 대화를 시작할 수 없습니다.");
            return;
        }

        if (llmAgent == null)
        {
            Debug.LogWarning("[NpcDialogueController] LLMAgent가 없어 대화를 시작할 수 없습니다.");
            return;
        }

        isDialogueActive = true;
        currentStreamBuffer = string.Empty;

        chatUI.Open(profile.displayName);
        chatUI.AppendNpc(profile.GetGreeting());

        // 모델이 아직 준비되지 않았다면 입력을 잠그고 "준비 중"을 표시한다.
        if (isAgentReady && isWarmupDone)
        {
            chatUI.SetInputLocked(false);
            chatUI.FocusInput();
        }
        else
        {
            chatUI.SetInputLocked(true);
            chatUI.SetThinking(true);
        }

        ApplySystemPrompt();
    }

    /// <summary>
    /// 대화를 종료한다.
    /// </summary>
    public void CloseDialogue()
    {
        if (!isDialogueActive) return;

        isDialogueActive = false;
        isResponding = false;
        currentStreamBuffer = string.Empty;

        if (llmAgent != null)
        {
            llmAgent.CancelRequests();
        }

        chatUI.Close();
    }

    /// <summary>
    /// NPC 프로필로 시스템 프롬프트를 갱신하고 히스토리를 초기화한다.
    /// </summary>
    private void ApplySystemPrompt()
    {
        if (llmAgent == null || profile == null) return;

        llmAgent.systemPrompt = profile.BuildSystemPrompt();
        _ = llmAgent.ClearHistory();
    }

    private void HandleCloseRequested()
    {
        CloseDialogue();
    }

    // ========================================================================
    // LLM 호출
    // ========================================================================
    /// <summary>
    /// 플레이어 발화를 NPC에게 전달하고 스트리밍 응답을 채팅창에 표시한다.
    /// </summary>
    private void HandlePlayerMessage(string message)
    {
        if (!isDialogueActive || isResponding) return;
        if (string.IsNullOrWhiteSpace(message)) return;

        chatUI.AppendPlayer(message);
        chatUI.SetInputLocked(true);
        chatUI.SetThinking(true);

        isResponding = true;
        currentStreamBuffer = string.Empty;

        _ = RequestNpcResponse(message);
    }

    /// <summary>
    /// LLM에 질문을 보내고 스트리밍 콜백으로 응답을 받는다.
    /// </summary>
    private async Task RequestNpcResponse(string query)
    {
        try
        {
            string response = await llmAgent.Chat(query, HandleStreamChunk, OnResponseCompleted);

            if (!string.IsNullOrWhiteSpace(response))
            {
                chatUI.AppendNpcStream(NpcProfile.RemoveThinkBlocks(response).Trim());
            }
        }
        catch (Exception e)
        {
            Debug.LogError($"[NpcDialogueController] NPC 응답 실패: {e.Message}");
        }
        finally
        {
            isResponding = false;
            chatUI.SetThinking(false);
            chatUI.SetInputLocked(false);
            chatUI.FocusInput();
        }
    }

    /// <summary>
    /// 스트리밍 콜백: 누적 버퍼에서 think 블록을 제거해 표시한다.
    /// </summary>
    private void HandleStreamChunk(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;

        // 콜백이 누적 문자열을 주는 경우와 증분 문자열을 주는 경우를 모두 처리한다.
        if (chunk.StartsWith(currentStreamBuffer))
        {
            currentStreamBuffer = chunk;
        }
        else
        {
            currentStreamBuffer += chunk;
        }

        string display = NpcProfile.RemoveThinkBlocks(currentStreamBuffer).Trim();
        chatUI.AppendNpcStream(string.IsNullOrEmpty(display) ? "..." : display);
    }

    private void OnResponseCompleted()
    {
        if (verboseLogging)
        {
            Debug.Log("[NpcDialogueController] NPC 응답이 완료되었습니다.");
        }
    }

    private void OnWarmupCompleted()
    {
        isWarmupDone = true;

        if (verboseLogging)
        {
            Debug.Log("[NpcDialogueController] LLM 예열이 완료되었습니다.");
        }

        // 대화 중이던 경우 잠금을 해제한다.
        if (isDialogueActive)
        {
            chatUI.SetThinking(false);
            chatUI.SetInputLocked(false);
            chatUI.FocusInput();
        }
    }

    // ========================================================================
    // 정리
    // ========================================================================
    private void OnDestroy()
    {
        if (chatUI != null)
        {
            chatUI.OnSubmit -= HandlePlayerMessage;
            chatUI.OnClose -= HandleCloseRequested;
        }
    }
}
