using System;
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

    [Tooltip("Odada kaç oyuncu olduğunu gösteren metin alanı (Örn: 1/2)")]
    [SerializeField] private TMP_Text playerCountText;

    [Tooltip("Odaya katılmayı sağlayan buton")]
    [SerializeField] private Button joinButton;

    /// <summary>
    /// Prefab oluşturulduğunda oda bilgilerini doldurur ve katılma aksiyonunu butona bağlar.
    /// </summary>
    /// <param name="roomName">Odanın benzersiz adı</param>
    /// <param name="players">Odada şu an bulunan oyuncu sayısı</param>
    /// <param name="max">Odanın kabul ettiği maksimum oyuncu kapasitesi</param>
    /// <param name="onJoin">Katıl butonuna basıldığında oda adını ileten geri çağırma (callback) fonksiyonu</param>
    public void Setup(string roomName, int players, int max, Action<string> onJoin)
    {
        // Oda adını ekrana yaz
        if (roomNameText != null)
        {
            roomNameText.text = roomName;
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
}

