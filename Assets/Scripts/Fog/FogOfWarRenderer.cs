using RTS.Core;
using UnityEngine;

namespace RTS.Fog
{
    /// <summary>
    /// Hücre başına 1 piksellik Texture2D (ve harita dışı alanları tamamen kapatan siyah çerçeve) üreterek
    /// FogOfWar sorting layer'ında Savaş Sisi (Hidden = tam siyah, Explored = yarı saydam, Visible = şeffaf) çizen bileşen (FAZ 6).
    /// </summary>
    [RequireComponent(typeof(SpriteRenderer))]
    public class FogOfWarRenderer : MonoBehaviour
    {
        private const int BorderPaddingCells = 24;

        [Header("Görünüm Renkleri")]
        [SerializeField] private Color hiddenColor = new Color(0f, 0f, 0f, 1.0f);
        [SerializeField] private Color exploredColor = new Color(0f, 0f, 0f, 0.65f);
        [SerializeField] private Color visibleColor = new Color(0f, 0f, 0f, 0f);

        private SpriteRenderer spriteRenderer;
        private Texture2D fogTexture;
        private Color32[] pixelBuffer;
        private Vector2Int currentMapSize;

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
            ApplyTopSortingLayer();
        }

        private void ApplyTopSortingLayer()
        {
            if (spriteRenderer == null) return;

            if (SortingLayer.NameToID("FogOfWar") != 0)
            {
                spriteRenderer.sortingLayerName = "FogOfWar";
            }
            else if (SortingLayer.NameToID("UI-World") != 0)
            {
                spriteRenderer.sortingLayerName = "UI-World";
            }
            spriteRenderer.sortingOrder = 500;
        }

        private void OnEnable()
        {
            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated -= RefreshFogTexture;
                VisibilityService.Instance.OnVisibilityUpdated += RefreshFogTexture;
            }
        }

        private void Start()
        {
            ApplyTopSortingLayer();
            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated -= RefreshFogTexture;
                VisibilityService.Instance.OnVisibilityUpdated += RefreshFogTexture;
                RefreshFogTexture();
            }
        }

        private void OnDisable()
        {
            if (VisibilityService.Instance != null)
            {
                VisibilityService.Instance.OnVisibilityUpdated -= RefreshFogTexture;
            }
        }

        private void EnsureTextureInitialized(Vector2Int mapSize)
        {
            if (fogTexture != null && currentMapSize == mapSize)
                return;

            currentMapSize = mapSize;
            int texWidth = mapSize.x + BorderPaddingCells * 2;
            int texHeight = mapSize.y + BorderPaddingCells * 2;

            fogTexture = new Texture2D(texWidth, texHeight, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };

            pixelBuffer = new Color32[texWidth * texHeight];

            // 1 piksel = 1 dünya birimi (pixelsPerUnit = 1f), merkez pivot (0.5, 0.5)
            Sprite fogSprite = Sprite.Create(
                fogTexture,
                new Rect(0, 0, texWidth, texHeight),
                new Vector2(0.5f, 0.5f),
                1.0f);

            spriteRenderer.sprite = fogSprite;
            transform.position = new Vector3(mapSize.x * 0.5f, mapSize.y * 0.5f, 0f);
            transform.localScale = Vector3.one;
        }

        public void RefreshFogTexture()
        {
            VisibilityService service = VisibilityService.Instance;
            if (service == null) return;

            Vector2Int mapSize = service.GridSize;
            if (mapSize.x <= 0 || mapSize.y <= 0) return;

            ApplyTopSortingLayer();
            EnsureTextureInitialized(mapSize);

            int texWidth = mapSize.x + BorderPaddingCells * 2;
            int texHeight = mapSize.y + BorderPaddingCells * 2;

            Color32 cHidden = new Color32(0, 0, 0, 255);
            Color32 cExplored = exploredColor;
            cExplored.a = (byte)Mathf.Clamp(Mathf.RoundToInt(exploredColor.a * 255f), 140, 220);
            Color32 cVisible = visibleColor;

            // Önce tüm çerçeveyi ve haritayı tam opak siyah ile doldur (oyun alanı dışı dahil)
            for (int i = 0; i < pixelBuffer.Length; i++)
            {
                pixelBuffer[i] = cHidden;
            }

            // Oynanabilir alan [0..mapSize.x-1, 0..mapSize.y-1] hücrelerini güncelle
            for (int y = 0; y < mapSize.y; y++)
            {
                int rowOffset = (y + BorderPaddingCells) * texWidth;
                for (int x = 0; x < mapSize.x; x++)
                {
                    FogState state = service.GetCellFogState(new Vector2Int(x, y));
                    int idx = rowOffset + (x + BorderPaddingCells);
                    switch (state)
                    {
                        case FogState.Visible:
                            pixelBuffer[idx] = cVisible;
                            break;
                        case FogState.Explored:
                            pixelBuffer[idx] = cExplored;
                            break;
                        default:
                            pixelBuffer[idx] = cHidden;
                            break;
                    }
                }
            }

            fogTexture.SetPixels32(pixelBuffer);
            fogTexture.Apply(false);
        }
    }
}
