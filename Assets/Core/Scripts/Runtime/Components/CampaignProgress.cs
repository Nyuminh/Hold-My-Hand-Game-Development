using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    // Campaign progress is stored per account on the backend (GET/PUT /game/me/campaign) so it follows
    // the player to any machine. Levels unlock in order: level N needs every earlier level completed.
    // PlayerPrefs is only an offline fallback (not logged in, e.g. editor validation runs).
    // The room host selects the start; Netcode replicates the result.
    public static class CampaignProgress
    {
        [Serializable] private class Param { public string key; public float value; }
        [Serializable] private class QuestParam { public string quest; public string key; public float value; }
        [Serializable] private class Chapter { public string scene; public string[] quests; public Param[] @params; public QuestParam[] questParams; }
        [Serializable] private class Catalog { public Chapter[] chapters; }
        [Serializable] private class ChapterProgress { public string scene; public int checkpoint; public bool completed; public bool unlocked; }
        [Serializable] private class Progress { public string lastScene; public ChapterProgress[] chapters; }
        [Serializable] private class SaveRequest { public string scene; public int checkpoint; public bool completed; }

        private const string ProgressEndpoint = "/game/me/campaign";
        private static Catalog catalog;
        private static Progress progress;
        private static string progressOwner;
        private static Task inFlight;
        private static Task saveQueue = Task.CompletedTask;

        public static Task RefreshCatalog()
        {
            if (inFlight == null || inFlight.IsCompleted) inFlight = LoadCatalog();
            return inFlight;
        }

        private static async Task LoadCatalog()
        {
            var json = await ApiClient.GetAsync("/game/campaign", false);
            var result = JsonUtility.FromJson<Catalog>(json);
            if (result?.chapters == null) throw new InvalidOperationException("Danh sách màn chơi không hợp lệ.");
            catalog = result;
            await LoadProgress();
        }

        private static async Task LoadProgress()
        {
            if (!ApiClient.IsLoggedIn) { progress = null; progressOwner = null; return; }
            string owner = ApiClient.UserId;
            RetryPendingCompletions(owner);
            // Let queued saves land first so a refresh never rolls back a fresh checkpoint.
            await saveQueue;
            var result = JsonUtility.FromJson<Progress>(await ApiClient.GetAsync(ProgressEndpoint));
            if (result?.chapters == null) throw new InvalidOperationException("Tiến trình chơi không hợp lệ.");
            if (owner != ApiClient.UserId) return; // Account changed while loading.
            progress = result;
            progressOwner = owner;
        }

        private static Progress Current =>
            progress != null && ApiClient.IsLoggedIn && progressOwner == ApiClient.UserId ? progress : null;

        private static ChapterProgress Find(int level)
        {
            var current = Current;
            return current == null ? null : Array.Find(current.chapters, c => c.scene == Scene(level));
        }

        public static bool Available(int level) => level >= 1 && level <= 3 && catalog != null &&
            Array.Exists(catalog.chapters, chapter => chapter.scene == Scene(level));

        /// <summary>Available and every earlier level completed. Server data wins when logged in.</summary>
        public static bool Unlocked(int level)
        {
            if (!Available(level)) return false;
            if (ApiClient.IsLoggedIn)
            {
                // Progress failed to load: only the first playable level stays open.
                if (Current == null) return level == NextAvailable(0);
                return Find(level)?.unlocked == true;
            }
            for (int i = 1; i < level; i++) if (Available(i) && !Completed(i)) return false;
            return true;
        }

        public static bool Completed(int level)
        {
            if (Current != null) return Find(level)?.completed == true;
            return PlayerPrefs.GetInt("HMH.Level" + level + ".Completed", 0) == 1 ||
                   PlayerPrefs.GetInt(CheckpointKey(level), 0) >= Final(level);
        }

        /// <summary>First earlier level not yet completed (0 if none), used for lobby hints.</summary>
        public static int RequiredBefore(int level)
        {
            for (int i = 1; i < level; i++) if (Available(i) && !Completed(i)) return i;
            return 0;
        }

        public static int NextAvailable(int current)
        {
            for (int i = current + 1; i <= 3; i++) if (Available(i)) return i;
            return 0;
        }

        public static bool SkipQuest(int level, string key)
        {
            var chapter = catalog == null ? null : Array.Find(catalog.chapters, item => item.scene == Scene(level));
            return chapter?.quests != null && Array.IndexOf(chapter.quests, key) < 0;
        }

        /// <summary>
        /// Effective level params (chapter + enabled quests) set by moderators, encoded for
        /// LevelTuning. Empty when the catalog is unavailable: components keep their Inspector values.
        /// </summary>
        public static string TuningSnapshot(int level)
        {
            var chapter = catalog == null ? null : Array.Find(catalog.chapters, item => item.scene == Scene(level));
            if (chapter == null) return string.Empty;
            var values = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, float>>();
            if (chapter.@params != null)
                foreach (var p in chapter.@params) values.Add(new System.Collections.Generic.KeyValuePair<string, float>(p.key, p.value));
            if (chapter.questParams != null)
                foreach (var p in chapter.questParams) values.Add(new System.Collections.Generic.KeyValuePair<string, float>(p.key, p.value));
            return LevelTuning.Encode(values);
        }

        public const string LastLevelKey = "HMH.Campaign.LastLevel";
        private static int requestedLevel, requestedCheckpoint;
        public static string CheckpointKey(int level) => "HMH.Campaign.Level" + level + ".Checkpoint";
        public static int LastLevel
        {
            get
            {
                var current = Current;
                if (current != null) { int level = Level(current.lastScene); return level >= 1 ? level : 1; }
                return Mathf.Clamp(PlayerPrefs.GetInt(LastLevelKey,
                    PlayerPrefs.GetInt("HMH.Level1.Completed", 0) == 1 ? 2 : 1), 1, 3);
            }
        }
        public static string Scene(int level) => level == 3 ? "PlayScene4" : level == 2 ? "PlayScene2" : "PlayScene1";
        // Older rooms may still advertise PlayScene3. Resolve their level number using the current scene mapping.
        public static int Level(string scene) => scene == "PlayScene4" || scene == "PlayScene3" ? 3 : scene == "PlayScene2" ? 2 : scene == "PlayScene1" ? 1 : 0;
        private static int Final(int level) => level == 2 ? 6 : 4;
        public static int Clamp(int level, int checkpoint) => Mathf.Clamp(checkpoint, 0, Final(level));
        public static int SavedCheckpoint(int level)
        {
            var item = Find(level);
            return Clamp(level, item != null ? item.checkpoint : PlayerPrefs.GetInt(CheckpointKey(level), 0));
        }

        public static void Save(int level, int checkpoint) => Save(level, checkpoint, false);

        /// <summary>Records a level victory (unlocks the next level) without moving the resume checkpoint.</summary>
        public static void MarkCompleted(int level) => Save(level, SavedCheckpoint(level), true);

        private static void Save(int level, int checkpoint, bool completed)
        {
            if (level < 1 || level > 3) return;
            checkpoint = Clamp(level, checkpoint);
            completed |= checkpoint >= Final(level);
            PlayerPrefs.SetInt(LastLevelKey, level);
            PlayerPrefs.SetInt(CheckpointKey(level), checkpoint);
            if (completed) PlayerPrefs.SetInt("HMH.Level" + level + ".Completed", 1);
            PlayerPrefs.Save();
            if (completed) AchievementTracker.NotifyChapterCompleted(level);

            // Optimistic local update so the lobby reflects the save before the server answers.
            var current = Current;
            var item = Find(level);
            if (item != null)
            {
                item.checkpoint = checkpoint;
                item.completed |= completed;
                bool open = true;
                foreach (var chapter in current.chapters) { chapter.unlocked |= open; open &= chapter.completed; }
                // A guest may play the host's level while it is still locked for them; keep Continue on an open level.
                if (item.unlocked) current.lastScene = Scene(level);
            }

            if (!ApiClient.IsLoggedIn) return;
            var body = new SaveRequest { scene = Scene(level), checkpoint = checkpoint, completed = completed };
            saveQueue = Send(saveQueue, ApiClient.UserId, body);
        }

        // Saves run one at a time, in order, on the main thread (UnityWebRequest requirement).
        private static async Task Send(Task previous, string owner, SaveRequest body)
        {
            await previous;
            if (!ApiClient.IsLoggedIn || owner != ApiClient.UserId) return;
            try
            {
                var result = JsonUtility.FromJson<Progress>(await ApiClient.PutAsync(ProgressEndpoint, JsonUtility.ToJson(body)));
                if (result?.chapters != null && owner == ApiClient.UserId) { progress = result; progressOwner = owner; }
                if (body.completed) PlayerPrefs.DeleteKey(PendingKey(owner, body.scene));
            }
            catch (Exception ex)
            {
                // A lost checkpoint is replaced by the next save, but a lost victory would re-lock
                // the next level, so remember it and retry on the next refresh.
                if (body.completed) { PlayerPrefs.SetInt(PendingKey(owner, body.scene), 1); PlayerPrefs.Save(); }
                Debug.LogWarning("[Campaign] Chưa lưu được tiến trình lên server: " + ex.Message);
            }
        }

        private static string PendingKey(string owner, string scene) => "HMH.Campaign.PendingComplete." + owner + "." + scene;

        private static void RetryPendingCompletions(string owner)
        {
            for (int level = 1; level <= 3; level++)
            {
                string scene = Scene(level);
                if (PlayerPrefs.GetInt(PendingKey(owner, scene), 0) != 1) continue;
                var body = new SaveRequest { scene = scene, checkpoint = SavedCheckpoint(level), completed = true };
                saveQueue = Send(saveQueue, owner, body);
            }
        }

        public static void Select(int level, int checkpoint)
        { requestedLevel = Mathf.Clamp(level, 1, 3); requestedCheckpoint = Clamp(requestedLevel, checkpoint); }
        public static int ConsumeStart(int level)
        {
            // Only Lobby Continue supplies a saved checkpoint. Direct scene entry and
            // progression from the previous level start a fresh attempt.
            int checkpoint = requestedLevel == level ? requestedCheckpoint : 0;
            requestedLevel = 0;
            return checkpoint;
        }
        public static string Description(int level, int checkpoint) => "Màn " + level + " · " +
            (checkpoint >= Final(level) ? "Đã hoàn thành" : "Chặng " + (checkpoint + 1));
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            requestedLevel = 0; catalog = null; inFlight = null;
            progress = null; progressOwner = null; saveQueue = Task.CompletedTask;
        }
    }
}
