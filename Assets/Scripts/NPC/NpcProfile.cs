// ============================================================================
// NpcProfile.cs
// NPC 캐릭터 프로필(JSON) 파싱 및 시스템 프롬프트 조립
// ============================================================================

using System;
using System.Text;
using UnityEngine;

[Serializable]
public class KnowledgeEntry
{
    public string topic;
    public string content;
}

[Serializable]
public class NpcProfile
{
    public string id;
    public string displayName;
    public string personality;
    public string speechStyle;
    public string greeting;
    public KnowledgeEntry[] basicKnowledge;
    public string[] unknownTopics;
    public string systemPromptTemplate;

    /// <summary>
    /// TextAsset(JSON)로부터 프로필을 파싱한다.
    /// </summary>
    public static NpcProfile FromJson(TextAsset jsonAsset)
    {
        if (jsonAsset == null)
        {
            Debug.LogError("[NpcProfile] JSON TextAsset가 null입니다.");
            return null;
        }

        try
        {
            NpcProfile profile = JsonUtility.FromJson<NpcProfile>(jsonAsset.text);
            if (profile == null)
            {
                Debug.LogError("[NpcProfile] JSON 파싱 결과가 null입니다.");
                return null;
            }

            profile.Sanitize();
            return profile;
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[NpcProfile] JSON 파싱 실패: {e.Message}");
            return null;
        }
    }

    /// <summary>
    /// 파싱 후 null 필드를 안전한 기본값으로 정리한다.
    /// </summary>
    private void Sanitize()
    {
        id = id ?? "";
        displayName = displayName ?? "무명의 NPC";
        personality = personality ?? "";
        speechStyle = speechStyle ?? "";
        greeting = greeting ?? "";
        basicKnowledge = basicKnowledge ?? Array.Empty<KnowledgeEntry>();
        unknownTopics = unknownTopics ?? Array.Empty<string>();
        systemPromptTemplate = string.IsNullOrEmpty(systemPromptTemplate)
            ? DefaultSystemPromptTemplate
            : systemPromptTemplate;
    }

    /// <summary>
    /// 기본 지식 목록을 프롬프트용 텍스트로 변환한다.
    /// </summary>
    public string BuildKnowledgeText()
    {
        if (basicKnowledge == null || basicKnowledge.Length == 0)
        {
            return "(기본 지식 없음)";
        }

        StringBuilder sb = new StringBuilder();
        foreach (var entry in basicKnowledge)
        {
            if (entry == null) continue;
            sb.Append("- ").Append(entry.topic).Append(": ").Append(entry.content).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// 모르는 질문에 대한 처리 지침을 프롬프트용 텍스트로 변환한다.
    /// </summary>
    public string BuildUnknownTopicsText()
    {
        if (unknownTopics == null || unknownTopics.Length == 0)
        {
            return "(모르는 질문에 대한 지침 없음)";
        }

        return string.Join("\n", unknownTopics);
    }

    /// <summary>
    /// 템플릿의 플레이스홀더를 채워 최종 시스템 프롬프트를 만든다.
    /// </summary>
    public string BuildSystemPrompt()
    {
        string prompt = systemPromptTemplate;

        prompt = prompt.Replace("{name}", displayName);
        prompt = prompt.Replace("{personality}", personality);
        prompt = prompt.Replace("{speechStyle}", speechStyle);
        prompt = prompt.Replace("{knowledge}", BuildKnowledgeText());
        prompt = prompt.Replace("{unknownTopics}", BuildUnknownTopicsText());

        return RemoveThinkBlocks(prompt).Trim();
    }

    /// <summary>
    /// Removes <think>...</think> blocks. If a <think> is left unclosed, the trailing part is dropped.
    /// </summary>
    public static string RemoveThinkBlocks(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        const string openTag = "<think>";
        const string closeTag = "</think>";

        StringBuilder sb = new StringBuilder();
        int index = 0;

        while (index < text.Length)
        {
            int openIndex = text.IndexOf(openTag, index, StringComparison.Ordinal);
            if (openIndex < 0)
            {
                sb.Append(text, index, text.Length - index);
                break;
            }

            sb.Append(text, index, openIndex - index);

            int closeIndex = text.IndexOf(closeTag, openIndex + openTag.Length, StringComparison.Ordinal);
            if (closeIndex < 0)
            {
                // Unclosed tag: discard everything after it.
                break;
            }

            index = closeIndex + closeTag.Length;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Default system prompt template used when the JSON does not provide one.
    /// </summary>
    private const string DefaultSystemPromptTemplate =
        "당신은 {name}이다.\n\n[성격]\n{personality}\n\n[말투]\n{speechStyle}\n\n[기본 지식]\n{knowledge}\n\n[대화 규칙]\n- 이 캐릭터의 성격과 말투에 맞는 대답을 한다.\n- 기본 지식에 없는 내용은 지어내지 않는다.\n- 항상 한국어로, 간결하게 답한다.";

    /// <summary>
    /// First-impression line shown when the conversation opens.
    /// </summary>
    public string GetGreeting()
    {
        return RemoveThinkBlocks(greeting).Trim();
    }
}
