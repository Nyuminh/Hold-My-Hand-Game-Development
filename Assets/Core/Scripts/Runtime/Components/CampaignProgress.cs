using System;
using System.Threading.Tasks;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    // Progress lives in named save slots on the backend (/game/me/saves). In the lobby the host picks
    // "Game mới" (new named slot, starts at level 1) or "Tiếp tục" (an existing slot) before creating the room.
    // Only the host has an active slot: invited players play the host's slot and never write their own.
    // PlayerPrefs is only an offline fallback (not logged in, e.g. editor validation runs).
    public static class CampaignProgress
    {
        [Serializable] private class Param { public string key; public float value; }
        [Serializable] private class QuestParam { public string quest; public string key; public float value; }
        [Serializable] private class Chapter { public string scene; public string[] quests; public Param[] @params; public QuestParam[] questParams; }
        [Serializable] private class Catalog { public Chapter[] chapters; }
        [Serializable] public class ChapterProgress { public string scene; public int checkpoint; public bool completed; public bool unlocked; }
        /// <summary>A named save slot ("phiên lưu"). lastScene/checkpoint is where Continue resumes.</summary>
        [Serializable] public class SaveSlot
        {
            public string id; public string name; public string lastScene; public int checkpoint;
            public string createdAt; public string updatedAt; public ChapterProgress[] chapters;
            public int ResumeLevel { get { int level = Level(lastScene); return level >= 1 ? level : 1; } }
        }
        [Serializable] private class SlotList { public int max; public SaveSlot[] saves; }
        [Serializable] private class CreateRequest { public string name; }
        [Serializable] private class SaveRequest { public string scene; public int checkpoint; public bool completed; }

        private const string SavesEndpoint = "/game/me/saves";
        private static Catalog catalog;
        private static SaveSlot progress;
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

        // Refreshes the active slot (if any) from the server.
        private static async Task LoadProgress()
        {
            var slot = Current;
            if (slot == null) return;
            string owner = progressOwner, id = slot.id;
            RetryPendingCompletions(owner, slot);
            // Let queued saves land first so a refresh never rolls back a fresh checkpoint.
            await saveQueue;
            SaveSlot result;
            try { result = JsonUtility.FromJson<SaveSlot>(await ApiClient.GetAsync(SavesEndpoint + "/" + id)); }
            catch (ApiException ex) when (ex.StatusCode == 404)
            {
                if (ActiveSlot?.id == id) ClearSlot(); // Deleted from another machine.
                throw new InvalidOperationException("Phiên lưu không còn tồn tại.");
            }
            if (result?.chapters == null) throw new InvalidOperationException("Phiên lưu không hợp lệ.");
            if (owner != ApiClient.UserId || ActiveSlot?.id != id) return; // Account/slot changed while loading.
            progress = result;
        }

        private static SaveSlot Current =>
            progress != null && ApiClient.IsLoggedIn && progressOwner == ApiClient.UserId ? progress : null;

        /// <summary>The host's chosen save slot; null for invited players and before choosing.</summary>
        public static SaveSlot ActiveSlot => Current;

        public static void UseSlot(SaveSlot slot)
        {
            progress = slot;
            progressOwner = slot == null ? null : ApiClient.UserId;
        }

        public static void ClearSlot() => UseSlot(null);

        public static async Task<SaveSlot[]> ListSlots()
        {
            var list = JsonUtility.FromJson<SlotList>(await ApiClient.GetAsync(SavesEndpoint));
            return list?.saves ?? Array.Empty<SaveSlot>();
        }

        /// <summary>Creates a new slot that starts from the first level.</summary>
        public static async Task<SaveSlot> CreateSlot(string name)
        {
            var slot = JsonUtility.FromJson<SaveSlot>(await ApiClient.PostAsync(SavesEndpoint, JsonUtility.ToJson(new CreateRequest { name = name })));
            if (slot?.chapters == null || string.IsNullOrEmpty(slot.id)) throw new InvalidOperationException("Không tạo được phiên lưu.");
            return slot;
        }

        public static async Task DeleteSlot(string id)
        {
            await ApiClient.DeleteAsync(SavesEndpoint + "/" + id);
            if (ActiveSlot?.id == id) ClearSlot();
        }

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
            if (Current != null) return Find(level)?.unlocked == true;
            for (int i = 1; i < level; i++) if (Available(i) && !Completed(i)) return false;
            return true;
        }

        public static bool Completed(int level)
        {
            if (Current != null) return Find(level)?.completed == true;
            return PlayerPrefs.GetInt("HMH.Level" + level + ".Completed", 0) == 1 ||
                   CheckpointCompletes(level, PlayerPrefs.GetInt(CheckpointKey(level), 0));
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

        /// <summary>The level itself if enabled, else the next enabled level after it (0 if none).</summary>
        public static int PlayableFrom(int level) => Available(level) ? level : NextAvailable(level);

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
        // Level 1's last chase checkpoint (4) is reached when the castle gate is won, but the
        // courtyard quest (key -> rear gate -> exit bridge) still follows it. Only the explicit
        // victory (MarkCompleted from CastleGateClimaxManager.OnCourtyardQuestVictory) finishes it.
        // Levels 2 and 3 save their final checkpoint only at the real victory.
        private static bool CheckpointCompletes(int level, int checkpoint) => level != 1 && checkpoint >= Final(level);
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
            ClientEventLog.NoteCheckpoint(level, checkpoint);
            completed |= CheckpointCompletes(level, checkpoint);
            PlayerPrefs.SetInt(LastLevelKey, level);
            PlayerPrefs.SetInt(CheckpointKey(level), checkpoint);
            if (completed) PlayerPrefs.SetInt("HMH.Level" + level + ".Completed", 1);
            PlayerPrefs.Save();
            if (completed) AchievementTracker.NotifyChapterCompleted(level);

            // Invited players (no active slot) play the host's save and keep nothing on the server.
            var current = Current;
            if (current == null) return;

            // Optimistic local update so the lobby reflects the save before the server answers.
            var item = Find(level);
            if (item != null) { item.checkpoint = checkpoint; item.completed |= completed; }
            current.lastScene = Scene(level);
            current.checkpoint = checkpoint;

            var body = new SaveRequest { scene = Scene(level), checkpoint = checkpoint, completed = completed };
            saveQueue = Send(saveQueue, progressOwner, current.id, body);
        }

        // Saves run one at a time, in order, on the main thread (UnityWebRequest requirement).
        private static async Task Send(Task previous, string owner, string slotId, SaveRequest body)
        {
            await previous;
            if (!ApiClient.IsLoggedIn || owner != ApiClient.UserId) return;
            try
            {
                var result = JsonUtility.FromJson<SaveSlot>(await ApiClient.PutAsync(SavesEndpoint + "/" + slotId, JsonUtility.ToJson(body)));
                if (result?.chapters != null && owner == ApiClient.UserId && ActiveSlot?.id == slotId) progress = result;
                if (body.completed) PlayerPrefs.DeleteKey(PendingKey(owner, slotId, body.scene));
            }
            catch (Exception ex)
            {
                // A lost checkpoint is replaced by the next save, but a lost victory must not vanish,
                // so remember it and retry on the next refresh.
                if (body.completed) { PlayerPrefs.SetInt(PendingKey(owner, slotId, body.scene), 1); PlayerPrefs.Save(); }
                Debug.LogWarning("[Campaign] Chưa lưu được tiến trình lên server: " + ex.Message);
            }
        }

        private static string PendingKey(string owner, string slotId, string scene) =>
            "HMH.Campaign.PendingComplete." + owner + "." + slotId + "." + scene;

        private static void RetryPendingCompletions(string owner, SaveSlot slot)
        {
            for (int level = 1; level <= 3; level++)
            {
                string scene = Scene(level);
                if (PlayerPrefs.GetInt(PendingKey(owner, slot.id, scene), 0) != 1) continue;
                var body = new SaveRequest { scene = scene, checkpoint = SavedCheckpoint(level), completed = true };
                saveQueue = Send(saveQueue, owner, slot.id, body);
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
            ClientEventLog.NoteLevelStart(level, checkpoint);
            return checkpoint;
        }
        /// <summary>Where Continue starts for a slot: a finished level moves on to the next one.</summary>
        public static void ResumePoint(SaveSlot slot, out int level, out int checkpoint)
        {
            level = slot.ResumeLevel;
            checkpoint = Clamp(level, slot.checkpoint);
            if (!SlotFinished(slot, level, checkpoint)) return;
            int next = NextAvailable(level);
            if (next == 0) return;
            var item = slot.chapters == null ? null : Array.Find(slot.chapters, c => c.scene == Scene(next));
            level = next;
            checkpoint = item == null || SlotFinished(slot, next, item.checkpoint) ? 0 : Clamp(next, item.checkpoint);
        }

        // A level is finished at its final checkpoint only if the server also recorded the victory
        // (level 1 sits on checkpoint 4 for the whole courtyard quest before it is won).
        private static bool SlotFinished(SaveSlot slot, int level, int checkpoint)
        {
            if (checkpoint < Final(level)) return false;
            if (level != 1) return true;
            var item = slot.chapters == null ? null : Array.Find(slot.chapters, c => c.scene == Scene(level));
            return item != null && item.completed;
        }
        public static string Description(int level, int checkpoint) => "Màn " + level + " · " +
            (CheckpointCompletes(level, checkpoint) ? "Đã hoàn thành" :
             level == 1 && checkpoint >= Final(1) ? "Sân trong lâu đài" : "Chặng " + (checkpoint + 1));
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSession()
        {
            requestedLevel = 0; catalog = null; inFlight = null;
            progress = null; progressOwner = null; saveQueue = Task.CompletedTask;
        }
    }
}
