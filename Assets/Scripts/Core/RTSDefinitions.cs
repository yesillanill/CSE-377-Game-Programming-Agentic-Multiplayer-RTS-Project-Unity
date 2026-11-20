using System;
using System.Collections.Generic;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Oyunun desteklediği modlar (Medieval varsayılan, SciFi ikinci mod; ileride genişletilebilir).
    /// </summary>
    public enum GameMode
    {
        Medieval = 0,
        SciFi = 1
    }

    /// <summary>
    /// Birim görselinin hareket yönüne göre nasıl döneceğini belirleyen mod.
    /// FlipX: Yalnızca yatay eksende (sağ/sol) aynalama yapar (Medieval varsayılanı).
    /// RotateToMovement: Hareket vektörüne göre Visual child objesini Z ekseninde döndürür (Sci-Fi Tank vb.).
    /// </summary>
    public enum FacingMode
    {
        FlipX = 0,
        RotateToMovement = 1
    }

    /// <summary>
    /// Oyundaki kaynak türleri.
    /// </summary>
    public enum ResourceType
    {
        Wood = 0,
        Food = 1,
        Gold = 2
    }

    /// <summary>
    /// Oyundaki birim türleri.
    /// </summary>
    public enum UnitType
    {
        None = 0,
        Worker = 1,
        Spearman = 2,
        Archer = 3,
        Cavalry = 4
    }

    /// <summary>
    /// Birimin anlık davranış durumu.
    /// </summary>
    public enum UnitState
    {
        Idle = 0,
        Moving = 1,
        Gathering = 2,
        Building = 3,
        Attacking = 4,
        /// <summary>Birim bir savunma kulesinde görevli (kulenin içinde / üstünde); kendi başına hareket etmez ve saldırmaz.</summary>
        Garrisoned = 5,
        /// <summary>Birim bir sağlık merkezinin (Health Center / Med Bay) içinde iyileşiyor; haritada görünmez, emir almaz.</summary>
        Healing = 6
    }

    /// <summary>
    /// Oyundaki bina türleri.
    /// </summary>
    public enum BuildingType
    {
        None = 0,
        TownCenter = 1,
        House = 2,
        Barracks = 3,
        Stable = 4,
        /// <summary>Silah / zırh yükseltmelerinin araştırıldığı bina (Medieval: Blacksmith, Sci-Fi: Tech Lab).</summary>
        Blacksmith = 5,
        /// <summary>Altınla kurulan, atanan işçi çalıştığı sürece belirli aralıklarla altın üreten maden (Medieval: Mine, Sci-Fi: Gold Refinery).</summary>
        Mine = 6,
        /// <summary>
        /// Altınla kurulan savunma yapısı (Medieval: okçu kulesi, Sci-Fi: roket taretli silah). Görevlendirilen asker
        /// varken menzildeki düşmanlara ateş eder. Medieval'da yalnızca okçular, Sci-Fi'da yalnızca tanklar saldırabilir.
        /// </summary>
        DefenseTower = 7,
        /// <summary>
        /// 1x1 duvar (Medieval: Wood → Stone → Brick, Sci-Fi: Cement → Iron → Obsidian). Malzeme yükseltmeleri Blacksmith /
        /// Tech Lab'da araştırılır; araştırma bitince var olan tüm duvarlar can ve görünüş olarak yükseltilir.
        /// </summary>
        Wall = 8,
        /// <summary>
        /// Sağlık merkezi (Medieval: Health Center, Sci-Fi: Med Bay). Canı eşiğin (%30) altına düşen ve o an bir işle
        /// uğraşmayan kendi birimlerimiz otomatik olarak buraya gelir, birkaç saniye içeride kalıp tam canla çıkar.
        /// </summary>
        HealthCenter = 9
    }

    /// <summary>
    /// Araştırılabilir teknoloji türleri.
    /// Silah ve zırh yükseltmelerinin moda göre isimleri / etkileri <see cref="UpgradeCatalog"/> içindedir:
    ///   Silah (başlangıç kademesi 0): Medieval Wood → Copper → Iron → Gold, Sci-Fi Platinum → Meteorite → Obsidian → Titanium
    ///   Zırh  (başlangıçta zırh yok): aynı malzemelerle 4 kademe.
    /// WeaponUpgrade1 = 1 değeri, kayıtlı asset'lerle uyum için eski IronWeapons değerini korur.
    /// </summary>
    public enum TechType
    {
        None = 0,
        WeaponUpgrade1 = 1,
        WeaponUpgrade2 = 2,
        WeaponUpgrade3 = 3,
        ArmorUpgrade1 = 11,
        ArmorUpgrade2 = 12,
        ArmorUpgrade3 = 13,
        ArmorUpgrade4 = 14,
        /// <summary>Duvar malzemesi 2. kademe (Medieval: Stone, Sci-Fi: Iron).</summary>
        WallUpgrade1 = 21,
        /// <summary>Duvar malzemesi 3. kademe (Medieval: Brick, Sci-Fi: Obsidian).</summary>
        WallUpgrade2 = 22
    }

    /// <summary>
    /// Hücre bazlı Savaş Sisi (Fog of War) görünürlük durumu.
    /// </summary>
    public enum FogState
    {
        Hidden = 0,
        Explored = 1,
        Visible = 2
    }

    /// <summary>
    /// Harita üzerindeki 3x3 bölge isimlendirmesi (VisibilityService özetleri için).
    /// </summary>
    public enum MapRegion
    {
        SouthWest,
        South,
        SouthEast,
        West,
        Center,
        East,
        NorthWest,
        North,
        NorthEast
    }

    /// <summary>
    /// Photon ActorNumber değerlerini maçtaki oyuncu sırasına (slot 1 / slot 2) eşler.
    /// Photon ActorNumber'ları odaya giriş sırasına göre artarak verilir (1, 2, 3, ...); örneğin odaya
    /// giren bir oyuncu çıkıp yerine başka biri girerse yeni oyuncu 3 numara alır. Başlangıç noktası,
    /// takım rengi ve kazanan hesabı bu yüzden ActorNumber yerine slot üzerinden yapılır.
    /// Eşleme odadaki oyuncuların ActorNumber'a göre sıralanmasıyla her client'ta aynı şekilde üretilir ve
    /// maç boyunca önbellekte tutulur (bir oyuncu ayrılınca diğerinin slotu değişmez).
    /// </summary>
    public static class PlayerSlots
    {
        public const int MaxSlots = 2;

        private static readonly Dictionary<int, int> actorToSlot = new Dictionary<int, int>();

        private static bool IsOnlineRoom =>
            PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode && PhotonNetwork.CurrentRoom != null;

        /// <summary>Yeni maç başlarken (GameBootstrap.Awake) önbelleği temizler.</summary>
        public static void Reset()
        {
            actorToSlot.Clear();
        }

        /// <summary>ActorNumber için 1 veya 2 döndürür; eşlenemeyen (izleyici vb.) için 0.</summary>
        public static int GetSlot(int actorNumber)
        {
            if (actorNumber <= 0) return 0;

            if (!IsOnlineRoom)
            {
                // Çevrimdışı / test: ActorNumber doğrudan slot kabul edilir
                return actorNumber <= MaxSlots ? actorNumber : 0;
            }

            if (actorToSlot.TryGetValue(actorNumber, out int slot)) return slot;

            RefreshFromRoom();
            return actorToSlot.TryGetValue(actorNumber, out slot) ? slot : 0;
        }

        /// <summary>Verilen oyuncunun rakibinin ActorNumber'ı (bulunamazsa -1).</summary>
        public static int GetOpponentActor(int actorNumber)
        {
            if (!IsOnlineRoom)
            {
                return actorNumber == 1 ? 2 : 1;
            }

            RefreshFromRoom();
            foreach (KeyValuePair<int, int> kvp in actorToSlot)
            {
                if (kvp.Key != actorNumber) return kvp.Key;
            }

            foreach (Player p in PhotonNetwork.PlayerList)
            {
                if (p != null && p.ActorNumber != actorNumber) return p.ActorNumber;
            }

            return -1;
        }

        private static void RefreshFromRoom()
        {
            if (!IsOnlineRoom) return;

            List<int> actors = new List<int>();
            foreach (Player p in PhotonNetwork.PlayerList)
            {
                if (p != null && p.ActorNumber > 0) actors.Add(p.ActorNumber);
            }
            actors.Sort();

            for (int i = 0; i < actors.Count; i++)
            {
                int actor = actors[i];
                if (actorToSlot.ContainsKey(actor)) continue;

                int freeSlot = FindFreeSlot();
                if (freeSlot == 0) break;
                actorToSlot[actor] = freeSlot;
            }
        }

        private static int FindFreeSlot()
        {
            for (int slot = 1; slot <= MaxSlots; slot++)
            {
                if (!actorToSlot.ContainsValue(slot)) return slot;
            }
            return 0;
        }
    }

    /// <summary>
    /// Oyuncuların takım renklerini döndüren yardımcı sınıf (Kural 1: Oyuncu 1 Mavi, Oyuncu 2 Kırmızı).
    /// Renk ActorNumber'a değil oyuncu sırasına (PlayerSlots) göre seçilir.
    /// </summary>
    public static class TeamColorHelper
    {
        public static readonly Color Player1Blue = new Color(0.20f, 0.50f, 0.95f, 1f);
        public static readonly Color Player2Red = new Color(0.90f, 0.22f, 0.22f, 1f);
        public static readonly Color NeutralColor = new Color(0.75f, 0.75f, 0.75f, 1f);

        public static Color GetColor(int actorNumber)
        {
            int slot = PlayerSlots.GetSlot(actorNumber);
            if (slot == 1) return Player1Blue;
            if (slot == 2) return Player2Red;
            return NeutralColor;
        }

        /// <summary>Kırmızı takıma özel sprite kullanılıp kullanılmayacağı (ikinci oyuncu).</summary>
        public static bool IsSecondPlayer(int actorNumber)
        {
            return PlayerSlots.GetSlot(actorNumber) == 2;
        }
    }
}

