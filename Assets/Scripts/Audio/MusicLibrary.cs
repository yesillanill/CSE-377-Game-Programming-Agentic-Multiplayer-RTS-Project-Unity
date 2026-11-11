using UnityEngine;

namespace RTS.Audio
{
    public enum MusicTrack
    {
        Menu,
        Medieval,
        SciFi
    }

    /// <summary>
    /// Arka plan müziklerini (UI / Medieval Mode / Sci-Fi Mode) tutan veri dosyası.
    /// Resources/Audio/MusicLibrary.asset yolundan yüklenir, böylece build'e de dahil olur.
    /// </summary>
    [CreateAssetMenu(fileName = "MusicLibrary", menuName = "RTS/Audio/Music Library")]
    public class MusicLibrary : ScriptableObject
    {
        public const string ResourcesPath = "Audio/MusicLibrary";

        [Tooltip("Ana menü, lobi ve oda ekranlarında çalar (Assets/Sounds/UI).")]
        public AudioClip menuMusic;

        [Tooltip("Medieval modunda maç sırasında çalar (Assets/Sounds/Medieval Mode).")]
        public AudioClip medievalMusic;

        [Tooltip("Sci-Fi modunda maç sırasında çalar (Assets/Sounds/Scifi Mode).")]
        public AudioClip sciFiMusic;

        public AudioClip Get(MusicTrack track)
        {
            switch (track)
            {
                case MusicTrack.Medieval: return medievalMusic;
                case MusicTrack.SciFi: return sciFiMusic;
                default: return menuMusic;
            }
        }
    }
}
