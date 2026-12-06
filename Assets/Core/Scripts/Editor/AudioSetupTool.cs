using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;

namespace Blocks.Gameplay.Core.AudioAuthoring
{
    /// <summary>
    /// Nối dây âm thanh ưu tiên 1 (AUD-003 + AUD-004) bằng một lần bấm:
    /// tạo SoundDef nhảy / tiếp đất, MusicCue chase Level 1, gán vào prefab nhân vật và thêm ChaseAudioDriver vào PlayScene1.
    /// Chạy lại nhiều lần vẫn an toàn (chỉ cập nhật, không nhân bản).
    /// </summary>
    public static class AudioSetupTool
    {
        private const string k_Mixer = "Assets/Core/Audio/Mixers/DefaultMixer.mixer";
        private const string k_SoundDefDir = "Assets/Core/Audio/Sounddefs/";
        private const string k_FootstepDef = k_SoundDefDir + "SoundDef_Footstep.asset";
        private const string k_ChaseCue = "Assets/Core/Audio/Music/Level1/Cue_Level1_Chase.asset";
        private const string k_Scene = "Assets/Core/Scenes/PlayScene1.unity";

        private const string k_ClipChase = "Assets/Core/Audio/Music/Level1/Music_Level1_Chase.mp3";
        private const string k_ClipHeartbeat = "Assets/Core/Audio/Clips/Boss/Boss_Heartbeat_Loop.mp3";
        private const string k_ClipRoar = "Assets/Core/Audio/Clips/Boss/Boss_Roar.mp3";
        private const string k_ClipStinger = "Assets/Core/Audio/Clips/Stingers/Stinger_HorrorHit.mp3";
        private const string k_ClipPanting = "Assets/Core/Audio/Clips/Player/Breath/Player_Panting_Loop.mp3";
        private const string k_ClipJump = "Assets/Core/Audio/Clips/Player/Jump/Player_Jump_01.mp3";
        private const string k_ClipLand = "Assets/Core/Audio/Clips/Player/Jump/Player_JumpLand_01.mp3";

        // Prefab gốc chứa CoreAnimator (các variant thừa hưởng) + cents lệch giọng.
        private static readonly (string path, float pitchCents)[] k_PlayerPrefabs =
        {
            ("Assets/Core/Art/Models/Dad.prefab", 0f),
            ("Assets/Core/Art/Models/Son.prefab", 250f),
            ("Assets/Core/Art/Models/The Child.prefab", 250f),
            ("Assets/Core/Prefabs/[BB] Dad Variant 1.prefab", 0f),
        };

        [MenuItem("Hold My Hand/Audio/Setup Priority-1 Audio (Level 1 Chase + Jump)")]
        public static void Setup()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var log = new List<string>();
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(k_Mixer);
            AudioMixerGroup musicGroup = mixer != null ? FirstGroup(mixer, "Music") : null;
            AudioMixerGroup sfxGroup = mixer != null ? FirstGroup(mixer, "SFX") : null;
            if (mixer == null) log.Add("⚠ Không tìm thấy DefaultMixer, âm thanh sẽ không qua mixer.");

            // 1. SoundDef nhảy / tiếp đất (copy từ Footstep để giữ thông số 3D hợp lý)
            var jumpDef = MakeSoundDef("SoundDef_PlayerJump", Clip(k_ClipJump, log), SoundMixer.SoundMixerGroup.Sfx, -150f, 150f, -3f, 0f);
            var landDef = MakeSoundDef("SoundDef_PlayerJumpLand", Clip(k_ClipLand, log), SoundMixer.SoundMixerGroup.Footsteps, -200f, 100f, -4f, 0f);

            // 2. MusicCue chase Level 1 (1 stem, luôn bật)
            var chaseCue = AssetDatabase.LoadAssetAtPath<MusicCue>(k_ChaseCue);
            if (chaseCue == null)
            {
                chaseCue = ScriptableObject.CreateInstance<MusicCue>();
                AssetDatabase.CreateAsset(chaseCue, k_ChaseCue);
            }
            chaseCue.stems = new[] { new MusicCue.Stem { clip = Clip(k_ClipChase, log), threshold = 0f, volume = 1f } };
            chaseCue.volume = 0.75f;
            chaseCue.crossfadeTime = 1.5f;
            EditorUtility.SetDirty(chaseCue);
            AssetDatabase.SaveAssets();

            // 3. Gán vào prefab nhân vật
            foreach (var (path, pitch) in k_PlayerPrefabs)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) { log.Add($"⚠ Bỏ qua prefab không tồn tại: {path}"); continue; }
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int count = 0;
                    foreach (var animator in root.GetComponentsInChildren<CoreAnimator>(true))
                    {
                        var so = new SerializedObject(animator);
                        so.FindProperty("soundDefJump").objectReferenceValue = jumpDef;
                        so.FindProperty("soundDefLand").objectReferenceValue = landDef;
                        so.FindProperty("voicePitchCents").floatValue = pitch;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        count++;
                    }
                    if (count > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                    log.Add($"✔ {path}: {count} CoreAnimator");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            // 4. PlayScene1: ChaseAudioDriver
            var scene = EditorSceneManager.OpenScene(k_Scene, OpenSceneMode.Single);
            var boss = Object.FindAnyObjectByType<ChaseBossController>(FindObjectsInactive.Include);
            if (boss == null)
            {
                log.Add("⚠ PlayScene1 không có ChaseBossController, bỏ qua bước gắn driver.");
            }
            else
            {
                var driver = Object.FindAnyObjectByType<ChaseAudioDriver>(FindObjectsInactive.Include);
                if (driver == null)
                {
                    var go = new GameObject("ChaseAudio");
                    driver = go.AddComponent<ChaseAudioDriver>();
                }
                var so = new SerializedObject(driver);
                so.FindProperty("boss").objectReferenceValue = boss;
                so.FindProperty("musicMixerGroup").objectReferenceValue = musicGroup;
                so.FindProperty("sfxMixerGroup").objectReferenceValue = sfxGroup;
                so.FindProperty("chaseCue").objectReferenceValue = chaseCue;
                so.FindProperty("revealStinger").objectReferenceValue = Clip(k_ClipStinger, log);
                so.FindProperty("caughtStinger").objectReferenceValue = Clip(k_ClipStinger, log);
                so.FindProperty("roarClip").objectReferenceValue = Clip(k_ClipRoar, log);
                so.FindProperty("heartbeatLoop").objectReferenceValue = Clip(k_ClipHeartbeat, log);
                so.FindProperty("pantingLoop").objectReferenceValue = Clip(k_ClipPanting, log);
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                log.Add("✔ PlayScene1: ChaseAudioDriver đã gắn và lưu scene.");
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[AudioSetupTool]\n" + string.Join("\n", log));
            EditorUtility.DisplayDialog("Audio Setup", string.Join("\n", log), "OK");
        }

        // ───────────── Ưu tiên 2: Level 3 (nhạc, dây xích) + gió khi rơi ─────────────

        private const string k_Scene3 = "Assets/Core/Scenes/PlayScene4.unity";
        private const string k_SceneTutorial = "Assets/Core/Scenes/Tutorial.unity";
        private const string k_Level3Cue = "Assets/Core/Audio/Music/Level3/Cue_Level3_Adventure.asset";
        private const string k_ClipLevel3Music = "Assets/Core/Audio/Music/Level3/Music_Level3_Adventure.wav";
        private const string k_ClipChainRattle = "Assets/Core/Audio/Clips/Level3/Level3_ChainRattle_Loop.wav";
        private const string k_ClipFallWind = "Assets/Core/Audio/Clips/Player/Fall/Player_FallWind_Loop.wav";

        [MenuItem("Hold My Hand/Audio/Setup Priority-2 Audio (Level 3 Music + Chain + Fall Wind)")]
        public static void SetupPriority2()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var log = new List<string>();
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(k_Mixer);
            AudioMixerGroup musicGroup = mixer != null ? FirstGroup(mixer, "Music") : null;
            AudioMixerGroup sfxGroup = mixer != null ? FirstGroup(mixer, "SFX") : null;

            // 1. Import settings: file dài → Streaming, tất cả → Vorbis, ép 44.1kHz cho file 96kHz.
            OptimizeImport(k_ClipLevel3Music, AudioClipLoadType.Streaming, log);
            OptimizeImport(k_ClipFallWind, AudioClipLoadType.Streaming, log);
            OptimizeImport(k_ClipChainRattle, AudioClipLoadType.CompressedInMemory, log);
            OptimizeImport(k_ClipChase, AudioClipLoadType.Streaming, log);
            OptimizeImport(k_ClipHeartbeat, AudioClipLoadType.CompressedInMemory, log);

            // 2. MusicCue Level 3
            var cue = AssetDatabase.LoadAssetAtPath<MusicCue>(k_Level3Cue);
            if (cue == null)
            {
                cue = ScriptableObject.CreateInstance<MusicCue>();
                AssetDatabase.CreateAsset(cue, k_Level3Cue);
            }
            cue.stems = new[] { new MusicCue.Stem { clip = Clip(k_ClipLevel3Music, log), threshold = 0f, volume = 1f } };
            cue.volume = 0.6f;
            cue.crossfadeTime = 3f;
            EditorUtility.SetDirty(cue);
            AssetDatabase.SaveAssets();

            // 3. Gió khi rơi trên prefab nhân vật
            var wind = Clip(k_ClipFallWind, log);
            foreach (var (path, _) in k_PlayerPrefabs)
            {
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null) continue;
                var root = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    int count = 0;
                    foreach (var animator in root.GetComponentsInChildren<CoreAnimator>(true))
                    {
                        var so = new SerializedObject(animator);
                        so.FindProperty("fallWindLoop").objectReferenceValue = wind;
                        so.FindProperty("fallWindMixerGroup").objectReferenceValue = sfxGroup;
                        so.ApplyModifiedPropertiesWithoutUndo();
                        count++;
                    }
                    if (count > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                    log.Add($"✔ Gió rơi → {path}");
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
            }

            // 4. PlayScene4: nhạc nền + dây xích
            var rattle = Clip(k_ClipChainRattle, log);
            var scene = EditorSceneManager.OpenScene(k_Scene3, OpenSceneMode.Single);
            var music = Object.FindAnyObjectByType<SceneMusic>(FindObjectsInactive.Include);
            if (music == null) music = new GameObject("SceneMusic").AddComponent<SceneMusic>();
            var mso = new SerializedObject(music);
            mso.FindProperty("cue").objectReferenceValue = cue;
            mso.FindProperty("musicMixerGroup").objectReferenceValue = musicGroup;
            mso.ApplyModifiedPropertiesWithoutUndo();
            int chains = AssignRattle(rattle, sfxGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            log.Add($"✔ PlayScene4: SceneMusic + {chains} dây xích.");

            // 5. Tutorial cũng có dây xích
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(k_SceneTutorial) != null)
            {
                var tut = EditorSceneManager.OpenScene(k_SceneTutorial, OpenSceneMode.Single);
                int n = AssignRattle(rattle, sfxGroup);
                if (n > 0) { EditorSceneManager.MarkSceneDirty(tut); EditorSceneManager.SaveScene(tut); }
                log.Add($"✔ Tutorial: {n} dây xích.");
            }

            AssetDatabase.SaveAssets();
            Debug.Log("[AudioSetupTool]\n" + string.Join("\n", log));
            EditorUtility.DisplayDialog("Audio Setup (Priority 2)", string.Join("\n", log), "OK");
        }

        private static int AssignRattle(AudioClip rattle, AudioMixerGroup sfxGroup)
        {
            var chains = Object.FindObjectsByType<CoopTetherChain>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var chain in chains)
            {
                var so = new SerializedObject(chain);
                so.FindProperty("rattleLoop").objectReferenceValue = rattle;
                so.FindProperty("rattleMixerGroup").objectReferenceValue = sfxGroup;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            return chains.Length;
        }

        private static void OptimizeImport(string path, AudioClipLoadType loadType, List<string> log)
        {
            if (!(AssetImporter.GetAtPath(path) is AudioImporter importer)) return;
            var s = importer.defaultSampleSettings;
            s.loadType = loadType;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.6f;
            s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
            s.sampleRateOverride = 44100;
            importer.defaultSampleSettings = s;
            importer.loadInBackground = loadType == AudioClipLoadType.Streaming;
            importer.SaveAndReimport();
            log.Add($"✔ Nén: {System.IO.Path.GetFileName(path)} ({loadType})");
        }

        private static AudioMixerGroup FirstGroup(AudioMixer mixer, string name)
        {
            var groups = mixer.FindMatchingGroups(name);
            return groups != null && groups.Length > 0 ? groups[0] : null;
        }

        private static AudioClip Clip(string path, List<string> log)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (clip == null && !log.Contains("⚠ Thiếu clip: " + path)) log.Add("⚠ Thiếu clip: " + path);
            return clip;
        }

        private static SoundDef MakeSoundDef(string name, AudioClip clip, SoundMixer.SoundMixerGroup group,
            float pitchMinCents, float pitchMaxCents, float volMinDb, float volMaxDb)
        {
            string path = k_SoundDefDir + name + ".asset";
            var def = AssetDatabase.LoadAssetAtPath<SoundDef>(path);
            if (def == null)
            {
                if (!AssetDatabase.CopyAsset(k_FootstepDef, path))
                {
                    def = ScriptableObject.CreateInstance<SoundDef>();
                    AssetDatabase.CreateAsset(def, path);
                }
                def = AssetDatabase.LoadAssetAtPath<SoundDef>(path);
            }

            def.mixerGroup = group;
            def.playbackType = SoundDef.PlaybackTypes.RandomNotLast;
            def.clips = new List<AudioClip>();
            if (clip != null) def.clips.Add(clip);
            def.pitchAndVolumeInfo ??= new SoundDef.PitchAndVolume();
            def.pitchAndVolumeInfo.pitchMin = pitchMinCents;
            def.pitchAndVolumeInfo.pitchMax = pitchMaxCents;
            def.pitchAndVolumeInfo.volumeMin = volMinDb;
            def.pitchAndVolumeInfo.volumeMax = volMaxDb;
            def.repeatInfo ??= new SoundDef.Repeat();
            def.repeatInfo.loopCount = 1;
            EditorUtility.SetDirty(def);
            return def;
        }
    }
}
