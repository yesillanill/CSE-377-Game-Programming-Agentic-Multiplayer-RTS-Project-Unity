using System.Collections.Generic;
using RTS.Core;
using RTS.UI;
using UnityEngine;

namespace RTS.Buildings
{
    /// <summary>
    /// Yanan binanın üzerinde gösterilen alev görseli (yangın felaketi).
    /// Alev sprite'ı aktif temanın paletindeki yangın tile'ından (ThemeData.fireTile) alınır;
    /// birkaç alev footprint üzerine dağıtılır ve titreşerek (flicker) canlandırılır.
    /// </summary>
    public class BuildingFireVisual : MonoBehaviour
    {
        private const int SortingOrderOffset = 6;

        private struct Flame
        {
            public SpriteRenderer Renderer;
            public Vector3 BaseScale;
            public float Phase;
            public float Speed;
        }

        private readonly List<Flame> flames = new List<Flame>();
        private SpriteRenderer glow;
        private bool visible = true;

        public static BuildingFireVisual Create(Building building)
        {
            if (building == null) return null;

            GameObject go = new GameObject("FireVisual");
            go.transform.SetParent(building.transform, false);
            go.transform.localPosition = Vector3.zero;

            BuildingFireVisual visual = go.AddComponent<BuildingFireVisual>();
            visual.Build(building);
            return visual;
        }

        private void Build(Building building)
        {
            SpriteRenderer baseSr = building.MainSpriteRenderer;
            int layerId = baseSr != null ? baseSr.sortingLayerID : SortingLayer.NameToID("Buildings");
            int baseOrder = baseSr != null ? baseSr.sortingOrder : 0;

            ThemeData theme = GameModeController.CurrentTheme;
            Sprite fireSprite = theme != null ? theme.FireSprite : null;
            bool usingFallback = fireSprite == null;
            if (usingFallback)
            {
                fireSprite = UITheme.RadialGlow();
            }

            Vector2 fp = building.Footprint;
            float unit = Mathf.Max(1f, Mathf.Min(fp.x, fp.y));

            // Turuncu zemin parlaması
            glow = CreateRenderer("FireGlow", UITheme.RadialGlow(), layerId, baseOrder + SortingOrderOffset - 1);
            glow.color = new Color(1f, 0.45f, 0.1f, 0.45f);
            FitToHeight(glow, unit * 1.3f);

            // Alevler: ortada büyük, iki yanda daha küçük
            Vector2[] offsets =
            {
                new Vector2(0f, 0.05f),
                new Vector2(-0.28f, -0.18f),
                new Vector2(0.28f, -0.12f)
            };
            float[] heights = { 0.62f, 0.42f, 0.46f };

            for (int i = 0; i < offsets.Length; i++)
            {
                SpriteRenderer sr = CreateRenderer($"Flame_{i}", fireSprite, layerId, baseOrder + SortingOrderOffset + i);
                sr.color = usingFallback ? new Color(1f, 0.5f, 0.1f, 0.95f) : Color.white;
                sr.transform.localPosition = new Vector3(offsets[i].x * fp.x, offsets[i].y * fp.y, 0f);
                FitToHeight(sr, unit * heights[i]);

                flames.Add(new Flame
                {
                    Renderer = sr,
                    BaseScale = sr.transform.localScale,
                    Phase = Random.Range(0f, Mathf.PI * 2f),
                    Speed = Random.Range(7f, 11f)
                });
            }
        }

        private SpriteRenderer CreateRenderer(string name, Sprite sprite, int layerId, int order)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, false);
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerID = layerId;
            sr.sortingOrder = order;
            return sr;
        }

        private static void FitToHeight(SpriteRenderer sr, float worldHeight)
        {
            if (sr == null || sr.sprite == null) return;
            float h = Mathf.Max(0.01f, sr.sprite.bounds.size.y);
            float s = worldHeight / h;
            sr.transform.localScale = new Vector3(s, s, 1f);
        }

        public void SetVisible(bool isVisible)
        {
            visible = isVisible;
            if (glow != null) glow.enabled = isVisible;
            for (int i = 0; i < flames.Count; i++)
            {
                if (flames[i].Renderer != null) flames[i].Renderer.enabled = isVisible;
            }
        }

        private void Update()
        {
            if (!visible) return;

            float t = Time.time;
            for (int i = 0; i < flames.Count; i++)
            {
                Flame f = flames[i];
                if (f.Renderer == null) continue;

                float wave = Mathf.Sin(t * f.Speed + f.Phase);
                float wave2 = Mathf.Sin(t * f.Speed * 1.7f + f.Phase * 0.5f);
                f.Renderer.transform.localScale = new Vector3(
                    f.BaseScale.x * (1f + 0.06f * wave2),
                    f.BaseScale.y * (1f + 0.12f * wave),
                    1f);

                Color c = f.Renderer.color;
                c.a = 0.82f + 0.18f * (0.5f + 0.5f * wave2);
                f.Renderer.color = c;
            }

            if (glow != null)
            {
                Color gc = glow.color;
                gc.a = 0.35f + 0.12f * Mathf.Sin(t * 5f);
                glow.color = gc;
            }
        }
    }
}
