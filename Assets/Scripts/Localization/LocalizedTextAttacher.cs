using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace RTS.Localization
{
    /// <summary>
    /// Bir UI ağacındaki sabit metinlere <see cref="LocalizedText"/> bileşeni ekler.
    /// Yalnızca metni çeviri tablosunda birebir bulunan TMP metinleri işlenir; içeriği kodla yönetilen metinler
    /// (değer yazıları, oyuncu adları, açılır liste başlıkları, input içerikleri vb.) atlanır.
    /// Editör aracı tarafından sahneler kaydedilirken çalıştırılır (idempotent).
    /// </summary>
    public static class LocalizedTextAttacher
    {
        /// <summary>İçeriği kodla yazılan / dinamik olan metin objeleri (ve bu isimli objelerin altındaki metinler).</summary>
        private static readonly HashSet<string> ExcludedNames = new HashSet<string>
        {
            "MusicVolumeValueText",
            "BrightnessValueText",
            "MusicToggleButton",
            "ModeStatusText",
            "MatchResultText",
            "PlayAgainButton",
            "StatusText",
            "WarningToastText",
            "RoomNameText",
            "RoomModeText",
            "RoomCodeText",
            "Player1Text",
            "Player2Text",
            "PlayerCountText",
            "ModeText",
            "NameText",
            "StatsText",
            "Value",
            "TechStatusText",
            "ChatPanel", // sekme / buton / yer tutucu metinlerini ChatPanelController dile göre yazar
        };

        /// <summary>Kökün altındaki uygun metinlere LocalizedText ekler. Eklenen / güncellenen bileşen sayısını döndürür.</summary>
        public static int Attach(Transform root)
        {
            if (root == null) return 0;

            int count = 0;
            TMP_Text[] texts = root.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                TMP_Text t = texts[i];
                if (t == null || IsExcluded(t, root)) continue;

                LocalizedText existing = t.GetComponent<LocalizedText>();
                string key = existing != null && !string.IsNullOrEmpty(existing.Key) ? existing.Key : t.text;

                if (!Loc.HasExactTranslation(key))
                {
                    continue;
                }

                if (existing == null)
                {
                    existing = t.gameObject.AddComponent<LocalizedText>();
                }

#if UNITY_EDITOR
                if (!Application.isPlaying)
                {
                    existing.EditorSetKey(key);
                    count++;
                    continue;
                }
#endif
                existing.SetKey(key);
                count++;
            }
            return count;
        }

        private static bool IsExcluded(TMP_Text t, Transform root)
        {
            // Açılır listelerin başlık / şablon metinleri LocalizedDropdown tarafından yönetilir
            if (t.GetComponentInParent<TMP_Dropdown>(true) != null) return true;

            // Input alanlarının yazılan metni çevrilmez (placeholder çevrilebilir)
            TMP_InputField input = t.GetComponentInParent<TMP_InputField>(true);
            if (input != null && input.textComponent == t) return true;

            for (Transform tr = t.transform; tr != null; tr = tr.parent)
            {
                if (ExcludedNames.Contains(tr.name)) return true;
                if (tr == root) break;
            }
            return false;
        }
    }
}
