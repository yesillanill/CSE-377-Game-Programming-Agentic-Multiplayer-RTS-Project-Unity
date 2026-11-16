using RTS.Core;
using RTS.Units;
using UnityEngine;

namespace RTS.Farming
{
    /// <summary>
    /// Haritadaki tek bir tarla hücresi (1x1).
    /// Zemin görseli komşu tarlalara göre FarmManager tarafından seçilir (yan yana tarlalar birleşik görünür);
    /// üzerindeki buğdayın büyüme aşaması ekim zamanından (PhotonNetwork.Time) her client'ta yerel olarak hesaplanır,
    /// böylece büyüme için ağ mesajı gerekmez. Tarlalar yürünebilir zemindir, birimler üzerinden geçebilir.
    /// </summary>
    public class FarmPlot : MonoBehaviour
    {
        private const string SortingLayer = "Ground";
        private const int SoilSortingOrder = 5;
        private const int CropSortingOrder = 6;

        private SpriteRenderer soilRenderer;
        private SpriteRenderer cropRenderer;
        private Sprite[] growthStages;
        private int shownStage = int.MinValue;

        // Rakip tarlaları Savaş Sisi'ne göre gizle (kendi tarlalarımız her zaman çizilir; sis katmanı zaten üstünü örter)
        private bool seenByLocalPlayer;
        private float fogCheckTimer;

        // Bu tarlada çalışmak üzere yola çıkmış yerel işçi (yalnızca sahibin client'ında anlamlıdır)
        private WorkerGatherer reservedBy;

        public Vector2Int Cell { get; private set; }
        public int OwnerId { get; private set; }
        public bool IsPlanted { get; private set; }
        public double PlantTime { get; private set; }

        public bool IsMine => OwnerId == RTS.Resources.ResourceManager.LocalPlayerActorNumber;
        /// <summary>Bu client tarlayı işler mi (ekim / hasat)? Çok oyunculu: IsMine; VsAI: bot tarlaları da.</summary>
        public bool HasAuthority => IsMine || RTS.Core.TeamContext.IsBotTeam(OwnerId);
        public bool IsEmpty => !IsPlanted;
        public bool IsRipe => IsPlanted && Growth01 >= 1f;
        public bool IsGrowing => IsPlanted && Growth01 < 1f;

        /// <summary>Buğdayın büyüme oranı (0 = yeni ekildi, 1 = hasada hazır). Ekili değilse 0.</summary>
        public float Growth01
        {
            get
            {
                if (!IsPlanted) return 0f;
                float duration = Mathf.Max(1f, FarmManager.GrowSeconds);
                double elapsed = FarmManager.NetworkTime - PlantTime;
                if (elapsed <= 0d) return 0f;
                return Mathf.Clamp01((float)(elapsed / duration));
            }
        }

        /// <summary>Hasada kalan süre (saniye). Ekili değilse 0.</summary>
        public float SecondsUntilRipe => IsPlanted ? Mathf.Max(0f, (1f - Growth01) * FarmManager.GrowSeconds) : 0f;

        public void Initialize(int ownerId, Vector2Int cell, Sprite[] wheatStages)
        {
            OwnerId = ownerId;
            Cell = cell;
            growthStages = wheatStages;

            soilRenderer = CreateRenderer("Soil", SoilSortingOrder);
            cropRenderer = CreateRenderer("Wheat", CropSortingOrder);
            cropRenderer.enabled = false;

            seenByLocalPlayer = IsMine;
            ApplyFogVisibility(force: true);
        }

        private SpriteRenderer CreateRenderer(string childName, int order)
        {
            GameObject go = new GameObject(childName);
            go.transform.SetParent(transform, false);
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sortingLayerName = SortingLayer;
            sr.sortingOrder = order;
            return sr;
        }

        /// <summary>FarmManager'ın komşuluğa göre seçtiği zemin sprite'ını uygular (sprite 1 hücreyi kaplayacak şekilde ölçeklenir).</summary>
        public void SetSoilSprite(Sprite sprite, Color fallbackTint)
        {
            if (soilRenderer == null) return;

            if (sprite != null)
            {
                soilRenderer.sprite = sprite;
                soilRenderer.color = Color.white;
            }
            else
            {
                soilRenderer.sprite = FarmManager.GetFallbackSquareSprite();
                soilRenderer.color = fallbackTint;
            }
            FitToCell(soilRenderer, 1f);
        }

        /// <summary>Ekim / hasat durumunu uygular (ağdan gelen RPC veya yerel işlem).</summary>
        public void ApplyState(bool planted, double plantTime)
        {
            IsPlanted = planted;
            PlantTime = plantTime;
            shownStage = int.MinValue;
            RefreshCropVisual();
        }

        // ----- İşçi rezervasyonu (aynı tarlaya iki işçi gitmesin) -----

        public bool IsReservedByOther(WorkerGatherer worker)
        {
            if (reservedBy == null || reservedBy == worker) return false;
            if (!reservedBy.isActiveAndEnabled || !reservedBy.IsTargetingFarm(this))
            {
                reservedBy = null;
                return false;
            }
            return true;
        }

        public void Reserve(WorkerGatherer worker)
        {
            reservedBy = worker;
        }

        public void ReleaseReservation(WorkerGatherer worker)
        {
            if (reservedBy == worker) reservedBy = null;
        }

        private void Update()
        {
            RefreshCropVisual();

            if (!IsMine)
            {
                fogCheckTimer -= Time.deltaTime;
                if (fogCheckTimer <= 0f)
                {
                    fogCheckTimer = 0.25f;
                    ApplyFogVisibility(force: false);
                }
            }
        }

        private void RefreshCropVisual()
        {
            if (cropRenderer == null) return;

            int stage = -1;
            if (IsPlanted)
            {
                int count = growthStages != null ? growthStages.Length : 0;
                if (count <= 1)
                {
                    stage = 0;
                }
                else
                {
                    float g = Growth01;
                    // Olgunlaşmadan önceki aşamalar büyüme süresine eşit dağılır, son sprite yalnızca hasada hazırken görünür
                    stage = g >= 1f ? count - 1 : Mathf.Min(count - 2, Mathf.FloorToInt(g * (count - 1)));
                }
            }

            if (stage == shownStage) return;
            shownStage = stage;

            if (stage < 0)
            {
                cropRenderer.enabled = false;
                return;
            }

            Sprite s = growthStages != null && stage < growthStages.Length ? growthStages[stage] : null;
            if (s != null)
            {
                cropRenderer.sprite = s;
                cropRenderer.color = Color.white;
                FitToCell(cropRenderer, 1f);
            }
            else
            {
                // Görsel yoksa yeşilden altına dönen küçük kare
                cropRenderer.sprite = FarmManager.GetFallbackSquareSprite();
                float g = Growth01;
                cropRenderer.color = Color.Lerp(new Color(0.35f, 0.75f, 0.3f), new Color(0.95f, 0.75f, 0.25f), g);
                FitToCell(cropRenderer, 0.3f + 0.4f * g);
            }

            cropRenderer.enabled = soilRenderer == null || soilRenderer.enabled;
        }

        private static void FitToCell(SpriteRenderer sr, float cellFraction)
        {
            if (sr == null || sr.sprite == null) return;
            Vector2 size = sr.sprite.bounds.size;
            if (size.x <= 0.0001f || size.y <= 0.0001f) return;
            sr.transform.localScale = new Vector3(cellFraction / size.x, cellFraction / size.y, 1f);
        }

        /// <summary>
        /// Rakip tarlası yalnızca yerel oyuncu o hücreyi en az bir kez gördükten sonra çizilir
        /// (aksi halde keşfedilmiş ama şu an görülmeyen bölgede yeni açılan tarlalar ele verirdi).
        /// </summary>
        private void ApplyFogVisibility(bool force)
        {
            if (!seenByLocalPlayer)
            {
                RTS.Fog.VisibilityService vs = RTS.Fog.VisibilityService.Instance;
                if (vs == null || vs.IsCellVisible(Cell))
                {
                    seenByLocalPlayer = true;
                }
            }

            bool show = seenByLocalPlayer;
            if (soilRenderer != null && (force || soilRenderer.enabled != show)) soilRenderer.enabled = show;
            if (cropRenderer != null)
            {
                if (!show) cropRenderer.enabled = false;
                else if (force || !cropRenderer.enabled) cropRenderer.enabled = shownStage >= 0;
            }
        }
    }
}
