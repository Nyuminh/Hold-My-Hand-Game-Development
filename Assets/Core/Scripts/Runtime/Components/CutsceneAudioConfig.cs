using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Holds direct references to cutscene background music clips stored in Assets/Audio/.
    /// Loaded from Resources/CutsceneAudioConfig so runtime-spawned cutscene directors
    /// can play them reliably in both Editor and builds.
    /// </summary>
    [CreateAssetMenu(fileName = "CutsceneAudioConfig", menuName = "Hold My Hand/Cutscene Audio Config")]
    public sealed class CutsceneAudioConfig : ScriptableObject
    {
        public AudioClip cutScene1Music;
        public AudioClip cutScene2Music;
        public AudioClip endingMusic;

        public static CutsceneAudioConfig Load() => Resources.Load<CutsceneAudioConfig>("CutsceneAudioConfig");

        public AudioClip GetClipForFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder)) return null;
            if (folder == "CutScene 1") return cutScene1Music;
            if (folder == "CutScene3") return cutScene2Music;
            return null;
        }
    }
}
