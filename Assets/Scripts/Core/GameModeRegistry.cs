using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using UnityEngine;

namespace RTS.Core
{
    public static class GameModeRegistry
    {
        public const string RoomModePropertyKey = "mode";
        public const string ResourcesFolderPath = "Modes";

        private static readonly Dictionary<GameMode, GameModeData> CachedModes = new Dictionary<GameMode, GameModeData>();
        private static readonly List<GameModeData> OrderedModes = new List<GameModeData>();
        private static bool isLoaded;

        public static void Reload()
        {
            CachedModes.Clear();
            OrderedModes.Clear();
            isLoaded = false;
            EnsureLoaded();
        }

        public static GameModeData Get(GameMode mode)
        {
            EnsureLoaded();
            if (CachedModes.TryGetValue(mode, out GameModeData data) && data != null)
            {
                return data;
            }

            GameModeData fallback = GameModeData.CreateRuntimeFallback(mode);
            CachedModes[mode] = fallback;
            RebuildOrderedList();
            return fallback;
        }

        public static IReadOnlyList<GameModeData> GetAll()
        {
            EnsureLoaded();
            return OrderedModes;
        }

        public static string GetDisplayName(GameMode mode)
        {
            GameModeData data = Get(mode);
            if (data != null && !string.IsNullOrWhiteSpace(data.displayName))
            {
                return data.displayName;
            }
            return mode == GameMode.SciFi ? "Sci-Fi" : "Medieval";
        }

        public static string ToPropertyValue(GameMode mode)
        {
            return mode.ToString();
        }

        public static GameMode ParseMode(object rawValue, GameMode fallback = GameMode.Medieval)
        {
            if (rawValue == null)
            {
                return fallback;
            }

            if (rawValue is GameMode directMode)
            {
                return Enum.IsDefined(typeof(GameMode), directMode) ? directMode : fallback;
            }

            if (rawValue is int intVal)
            {
                if (Enum.IsDefined(typeof(GameMode), intVal))
                {
                    return (GameMode)intVal;
                }
                return fallback;
            }

            if (rawValue is byte byteVal)
            {
                if (Enum.IsDefined(typeof(GameMode), (int)byteVal))
                {
                    return (GameMode)byteVal;
                }
                return fallback;
            }

            string text = rawValue.ToString();
            if (string.IsNullOrWhiteSpace(text))
            {
                return fallback;
            }

            string normalized = text.Trim().Replace("-", string.Empty).Replace(" ", string.Empty).Replace("_", string.Empty);
            if (Enum.TryParse(normalized, true, out GameMode parsedEnum) && Enum.IsDefined(typeof(GameMode), parsedEnum))
            {
                return parsedEnum;
            }

            EnsureLoaded();
            for (int i = 0; i < OrderedModes.Count; i++)
            {
                GameModeData modeData = OrderedModes[i];
                if (modeData != null && !string.IsNullOrWhiteSpace(modeData.displayName))
                {
                    string displayNormalized = modeData.displayName.Trim().Replace("-", string.Empty).Replace(" ", string.Empty).Replace("_", string.Empty);
                    if (string.Equals(displayNormalized, normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return modeData.mode;
                    }
                }
            }

            return fallback;
        }

        public static GameMode GetModeFromRoomProperties(Hashtable customProperties, GameMode fallback = GameMode.Medieval)
        {
            if (customProperties != null && customProperties.TryGetValue(RoomModePropertyKey, out object rawMode))
            {
                return ParseMode(rawMode, fallback);
            }
            return fallback;
        }

        public static string GetDisplayNameFromRoomProperties(Hashtable customProperties, GameMode fallback = GameMode.Medieval)
        {
            GameMode mode = GetModeFromRoomProperties(customProperties, fallback);
            return GetDisplayName(mode);
        }

        private static void EnsureLoaded()
        {
            if (isLoaded && CachedModes.Count > 0)
            {
                return;
            }

            isLoaded = true;
            CachedModes.Clear();

            GameModeData[] loadedFromResources = UnityEngine.Resources.LoadAll<GameModeData>(ResourcesFolderPath);
            if (loadedFromResources != null)
            {
                for (int i = 0; i < loadedFromResources.Length; i++)
                {
                    GameModeData asset = loadedFromResources[i];
                    if (asset != null)
                    {
                        CachedModes[asset.mode] = asset;
                    }
                }
            }

#if UNITY_EDITOR
            if (CachedModes.Count < Enum.GetValues(typeof(GameMode)).Length)
            {
                string[] guids = UnityEditor.AssetDatabase.FindAssets("t:GameModeData");
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                    GameModeData asset = UnityEditor.AssetDatabase.LoadAssetAtPath<GameModeData>(path);
                    if (asset != null && !CachedModes.ContainsKey(asset.mode))
                    {
                        CachedModes[asset.mode] = asset;
                    }
                }
            }
#endif

            foreach (GameMode mode in Enum.GetValues(typeof(GameMode)))
            {
                if (!CachedModes.TryGetValue(mode, out GameModeData existing) || existing == null)
                {
                    CachedModes[mode] = GameModeData.CreateRuntimeFallback(mode);
                }
                else if (existing.theme == null)
                {
                    existing.theme = GameModeData.CreateDefaultTheme(mode);
                }
            }

            RebuildOrderedList();
        }

        private static void RebuildOrderedList()
        {
            OrderedModes.Clear();
            foreach (GameMode mode in Enum.GetValues(typeof(GameMode)))
            {
                if (CachedModes.TryGetValue(mode, out GameModeData data) && data != null)
                {
                    OrderedModes.Add(data);
                }
            }
        }
    }
}
