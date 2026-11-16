using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace RTS.AI
{
    /// <summary>
    /// Unity → AI Gateway (ai/gateway, Python) HTTP istemcisi. Game sahnesinde AI_Systems objesinde hazır bulunur.
    /// - Yalnızca yerel makinedeki gateway'e (127.0.0.1 / localhost) bağlanır; başka bir adres reddedilir.
    /// - Her maç için rastgele bir oturum anahtarı (X-RTS-Session) üretir. Gateway bu anahtarı maça bağlar;
    ///   LLM bu anahtarı ve oyuncu kimliğini hiçbir zaman görmez.
    /// </summary>
    public class AiGatewayClient : MonoBehaviour
    {
        public static AiGatewayClient Instance { get; private set; }

        [SerializeField] private string gatewayUrl = "http://127.0.0.1:8765";
        [SerializeField, Range(10, 300)] private int requestTimeoutSeconds = 150;

        private string sessionToken;

        public bool IsBusy { get; private set; }
        public string GatewayUrl => gatewayUrl;

        private void Awake()
        {
            Instance = this;
            ResetSession();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Yeni maçta (rövanş dahil) yeni oturum anahtarı üretilir.</summary>
        public void ResetSession()
        {
            sessionToken = "rts_" + Guid.NewGuid().ToString("N");
        }

        public static bool IsLoopbackUrl(string url)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)) return false;
            return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) &&
                   (uri.Host == "127.0.0.1" || uri.Host == "localhost" || uri.Host == "[::1]");
        }

        /// <summary>Soru + güvenli snapshot gönderir. Tam olarak bir geri çağırma tetiklenir.</summary>
        public void Ask(string question, AiSafeSnapshot snapshot, Action<AiAskResponse> onSuccess, Action<string> onError)
        {
            if (IsBusy)
            {
                onError?.Invoke("The AI Commander is still answering the previous question.");
                return;
            }
            AiAskRequest body = new AiAskRequest { question = question, snapshot = snapshot };
            StartCoroutine(PostRoutine("/v1/ask", JsonUtility.ToJson(body), requestTimeoutSeconds, json =>
            {
                AiAskResponse response = null;
                try
                {
                    response = JsonUtility.FromJson<AiAskResponse>(json);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[AiGatewayClient] Invalid response JSON: " + e.Message);
                }
                if (response == null || string.IsNullOrEmpty(response.answer))
                    onError?.Invoke("The AI gateway returned an invalid response.");
                else
                    onSuccess?.Invoke(response);
            }, onError, true));
        }

        /// <summary>Onay / ret kararını gateway'in denetim günlüğüne yazar (sonuç oyun durumunu etkilemez).</summary>
        public void SendPlanDecision(AiPlanDecisionRecord decision)
        {
            if (decision == null || string.IsNullOrEmpty(decision.request_id)) return;
            StartCoroutine(PostRoutine("/v1/plan-decision", JsonUtility.ToJson(decision), 10, null, null, false));
        }

        /// <summary>
        /// Kısa zaman aşımlı (saniye kesirli) POST: VsAI bot kararı (/bot/decide) ve plan çözümleme (/plan/resolve) için.
        /// Commander sorusunun "meşgul" durumunu etkilemez. Zaman aşımında istek iptal edilir ve onError(0, "timeout") çağrılır;
        /// oyun hiçbir koşulda yanıtı beklemez (coroutine). Tam olarak bir geri çağırma tetiklenir.
        /// </summary>
        public void PostShort(string path, string json, float timeoutSeconds, Action<string> onSuccess, Action<long, string> onError)
        {
            StartCoroutine(PostShortRoutine(path, json, timeoutSeconds, onSuccess, onError));
        }

        private IEnumerator PostShortRoutine(string path, string json, float timeoutSeconds, Action<string> onSuccess, Action<long, string> onError)
        {
            if (!IsLoopbackUrl(gatewayUrl))
            {
                onError?.Invoke(0, "non-loopback gateway url");
                yield break;
            }
            using (UnityWebRequest req = new UnityWebRequest(gatewayUrl.TrimEnd('/') + path, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                req.SetRequestHeader("X-RTS-Session", sessionToken);
                req.timeout = Mathf.Max(1, Mathf.CeilToInt(timeoutSeconds) + 1); // güvenlik ağı; asıl süre aşağıda
                UnityWebRequestAsyncOperation op = req.SendWebRequest();
                float deadline = Time.realtimeSinceStartup + Mathf.Max(0.1f, timeoutSeconds);
                while (!op.isDone && Time.realtimeSinceStartup < deadline) yield return null;
                if (!op.isDone)
                {
                    req.Abort();
                    onError?.Invoke(0, "timeout");
                    yield break;
                }
                if (req.result == UnityWebRequest.Result.Success) onSuccess?.Invoke(req.downloadHandler.text);
                else onError?.Invoke(req.responseCode, req.result == UnityWebRequest.Result.ConnectionError ? "unreachable" : req.error);
            }
        }

        private IEnumerator PostRoutine(string path, string json, int timeout, Action<string> onSuccess, Action<string> onError, bool markBusy)
        {
            if (!IsLoopbackUrl(gatewayUrl))
            {
                onError?.Invoke("AI gateway URL must point to this computer (127.0.0.1).");
                yield break;
            }

            if (markBusy) IsBusy = true;
            using (UnityWebRequest req = new UnityWebRequest(gatewayUrl.TrimEnd('/') + path, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json; charset=utf-8");
                req.SetRequestHeader("X-RTS-Session", sessionToken);
                req.timeout = timeout;
                yield return req.SendWebRequest();
                if (markBusy) IsBusy = false;

                if (req.result == UnityWebRequest.Result.Success)
                {
                    onSuccess?.Invoke(req.downloadHandler.text);
                }
                else if (req.result == UnityWebRequest.Result.ConnectionError)
                {
                    onError?.Invoke("AI gateway is not running. Start it with ai/start_gateway.bat.");
                }
                else
                {
                    long code = req.responseCode;
                    string message = code == 429 ? "The AI Commander is still answering the previous question."
                        : code == 504 ? "The AI took too long to answer."
                        : code == 422 ? "The AI gateway rejected the request (invalid data)."
                        : $"AI gateway error (HTTP {code}).";
                    Debug.LogWarning($"[AiGatewayClient] {path} failed: {req.responseCode} {req.error}");
                    onError?.Invoke(message);
                }
            }
        }
    }
}
