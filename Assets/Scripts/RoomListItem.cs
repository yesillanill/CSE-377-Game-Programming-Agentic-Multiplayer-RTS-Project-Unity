using System;
using RTS.Core;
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

    private void Awake()
    {
        AutoBindIfNeeded();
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
        AutoBindIfNeeded();

        // Oda adını ekrana yaz
        if (roomNameText != null)
        {
            roomNameText.text = roomName;
        }

        // Oyun modunu ekrana yaz (boş/null ise geriye dönük uyumluluk için Medieval)
        if (modeText != null)
        {
            string resolvedMode = string.IsNullOrWhiteSpace(modeDisplayName)
                ? GameModeRegistry.GetDisplayName(GameMode.Medieval)
                : modeDisplayName;
            modeText.text = resolvedMode;
        }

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
