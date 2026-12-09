using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Hệ thống Chết Khi Rơi Vực & Hồi Sinh An Toàn (Fall-Death & Checkpoint Respawn) cho PlayScene3.
    /// Thiết kế chống chết oan tuyệt đối ("đang đi không bao giờ chết"):
    /// 1. Ghi nhận liên tục vị trí mặt đất an toàn gần nhất (lastSafePos) của từng nhân vật khi đứng vững trên sàn cố định.
    /// 2. Chỉ kích hoạt chết khi rơi THẬT SỰ:
    ///    - Chạm mặt biển / vực sâu toàn cục (Y <= oceanKillY = 0.6m, thấp hơn hẳn bãi biển Cove Y ≈ 3.2m), HOẶC
    ///    - Rơi tự do liên tục trên không >= 1.15s, vận tốc rơi < -5.5 m/s và tụt sâu >= 13.5m so với vị trí an toàn gần nhất.
    /// 3. Tự động miễn nhiễm khi đang đi cáp treo Zipline, leo thang dây, bay bập bênh, Cutscene mở màn/kết thúc hoặc trong 2.0s sau khi hồi sinh.
    /// 4. Đồng bộ chuẩn cho cả Solo Mode và Co-op 2 người (chỉ chủ sở hữu nhân vật bị rơi mới hiện hiệu ứng tối màn hình & dịch chuyển mượt).
    /// </summary>
    [DefaultExecutionOrder(-10)]
    public class PlayScene3RespawnManager : NetworkBehaviour
    {
        public static PlayScene3RespawnManager Instance { get; private set; }

        [Header("Fall & Death Settings (Anti False-Death)")]
        [Tooltip("Cao độ mặt nước biển / vực sâu toàn cục (mọi mặt đất đi được đều > 2.8m)")]
        [SerializeField] private float oceanKillY = 0.6f;

        [Tooltip("Độ sâu rơi tự do so với điểm đứng an toàn gần nhất để kích hoạt chết khi rơi từ đảo bay/cầu cao")]
        [SerializeField] private float freefallDropThreshold = 13.5f;

        [Tooltip("Thời gian rơi liên tục trên không tối thiểu (giây) mới tính là rơi vực")]
        [SerializeField] private float minAirborneSeconds = 1.15f;

        [Tooltip("Thời gian miễn nhiễm sau khi hồi sinh để tránh chết lặp (giây)")]
        [SerializeField] private float respawnGraceSeconds = 2.0f;

        [Header("Checkpoints Configuration")]
        [SerializeField] private List<CheckpointData> checkpoints = new List<CheckpointData>();

        [System.Serializable]
        public struct CheckpointData
        {
            public string name;
            public Vector3 position;
            public float triggerRadius;
            public bool isReached;

            public CheckpointData(string n, Vector3 pos, float r = 6.0f)
            {
                name = n;
                position = pos;
                triggerRadius = r;
                isReached = false;
            }
        }

        private class PlayerFallState
        {
            public Vector3 lastSafePos;
            public bool hasSafePos;
            public Vector3 prevPos;
            public float airborneTimer;
            public float safeRecordTimer;
            public float graceUntil;
            public bool isRespawning;
        }

        private readonly NetworkVariable<int> currentCheckpointIndex = new NetworkVariable<int>(
            0,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        private int localSoloCheckpoint = 0;
        private readonly Dictionary<Transform, PlayerFallState> playerStates = new Dictionary<Transform, PlayerFallState>();
        private readonly List<CharacterController> cachedPlayers = new List<CharacterController>();
        private float nextCacheTime;
        private Transform windmillJumpPadRef;
        private Vector3 windmillJumpPadSpawnPos = new Vector3(-0.11f, 38.85f, -173.09f);

        // UI Feedback (chỉ hiển thị cho người chơi cục bộ bị rơi hoặc khi lưu checkpoint)
        private float fadeAlpha = 0f;
        private Color fadeColor = new Color(0.06f, 0.01f, 0.02f, 1f);
        private string centerTitle = "";
        private string centerSub = "";
        private Color centerTitleColor = new Color(1f, 0.35f, 0.32f);
        private float centerUntil = 0f;

        private string toastText = "";
        private Color toastColor = new Color(0.55f, 1f, 0.68f);
        private float toastUntil = 0f;

        public int CurrentCheckpoint => IsNetworkActive ? currentCheckpointIndex.Value : localSoloCheckpoint;
        public bool IsNetworkActive => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening && IsSpawned;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            InitializeDefaultCheckpoints();
        }

        private void InitializeDefaultCheckpoints()
        {
            if (checkpoints.Count > 0) return;

            // Tọa độ an toàn đã xác thực 100% trên mặt đất vững chắc của từng Zone trong PlayScene3
            checkpoints.Add(new CheckpointData("Zone 1: Điểm Xuất Phát & Cầu Rút",     new Vector3(-20.20f, 6.55f, 2.80f),    7.0f));
            checkpoints.Add(new CheckpointData("Zone 2: Bục Cần Cẩu & Thang Máy",      new Vector3(-10.20f, 9.13f, -14.00f),  6.5f));
            checkpoints.Add(new CheckpointData("Zone 3: Cao Nguyên & Cầu Vịnh Cove",   new Vector3(-2.00f, 14.31f, -52.00f),  7.5f));
            checkpoints.Add(new CheckpointData("Zone 4: Tàu Đắm Sao Bắc Đẩu",          new Vector3(40.00f, 6.10f, -54.00f),   7.0f));
            checkpoints.Add(new CheckpointData("Zone 5: Đỉnh Tháp Canh & Zipline",     new Vector3(11.20f, 31.95f, -87.00f),  6.5f));
            checkpoints.Add(new CheckpointData("Zone 6: Sân Trước Cổng Lâu Đài",       new Vector3(5.00f, 24.60f, -101.00f),  7.0f));
            checkpoints.Add(new CheckpointData("Zone 7: Sân Trong Lâu Đài Hoàng Gia",  new Vector3(0.00f, 24.64f, -118.50f),  8.0f));
            checkpoints.Add(new CheckpointData("Zone 8: Thềm Đá Cối Xay Gió",          new Vector3(-0.11f, 38.85f, -173.09f), 5.5f));
            checkpoints.Add(new CheckpointData("Zone 8: Bến Đá Khinh Khí Cầu Zephyr",  new Vector3(0.00f, 44.60f, -183.00f),  8.0f));
        }

        private void EnsureWindmillPadRef()
        {
            if (windmillJumpPadRef != null) return;
            var go = GameObject.Find("Zone5_Windmill_JumpPad");
            if (go != null)
            {
                windmillJumpPadRef = go.transform;
                var col = go.GetComponentInChildren<Collider>();
                if (col != null)
                    windmillJumpPadSpawnPos = new Vector3(col.bounds.center.x, col.bounds.max.y + 0.25f, col.bounds.center.z);
                else
                    windmillJumpPadSpawnPos = go.transform.position + Vector3.up * 0.8f;
            }
        }

        private bool IsInWindmillRotorZone(Vector3 pos)
        {
            // Khu vực cánh quạt cối xay gió Zone5_Windmill_Rotor (Z ≈ -178) và xung quanh thềm đá Zone5_Windmill_JumpPad (Z ≈ -173)
            return pos.z <= -169f && pos.z >= -186f && Mathf.Abs(pos.x) <= 16f;
        }

        private void Update()
        {
            // Miễn nhiễm hoàn toàn trong Cutscene mở màn
            if (PlayScene3IntroCutscene.IsPlaying) return;

            if (Time.time >= nextCacheTime)
            {
                nextCacheTime = Time.time + 0.75f;
                RefreshPlayerCache();
            }

            if (cachedPlayers.Count == 0) return;

            TrackPlayerProgress();
            MonitorPlayerSafetyAndFalls();
        }

        private void RefreshPlayerCache()
        {
            cachedPlayers.Clear();
            foreach (var cc in FindObjectsByType<CharacterController>())
            {
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                cachedPlayers.Add(cc);
                if (!playerStates.ContainsKey(cc.transform))
                {
                    playerStates[cc.transform] = new PlayerFallState
                    {
                        lastSafePos = cc.transform.position,
                        hasSafePos = cc.transform.position.y > oceanKillY + 1.5f,
                        prevPos = cc.transform.position,
                        graceUntil = Time.time + 2.5f
                    };
                }
            }
        }

        public List<Transform> GetAllPlayerTransforms()
        {
            var list = new List<Transform>();
            for (int i = 0; i < cachedPlayers.Count; i++)
            {
                if (cachedPlayers[i] != null) list.Add(cachedPlayers[i].transform);
            }
            return list;
        }

        /// <summary>
        /// Gọi từ Cheat Console hoặc dịch chuyển kịch bản để cấp thời gian miễn nhiễm & cập nhật điểm an toàn.
        /// </summary>
        public void NotifyTeleported(Transform player, Vector3 newPos)
        {
            if (player == null) return;
            if (!playerStates.TryGetValue(player, out var st))
            {
                st = new PlayerFallState();
                playerStates[player] = st;
            }
            st.lastSafePos = newPos + Vector3.up * 0.15f;
            st.hasSafePos = newPos.y > oceanKillY + 1.5f;
            st.prevPos = newPos;
            st.airborneTimer = 0f;
            st.graceUntil = Time.time + respawnGraceSeconds;
        }

        private void TrackPlayerProgress()
        {
            for (int i = CurrentCheckpoint + 1; i < checkpoints.Count; i++)
            {
                var cp = checkpoints[i];
                for (int p = 0; p < cachedPlayers.Count; p++)
                {
                    var cc = cachedPlayers[p];
                    if (cc == null || !cc.enabled) continue;
                    Vector3 d = cc.transform.position - cp.position;
                    float horizSq = d.x * d.x + d.z * d.z;
                    if (horizSq <= cp.triggerRadius * cp.triggerRadius && Mathf.Abs(d.y) <= 4.5f)
                    {
                        SetCheckpoint(i);
                        return;
                    }
                }
            }
        }

        private bool CanControlLocally(Transform playerTf)
        {
            var netObj = playerTf.GetComponentInParent<NetworkObject>();
            if (netObj == null || !netObj.IsSpawned) return true; // Solo Dummy hoặc Offline
            return netObj.IsOwner;
        }

        private bool IsStandingOnStableGround(CharacterController cc, out Vector3 safeGroundPos)
        {
            safeGroundPos = cc.transform.position;
            if (!cc.isGrounded) return false;

            Vector3 origin = cc.transform.position + Vector3.up * 0.6f;
            if (!Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 1.5f, ~0, QueryTriggerInteraction.Ignore))
                return false;

            if (hit.collider == null) return false;
            string hitName = hit.collider.gameObject.name.ToLower();
            // Không lưu điểm đứng trên các vật thể đang di chuyển/nguy hiểm (bập bênh, thang máy, cánh quạt cối xay, mặt nước)
            if (hitName.Contains("seesaw") || hitName.Contains("oak_main_plank") ||
                hitName.Contains("crane_lift") || hitName.Contains("windmill_rotor") ||
                hitName.Contains("rotor") || hitName.Contains("blade") ||
                hitName.Contains("water") || hitName.Contains("abyss") || hitName.Contains("kill"))
            {
                return false;
            }

            if (hit.point.y <= oceanKillY + 1.2f) return false;

            safeGroundPos = hit.point + Vector3.up * 0.15f;
            return true;
        }

        private void MonitorPlayerSafetyAndFalls()
        {
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            for (int i = 0; i < cachedPlayers.Count; i++)
            {
                var cc = cachedPlayers[i];
                if (cc == null || !cc.gameObject.activeInHierarchy) continue;
                Transform tf = cc.transform;

                if (!playerStates.TryGetValue(tf, out var st)) continue;

                // Nếu CharacterController đang bị tắt (đang trượt Zipline, leo thang, bay bập bênh, Cutscene Khinh khí cầu)
                // -> Miễn nhiễm tuyệt đối và reset bộ đếm rơi!
                if (!cc.enabled || st.isRespawning)
                {
                    st.airborneTimer = 0f;
                    st.prevPos = tf.position;
                    continue;
                }

                // Chỉ kiểm tra cho nhân vật thuộc quyền điều khiển máy này (hoặc Solo Dummy)
                if (!CanControlLocally(tf))
                {
                    st.prevPos = tf.position;
                    continue;
                }

                Vector3 pos = tf.position;
                float approxVy = (pos.y - st.prevPos.y) / dt;
                st.prevPos = pos;

                // Nếu vừa teleport xa đột ngột (> 12m trong 1 frame, ví dụ dùng Cheat [TAB]) -> tự cấp miễn nhiễm!
                if (Mathf.Abs(approxVy) > 80f)
                {
                    st.airborneTimer = 0f;
                    st.graceUntil = Time.time + respawnGraceSeconds;
                    if (pos.y > oceanKillY + 1.5f) { st.lastSafePos = pos + Vector3.up * 0.15f; st.hasSafePos = true; }
                    continue;
                }

                // 1. Ghi nhận vị trí an toàn định kỳ khi đang đứng vững trên mặt đất ổn định
                if (cc.isGrounded && Mathf.Abs(approxVy) < 1.5f)
                {
                    st.airborneTimer = 0f;
                    st.safeRecordTimer += dt;
                    if (st.safeRecordTimer >= 0.25f)
                    {
                        st.safeRecordTimer = 0f;
                        if (IsStandingOnStableGround(cc, out Vector3 safePos))
                        {
                            st.lastSafePos = safePos;
                            st.hasSafePos = true;
                        }
                    }
                    continue;
                }

                // 2. Đang trong thời gian miễn nhiễm sau khi hồi sinh -> không kiểm tra rơi chết
                if (Time.time < st.graceUntil)
                {
                    st.airborneTimer = 0f;
                    continue;
                }

                // 3. Kiểm tra rơi khỏi khu vực cánh quạt Zone5_Windmill_Rotor (rơi tụt xuống dưới Y < 32.5m khi đang trên không)
                if (IsInWindmillRotorZone(pos) && pos.y < 32.5f && approxVy < -1.0f)
                {
                    TriggerFallRespawn(cc, st, "Bạn đã rơi khỏi cối xay gió!");
                    continue;
                }

                // 4. Kiểm tra rơi xuống biển / vực sâu toàn cục (Y <= 0.6m — mọi mặt đất đi được đều > 2.8m)
                if (pos.y <= oceanKillY)
                {
                    TriggerFallRespawn(cc, st, "Bạn đã rơi xuống biển sâu!");
                    continue;
                }

                // 4. Kiểm tra rơi tự do thật sự từ trên cao (cầu treo, lâu đài, đảo bay, khinh khí cầu)
                bool hasGroundBelow = Physics.Raycast(pos + Vector3.up * 0.4f, Vector3.down, 1.4f, ~0, QueryTriggerInteraction.Ignore);
                if (!hasGroundBelow && approxVy < -1.5f)
                {
                    st.airborneTimer += dt;
                }
                else if (hasGroundBelow)
                {
                    st.airborneTimer = 0f;
                }

                float dropFromSafe = st.hasSafePos ? (st.lastSafePos.y - pos.y) : 0f;
                if (st.airborneTimer >= minAirborneSeconds && approxVy < -5.5f && dropFromSafe >= freefallDropThreshold)
                {
                    TriggerFallRespawn(cc, st, "Bạn đã rơi xuống vực thẳm!");
                }
            }
        }

        private void TriggerFallRespawn(CharacterController cc, PlayerFallState st, string reason)
        {
            if (st.isRespawning) return;
            st.isRespawning = true;
            st.airborneTimer = 0f;
            StartCoroutine(RespawnPlayerRoutine(cc, st, reason));
        }

        private Vector3 ResolveSafeRespawnPosition(Transform fallingPlayer, PlayerFallState st)
        {
            EnsureWindmillPadRef();

            // Nếu rơi ở khu vực cánh quạt Zone5_Windmill_Rotor -> luôn hồi sinh thẳng về mặt trên thềm đá Zone5_Windmill_JumpPad!
            bool fellAtWindmill = (fallingPlayer != null && IsInWindmillRotorZone(fallingPlayer.position)) ||
                                  (st != null && st.hasSafePos && IsInWindmillRotorZone(st.lastSafePos));
            Vector3 candidate = fellAtWindmill
                ? windmillJumpPadSpawnPos
                : ((st != null && st.hasSafePos && st.lastSafePos.y > oceanKillY + 1.5f)
                    ? st.lastSafePos
                    : GetCheckpointPosition(CurrentCheckpoint));

            // Nếu đồng đội đang đứng ngay đúng vị trí hồi sinh, dịch nhẹ sang bên 0.9m cho thoáng
            for (int i = 0; i < cachedPlayers.Count; i++)
            {
                var other = cachedPlayers[i];
                if (other == null || other.transform == fallingPlayer) continue;
                if (Vector3.Distance(other.transform.position, candidate) < 0.85f)
                {
                    candidate += new Vector3(0.95f, 0f, 0f);
                    break;
                }
            }

            // Raycast xuống mặt đất để bảo đảm chân nhân vật đặt chuẩn trên sàn (không bao giờ kẹt lòng đất)
            if (Physics.Raycast(candidate + Vector3.up * 2.2f, Vector3.down, out RaycastHit hit, 6.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.point.y > oceanKillY + 1.0f)
                {
                    return hit.point + Vector3.up * 0.2f;
                }
            }

            return candidate + Vector3.up * 0.25f;
        }

        private IEnumerator RespawnPlayerRoutine(CharacterController cc, PlayerFallState st, string reason)
        {
            bool isDummy = cc.GetComponent<SoloCompanionDummy>() != null;
            bool showLocalOverlay = !isDummy;

            if (showLocalOverlay)
            {
                centerTitle = $"💀 {reason.ToUpper()}";
                centerSub = "Đang đưa bạn trở lại vị trí an toàn...";
                centerTitleColor = new Color(1f, 0.35f, 0.30f);
                centerUntil = Time.unscaledTime + 1.25f;
            }

            // Khóa điều khiển trong lúc mờ màn hình
            var movement = cc.GetComponent<CoreMovement>();
            bool mvWas = movement != null && movement.enabled;
            if (movement != null)
            {
                movement.ResetMovementForces();
                movement.enabled = false;
            }
            cc.enabled = false;

            // Fade tối mượt mà (0.35s)
            float t = 0f;
            while (t < 0.35f)
            {
                t += Time.unscaledDeltaTime;
                if (showLocalOverlay) fadeAlpha = Mathf.SmoothStep(0f, 0.86f, t / 0.35f);
                yield return null;
            }

            // Dịch chuyển về vị trí an toàn
            if (cc != null)
            {
                Vector3 safePos = ResolveSafeRespawnPosition(cc.transform, st);
                cc.transform.position = safePos;
                if (movement != null)
                {
                    movement.enabled = mvWas;
                    movement.SetPosition(safePos);
                    movement.ResetMovementForces();
                }
                cc.enabled = true;

                st.prevPos = safePos;
                st.airborneTimer = 0f;
                st.graceUntil = Time.time + respawnGraceSeconds;
            }

            if (showLocalOverlay)
            {
                UISoundManager.PlayConfirm();
                ShowToast("✨ Đã hồi sinh an toàn!", new Color(0.45f, 1f, 0.65f), 2.2f);
            }

            // Fade sáng trở lại (0.38s)
            t = 0f;
            while (t < 0.38f)
            {
                t += Time.unscaledDeltaTime;
                if (showLocalOverlay) fadeAlpha = Mathf.SmoothStep(0.86f, 0f, t / 0.38f);
                yield return null;
            }
            if (showLocalOverlay) fadeAlpha = 0f;

            st.isRespawning = false;
        }

        public void SetCheckpoint(int index)
        {
            index = Mathf.Clamp(index, 0, checkpoints.Count - 1);
            if (index <= CurrentCheckpoint) return;

            if (IsNetworkActive)
            {
                if (IsServer) currentCheckpointIndex.Value = index;
                else RequestSetCheckpointServerRpc(index);
            }
            else
            {
                localSoloCheckpoint = index;
            }

            ShowToast($"🚩 Đã lưu điểm hồi sinh: {checkpoints[index].name}", new Color(1f, 0.90f, 0.38f), 2.8f);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestSetCheckpointServerRpc(int index)
        {
            index = Mathf.Clamp(index, 0, checkpoints.Count - 1);
            if (index > currentCheckpointIndex.Value)
                currentCheckpointIndex.Value = index;
        }

        public Vector3 GetCheckpointPosition(int index)
        {
            if (checkpoints.Count == 0) return new Vector3(-20.20f, 6.55f, 2.80f);
            index = Mathf.Clamp(index, 0, checkpoints.Count - 1);
            return checkpoints[index].position;
        }

        /// <summary>
        /// Gọi từ các trigger rơi vực nếu có trong scene.
        /// </summary>
        public void HandlePlayerFall(Transform playerTransform)
        {
            if (playerTransform == null || PlayScene3IntroCutscene.IsPlaying) return;
            var cc = playerTransform.GetComponent<CharacterController>() ?? playerTransform.GetComponentInParent<CharacterController>();
            if (cc == null || !cc.enabled || !CanControlLocally(cc.transform)) return;

            if (!playerStates.TryGetValue(cc.transform, out var st))
            {
                st = new PlayerFallState { prevPos = cc.transform.position };
                playerStates[cc.transform] = st;
            }
            if (st.isRespawning || Time.time < st.graceUntil) return;
            TriggerFallRespawn(cc, st, "Bạn đã rơi xuống vực thẳm!");
        }

        private void ShowToast(string message, Color col, float duration)
        {
            toastText = message;
            toastColor = col;
            toastUntil = Time.unscaledTime + duration;
        }

        private void OnGUI()
        {
            if (PlayScene3IntroCutscene.IsPlaying) return;

            GUI.depth = -150;
            Color prev = GUI.color;

            if (fadeAlpha > 0.01f)
            {
                GUI.color = new Color(fadeColor.r, fadeColor.g, fadeColor.b, fadeAlpha);
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
                GUI.color = prev;
            }

            if (Time.unscaledTime < centerUntil && !string.IsNullOrEmpty(centerTitle))
            {
                var titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 26,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = centerTitleColor }
                };
                var subStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Normal,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = new Color(0.92f, 0.94f, 0.98f) }
                };
                float cy = Screen.height * 0.42f;
                GUI.Label(new Rect(0, cy, Screen.width, 38f), centerTitle, titleStyle);
                GUI.Label(new Rect(0, cy + 40f, Screen.width, 28f), centerSub, subStyle);
            }

            if (Time.unscaledTime < toastUntil && !string.IsNullOrEmpty(toastText))
            {
                var boxStyle = new GUIStyle(GUI.skin.box)
                {
                    fontSize = 14,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter,
                    normal = { textColor = toastColor }
                };
                float w = 480f;
                float h = 36f;
                GUI.backgroundColor = new Color(0.06f, 0.08f, 0.12f, 0.88f);
                GUI.Box(new Rect((Screen.width - w) * 0.5f, 88f, w, h), toastText, boxStyle);
            }

            GUI.color = prev;
        }
    }

    /// <summary>
    /// Trigger Zone gây chết khi rơi xuống vực sâu cho PlayScene3.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class PlayScene3FallDamageZone : MonoBehaviour
    {
        [Tooltip("Tên khu vực rơi vực hiển thị trên thông báo")]
#pragma warning disable CS0414
        [SerializeField] private string hazardZoneName = "Vực Thẳm";
#pragma warning restore CS0414

        private Collider triggerCollider;

        private void Awake()
        {
            triggerCollider = GetComponent<Collider>();
            if (triggerCollider != null) triggerCollider.isTrigger = true;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other == null || PlayScene3RespawnManager.Instance == null) return;
            var cc = other.GetComponent<CharacterController>() ?? other.GetComponentInParent<CharacterController>();
            if (cc != null)
            {
                PlayScene3RespawnManager.Instance.HandlePlayerFall(cc.transform);
            }
        }
    }
}
