using RTS.Core;
using UnityEngine;

namespace RTS.Resources
{
    /// <summary>
    /// Harita üzerindeki ağaç (Wood), çalı/çiftlik (Food) ve altın madeni (Gold) düğümü (FAZ 3).
    /// Ağ üzerinden PhotonNetwork.Instantiate ile doğmaz; tüm istemcilerde ortak seed ile
    /// ResourceSpawner tarafından deterministik olarak oluşturulur (Kural 5 & Kural 7).
    /// Kalan miktar üzerinde Master Client yetkilidir (Kural 4).
    /// </summary>
    public class ResourceNode : MonoBehaviour
    {
        public const int AmountPerGather = 10;
        public const int WoodAndFoodMaxGathers = 2;
        public const int GoldMaxGathers = 3;

        [Header("Kaynak Ayarları")]
        [SerializeField] private int nodeId;
        [SerializeField] private ResourceType resourceType = ResourceType.Wood;
        [SerializeField] private int maxAmount = 20;
        [SerializeField] private int remainingAmount = 20;
        [SerializeField] private Vector2Int gridCell;
        private SpriteRenderer spriteRenderer;
        private FogState currentFogState = FogState.Hidden;

        public int NodeId => nodeId;
        public ResourceType ResourceType => resourceType;
        public int MaxAmount => maxAmount;
        public int RemainingAmount => remainingAmount;
        public Vector2Int GridCell => gridCell;
        public bool IsDepleted => remainingAmount <= 0;
        public bool IsRevealed => currentFogState != FogState.Hidden;

        public static int GetDefaultAmountForType(ResourceType type)
        {
            return type == ResourceType.Gold
                ? GoldMaxGathers * AmountPerGather
                : WoodAndFoodMaxGathers * AmountPerGather;
        }

        private void Awake()
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
        }

        public void Initialize(int id, ResourceType type, int initialAmount, Vector2Int cell)
        {
            nodeId = id;
            resourceType = type;
            int targetAmount = GetDefaultAmountForType(type);
            maxAmount = targetAmount;
            remainingAmount = targetAmount;
            gridCell = cell;
            if (spriteRenderer == null)
                spriteRenderer = GetComponent<SpriteRenderer>();

            ThemeApplier applier = GetComponent<ThemeApplier>();
            if (applier != null)
            {
                applier.ApplyActiveTheme();
            }

            if (Application.isPlaying)
            {
                FogState state = RTS.Fog.VisibilityService.Instance != null
                    ? RTS.Fog.VisibilityService.Instance.GetCellFogState(cell)
                    : FogState.Hidden;
                SetFogState(state);
            }
        }

        /// <summary>
        /// Savaş Sisi (Fog of War) durumuna göre kaynak düğümünün görünürlüğünü günceller.
        /// Hidden (keşfedilmemiş) hücredeki kaynak düğümleri tamamen gizlenir.
        /// </summary>
        public void SetFogState(FogState state)
        {
            currentFogState = state;
            if (spriteRenderer == null)
                spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
                return;

            switch (state)
            {
                case FogState.Visible:
                    spriteRenderer.enabled = true;
                    spriteRenderer.color = Color.white;
                    break;
                case FogState.Explored:
                    spriteRenderer.enabled = true;
                    spriteRenderer.color = new Color(0.45f, 0.45f, 0.45f, 1f);
                    break;
                default: // FogState.Hidden
                    spriteRenderer.enabled = false;
                    break;
            }
        }

        // ----- İşçi rezervasyonu: bir kaynağı aynı anda yalnızca BİR işçi toplar -----
        // (Birden fazla işçi aynı kaynağa gönderildiğinde kaynak aynı anda işçi sayısı kadar toplanmasın.)
        // Rezervasyon bu client'ta simüle edilen işçiler içindir; client'lar arası çakışmayı Master Client
        // ResourceSpawner.RPC_RequestHarvestOnMaster'da engeller.
        private RTS.Units.WorkerGatherer reservedBy;

        /// <summary>Kaynak, verilen işçiden başka (hâlâ bu kaynağı hedefleyen) bir işçi tarafından toplanıyor mu?</summary>
        public bool IsReservedByOther(RTS.Units.WorkerGatherer worker)
        {
            if (reservedBy == null || reservedBy == worker) return false;
            if (!reservedBy.isActiveAndEnabled || !reservedBy.IsTargetingNode(this))
            {
                reservedBy = null; // işçi öldü / başka işe geçti / bırakma turuna çıktı: rezervasyon düşer
                return false;
            }
            return true;
        }

        /// <summary>Kaynağı işçiye ayırır. Başka bir işçi tarafından toplanıyorsa false döner.</summary>
        public bool TryReserve(RTS.Units.WorkerGatherer worker)
        {
            if (worker == null || IsDepleted || IsReservedByOther(worker)) return false;
            reservedBy = worker;
            return true;
        }

        public void ReleaseReservation(RTS.Units.WorkerGatherer worker)
        {
            if (reservedBy == worker) reservedBy = null;
        }

        /// <summary>
        /// Master Client tarafından onaylanan yeni kalan miktarı günceller.
        /// Miktar sıfırlanırsa GridManager'daki hücre engeli kaldırılır ve obje yok edilir.
        /// </summary>
        public void SetRemainingAmount(int newAmount)
        {
            remainingAmount = Mathf.Max(0, newAmount);

            if (remainingAmount <= 0)
            {
                if (GridManager.Instance != null)
                {
                    GridManager.Instance.SetBlocked(gridCell, false);
                }
                Destroy(gameObject);
            }
        }
    }
}

