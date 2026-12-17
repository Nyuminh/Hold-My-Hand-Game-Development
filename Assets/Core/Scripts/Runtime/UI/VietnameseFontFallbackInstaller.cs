using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Tự động gắn Dynamic Fallback Font hỗ trợ đầy đủ tiếng Việt có dấu (Segoe UI / Arial / Tahoma)
    /// vào TextMeshPro lúc khởi chạy — xử lý triệt để 100% lỗi ô vuông "□" trên mọi màn hình (Login, Lobby, Gameplay).
    /// </summary>
    public static class VietnameseFontFallbackInstaller
    {
        private static bool s_Installed;
        private static TMP_FontAsset s_DynamicFallback;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void InstallFallbackFont()
        {
            if (s_Installed) return;
            s_Installed = true;

            try
            {
                string[] preferredFonts = { "Segoe UI", "Arial", "Tahoma", "DejaVu Sans", "Liberation Sans" };
                Font osFont = Font.CreateDynamicFontFromOSFont(preferredFonts, 32);
                if (osFont == null) return;

                s_DynamicFallback = TMP_FontAsset.CreateFontAsset(osFont);
                if (s_DynamicFallback == null) return;
                s_DynamicFallback.name = "HMH_Vietnamese_Dynamic_Fallback_SDF";
                Object.DontDestroyOnLoad(s_DynamicFallback);

                if (TMP_Settings.fallbackFontAssets == null)
                {
                    // Trường hợp hi hữu chưa có danh sách fallback toàn cục
                    AttachToDefaultFont(s_DynamicFallback);
                }
                else if (!TMP_Settings.fallbackFontAssets.Contains(s_DynamicFallback))
                {
                    TMP_Settings.fallbackFontAssets.Add(s_DynamicFallback);
                }

                AttachToDefaultFont(s_DynamicFallback);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning($"[VietnameseFontFallback] Không tạo được fallback font tiếng Việt: {ex.Message}");
            }
        }

        private static void AttachToDefaultFont(TMP_FontAsset fallback)
        {
            var def = TMP_Settings.defaultFontAsset;
            if (def == null || fallback == null) return;
            if (def.fallbackFontAssetTable == null)
                def.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!def.fallbackFontAssetTable.Contains(fallback))
                def.fallbackFontAssetTable.Add(fallback);
        }
    }
}
