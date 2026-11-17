using ExitGames.Client.Photon;
using UnityEngine;

namespace RTS.AI
{
    /// <summary>
    /// "AI planlarını uygulamaya izin ver" oda ayarının tek kaynağı.
    ///
    /// Yaşam döngüsü (kim yazar, kim okur, ne zaman):
    ///  1. Oda kurulurken (LobbyManager.BuildRoomOptions) CustomRoomProperties["aiExec"] = false yazılır ve
    ///     CustomRoomPropertiesForLobby listesine eklenir; böylece lobideki oda listesi de değeri görür.
    ///  2. Bekleme odasında YALNIZCA Master Client, oda hâlâ açıkken (oyun başlamamışken) toggle ile
    ///     PhotonNetwork.CurrentRoom.SetCustomProperties({"aiExec": bool}) çağırır. Diğer oyuncu değeri
    ///     OnRoomPropertiesUpdate ile salt okunur görür. Master Client değişirse yeni sahip kontrolü alır.
    ///     Photon özelliği sunucuda kısıtlamadığı için sahip, kendisinin yazmadığı her değişikliği geri yazar
    ///     (LobbyManager.EnforceHostAiExecValue) ve "Başlat"ta değerini son kez yazar.
    ///  3. "Başlat"a basılınca oda kapanır (IsOpen = false) ve LobbyManager artık bu özelliği yazmaz.
    ///  4. Oyun sahnesinde GameBootstrap, maç kurulurken değeri BİR KEZ okuyup <see cref="LockForMatch"/> ile
    ///     sabitler. Maç boyunca oda özelliği değişse bile (ör. hileli bir istemci) kilitli değer kullanılır.
    ///  5. Offline/test modunda değer GameBootstrap Inspector'ındaki test alanından gelir.
    /// Varsayılan: kapalı (false) — AI yalnızca danışmanlık yapar.
    /// </summary>
    public static class AiRoomSettings
    {
        /// <summary>Photon oda özelliği anahtarı (bool).</summary>
        public const string ExecPropertyKey = "aiExec";

        /// <summary>Maç boyunca sabit değer: true = oyuncu onayıyla plan maddeleri uygulanabilir.</summary>
        public static bool ExecutionAllowed { get; private set; }

        /// <summary>Değer bu maç için kilitlendi mi (GameBootstrap maçı kurduktan sonra true).</summary>
        public static bool IsLocked { get; private set; }

        /// <summary>Oda özelliklerinden değeri okur; anahtar yoksa / tipi yanlışsa güvenli varsayılan: kapalı.</summary>
        public static bool ReadFromRoom(Hashtable roomProperties)
        {
            return roomProperties != null &&
                   roomProperties.TryGetValue(ExecPropertyKey, out object raw) &&
                   raw is bool b && b;
        }

        /// <summary>Maç başında bir kez çağrılır (GameBootstrap). Sonraki çağrılar değeri değiştirmez.</summary>
        public static void LockForMatch(bool executionAllowed)
        {
            if (IsLocked)
            {
                if (executionAllowed != ExecutionAllowed)
                    Debug.LogWarning("[AiRoomSettings] Maç sırasında aiExec değiştirilmeye çalışıldı; kilitli değer korunuyor.");
                return;
            }
            ExecutionAllowed = executionAllowed;
            IsLocked = true;
            Debug.Log($"[AiRoomSettings] AI plan uygulama bu maç için kilitlendi: {(executionAllowed ? "AÇIK (onaylı uygulama)" : "KAPALI (yalnızca öneri)")}");
        }

        /// <summary>Yeni maç sahnesi yüklenirken (GameBootstrap.Awake) kilit açılır; değer tekrar okunacak.</summary>
        public static void ResetForNewMatch()
        {
            IsLocked = false;
            ExecutionAllowed = false;
        }
    }
}
