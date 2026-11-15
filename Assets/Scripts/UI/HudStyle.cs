using UnityEngine;
using UnityEngine.UI;

namespace RTS.UI
{
    /// <summary>
    /// HUD panel renginin TEK kaynağı (Assets/Resources/HudStyle.asset). Sohbet sekme butonlarının (AI / Oyuncu) zemini,
    /// hover / basılı / pasif tonları ve pasif ikon opaklığı buradan türetilir; rengi değiştirmek için yalnızca bu
    /// asset'i düzenlemek yeterlidir. Asset ilk kez Tools/RTS/Fix Chat Tab Buttons ile oluşturulurken renk, alt HUD
    /// panelinin (BottomPanel) gerçekte görünen arka plan renginden okunur.
    /// </summary>
    [CreateAssetMenu(fileName = "HudStyle", menuName = "RTS/HUD Style")]
    public class HudStyle : ScriptableObject
    {
        public const string ResourcesPath = "HudStyle";

        [Tooltip("HUD'daki panellerin (seçim kartı, komut paneli, sohbet paneli) görünen arka plan rengi; " +
                 "sekme butonlarının normal zemini.")]
        public Color panelColor = new Color(0.09f, 0.11f, 0.15f, 1f);

        [Tooltip("Açıkken Tools/RTS menüleri rengi her çalıştırmada HUD panelinden yeniden okur. " +
                 "Rengi elle sabitlemek için kapatın.")]
        public bool autoSampleFromHud = true;

        [Tooltip("Rengin okunduğu panel (bilgi amaçlı, araç yazar).")]
        public string sampledFrom = string.Empty;

        [Range(0f, 0.5f)] public float activeLighten = 0.07f;
        [Range(0f, 0.5f)] public float hoverLighten = 0.12f;
        [Range(0f, 0.5f)] public float pressedDarken = 0.08f;
        [Range(0f, 1f)] public float disabledAlpha = 0.5f;
        [Range(0f, 1f)] public float inactiveIconAlpha = 0.6f;

        private static HudStyle cached;

        /// <summary>Asset yoksa varsayılanlarla geçici bir örnek döner (oyun çökmez).</summary>
        public static HudStyle Load()
        {
            if (cached != null) return cached;
            cached = UnityEngine.Resources.Load<HudStyle>(ResourcesPath); // RTS.Resources namespace'i ile karışmasın
            if (cached == null) cached = CreateInstance<HudStyle>();
            return cached;
        }

        public Color Active => UITheme.Lighten(panelColor, activeLighten);
        public Color Hover => UITheme.Lighten(panelColor, hoverLighten);
        public Color Pressed => UITheme.Darken(panelColor, pressedDarken);
        public Color Disabled => UITheme.WithAlpha(panelColor, panelColor.a * disabledAlpha);

        /// <summary>Button ColorBlock'u HUD rengine göre (beyaz değil). Transition None olduğu için değerleri
        /// <see cref="HudTabButtonVisual"/> doğrudan Image.color'a uygular.</summary>
        public ColorBlock ToColorBlock()
        {
            ColorBlock cb = ColorBlock.defaultColorBlock;
            cb.normalColor = panelColor;
            cb.highlightedColor = Hover;
            cb.pressedColor = Pressed;
            cb.selectedColor = panelColor;
            cb.disabledColor = Disabled;
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            return cb;
        }
    }
}
