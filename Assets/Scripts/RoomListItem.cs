using System;
using RTS.Core;
using RTS.Localization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Lobi ekranında listelenen her bir odanın satır arayüzünü (UI) yöneten sınıftır.
/// Oda prefab'ı üzerine eklenir ve Setup() metodu ile yapılandırılır.
/// </summary>
public class RoomListItem : MonoBehaviour
{
    [Header("UI Elemanları")]
    [Tooltip("Oda adının gösterildiği metin alanı")]
    [SerializeField] private TMP_Text roomNameText;

    [Tooltip("Odanın oyun modunu gösteren metin alanı (Örn: Medieval, Sci-Fi)")]
    [SerializeField] private TMP_Text modeText;

    [Tooltip("Odada kaç oyuncu olduğunu gösteren metin alanı (Örn: 1/2)")]
    [SerializeField] private TMP_Text playerCountText;

    [Tooltip("Odaya katılmayı sağlayan buton")]
    [SerializeField] private Button joinButton;

    public TMP_Text ModeText => modeText;

    /// <summary>Gösterilen oyun modunun İngilizce adı (çeviri anahtarı).</summary>
    private string modeKey;

    /// <summary>Odanın "aiExec" lobi özelliği (yoksa Kapalı). Mod yazısının yanında küçük gösterge olarak yazılır.</summary>
    private bool aiExecEnabled;

    private void Awake()
    {
        AutoBindIfNeeded();
    }

    private void OnEnable()
    {
        Loc.LanguageChanged -= RefreshLocalizedTexts;
        Loc.LanguageChanged += RefreshLocalizedTexts;
        RefreshLocalizedTexts();
    }

    private void OnDisable()
    {
        Loc.LanguageChanged -= RefreshLocalizedTexts;
    }

    /// <summary>Mod adı ve Katıl butonu etkin dilde yazılır.</summary>
    private void RefreshLocalizedTexts()
    {
        if (modeText != null && !string.IsNullOrEmpty(modeKey))
        {
            string muted = ColorUtility.ToHtmlStringRGB(RTS.UI.UITheme.TextMuted);
            string aiState = Loc.T(aiExecEnabled ? "On" : "Off");
            modeText.richText = true;
            Loc.SetText(modeText, $"{Loc.T(modeKey)}  <size=78%><color=#{muted}>· {Loc.F("AI apply: {0}", aiState)}</color></size>");
        }

        if (joinButton != null)
        {
            TMP_Text joinLabel = joinButton.GetComponentInChildren<TMP_Text>(true);
            if (joinLabel != null) Loc.SetText(joinLabel, Loc.T("Join"));
        }
    }

    public void ConfigureReferences(TMP_Text nameTxt, TMP_Text modeTxt, TMP_Text countTxt, Button joinBtn)
    {
        roomNameText = nameTxt;
        modeText = modeTxt;
        playerCountText = countTxt;
        joinButton = joinBtn;
    }

    /// <summary>
    /// Prefab oluşturulduğunda oda bilgilerini doldurur ve katılma aksiyonunu butona bağlar.
    /// </summary>
    /// <param name="roomName">Odanın benzersiz adı</param>
    /// <param name="players">Odada şu an bulunan oyuncu sayısı</param>
    /// <param name="max">Odanın kabul ettiği maksimum oyuncu kapasitesi</param>
    /// <param name="onJoin">Katıl butonuna basıldığında oda adını ileten geri çağırma (callback) fonksiyonu</param>
    /// <param name="modeDisplayName">Odanın oyun modu adı (varsayılan: Medieval)</param>
    public void Setup(string roomName, int players, int max, Action<string> onJoin, string modeDisplayName = "Medieval")
    {
        Setup(roomName, roomName, players, max, onJoin, modeDisplayName);
    }

    /// <summary>
    /// Görünen oda adı ile Photon oda adını (4 haneli oda kodu) ayrı ayrı alan sürüm.
    /// Katıl butonu onJoin'e oda kodunu iletir; satırda ad ile birlikte "#kod" da gösterilir.
    /// </summary>
    public void Setup(string displayName, string roomCode, int players, int max, Action<string> onJoin, string modeDisplayName = "Medieval")
    {
        AutoBindIfNeeded();

        string roomName = roomCode;

        // Oda adını (ve farklıysa oda kodunu) ekrana yaz
        if (roomNameText != null)
        {
            string shownName = string.IsNullOrWhiteSpace(displayName) ? roomCode : displayName;
            if (!string.IsNullOrEmpty(roomCode) && roomCode != shownName)
            {
                string muted = ColorUtility.ToHtmlStringRGB(RTS.UI.UITheme.TextMuted);
                roomNameText.richText = true;
                roomNameText.text = $"<noparse>{shownName}</noparse>  <size=75%><color=#{muted}>#{roomCode}</color></size>";
            }
            else
            {
                roomNameText.text = $"<noparse>{shownName}</noparse>";
            }
        }

        // Oyun modunu ekrana yaz (boş/null ise geriye dönük uyumluluk için Medieval); dil değişince yenilenir
        aiExecEnabled = false; // varsayılan: Kapalı (lobi özelliği yoksa)
        modeKey = string.IsNullOrWhiteSpace(modeDisplayName)
            ? GameModeRegistry.GetDisplayName(GameMode.Medieval)
            : modeDisplayName;
        RefreshLocalizedTexts();

        // Oyuncu sayısını "1 / 2" formatında ekrana yaz
        if (playerCountText != null)
        {
            playerCountText.text = $"{players} / {max}";
        }

        // Katıl butonunu yapılandır
        if (joinButton != null)
        {
            // Önceki olası dinleyicileri temizle (hafıza sızıntısı ve mükerrer çağrıları önlemek için)
            joinButton.onClick.RemoveAllListeners();

            // Butona tıklandığında dışarıdan aktarılan onJoin aksiyonuna oda adını parametre olarak gönder
            joinButton.onClick.AddListener(() =>
            {
                onJoin?.Invoke(roomName);
            });

            // Eğer oda dolmuşsa butonu tıklanamaz yap (güvenlik kontrolü)
            joinButton.interactable = players < max;
        }
    }

    /// <summary>Lobi listesindeki odanın AI plan uygulama ayarını gösterir (LobbyManager.UpdateRoomListView çağırır).</summary>
    public void SetAiExecution(bool enabled)
    {
        aiExecEnabled = enabled;
        RefreshLocalizedTexts();
    }

    private void AutoBindIfNeeded()
    {
        if (roomNameText == null)
        {
            Transform t = transform.Find("RoomNameText");
            if (t != null) roomNameText = t.GetComponent<TMP_Text>();
        }

        if (modeText == null)
        {
            Transform t = transform.Find("ModeText");
            if (t != null) modeText = t.GetComponent<TMP_Text>();
        }

        if (playerCountText == null)
        {
            Transform t = transform.Find("PlayerCountText");
            if (t != null) playerCountText = t.GetComponent<TMP_Text>();
        }

        if (joinButton == null)
        {
            Transform t = transform.Find("JoinButton");
            if (t != null) joinButton = t.GetComponent<Button>();
        }
    }
}
