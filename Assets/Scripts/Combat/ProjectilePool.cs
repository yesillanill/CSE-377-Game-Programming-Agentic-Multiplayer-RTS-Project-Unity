using System;
using System.Collections.Generic;
using UnityEngine;

namespace RTS.Combat
{
    /// <summary>
    /// Ok ve roket mermilerinin havuzu. Game sahnesinde yalnızca prefab referanslarını tutan boş bir obje olarak bulunur
    /// (RTSDefenseTowerSetupTools kurar). Mermiler sahneye önceden konmaz: bir türden boşta mermi yoksa ilk atışta
    /// prefab'dan çalışma zamanında oluşturulur, uçuşu bitince kapatılıp sonraki atışlarda yeniden kullanılır.
    /// Mermiler yalnızca görseldir; hasarı, saldıranın client'ında çarpma geri çağrısı uygular.
    /// </summary>
    [DisallowMultipleComponent]
    public class ProjectilePool : MonoBehaviour
    {
        /// <summary>Prefab'ların Resources altındaki klasörü (sahnede havuz yoksa yedek olarak buradan yüklenir).</summary>
        public const string ResourcesFolder = "Projectiles";

        public static ProjectilePool Instance { get; private set; }

        [Header("Mermi Prefab'ları (Resources/Projectiles)")]
        [SerializeField] private Projectile arrowPrefab;
        [SerializeField] private Projectile tankRocketPrefab;
        [SerializeField] private Projectile turretRocketPrefab;
        [SerializeField] private Projectile boltPrefab;

        private readonly Dictionary<ProjectileKind, Stack<Projectile>> freeByKind = new Dictionary<ProjectileKind, Stack<Projectile>>();
        private static bool warnedMissingPool;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[ProjectilePool] Sahnede birden fazla ProjectilePool var; fazlası devre dışı bırakıldı.");
                enabled = false;
                return;
            }

            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        private Stack<Projectile> GetStack(ProjectileKind kind)
        {
            if (!freeByKind.TryGetValue(kind, out Stack<Projectile> stack))
            {
                stack = new Stack<Projectile>();
                freeByKind[kind] = stack;
            }
            return stack;
        }

        private Projectile GetPrefab(ProjectileKind kind)
        {
            Projectile prefab;
            switch (kind)
            {
                case ProjectileKind.TankRocket: prefab = tankRocketPrefab; break;
                case ProjectileKind.TurretRocket: prefab = turretRocketPrefab; break;
                case ProjectileKind.Bolt: prefab = boltPrefab; break;
                default: prefab = arrowPrefab; break;
            }

            if (prefab == null)
            {
                // Yedek: sahnedeki havuzun referansı eksikse Resources'tan yüklenir
                GameObject go = UnityEngine.Resources.Load<GameObject>($"{ResourcesFolder}/{kind}");
                prefab = go != null ? go.GetComponent<Projectile>() : null;
                switch (kind)
                {
                    case ProjectileKind.TankRocket: tankRocketPrefab = prefab; break;
                    case ProjectileKind.TurretRocket: turretRocketPrefab = prefab; break;
                    case ProjectileKind.Bolt: boltPrefab = prefab; break;
                    default: arrowPrefab = prefab; break;
                }
            }
            return prefab;
        }

        private Projectile Take(ProjectileKind kind)
        {
            Stack<Projectile> stack = GetStack(kind);
            while (stack.Count > 0)
            {
                Projectile p = stack.Pop();
                if (p != null) return p;
            }

            Projectile prefab = GetPrefab(kind);
            if (prefab == null) return null;

            Projectile created = Instantiate(prefab, transform);
            created.name = prefab.name;
            created.OwnerPool = this;
            created.gameObject.SetActive(false);
            return created;
        }

        /// <summary>Uçuşu biten mermiyi havuza geri koyar.</summary>
        public void Return(Projectile projectile)
        {
            if (projectile == null) return;
            projectile.gameObject.SetActive(false);
            GetStack(projectile.Kind).Push(projectile);
        }

        /// <summary>
        /// Havuzdan bir mermi alıp fırlatır. Havuz / prefab bulunamazsa çarpma geri çağrısı hemen çalışır
        /// (hasar kaybolmasın).
        /// </summary>
        public static Projectile Launch(ProjectileKind kind, Vector2 from, Vector2 to, Transform homingTarget, Action onImpact)
        {
            ProjectilePool pool = GetOrCreate();
            Projectile p = pool != null ? pool.Take(kind) : null;
            if (p == null)
            {
                onImpact?.Invoke();
                return null;
            }

            p.Launch(from, to, homingTarget, onImpact);
            return p;
        }

        private static ProjectilePool GetOrCreate()
        {
            if (Instance != null) return Instance;

            // Güvenlik ağı: Game sahnesine havuz eklenmemişse (Tools/RTS/Setup Defense Towers çalıştırılmamış) boş bir havuz açılır.
            if (!warnedMissingPool)
            {
                warnedMissingPool = true;
                Debug.LogWarning("[ProjectilePool] Sahnede ProjectilePool bulunamadı; geçici havuz oluşturuluyor. " +
                                 "Tools/RTS/Setup Defense Towers ile sahneye hazır havuz ekleyin.");
            }

            GameObject go = new GameObject("ProjectilePool (Runtime)");
            return go.AddComponent<ProjectilePool>();
        }

        /// <summary>Editör kurulum aracı sahnedeki havuzun prefab referanslarını bağlar.</summary>
        public void SetupPrefabReferences(Projectile arrow, Projectile tankRocket, Projectile turretRocket, Projectile bolt)
        {
            arrowPrefab = arrow;
            tankRocketPrefab = tankRocket;
            turretRocketPrefab = turretRocket;
            boltPrefab = bolt;
        }
    }
}
