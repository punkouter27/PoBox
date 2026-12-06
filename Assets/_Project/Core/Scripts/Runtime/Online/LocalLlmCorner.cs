using System;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using PoBox.Broadcast;

namespace PoBox.Online
{
    /// <summary>
    /// Zero-key local Small Language Model (SLM) bridge for on-device or localhost runtimes
    /// (Ollama / llama.cpp server / LM Studio OpenAI-compatible <c>/v1/chat/completions</c>).
    /// Automatically falls back to <see cref="TacticalCornerEngine"/> when no local SLM is configured
    /// or reachable, so cornerman and color commentary work everywhere with zero API keys.
    /// </summary>
    public static class LocalLlmCorner
    {
        public const string UrlPrefKey = "pobox.local_llm.url";
        public const string ModelPrefKey = "pobox.local_llm.model";

        public static string EndpointUrl => PlayerPrefs.GetString(UrlPrefKey, "").Trim();
        public static string ModelName => PlayerPrefs.GetString(ModelPrefKey, "gemma3:1b").Trim();

        [Serializable]
        class ChatResponse
        {
            public Choice[] choices = null;
        }

        [Serializable]
        class Choice
        {
            public Message message = null;
        }

        [Serializable]
        class Message
        {
            public string content = null;
        }

        /// <summary>Builds a compact OpenAI-compatible chat completions request body.</summary>
        public static string BuildRequestJson(string model, string systemPrompt, string userPrompt, int maxTokens = 48)
        {
            string m = string.IsNullOrWhiteSpace(model) ? "gemma3:1b" : model;
            return $"{{\"model\":\"{Escape(m)}\",\"temperature\":0.7,\"max_tokens\":{maxTokens}," +
                   $"\"messages\":[{{\"role\":\"system\",\"content\":\"{Escape(systemPrompt)}\"}}," +
                   $"{{\"role\":\"user\",\"content\":\"{Escape(userPrompt)}\"}}]}}";
        }

        /// <summary>Parses the assistant reply from an OpenAI-compatible JSON payload.</summary>
        public static string ParseReplyContent(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                ChatResponse resp = JsonUtility.FromJson<ChatResponse>(json);
                if (resp?.choices == null || resp.choices.Length == 0) return null;
                string content = resp.choices[0]?.message?.content;
                return string.IsNullOrWhiteSpace(content) ? null : content.Trim();
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>Sends an async request to a configured loopback/HTTPS local SLM, or returns null.</summary>
        public static UnityWebRequest Ask(string systemPrompt, string userPrompt, int timeoutSeconds = 4)
        {
            string configured = EndpointUrl;
            if (string.IsNullOrEmpty(configured)) return null;
            if (!Uri.TryCreate(configured, UriKind.Absolute, out Uri uri)) return null;
            bool okScheme = uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback);
            if (!okScheme) return null;

            string body = BuildRequestJson(ModelName, systemPrompt, userPrompt);
            var req = new UnityWebRequest(uri.AbsoluteUri, "POST")
            {
                uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = Math.Max(1, timeoutSeconds),
            };
            req.SetRequestHeader("content-type", "application/json");
            req.SendWebRequest();
            return req;
        }

        /// <summary>
        /// Completes an in-flight local SLM request if ready, or returns the deterministic offline
        /// <see cref="TacticalCornerEngine"/> fallback line immediately.
        /// </summary>
        public static string ResolveOrFallback(ref UnityWebRequest req, in TacticalCornerEngine.RoundSnapshot snap, int seed = 0)
        {
            if (req != null && req.isDone)
            {
                string reply = req.result == UnityWebRequest.Result.Success
                    ? ParseReplyContent(req.downloadHandler.text)
                    : null;
                req.Dispose();
                req = null;
                if (!string.IsNullOrEmpty(reply)) return reply;
            }
            return TacticalCornerEngine.BuildCornerAdvice(snap, seed);
        }

        static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", " ").Replace("\n", " ");
    }
}
