using System;
using UnityEngine;

namespace RTS.Combat
{
    /// <summary>Havuzdaki mermi türleri (her biri Resources/Projectiles altında hazır bir prefab'dır).</summary>
    public enum ProjectileKind : byte
    {
        /// <summary>Okçu ve Medieval okçu kulesi oku.</summary>
        Arrow = 0,
        /// <summary>Sci-Fi tankının ince roketi (towerDefense_tile251).</summary>
        TankRocket = 1,
        /// <summary>Sci-Fi roket taretinin kalın roketi (towerDefense_tile252).</summary>
        TurretRocket = 2,
        /// <summary>Sci-Fi Sniper'ının (okçu karşılığı) sarı enerji mermisi.</summary>
        Bolt = 3
    }

    /// <summary>
    /// Hazır prefab olarak gelen, ProjectilePool tarafından yeniden kullanılan mermi.
    /// Başlangıç noktasından hedefe (hedef hareket ediyorsa onu takip ederek) uçar, gövdesini uçuş yönüne çevirir,
    /// hedefe ulaşınca isteğe bağlı çarpma geri çağrısını (hasar) çalıştırır, varsa prefab'daki patlama görselini kısa süre
    /// gösterir ve havuza döner. Çalışma zamanında hiçbir alt obje oluşturulmaz.
    /// </summary>
    [DisallowMultipleComponent]
    public class Projectile : MonoBehaviour
    {
        [SerializeField] private ProjectileKind kind = ProjectileKind.Arrow;

        [Header("Prefab'daki Hazır Alt Objeler")]
        [Tooltip("Uçuş yönüne döndürülen gövde (ok / roket sprite'ı).")]
        [SerializeField] private Transform body;
        [Tooltip("Opsiyonel: roket egzoz alevi (uçarken titrer).")]
        [SerializeField] private SpriteRenderer flame;
        [Tooltip("Opsiyonel: çarpma anında kısa süre görünen patlama / şok dalgası.")]
        [SerializeField] private SpriteRenderer impactVisual;

        [Header("Uçuş")]
        [SerializeField, Min(1f)] private float speed = 12f;
        [Tooltip("Sprite'ın ileri yönü için açı ofseti (0 = sprite +X'e bakar, -90 = sprite +Y'ye bakar).")]
        [SerializeField] private float forwardAngleOffset = -90f;
        [Tooltip("Okun yay şeklinde uçması için tepe yüksekliği (dünya birimi, 0 = düz).")]
        [SerializeField, Min(0f)] private float arcHeight = 0f;
        [SerializeField, Min(0.2f)] private float maxLifetime = 3f;

        [Header("Çarpma")]
        [SerializeField, Min(0f)] private float impactDuration = 0.22f;

        private Vector2 groundPos;
        private Vector2 lastTargetPos;
        private Transform homingTarget;
        private Vector2 homingOffset;
        private Action onImpact;
        private float travelled;
        private float lifetime;
        private float impactTimer;
        private bool flying;
        private bool impacting;
        private float flickerSeed;

        private Vector3 flameBaseScale = Vector3.one;
        private Vector3 impactBaseScale = Vector3.one;
        private Color impactBaseColor = Color.white;
        private bool baselineCaptured;

        public ProjectileKind Kind => kind;
        public bool IsBusy => flying || impacting;

        /// <summary>Mermiyi havuza geri veren havuz (yoksa mermi sadece kapatılır).</summary>
        internal ProjectilePool OwnerPool { get; set; }

        private void Awake()
        {
            CaptureBaseline();
        }

        private void CaptureBaseline()
        {
            if (baselineCaptured) return;
            baselineCaptured = true;
            if (flame != null) flameBaseScale = flame.transform.localScale;
            if (impactVisual != null)
            {
                impactBaseScale = impactVisual.transform.localScale;
                impactBaseColor = impactVisual.color;
            }
        }

        /// <summary>
        /// Mermiyi fırlatır. homing verilirse hedefin güncel konumunu takip eder (hedef yok olursa son bilinen konuma gider).
        /// impactCallback hedefe ulaşıldığında bir kez çağrılır (yalnızca saldıranın client'ında hasar uygulamak için).
        /// </summary>
        public void Launch(Vector2 from, Vector2 to, Transform homing, Action impactCallback)
        {
            CaptureBaseline();

            groundPos = from;
            lastTargetPos = to;
            homingTarget = homing;
            homingOffset = homing != null ? to - (Vector2)homing.position : Vector2.zero;
            onImpact = impactCallback;
            travelled = 0f;
            lifetime = 0f;
            impactTimer = 0f;
            flying = true;
            impacting = false;
            flickerSeed = UnityEngine.Random.value * 100f;

            transform.position = new Vector3(from.x, from.y, 0f);
            if (body != null) body.gameObject.SetActive(true);
            if (flame != null) flame.gameObject.SetActive(true);
            if (impactVisual != null) impactVisual.gameObject.SetActive(false);

            Orient(to - from);
            gameObject.SetActive(true);
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            if (impacting)
            {
                TickImpact(dt);
                return;
            }

            if (!flying) return;

            lifetime += dt;
            if (homingTarget != null)
            {
                lastTargetPos = (Vector2)homingTarget.position + homingOffset;
            }

            Vector2 toTarget = lastTargetPos - groundPos;
            float remaining = toTarget.magnitude;
            float step = speed * dt;

            Vector3 previousDisplayed = transform.position;

            if (remaining <= step || lifetime >= maxLifetime)
            {
                groundPos = lastTargetPos;
                transform.position = new Vector3(groundPos.x, groundPos.y, 0f);
                Impact();
                return;
            }

            groundPos += toTarget / remaining * step;
            travelled += step;

            // Yay: kalan mesafeye göre 0-1 ilerleme; tepe noktası yolun ortasında
            float arc = 0f;
            if (arcHeight > 0f)
            {
                float t = travelled / Mathf.Max(0.001f, travelled + remaining - step);
                arc = arcHeight * 4f * t * (1f - t);
            }

            Vector3 displayed = new Vector3(groundPos.x, groundPos.y + arc, 0f);
            transform.position = displayed;
            Orient(displayed - previousDisplayed);

            if (flame != null)
            {
                float flicker = 0.8f + Mathf.PerlinNoise(Time.time * 18f, flickerSeed) * 0.45f;
                flame.transform.localScale = new Vector3(flameBaseScale.x, flameBaseScale.y * flicker, flameBaseScale.z);
            }
        }

        private void Orient(Vector2 direction)
        {
            if (body == null || direction.sqrMagnitude < 0.000001f) return;
            float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + forwardAngleOffset;
            body.rotation = Quaternion.Euler(0f, 0f, angle);
        }

        private void Impact()
        {
            flying = false;
            homingTarget = null;

            Action callback = onImpact;
            onImpact = null;
            if (callback != null)
            {
                try
                {
                    callback();
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }

            if (body != null) body.gameObject.SetActive(false);
            if (flame != null) flame.gameObject.SetActive(false);

            if (impactVisual != null && impactDuration > 0f)
            {
                impacting = true;
                impactTimer = 0f;
                impactVisual.transform.localScale = impactBaseScale * 0.35f;
                impactVisual.color = impactBaseColor;
                impactVisual.gameObject.SetActive(true);
                return;
            }

            Finish();
        }

        private void TickImpact(float dt)
        {
            impactTimer += dt;
            float t = Mathf.Clamp01(impactTimer / Mathf.Max(0.01f, impactDuration));
            if (impactVisual != null)
            {
                impactVisual.transform.localScale = impactBaseScale * Mathf.Lerp(0.35f, 1f, t);
                Color c = impactBaseColor;
                c.a *= 1f - t;
                impactVisual.color = c;
            }

            if (t >= 1f)
            {
                Finish();
            }
        }

        private void Finish()
        {
            impacting = false;
            flying = false;
            onImpact = null;
            homingTarget = null;
            if (impactVisual != null)
            {
                impactVisual.gameObject.SetActive(false);
                impactVisual.transform.localScale = impactBaseScale;
                impactVisual.color = impactBaseColor;
            }

            if (OwnerPool != null)
            {
                OwnerPool.Return(this);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        /// <summary>Editör kurulum aracı (RTSDefenseTowerSetupTools) prefab'ı oluştururken referansları ve ayarları bağlar.</summary>
        public void SetupPrefab(
            ProjectileKind projectileKind,
            Transform bodyTransform,
            SpriteRenderer flameRenderer,
            SpriteRenderer impactRenderer,
            float flightSpeed,
            float spriteForwardAngleOffset,
            float arc,
            float impactSeconds)
        {
            kind = projectileKind;
            body = bodyTransform;
            flame = flameRenderer;
            impactVisual = impactRenderer;
            speed = Mathf.Max(1f, flightSpeed);
            forwardAngleOffset = spriteForwardAngleOffset;
            arcHeight = Mathf.Max(0f, arc);
            impactDuration = Mathf.Max(0f, impactSeconds);
        }
    }
}
