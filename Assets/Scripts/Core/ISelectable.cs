using UnityEngine;

namespace RTS.Core
{
    /// <summary>
    /// Hem birimlerin (Unit) hem de binaların (Building) SelectionManager ve HUD tarafından
    /// ortak biçimde seçilebilmesini sağlayan arayüz.
    /// </summary>
    public interface ISelectable
    {
        int OwnerId { get; }
        bool IsMine { get; }
        string DisplayName { get; }
        Sprite Icon { get; }
        int CurrentHealth { get; }
        int MaxHealth { get; }
        Vector2 WorldPosition { get; }
        Vector2Int GridCell { get; }
        bool IsAlive { get; }
        GameObject GameObject { get; }

        void SetSelected(bool selected);
    }
}

