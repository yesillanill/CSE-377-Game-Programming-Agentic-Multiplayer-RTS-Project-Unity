using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RTS.UI
{
    public enum UIButtonStyle
    {
        Primary,
        Secondary,
        Ghost,
        Danger,
        Success
    }

    /// <summary>
    /// Mevcut uGUI / TextMeshPro bileşenlerini <see cref="UITheme"/> paletine göre yeniden stillendiren
    /// ve kart, ayırıcı, etiket gibi ortak yapı taşlarını oluşturan yardımcı metotlar.
    /// Tüm metotlar idempotenttir: aynı obje üzerinde tekrar çağrıldığında yeni kopya oluşturmaz.
    /// </summary>
    public static class UIStyler
    {
        public const int RadiusSmall = 6;
        public const int RadiusMedium = 10;
        public const int RadiusLarge = 16;

        private static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        // =====================================================================
        // RectTransform yardımcıları
        // =====================================================================
        public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            if (rt == null) return null;
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        /// <summary>Ebeveynin üst-ortasına göre (yukarıdan aşağı) yerleştirir. y: üst kenardan uzaklık.</summary>
        public static RectTransform PlaceTop(RectTransform rt, float y, Vector2 size, float x = 0f)
        {
            return Place(rt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(x, -y), size);
        }

        public static RectTransform Stretch(RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            if (rt == null) return null;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = Center;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        public static RectTransform EnsureRect(Transform parent, string name)
        {
            Transform t = parent.Find(name);
            if (t == null)
            {
                GameObject go = new GameObject(name, typeof(RectTransform));
                go.layer = parent.gameObject.layer;
                t = go.transform;
                t.SetParent(parent, false);
            }
            return (RectTransform)t;
        }

        public static T GetOrAdd<T>(GameObject go) where T : Component
        {
            T c = go.GetComponent<T>();
            if (c == null) c = go.AddComponent<T>();
            return c;
        }

        public static Transform FindDeep(Transform parent, string targetName)
        {
            if (parent == null) return null;
            if (parent.name == targetName) return parent;
            for (int i = 0; i < parent.childCount; i++)
            {
                Transform found = FindDeep(parent.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Objeyi, dünya konumunu korumadan yeni ebeveyne taşır.</summary>
        public static RectTransform Reparent(Transform child, Transform newParent)
        {
            if (child == null) return null;
            child.SetParent(newParent, false);
            child.localScale = Vector3.one;
            return child as RectTransform;
        }

        // =====================================================================
        // Image / Text oluşturucular
        // =====================================================================
        public static void SetSprite(Image img, Sprite sprite)
        {
            if (img == null) return;
            img.sprite = sprite;
            img.overrideSprite = null;
            img.type = sprite != null && sprite.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            img.pixelsPerUnitMultiplier = 1f;
            img.fillCenter = true;
        }

        public static Image EnsureImage(Transform parent, string name, Sprite sprite, Color color, bool raycast = false)
        {
            RectTransform rt = EnsureRect(parent, name);
            Image img = GetOrAdd<Image>(rt.gameObject);
            SetSprite(img, sprite);
            img.color = color;
            img.raycastTarget = raycast;
            return img;
        }

        public static TextMeshProUGUI EnsureText(Transform parent, string name, string text, float size, Color color,
            FontStyles style = FontStyles.Normal, TextAlignmentOptions align = TextAlignmentOptions.Center,
            TMP_FontAsset font = null, float spacing = 0f)
        {
            RectTransform rt = EnsureRect(parent, name);
            TextMeshProUGUI tmp = GetOrAdd<TextMeshProUGUI>(rt.gameObject);
            if (font != null) tmp.font = font;
            tmp.text = text;
            StyleText(tmp, size, color, style, spacing);
            tmp.alignment = align;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Truncate;
            return tmp;
        }

        public static void StyleText(TMP_Text t, float size, Color color, FontStyles style = FontStyles.Normal, float spacing = 0f)
        {
            if (t == null) return;
            t.enableAutoSizing = false;
            t.fontSize = size;
            t.color = color;
            t.enableVertexGradient = false;
            t.fontStyle = style;
            t.characterSpacing = spacing;
            t.raycastTarget = false;
        }

        private static readonly Dictionary<Material, Material> ShadowMaterials = new Dictionary<Material, Material>();

        public static void ClearCache()
        {
            ShadowMaterials.Clear();
        }

        /// <summary>TMP metnine yumuşak bir alt gölge (underlay) ekler. Malzeme font başına paylaşılır.</summary>
        public static void AddTextShadow(TMP_Text t)
        {
            if (t == null) return;
            Material baseMat = t.font != null ? t.font.material : t.fontSharedMaterial;
            if (baseMat == null) return;

            if (!ShadowMaterials.TryGetValue(baseMat, out Material mat) || mat == null)
            {
                mat = new Material(baseMat)
                {
                    name = baseMat.name + " UI Shadow"
                };
                mat.EnableKeyword("UNDERLAY_ON");
                mat.SetColor("_UnderlayColor", new Color(0f, 0f, 0f, 0.65f));
                mat.SetFloat("_UnderlayOffsetX", 0f);
                mat.SetFloat("_UnderlayOffsetY", -0.7f);
                mat.SetFloat("_UnderlayDilate", 0.15f);
                mat.SetFloat("_UnderlaySoftness", 0.45f);

                if (UITheme.AssetResolver != null)
                {
                    mat = UITheme.AssetResolver.ResolveMaterial(mat.name.Replace(' ', '_'), mat);
                }
                else
                {
                    mat.hideFlags = HideFlags.DontSave;
                }
                ShadowMaterials[baseMat] = mat;
            }

            t.fontSharedMaterial = mat;
        }

        /// <summary>Başlık metinleri için üstten alta açıklaşan altın/vurgu gradyanı.</summary>
        public static void ApplyHeadingGradient(TMP_Text t, Color accent)
        {
            if (t == null) return;
            Color top = UITheme.Lighten(accent, 0.65f);
            t.color = Color.white;
            t.enableVertexGradient = true;
            t.colorGradient = new VertexGradient(top, top, accent, accent);
        }

        /// <summary>Küçük, büyük harfli, harf aralıklı bölüm etiketi (ör. "PLAYER NAME").</summary>
        public static TextMeshProUGUI CreateSectionLabel(Transform parent, string name, string text, TMP_FontAsset font)
        {
            TextMeshProUGUI t = EnsureText(parent, name, text, 15f, UITheme.TextMuted,
                FontStyles.Bold | FontStyles.UpperCase, TextAlignmentOptions.MidlineLeft, font, 4f);
            return t;
        }

        /// <summary>Ortasında vurgu elması bulunan, iki ucu saydamlaşan yatay ayırıcı.</summary>
        public static RectTransform CreateDivider(Transform parent, string name, float width, bool withDiamond)
        {
            RectTransform root = EnsureRect(parent, name);
            root.sizeDelta = new Vector2(width, 14f);

            Image line = EnsureImage(root, "Line", UITheme.HorizontalFade(), UITheme.WithAlpha(UITheme.Accent, 0.55f));
            Place(line.rectTransform, Center, Center, Vector2.zero, new Vector2(width, 2f));

            if (withDiamond)
            {
                Image diamondBack = EnsureImage(root, "DiamondBack", UITheme.Diamond(), UITheme.BackgroundBottom);
                Place(diamondBack.rectTransform, Center, Center, Vector2.zero, new Vector2(18f, 18f));
                Image diamond = EnsureImage(root, "Diamond", UITheme.Diamond(), UITheme.Accent);
                Place(diamond.rectTransform, Center, Center, Vector2.zero, new Vector2(11f, 11f));
            }
            return root;
        }

        // =====================================================================
        // Kart / Panel
        // =====================================================================

        /// <summary>
        /// Gölgeli ve kenarlıklı bir kart oluşturur.
        /// Kartın içeriği, dönen RectTransform'un altına eklenen objelerdir.
        /// </summary>
        public static RectTransform CreateCard(Transform parent, string name, Vector2 size, Vector2 pos)
        {
            RectTransform root = EnsureRect(parent, name);
            Place(root, Center, Center, pos, size);
            DecorateAsCard(root, true);
            return root;
        }

        /// <summary>Var olan bir RectTransform'a kart zemini, gölgesi ve kenarlığı ekler.</summary>
        public static void DecorateAsCard(RectTransform root, bool blockRaycasts, int radius = RadiusLarge, Color? bodyColor = null)
        {
            // Eski sürümde kartların üstünde bulunan vurgu çizgisi artık kullanılmıyor
            RemoveChild(root, "AccentLine");

            Image shadow = EnsureImage(root, "Shadow", UITheme.SoftShadow(radius, 28), new Color(0f, 0f, 0f, 0.55f));
            Stretch(shadow.rectTransform, -28f, -22f, -28f, -34f);

            Image body = EnsureImage(root, "Body", UITheme.Rounded(radius), bodyColor ?? UITheme.Surface, blockRaycasts);
            Stretch(body.rectTransform);

            Image border = EnsureImage(root, "Border", UITheme.RoundedOutline(radius, 1.5f), UITheme.Border);
            Stretch(border.rectTransform);

            shadow.transform.SetSiblingIndex(0);
            body.transform.SetSiblingIndex(1);
            border.transform.SetSiblingIndex(2);
        }

        /// <summary>Verilen isimdeki doğrudan çocuğu siler (editörde DestroyImmediate, oyunda Destroy).</summary>
        public static void RemoveChild(Transform parent, string name)
        {
            if (parent == null) return;
            Transform t = parent.Find(name);
            if (t == null) return;
            if (Application.isPlaying) Object.Destroy(t.gameObject);
            else Object.DestroyImmediate(t.gameObject);
        }

        /// <summary>
        /// Paneli tam ekran karartma katmanına dönüştürür ve mevcut çocuklarının arkasına bir kart yerleştirir.
        /// (Duraklat, Ayarlar ve Maç Sonucu pencereleri için.)
        /// </summary>
        public static RectTransform MakeModal(RectTransform panel, Vector2 cardSize)
        {
            if (panel == null) return null;
            Image img = GetOrAdd<Image>(panel.gameObject);
            SetSprite(img, null);
            img.color = UITheme.Overlay;
            img.raycastTarget = true;
            Stretch(panel);

            RectTransform card = CreateCard(panel, "Card", cardSize, Vector2.zero);
            card.SetAsFirstSibling();
            return card;
        }

        // =====================================================================
        // Butonlar
        // =====================================================================
        public static void StyleButton(Button b, UIButtonStyle style, float fontSize = 24f, int radius = RadiusMedium, bool upperCase = true)
        {
            if (b == null) return;

            Image img = b.targetGraphic as Image;
            if (img == null) img = b.GetComponent<Image>();
            if (img == null)
            {
                img = b.gameObject.AddComponent<Image>();
            }
            b.targetGraphic = img;
            SetSprite(img, UITheme.Rounded(radius));
            img.color = Color.white;
            img.raycastTarget = true;

            GetButtonPalette(style, out Color fill, out Color textColor, out Color border, out Color borderHover, out Color hoverFill);

            b.transition = Selectable.Transition.ColorTint;
            b.colors = MakeColors(fill, hoverFill);

            Image borderImg = EnsureImage(b.transform, "Border", UITheme.RoundedOutline(radius, 1.5f), border);
            Stretch(borderImg.rectTransform);
            borderImg.transform.SetAsFirstSibling();

            // Üst kenarda ince bir parlama çizgisi (dolu butonlarda derinlik hissi verir)
            if (style == UIButtonStyle.Primary || style == UIButtonStyle.Success)
            {
                Image shine = EnsureImage(b.transform, "Shine", UITheme.HorizontalFade(), new Color(1f, 1f, 1f, 0.45f));
                RectTransform srt = shine.rectTransform;
                srt.anchorMin = new Vector2(0f, 1f);
                srt.anchorMax = new Vector2(1f, 1f);
                srt.pivot = new Vector2(0.5f, 1f);
                srt.offsetMin = new Vector2(radius, -2.5f);
                srt.offsetMax = new Vector2(-radius, -1f);
                shine.transform.SetSiblingIndex(1);
            }

            TMP_Text label = b.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                FontStyles fs = FontStyles.Bold;
                if (upperCase) fs |= FontStyles.UpperCase;
                StyleText(label, fontSize, textColor, fs, upperCase ? 3f : 0f);
                label.alignment = TextAlignmentOptions.Center;
                label.transform.SetAsLastSibling();
            }

            UIHoverFx fx = GetOrAdd<UIHoverFx>(b.gameObject);
            fx.Configure(borderImg, border, borderHover, label);
        }

        private static void GetButtonPalette(UIButtonStyle style, out Color fill, out Color text, out Color border,
            out Color borderHover, out Color hoverFill)
        {
            switch (style)
            {
                case UIButtonStyle.Primary:
                    fill = UITheme.Accent;
                    text = UITheme.OnAccent;
                    border = UITheme.WithAlpha(UITheme.Lighten(UITheme.Accent, 0.35f), 0.9f);
                    borderHover = Color.white;
                    hoverFill = UITheme.Lighten(UITheme.Accent, 0.18f);
                    break;
                case UIButtonStyle.Success:
                    fill = UITheme.Success;
                    text = Color.white;
                    border = UITheme.WithAlpha(UITheme.Lighten(UITheme.Success, 0.3f), 0.9f);
                    borderHover = Color.white;
                    hoverFill = UITheme.Lighten(UITheme.Success, 0.15f);
                    break;
                case UIButtonStyle.Danger:
                    fill = UITheme.Hex("3A1E22");
                    text = UITheme.Hex("F4BEB8");
                    border = UITheme.WithAlpha(UITheme.Danger, 0.65f);
                    borderHover = UITheme.Lighten(UITheme.Danger, 0.3f);
                    hoverFill = UITheme.Hex("4E2429");
                    break;
                case UIButtonStyle.Ghost:
                    fill = new Color(1f, 1f, 1f, 0f);
                    text = UITheme.TextSecondary;
                    border = UITheme.Border;
                    borderHover = UITheme.Accent;
                    hoverFill = new Color(1f, 1f, 1f, 0.06f);
                    break;
                default: // Secondary
                    fill = UITheme.SurfaceRaised;
                    text = UITheme.TextPrimary;
                    border = UITheme.BorderStrong;
                    borderHover = UITheme.Accent;
                    hoverFill = UITheme.Lighten(UITheme.SurfaceRaised, 0.08f);
                    break;
            }
        }

        public static ColorBlock MakeColors(Color normal, Color highlighted)
        {
            ColorBlock cb = ColorBlock.defaultColorBlock;
            cb.normalColor = normal;
            cb.highlightedColor = highlighted;
            cb.pressedColor = normal.a < 0.01f
                ? new Color(1f, 1f, 1f, 0.1f)
                : UITheme.Darken(normal, 0.18f);
            // Tıklandıktan sonra butonun "seçili" renkte takılı kalmaması için normal ile aynı
            cb.selectedColor = normal;
            cb.disabledColor = new Color(normal.r * 0.55f, normal.g * 0.55f, normal.b * 0.55f, normal.a * 0.55f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            return cb;
        }

        // =====================================================================
        // Input / Dropdown / Scrollbar / Slider
        // =====================================================================
        public static void StyleInput(TMP_InputField f, float fontSize = 22f)
        {
            if (f == null) return;

            Image bg = f.targetGraphic as Image;
            if (bg == null) bg = f.GetComponent<Image>();
            if (bg != null)
            {
                SetSprite(bg, UITheme.Rounded(RadiusMedium - 2));
                bg.color = Color.white;
                f.targetGraphic = bg;
            }

            f.transition = Selectable.Transition.ColorTint;
            ColorBlock cb = MakeColors(UITheme.SurfaceSunken, UITheme.Lighten(UITheme.SurfaceSunken, 0.05f));
            cb.selectedColor = UITheme.Lighten(UITheme.SurfaceSunken, 0.07f);
            f.colors = cb;

            Image border = EnsureImage(f.transform, "Border", UITheme.RoundedOutline(RadiusMedium - 2, 1.5f), UITheme.Border);
            Stretch(border.rectTransform);
            border.transform.SetAsFirstSibling();

            GetOrAdd<UIInputFocusFx>(f.gameObject).Configure(border, UITheme.Border, UITheme.Accent);

            if (f.textViewport != null) Stretch(f.textViewport, 16f, 4f, 16f, 4f);

            if (f.textComponent != null)
            {
                StyleText(f.textComponent, fontSize, UITheme.TextPrimary);
                f.textComponent.alignment = TextAlignmentOptions.MidlineLeft;
            }

            if (f.placeholder is TMP_Text ph)
            {
                StyleText(ph, fontSize, UITheme.TextMuted, FontStyles.Italic);
                ph.alignment = TextAlignmentOptions.MidlineLeft;
            }

            f.customCaretColor = true;
            f.caretColor = UITheme.Accent;
            f.caretWidth = 2;
            f.selectionColor = UITheme.WithAlpha(UITheme.Accent, 0.35f);
        }

        public static void StyleDropdown(TMP_Dropdown d, float fontSize = 20f, float itemHeight = 40f)
        {
            if (d == null) return;

            Image bg = d.targetGraphic as Image;
            if (bg == null) bg = d.GetComponent<Image>();
            if (bg != null)
            {
                SetSprite(bg, UITheme.Rounded(RadiusMedium - 2));
                bg.color = Color.white;
                d.targetGraphic = bg;
            }

            d.transition = Selectable.Transition.ColorTint;
            d.colors = MakeColors(UITheme.SurfaceRaised, UITheme.Lighten(UITheme.SurfaceRaised, 0.08f));

            Image border = EnsureImage(d.transform, "Border", UITheme.RoundedOutline(RadiusMedium - 2, 1.5f), UITheme.BorderStrong);
            Stretch(border.rectTransform);
            border.transform.SetAsFirstSibling();

            UIHoverFx fx = GetOrAdd<UIHoverFx>(d.gameObject);
            fx.Configure(border, UITheme.BorderStrong, UITheme.Accent, null, 1.0f);

            if (d.captionText != null)
            {
                StyleText(d.captionText, fontSize, UITheme.TextPrimary, FontStyles.Bold);
                d.captionText.alignment = TextAlignmentOptions.MidlineLeft;
                d.captionText.textWrappingMode = TextWrappingModes.NoWrap;
                d.captionText.overflowMode = TextOverflowModes.Truncate;
                Stretch(d.captionText.rectTransform, 16f, 0f, 40f, 0f);
            }

            Transform arrowTr = d.transform.Find("Arrow");
            if (arrowTr != null)
            {
                Image arrow = arrowTr.GetComponent<Image>();
                if (arrow != null)
                {
                    SetSprite(arrow, UITheme.Chevron());
                    arrow.color = UITheme.Accent;
                    arrow.preserveAspect = true;
                    arrow.raycastTarget = false;
                    Place(arrow.rectTransform, new Vector2(1f, 0.5f), Center, new Vector2(-22f, 0f), new Vector2(18f, 18f));
                }
            }

            RectTransform tpl = d.template;
            if (tpl == null) return;

            Image tImg = tpl.GetComponent<Image>();
            if (tImg != null)
            {
                SetSprite(tImg, UITheme.Rounded(RadiusMedium - 2));
                tImg.color = UITheme.WithAlpha(UITheme.SurfaceRaised, 1f);
            }

            Image tBorder = EnsureImage(tpl, "Border", UITheme.RoundedOutline(RadiusMedium - 2, 1.5f), UITheme.BorderStrong);
            Stretch(tBorder.rectTransform);
            tBorder.transform.SetAsLastSibling();

            tpl.anchorMin = new Vector2(0f, 0f);
            tpl.anchorMax = new Vector2(1f, 0f);
            tpl.pivot = new Vector2(0.5f, 1f);
            tpl.anchoredPosition = new Vector2(0f, -6f);
            tpl.sizeDelta = new Vector2(0f, itemHeight * 5f + 8f);

            ScrollRect sr = tpl.GetComponent<ScrollRect>();
            if (sr != null)
            {
                sr.movementType = ScrollRect.MovementType.Clamped;
                sr.scrollSensitivity = 20f;
                sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
                sr.verticalScrollbarSpacing = 2f;
                if (sr.verticalScrollbar != null) StyleScrollbar(sr.verticalScrollbar, 6f);
                if (sr.viewport != null)
                {
                    Image vpImg = sr.viewport.GetComponent<Image>();
                    if (vpImg != null) SetSprite(vpImg, UITheme.Rounded(RadiusMedium - 2));
                }
            }

            Toggle item = d.itemText != null ? d.itemText.GetComponentInParent<Toggle>(true) : tpl.GetComponentInChildren<Toggle>(true);
            if (item == null) return;

            RectTransform irt = (RectTransform)item.transform;
            irt.sizeDelta = new Vector2(irt.sizeDelta.x, itemHeight);
            if (irt.parent is RectTransform content)
            {
                content.sizeDelta = new Vector2(content.sizeDelta.x, itemHeight);
            }

            if (item.targetGraphic is Image itemBg)
            {
                SetSprite(itemBg, UITheme.Rounded(RadiusSmall));
                itemBg.color = Color.white;
                Stretch(itemBg.rectTransform, 4f, 2f, 4f, 2f);
            }

            item.transition = Selectable.Transition.ColorTint;
            ColorBlock icb = ColorBlock.defaultColorBlock;
            icb.normalColor = new Color(1f, 1f, 1f, 0f);
            icb.highlightedColor = UITheme.WithAlpha(UITheme.Accent, 0.16f);
            icb.pressedColor = UITheme.WithAlpha(UITheme.Accent, 0.28f);
            icb.selectedColor = UITheme.WithAlpha(UITheme.Accent, 0.10f);
            icb.disabledColor = new Color(1f, 1f, 1f, 0f);
            icb.colorMultiplier = 1f;
            icb.fadeDuration = 0.06f;
            item.colors = icb;

            if (item.graphic is Image check)
            {
                SetSprite(check, UITheme.Checkmark());
                check.color = UITheme.Accent;
                check.preserveAspect = true;
                Place(check.rectTransform, new Vector2(0f, 0.5f), Center, new Vector2(22f, 0f), new Vector2(18f, 18f));
            }

            if (d.itemText != null)
            {
                StyleText(d.itemText, fontSize - 1f, UITheme.TextPrimary);
                d.itemText.alignment = TextAlignmentOptions.MidlineLeft;
                Stretch(d.itemText.rectTransform, 42f, 0f, 12f, 0f);
            }
        }

        public static void StyleScrollbar(Scrollbar sb, float width = 8f)
        {
            if (sb == null) return;

            Image track = sb.GetComponent<Image>();
            if (track != null)
            {
                SetSprite(track, UITheme.Rounded(4));
                track.color = new Color(1f, 1f, 1f, 0.04f);
            }

            RectTransform rt = (RectTransform)sb.transform;
            rt.sizeDelta = new Vector2(width, rt.sizeDelta.y);

            if (sb.handleRect != null)
            {
                if (sb.handleRect.parent is RectTransform sliding && sliding != rt)
                {
                    Stretch(sliding);
                }
                sb.handleRect.offsetMin = Vector2.zero;
                sb.handleRect.offsetMax = Vector2.zero;

                Image h = sb.handleRect.GetComponent<Image>();
                if (h != null)
                {
                    SetSprite(h, UITheme.Rounded(4));
                    h.color = Color.white;
                    sb.targetGraphic = h;
                }

                sb.transition = Selectable.Transition.ColorTint;
                ColorBlock cb = MakeColors(UITheme.BorderStrong, UITheme.TextMuted);
                cb.pressedColor = UITheme.Accent;
                sb.colors = cb;
            }
        }

        public static void StyleBar(Slider s, Color fillColor)
        {
            if (s == null) return;

            s.interactable = false;
            s.transition = Selectable.Transition.None;

            Transform bgTr = s.transform.Find("Background");
            if (bgTr != null)
            {
                Image bg = bgTr.GetComponent<Image>();
                SetSprite(bg, UITheme.Rounded(5));
                if (bg != null) bg.color = UITheme.SurfaceSunken;
                Stretch(bgTr as RectTransform);
            }

            if (s.fillRect != null)
            {
                if (s.fillRect.parent is RectTransform fillArea && fillArea != s.transform)
                {
                    Stretch(fillArea, 2f, 2f, 2f, 2f);
                }
                s.fillRect.offsetMin = Vector2.zero;
                s.fillRect.offsetMax = Vector2.zero;

                Image fill = s.fillRect.GetComponent<Image>();
                SetSprite(fill, UITheme.Rounded(4));
                if (fill != null) fill.color = fillColor;
            }

            if (s.handleRect != null)
            {
                s.handleRect.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Verilen isimde etkileşimli bir Slider bulur, yoksa uGUI'nin varsayılan yapısıyla
        /// (Background / Fill Area / Handle Slide Area) oluşturur.
        /// </summary>
        public static Slider EnsureSlider(Transform parent, string name)
        {
            Transform existing = parent.Find(name);
            if (existing != null)
            {
                Slider found = existing.GetComponent<Slider>();
                if (found != null) return found;
            }

            GameObject go = DefaultControls.CreateSlider(new DefaultControls.Resources());
            go.name = name;
            go.layer = parent.gameObject.layer;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = parent.gameObject.layer;
            }
            go.transform.SetParent(parent, false);
            return go.GetComponent<Slider>();
        }

        /// <summary>Ayarlar ekranı için sürüklenebilir (etkileşimli) kaydırıcı stili: ince ray + yuvarlak tutamaç.</summary>
        public static void StyleSlider(Slider s, Color fillColor, float trackHeight = 8f, float handleSize = 22f)
        {
            if (s == null) return;

            s.interactable = true;
            s.direction = Slider.Direction.LeftToRight;
            s.navigation = new Navigation { mode = Navigation.Mode.None };

            RectTransform root = (RectTransform)s.transform;
            root.sizeDelta = new Vector2(root.sizeDelta.x, handleSize);

            Transform bgTr = s.transform.Find("Background");
            if (bgTr != null)
            {
                RectTransform bgRt = (RectTransform)bgTr;
                bgRt.anchorMin = new Vector2(0f, 0.5f);
                bgRt.anchorMax = new Vector2(1f, 0.5f);
                bgRt.pivot = Center;
                bgRt.anchoredPosition = Vector2.zero;
                bgRt.sizeDelta = new Vector2(0f, trackHeight);

                Image bg = bgTr.GetComponent<Image>();
                if (bg != null)
                {
                    SetSprite(bg, UITheme.Rounded(4));
                    bg.color = UITheme.SurfaceSunken;
                    bg.raycastTarget = true;
                }

                Image bgBorder = EnsureImage(bgTr, "Border", UITheme.RoundedOutline(4, 1.5f), UITheme.Border);
                Stretch(bgBorder.rectTransform);
            }

            if (s.fillRect != null)
            {
                if (s.fillRect.parent is RectTransform fillArea && fillArea != s.transform)
                {
                    fillArea.anchorMin = new Vector2(0f, 0.5f);
                    fillArea.anchorMax = new Vector2(1f, 0.5f);
                    fillArea.pivot = Center;
                    fillArea.anchoredPosition = Vector2.zero;
                    fillArea.sizeDelta = new Vector2(0f, trackHeight);
                }
                s.fillRect.offsetMin = Vector2.zero;
                s.fillRect.offsetMax = Vector2.zero;

                Image fill = s.fillRect.GetComponent<Image>();
                if (fill != null)
                {
                    SetSprite(fill, UITheme.Rounded(4));
                    fill.color = fillColor;
                    fill.raycastTarget = false;
                }
            }

            if (s.handleRect != null)
            {
                s.handleRect.gameObject.SetActive(true);
                if (s.handleRect.parent is RectTransform handleArea && handleArea != s.transform)
                {
                    Stretch(handleArea);
                }
                s.handleRect.sizeDelta = new Vector2(handleSize, 0f);

                Image h = s.handleRect.GetComponent<Image>();
                if (h != null)
                {
                    SetSprite(h, UITheme.Rounded(Mathf.RoundToInt(handleSize * 0.5f)));
                    h.color = Color.white;
                    h.raycastTarget = true;
                    s.targetGraphic = h;
                }

                Image hBorder = EnsureImage(s.handleRect, "Border",
                    UITheme.RoundedOutline(Mathf.RoundToInt(handleSize * 0.5f), 2f), fillColor);
                Stretch(hBorder.rectTransform);

                s.transition = Selectable.Transition.ColorTint;
                ColorBlock cb = MakeColors(UITheme.TextPrimary, Color.white);
                cb.pressedColor = UITheme.Lighten(fillColor, 0.45f);
                s.colors = cb;
            }
        }

        /// <summary>Metnin arkasına, boyutu metne göre ayarlanan yuvarlak bir zemin (bildirim balonu) ekler.</summary>
        public static Image AddTextBackdrop(TMP_Text text, Color color, Vector2 padding)
        {
            if (text == null || text.transform.parent == null) return null;

            Transform parent = text.transform.parent;
            string bgName = text.name + "_Backdrop";
            Image bg = EnsureImage(parent, bgName, UITheme.Rounded(RadiusMedium), color);
            if (bg.transform.GetSiblingIndex() > text.transform.GetSiblingIndex())
            {
                bg.transform.SetSiblingIndex(text.transform.GetSiblingIndex());
            }

            Image bgBorder = EnsureImage(bg.transform, "Border", UITheme.RoundedOutline(RadiusMedium, 1.5f), UITheme.BorderStrong);
            Stretch(bgBorder.rectTransform);

            UITextBackdrop follower = GetOrAdd<UITextBackdrop>(text.gameObject);
            follower.Configure(bg, padding);
            return bg;
        }

        /// <summary>
        /// İşaret kutucuğu (Toggle) oluşturur / günceller: koyu kutu + vurgu renginde onay işareti. Kutu "Box",
        /// işaret "Checkmark" adlı çocuklardır; etiket gerekiyorsa çağıran ayrıca ekler. İdempotenttir.
        /// </summary>
        public static Toggle EnsureCheckbox(Transform parent, string name, float boxSize = 20f)
        {
            RectTransform root = EnsureRect(parent, name);
            Toggle toggle = GetOrAdd<Toggle>(root.gameObject);

            Image box = EnsureImage(root, "Box", UITheme.Rounded(4), UITheme.SurfaceSunken, true);
            Place(box.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), Vector2.zero, new Vector2(boxSize, boxSize));
            Image boxBorder = EnsureImage(box.transform, "Border", UITheme.RoundedOutline(4, 1.5f), UITheme.BorderStrong);
            Stretch(boxBorder.rectTransform);

            Image check = EnsureImage(box.transform, "Checkmark", UITheme.Checkmark(), UITheme.Accent);
            check.preserveAspect = true;
            Stretch(check.rectTransform, 3f, 3f, 3f, 3f);

            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.transition = Selectable.Transition.ColorTint;
            toggle.colors = MakeColors(Color.white, new Color(1.15f, 1.15f, 1.15f, 1f));
            Navigation nav = toggle.navigation;
            nav.mode = Navigation.Mode.None; // tıklamadan sonra seçim vurgusu kalmasın
            toggle.navigation = nav;
            return toggle;
        }

        /// <summary>Bir Button tıklandıktan sonra EventSystem seçimini bırakır (hover rengi takılı kalmasın).</summary>
        public static void ReleaseSelection(GameObject go)
        {
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == go)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }
    }
}
