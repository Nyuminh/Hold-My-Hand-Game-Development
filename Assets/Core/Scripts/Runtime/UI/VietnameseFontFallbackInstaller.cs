using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Tự động nạp Dynamic Fallback Font tiếng Việt chuẩn (Segoe UI / Arial / Tahoma từ hệ thống Windows)
    /// và gắn vào TOÀN BỘ TMP_FontAsset + TMP_Settings trên mọi scene — xử lý triệt để 100% lỗi ô vuông "□"
    /// trên mọi màn hình (Login, Title, Lobby, Tutorial, PlayScene 1/2/3/4, Ending).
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
                s_DynamicFallback = CreateVietnameseDynamicFont();
                if (s_DynamicFallback == null)
                {
                    Debug.LogWarning("[VietnameseFontFallback] Không tạo được Dynamic Font tiếng Việt.");
                    return;
                }

                s_DynamicFallback.name = "HMH_Vietnamese_Dynamic_Fallback_SDF";
                s_DynamicFallback.isMultiAtlasTexturesEnabled = true;
                UnityEngine.Object.DontDestroyOnLoad(s_DynamicFallback);

                AttachGlobally();
                SceneManager.sceneLoaded += OnSceneLoaded;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VietnameseFontFallback] Lỗi khởi tạo fallback font tiếng Việt: {ex.Message}");
            }
        }

        private static TMP_FontAsset CreateVietnameseDynamicFont()
        {
            // Ưu tiên nạp trực tiếp file .ttf hệ thống Windows (bảo đảm FontEngine tải đủ bảng mã Unicode tiếng Việt)
            string fontsDir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string[] ttfCandidates =
            {
                "segoeui.ttf",
                "arial.ttf",
                "tahoma.ttf",
                "calibri.ttf"
            };

            if (!string.IsNullOrEmpty(fontsDir))
            {
                foreach (string file in ttfCandidates)
                {
                    string fullPath = Path.Combine(fontsDir, file);
                    if (!File.Exists(fullPath)) continue;

                    try
                    {
                        var asset = TMP_FontAsset.CreateFontAsset(
                            fullPath, 0, 48, 6,
                            GlyphRenderMode.SDFAA, 1024, 1024);
                        if (asset != null)
                        {
                            Debug.Log($"[VietnameseFontFallback] Loaded OS TTF fallback: {fullPath}");
                            return asset;
                        }
                    }
                    catch { /* thử font kế tiếp */ }
                }
            }

            // Fallback cho macOS / Linux / trường hợp không đọc được file trực tiếp
            string[] preferredFonts = { "Segoe UI", "Arial", "Tahoma", "DejaVu Sans", "Liberation Sans" };
            Font osFont = Font.CreateDynamicFontFromOSFont(preferredFonts, 36);
            if (osFont == null) return null;
            return TMP_FontAsset.CreateFontAsset(osFont);
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            AttachGlobally();
            RefreshSceneTexts();
        }

        private static void AttachGlobally()
        {
            if (s_DynamicFallback == null) return;

            if (TMP_Settings.fallbackFontAssets != null && !TMP_Settings.fallbackFontAssets.Contains(s_DynamicFallback))
                TMP_Settings.fallbackFontAssets.Add(s_DynamicFallback);

            AttachToFontAsset(TMP_Settings.defaultFontAsset);

            // Gắn vào TẤT CẢ TMP_FontAsset đã nạp trong bộ nhớ (kể cả font tiêu đề/nút bấm custom!)
            var loadedFonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            if (loadedFonts != null)
            {
                foreach (var font in loadedFonts)
                    AttachToFontAsset(font);
            }
        }

        private static void AttachToFontAsset(TMP_FontAsset target)
        {
            if (target == null || target == s_DynamicFallback || s_DynamicFallback == null) return;
            if (target.fallbackFontAssetTable == null)
                target.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!target.fallbackFontAssetTable.Contains(s_DynamicFallback))
                target.fallbackFontAssetTable.Add(s_DynamicFallback);
        }

        private static void RefreshSceneTexts()
        {
            if (s_DynamicFallback == null) return;
            var texts = UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (texts == null) return;

            foreach (var t in texts)
            {
                if (t == null) continue;
                if (t.font != null) AttachToFontAsset(t.font);
                t.SetVerticesDirty();
                t.ForceMeshUpdate(true, true);
            }
        }
    }
}
