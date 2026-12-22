using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    [RequireComponent(typeof(NetworkObject))]
    public sealed class GiantWatermillObstacle : NetworkBehaviour
    {
        public Transform wheel;
        public Transform safetyBoom;
        public CoopWoodenBoat boat;
        public MarshBeaconTrigger west, east;
        public float cycleSeconds = 8f;
        public float openingSeconds = 2.5f;
        // Moderator level params (LevelTuning) override the Inspector values when present.
        public float CycleSeconds => LevelTuning.Get("millCycleSeconds", cycleSeconds);
        public float OpeningSeconds => Mathf.Min(LevelTuning.Get("millOpeningSeconds", openingSeconds), CycleSeconds - 0.5f);
        private readonly NetworkVariable<double> epoch = new NetworkVariable<double>();
        private readonly NetworkVariable<bool> passed = new NetworkVariable<bool>();
        private readonly NetworkVariable<bool> bypass = new();
        private Vector3 boomClosed;
        private Vector3 lastBoat;
        private bool sampled;
        public bool Passed => passed.Value;
        public void RestoreCheckpoint(bool value) { if (IsServer) { passed.Value = value; sampled = false; epoch.Value = NetworkManager.ServerTime.Time; } }
        public bool BeaconsLit => west != null && east != null && west.Lit && east.Lit;
        public double CycleTime => IsSpawned ? (NetworkManager.ServerTime.Time - epoch.Value) % CycleSeconds : Time.time % CycleSeconds;
        public bool IsOpenWindow => BeaconsLit && CycleTime >= CycleSeconds - OpeningSeconds;
        public override void OnNetworkSpawn() { if (IsServer) { epoch.Value = NetworkManager.ServerTime.Time; bypass.Value = CampaignProgress.SkipQuest(2, "mill"); } boomClosed = safetyBoom.position; }
        private void FixedUpdate()
        {
            if (!IsSpawned) return;
            float turning = Mathf.Clamp01((float)CycleTime / (CycleSeconds - OpeningSeconds));
            // Four paddles turn for (cycle − opening) s, then dwell diagonally clear of the hull for the opening.
            // Server time gives late joiners and both peers the same angular phase.
            wheel.localRotation = Quaternion.Euler(bypass.Value ? 45f : 45f + 360f * turning, 0, 0);
            // Solving the light puzzle permanently raises the safety barrier; the
            // rotating paddles still retain their timed clearance window.
            safetyBoom.position = boomClosed + Vector3.up * (bypass.Value || BeaconsLit ? 4f : 0f);
            if (!IsServer || boat == null) return;
            var position = boat.transform.position;
            if (IsOpenWindow && boat.HasCoopCrew && boat.HasRecentStroke && boat.CurrentSpeed >= 6 &&
                position.z > transform.position.z - 10 && position.z < transform.position.z &&
                Vector3.Dot(boat.GetBoatWorldForward(), Vector3.forward) > 0.96f) boat.BeginRiverDash();
            if (sampled) TryPass(lastBoat, position);
            lastBoat = position; sampled = true;
        }
        public bool TryPass(Vector3 from, Vector3 to)
        {
            if (!IsServer || Passed || !IsOpenWindow || boat == null || !boat.HasCoopCrew || !boat.HasRecentStroke ||
                boat.CurrentSpeed < 5 || Vector3.Dot(boat.GetBoatWorldForward(), Vector3.forward) < 0.96f ||
                (to - from).sqrMagnitude > 100 || from.z >= transform.position.z + 2 || to.z < transform.position.z + 2 ||
                Mathf.Abs(to.x - transform.position.x) > 6) return false;
            passed.Value = true; return true;
        }
        private static string Seconds(float value) =>
            value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture).Replace('.', ',');
        private void OnGUI()
        {
            if (bypass.Value || boat == null || Mathf.Abs(boat.transform.position.z - transform.position.z) > 18) return;
            string msg = !BeaconsLit ? "Thắp sáng cả hai hải đăng để mở đường qua cối xay." :
                IsOpenWindow ? "CỬA MỞ! Con giữ thẳng mũi thuyền. Ba nhấn Space liên tục để nước rút!" :
                "Chờ cối xay dừng ở góc chéo. Chu kỳ " + Seconds(CycleSeconds) + " giây, khoảng trống " + Seconds(OpeningSeconds) + " giây.";
            GameplayHudRouter.SetObjective(this, 32, !BeaconsLit ? "Thắp sáng hai hải đăng để mở đường qua cối xay"
                : IsOpenWindow ? "CỬA MỞ! Chèo thật nhanh qua cối xay!" : "Chờ cối xay dừng rồi chèo qua khe hở");
            if (GameplayHudRouter.IsUnifiedHudActive)
            {
                GameplayHudRouter.SetContinuousQuest(this, 32, "MÀN 2 · CỐI XAY", "Vượt Cối Xay Nước Khổng Lồ", msg);
                return;
            }
            GUI.Box(new Rect(20, 85, 650, 60), GameLocalization.Tr(msg));
        }
    }
}
