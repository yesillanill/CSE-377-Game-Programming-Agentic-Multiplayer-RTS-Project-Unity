using ExitGames.Client.Photon;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Takım (TeamId) kavramının tek kaynağı.
    ///
    /// Sahiplik zaten Unit/Building.OwnerId alanında tutulur (PhotonNetwork.Instantiate InstantiationData[0]).
    ///  - Çok oyunculu: TeamId = Photon ActorNumber (değişmedi).
    ///  - VsAI (tek oyunculu, PhotonNetwork.OfflineMode): insan = <see cref="HumanTeam"/> (1), bot = <see cref="BotTeam"/> (2).
    ///    Offline modda bütün PhotonView'lar yerel oyuncuya ait göründüğü için "bu objeyi kim kontrol eder" sorusu
    ///    PhotonView.IsMine ile değil OwnerId ile cevaplanır:
    ///      * IsMine        → yerel İNSAN oyuncunun kontrolünde (seçim, UI, oyuncu komutları) — eski anlamı korunur.
    ///      * HasAuthority  → bu client objeyi simüle eder (hareket, savaş, toplama, eğitim). VsAI'da bot objeleri de dahil.
    /// Çok oyunculu modda IsVsAI her zaman false'tur; bu yüzden HasAuthority == IsMine ve davranış aynen kalır.
    /// </summary>
    public static class TeamContext
    {
        /// <summary>Oda özelliği: maç türü ("VsAI" ise tek oyunculu AI rakip modu).</summary>
        public const string MatchTypePropertyKey = "matchType";
        public const string MatchTypeVsAI = "VsAI";

        public const int HumanTeam = 1;
        public const int BotTeam = 2;

        /// <summary>Bu maç VsAI mı? (Maç başında GameBootstrap tarafından bir kez kilitlenir.)</summary>
        public static bool IsVsAI { get; private set; }

        public static bool IsLocked { get; private set; }

        /// <summary>Oda özelliklerinde matchType == "VsAI" mı?</summary>
        public static bool ReadIsVsAI(Hashtable roomProperties)
        {
            return roomProperties != null &&
                   roomProperties.TryGetValue(MatchTypePropertyKey, out object raw) &&
                   raw is string s && s == MatchTypeVsAI;
        }

        /// <summary>
        /// Maç başında bir kez çağrılır. Güvenlik: VsAI yalnızca offline odada açılabilir; çevrimiçi bir odada
        /// "matchType" yazılmış olsa bile bot/çoklu otorite devreye girmez.
        /// </summary>
        public static void LockForMatch(bool vsAi, bool offlineRoom)
        {
            if (IsLocked) return;
            if (vsAi && !offlineRoom)
            {
                Debug.LogWarning("[TeamContext] matchType=VsAI çevrimiçi odada yok sayıldı (VsAI yalnızca offline).");
                vsAi = false;
            }
            IsVsAI = vsAi;
            IsLocked = true;
            Debug.Log($"[TeamContext] Maç türü kilitlendi: {(vsAi ? "VsAI (insan=1, bot=2)" : "normal")}");
        }

        /// <summary>Yeni maç sahnesi yüklenirken (GameBootstrap.Awake) kilit açılır.</summary>
        public static void ResetForNewMatch()
        {
            IsLocked = false;
            IsVsAI = false;
        }

        /// <summary>Testler için: kilitten bağımsız olarak VsAI durumunu ayarlar.</summary>
        public static void SetForTests(bool vsAi)
        {
            IsVsAI = vsAi;
            IsLocked = true;
        }

        /// <summary>Takım VsAI botu mu?</summary>
        public static bool IsBotTeam(int team) => IsVsAI && team == BotTeam;

        /// <summary>
        /// Bu client, verilen sahipteki objeyi simüle eder mi? (isMine = objenin eski IsMine değeri.)
        /// Çok oyunculu: yalnızca isMine. VsAI: isMine veya bot takımı.
        /// </summary>
        public static bool HasAuthority(int ownerId, bool isMine)
        {
            return isMine || IsBotTeam(ownerId);
        }
    }
}
