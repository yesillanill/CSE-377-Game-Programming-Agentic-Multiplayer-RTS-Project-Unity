using System;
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
        Attacking = 4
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
        Stable = 4
    }

    /// <summary>
    /// Araştırılabilir teknoloji türleri.
    /// </summary>
    public enum TechType
    {
        None = 0,
        IronWeapons = 1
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
    /// Oyuncuların takım renklerini döndüren yardımcı sınıf (Kural 1: Oyuncu 1 Mavi, Oyuncu 2 Kırmızı).
    /// </summary>
    public static class TeamColorHelper
    {
        public static readonly Color Player1Blue = new Color(0.20f, 0.50f, 0.95f, 1f);
        public static readonly Color Player2Red = new Color(0.90f, 0.22f, 0.22f, 1f);
        public static readonly Color NeutralColor = new Color(0.75f, 0.75f, 0.75f, 1f);

        public static Color GetColor(int actorNumber)
        {
            if (actorNumber == 1) return Player1Blue;
            if (actorNumber == 2) return Player2Red;
            return NeutralColor;
        }
    }
}

