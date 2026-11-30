using UnityEngine;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Level 2: a player who falls into the river (off the boat, dock or bank) loses health
    /// on entry and every second while in the water, then is pulled back to the last dry spot.
    /// Runs on every client for its own local player only (stats are owner-authoritative).
    /// </summary>
    public class LevelTwoWaterHazard : MonoBehaviour
    {
        [Tooltip("Máu bị trừ ngay khi rơi xuống nước.")]
        [SerializeField] private float entryDamage = 15f;

        [Tooltip("Máu bị trừ mỗi giây khi còn ở dưới nước.")]
        [SerializeField] private float damagePerSecond = 10f;

        [Tooltip("Sau bao nhiêu giây dưới nước thì được kéo về chỗ khô gần nhất.")]
        [SerializeField] private float rescueDelay = 3f;

        [Tooltip("Chân người chơi thấp hơn mặt nước bao nhiêu mét thì tính là rơi xuống nước.")]
        [SerializeField] private float submergeThreshold = 0.25f;

        private bool m_InWater;
        private float m_WaterTime;
        private float m_NextTick;
        private bool m_HasSafePoint;
        private Vector3 m_LastSafePoint;
        private float m_MessageUntil;

        private void Update()
        {
            var actor = LevelTwoActors.Local;
            if (actor == null || !LevelTwoActors.OnFoot(actor) || actor.CoreStats == null)
            {
                // Seated on the boat, dead or not spawned: never counts as swimming.
                m_InWater = false;
                return;
            }

            Vector3 pos = actor.transform.position;
            bool inWater = LevelTwoRiverCarver.InRiver(pos.x, pos.z) &&
                           pos.y < LevelTwoRiverCarver.WaterSurfaceY - submergeThreshold;

            if (!inWater)
            {
                m_InWater = false;
                if (actor.CoreMovement != null && actor.CoreMovement.IsGrounded)
                {
                    m_LastSafePoint = pos;
                    m_HasSafePoint = true;
                }
                return;
            }

            if (!m_InWater)
            {
                m_InWater = true;
                m_WaterTime = 0f;
                m_NextTick = Time.time + 1f;
                m_MessageUntil = Time.time + 2.5f;
                Damage(actor, entryDamage);
                return;
            }

            m_WaterTime += Time.deltaTime;
            if (Time.time >= m_NextTick)
            {
                m_NextTick += 1f;
                Damage(actor, damagePerSecond);
            }

            if (m_WaterTime >= rescueDelay && LevelOnePlayer.IsAlive(actor) && TryGetRescuePoint(out var rescue))
            {
                actor.CoreMovement.ResetMovementForces();
                actor.CoreMovement.SetPosition(rescue);
                m_InWater = false;
            }
        }

        private bool TryGetRescuePoint(out Vector3 point)
        {
            if (m_HasSafePoint)
            {
                point = m_LastSafePoint + Vector3.up * 0.3f;
                return true;
            }
            // No dry ground visited yet (e.g. fell straight off the boat): climb back onto the boat.
            var boat = FindAnyObjectByType<CoopWoodenBoat>();
            point = boat != null ? boat.transform.position + Vector3.up * 1.2f : Vector3.zero;
            return boat != null;
        }

        private static void Damage(CorePlayerManager actor, float amount)
        {
            if (amount <= 0f || actor.CoreStats.GetCurrentValue(StatKeys.Health) <= 0f) return;
            actor.CoreStats.ModifyStat(StatKeys.Health, -amount, actor.OwnerClientId, ModificationSource.Damage);
        }

        private void OnGUI()
        {
            if (Time.time > m_MessageUntil && !m_InWater) return;
            var style = new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width * 0.5f - 170, Screen.height * 0.2f, 340, 44),
                "Rơi xuống nước! Đang mất máu...", style);
        }
    }
}
