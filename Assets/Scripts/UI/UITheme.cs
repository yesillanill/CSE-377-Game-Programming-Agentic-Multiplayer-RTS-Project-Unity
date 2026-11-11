using System.Collections.Generic;
using RTS.Core;
using UnityEngine;

namespace RTS.UI
{
    /// <summary>
    /// Tüm menü ve HUD arayüzleri için ortak renk paleti ve çalışma zamanında üretilen (prosedürel)
    /// UI sprite'ları (yuvarlatılmış köşeli kutular, çerçeveler, yumuşak gölgeler, gradyanlar, ikonlar).
    /// Harici bir görsel dosyasına ihtiyaç duymadan tutarlı ve modern bir görünüm sağlar.
    /// </summary>
    public static class UITheme
    {
        // ---------------------------------------------------------------------
        // Renk Paleti
        // ---------------------------------------------------------------------
        public static readonly Color BackgroundTop = Hex("161D2B");
        public static readonly Color BackgroundBottom = Hex("07090E");

        public static readonly Color Surface = new Color(0.071f, 0.090f, 0.125f, 0.96f);   // Kart zemini
        public static readonly Color SurfaceRaised = Hex("1B2230");                        // Buton / satır zemini
        public static readonly Color SurfaceSunken = Hex("0D1119");                        // Input / track zemini
        public static readonly Color Border = Hex("2A3445");
        public static readonly Color BorderStrong = Hex("3C4860");

        public static readonly Color TextPrimary = Hex("ECEFF4");
        public static readonly Color TextSecondary = Hex("A7B1C2");
        public static readonly Color TextMuted = Hex("6C7789");

        public static readonly Color Gold = Hex("E2B455");
        public static readonly Color Cyan = Hex("4FCFE6");
        public static readonly Color Success = Hex("3DA35D");
        public static readonly Color Danger = Hex("C4463F");
        public static readonly Color Warning = Hex("E8A23A");

        public static readonly Color Overlay = new Color(0.02f, 0.03f, 0.05f, 0.72f);

        /// <summary>Aktif vurgu rengi (Medieval: altın, Sci-Fi: camgöbeği).</summary>
        public static Color Accent = Gold;

        /// <summary>Vurgu renginin üzerindeki koyu metin rengi.</summary>
        public static Color OnAccent => new Color(0.08f, 0.07f, 0.04f, 1f);

        public static Color AccentFor(GameMode mode)
        {
            return mode == GameMode.SciFi ? Cyan : Gold;
        }

        public static Color Hex(string hex)
        {
            ColorUtility.TryParseHtmlString("#" + hex, out Color c);
            return c;
        }

        public static string ToHex(Color c)
        {
            return ColorUtility.ToHtmlStringRGBA(c);
        }

        public static Color Lighten(Color c, float amount)
        {
            return new Color(
                Mathf.Lerp(c.r, 1f, amount),
                Mathf.Lerp(c.g, 1f, amount),
                Mathf.Lerp(c.b, 1f, amount),
                c.a);
        }

        public static Color Darken(Color c, float amount)
        {
            return new Color(c.r * (1f - amount), c.g * (1f - amount), c.b * (1f - amount), c.a);
        }

        public static Color WithAlpha(Color c, float a)
        {
            c.a = a;
            return c;
        }

        /// <summary>Can yüzdesine göre yeşil → sarı → kırmızı renk döndürür.</summary>
        public static Color HealthColor(float normalized)
        {
            if (normalized > 0.6f) return Success;
            if (normalized > 0.3f) return Warning;
            return Danger;
        }

        // ---------------------------------------------------------------------
        // Prosedürel Sprite Önbelleği
        // ---------------------------------------------------------------------

        /// <summary>
        /// Üretilen doku/sprite/malzemeleri kalıcı asset'e çeviren çözümleyici.
        /// Editör aracı (Tools/RTS/Apply UI Theme To Scenes) tarafından atanır; böylece sahneye kaydedilen
        /// arayüz, proje içindeki PNG/.mat dosyalarına referans verir.
        /// </summary>
        public interface IAssetResolver
        {
            Sprite ResolveSprite(string key, Texture2D texture, int border);
            Texture2D ResolveTexture(string key, Texture2D texture);
            Material ResolveMaterial(string key, Material material);
        }

        public static IAssetResolver AssetResolver;

        private static readonly Dictionary<string, Sprite> SpriteCache = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, Texture2D> TextureCache = new Dictionary<string, Texture2D>();

        public static void ClearCache()
        {
            SpriteCache.Clear();
            TextureCache.Clear();
        }

        /// <summary>Dolu, yuvarlatılmış köşeli kutu (9-slice).</summary>
        public static Sprite Rounded(int radius)
        {
            radius = Mathf.Max(1, radius);
            string key = "rounded_" + radius;
            if (TryGetSprite(key, out Sprite cached)) return cached;

            int size = radius * 2 + 4;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectDistance(x + 0.5f, y + 0.5f, size, size, radius);
                    px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d));
                }
            }
            return Finish(key, tex, px, radius + 1);
        }

        /// <summary>Yalnızca kenar çizgisi olan yuvarlatılmış kutu (9-slice).</summary>
        public static Sprite RoundedOutline(int radius, float thickness = 1.5f)
        {
            radius = Mathf.Max(1, radius);
            string key = "outline_" + radius + "_" + Mathf.RoundToInt(thickness * 10f);
            if (TryGetSprite(key, out Sprite cached)) return cached;

            int size = radius * 2 + 4;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectDistance(x + 0.5f, y + 0.5f, size, size, radius);
                    float a = Mathf.Clamp01(0.5f - d) * Mathf.Clamp01(0.5f + d + thickness);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            return Finish(key, tex, px, radius + 1);
        }

        /// <summary>İçi yarı saydam, kenarı belirgin seçim kutusu (sürükleyerek seçim alanı).</summary>
        public static Sprite SelectionBox()
        {
            const string key = "selection_box";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 16;
            const int radius = 3;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectDistance(x + 0.5f, y + 0.5f, size, size, radius);
                    float inside = Mathf.Clamp01(0.5f - d);
                    float edge = Mathf.Clamp01(0.5f + d + 1.6f);
                    float a = inside * Mathf.Lerp(0.16f, 1f, edge);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            return Finish(key, tex, px, radius + 2);
        }

        /// <summary>Kartların arkasında kullanılan yumuşak gölge (9-slice).</summary>
        public static Sprite SoftShadow(int radius, int blur)
        {
            string key = "shadow_" + radius + "_" + blur;
            if (TryGetSprite(key, out Sprite cached)) return cached;

            int pad = blur;
            int size = (radius + pad) * 2 + 4;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            float inner = size - pad * 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = RoundedRectDistance(x + 0.5f - pad, y + 0.5f - pad, inner, inner, radius);
                    float a = 1f - Mathf.Clamp01(d / Mathf.Max(1f, blur));
                    a = a * a * (3f - 2f * a);
                    px[y * size + x] = new Color(0f, 0f, 0f, a);
                }
            }
            return Finish(key, tex, px, radius + pad + 1);
        }

        /// <summary>Dikey renk gradyanı (üstten alta).</summary>
        public static Sprite VerticalGradient(Color top, Color bottom)
        {
            string key = "vgrad_" + ToHex(top) + "_" + ToHex(bottom);
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int h = 128;
            Texture2D tex = NewTexture(2, h, TextureWrapMode.Clamp);
            Color[] px = new Color[2 * h];
            for (int y = 0; y < h; y++)
            {
                float t = y / (h - 1f);
                Color c = Color.Lerp(bottom, top, t);
                px[y * 2] = c;
                px[y * 2 + 1] = c;
            }
            return Finish(key, tex, px, 0);
        }

        /// <summary>Ortası dolu, iki ucu saydamlaşan yatay çizgi (ayırıcılar ve vurgu çizgileri için).</summary>
        public static Sprite HorizontalFade()
        {
            const string key = "hfade";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int w = 128;
            Texture2D tex = NewTexture(w, 2, TextureWrapMode.Clamp);
            Color[] px = new Color[w * 2];
            for (int x = 0; x < w; x++)
            {
                float t = (x + 0.5f) / w;
                float a = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Abs(t * 2f - 1f));
                px[x] = new Color(1f, 1f, 1f, a);
                px[w + x] = new Color(1f, 1f, 1f, a);
            }
            return Finish(key, tex, px, 0);
        }

        /// <summary>Kenarlara doğru koyulaşan radyal vinyet.</summary>
        public static Sprite Vignette()
        {
            const string key = "vignette";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 128;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float ny = (y + 0.5f) / size * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny) / 1.4142f;
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, dist)) * 0.9f;
                    px[y * size + x] = new Color(0f, 0f, 0f, a);
                }
            }
            return Finish(key, tex, px, 0);
        }

        /// <summary>Merkezden dışa doğru sönen yumuşak ışıma.</summary>
        public static Sprite RadialGlow()
        {
            const string key = "radial_glow";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 128;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float ny = (y + 0.5f) / size * 2f - 1f;
                    float a = 1f - Mathf.Clamp01(Mathf.Sqrt(nx * nx + ny * ny));
                    px[y * size + x] = new Color(1f, 1f, 1f, a * a);
                }
            }
            return Finish(key, tex, px, 0);
        }

        /// <summary>Arka planda kayan, tekrarlanabilir ince ızgara dokusu (RawImage için).</summary>
        public static Texture2D GridTexture()
        {
            const string key = "grid_tex";
            if (TextureCache.TryGetValue(key, out Texture2D cached) && cached != null) return cached;

            const int size = 64;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Repeat);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool line = x == 0 || y == 0;
                    bool dot = (x == 0 && y == 0);
                    float a = dot ? 1f : (line ? 0.45f : 0f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, false);
            tex.name = "UITheme_" + key;
            if (AssetResolver != null)
            {
                Texture2D asset = AssetResolver.ResolveTexture(key, tex);
                Object.DestroyImmediate(tex);
                tex = asset;
            }
            TextureCache[key] = tex;
            return tex;
        }

        /// <summary>Açılır liste oku (aşağı bakan ok / chevron).</summary>
        public static Sprite Chevron()
        {
            const string key = "chevron";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 32;
            Vector2 a = new Vector2(8f, 20f);
            Vector2 b = new Vector2(16f, 12f);
            Vector2 c = new Vector2(24f, 20f);
            return PolylineSprite(key, size, 2.2f, a, b, c);
        }

        /// <summary>Onay işareti.</summary>
        public static Sprite Checkmark()
        {
            const string key = "checkmark";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 32;
            Vector2 a = new Vector2(7f, 16f);
            Vector2 b = new Vector2(13f, 10f);
            Vector2 c = new Vector2(25f, 23f);
            return PolylineSprite(key, size, 2.4f, a, b, c);
        }

        /// <summary>Küçük elmas (ayırıcı süslemesi).</summary>
        public static Sprite Diamond()
        {
            const string key = "diamond";
            if (TryGetSprite(key, out Sprite cached)) return cached;

            const int size = 32;
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Abs(x + 0.5f - half) + Mathf.Abs(y + 0.5f - half) - (half - 2f);
                    px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d));
                }
            }
            return Finish(key, tex, px, 0);
        }

        // ---------------------------------------------------------------------
        // Yardımcılar
        // ---------------------------------------------------------------------
        private static bool TryGetSprite(string key, out Sprite sprite)
        {
            if (SpriteCache.TryGetValue(key, out sprite) && sprite != null && sprite.texture != null)
            {
                return true;
            }
            sprite = null;
            return false;
        }

        private static Texture2D NewTexture(int w, int h, TextureWrapMode wrap)
        {
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = wrap,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            return tex;
        }

        private static Sprite Finish(string key, Texture2D tex, Color[] px, int border)
        {
            tex.SetPixels(px);
            tex.Apply(false, false);
            tex.name = "UITheme_" + key;

            if (AssetResolver != null)
            {
                Sprite asset = AssetResolver.ResolveSprite(key, tex, border);
                Object.DestroyImmediate(tex);
                SpriteCache[key] = asset;
                return asset;
            }

            Sprite sprite = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            sprite.name = tex.name;
            sprite.hideFlags = HideFlags.HideAndDontSave;
            SpriteCache[key] = sprite;
            return sprite;
        }

        /// <summary>Yuvarlatılmış dikdörtgen için işaretli mesafe (içeride negatif).</summary>
        private static float RoundedRectDistance(float px, float py, float w, float h, float r)
        {
            float cx = Mathf.Abs(px - w * 0.5f) - (w * 0.5f - r);
            float cy = Mathf.Abs(py - h * 0.5f) - (h * 0.5f - r);
            float ox = Mathf.Max(cx, 0f);
            float oy = Mathf.Max(cy, 0f);
            float outside = Mathf.Sqrt(ox * ox + oy * oy);
            float inside = Mathf.Min(Mathf.Max(cx, cy), 0f);
            return outside + inside - r;
        }

        private static Sprite PolylineSprite(string key, int size, float halfThickness, params Vector2[] points)
        {
            Texture2D tex = NewTexture(size, size, TextureWrapMode.Clamp);
            Color[] px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float best = float.MaxValue;
                    for (int i = 0; i < points.Length - 1; i++)
                    {
                        best = Mathf.Min(best, DistanceToSegment(p, points[i], points[i + 1]));
                    }
                    float a = Mathf.Clamp01(halfThickness + 0.5f - best);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            return Finish(key, tex, px, 0);
        }

        private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
            return Vector2.Distance(p, a + ab * t);
        }
    }
}
