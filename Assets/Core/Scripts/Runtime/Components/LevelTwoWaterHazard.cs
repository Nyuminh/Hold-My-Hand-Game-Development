using UnityEngine;
#if UNITY_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Level 2 swimming: a player who falls into the deep river slowly sinks and slowly loses health.
    /// Hold Space to swim up to the surface; at the surface next to a bank, press Space to climb out.
    /// Runs on every client for its own local player only (movement and stats are owner-authoritative).
    /// </summary>
    public class LevelTwoWaterHazard : MonoBehaviour
    {
        [Header("Máu")]
        [Tooltip("Máu bị trừ mỗi giây khi ở dưới nước (trừ từ từ).")]
        [SerializeField] private float damagePerSecond = 3f;

        [Tooltip("Bao nhiêu giây sau khi rơi xuống mới bắt đầu trừ máu.")]
        [SerializeField] private float damageGracePeriod = 2f;

        [Header("Bơi")]
        [Tooltip("Chân thấp hơn mặt nước bao nhiêu mét thì tính là đang ở dưới nước.")]
        [SerializeField] private float submergeThreshold = 0.25f;

        [Tooltip("Khi nổi trên mặt nước, chân nằm dưới mặt nước bao nhiêu mét (đầu nhô lên).")]
        [SerializeField] private float floatDepth = 1.1f;

        [Tooltip("Tốc độ chìm khi không bấm Space (m/s).")]
        [SerializeField] private float sinkSpeed = 0.8f;

        [Tooltip("Tốc độ ngoi lên khi giữ Space (m/s).")]
        [SerializeField] private float swimUpSpeed = 3f;

        [Tooltip("Bán kính tìm bờ để leo lên khi bấm Space ở mặt nước (m).")]
        [SerializeField] private float climbOutRadius = 2.5f;

        private bool m_InWater;
        private float m_EnteredAt;
        private float m_DamageCarry;
        private bool m_CanClimbOut;
        private float m_NextBankProbe;
        private float m_MessageUntil;

        private void Update()
        {
            var actor = LevelTwoActors.Local;
            if (actor == null || !LevelTwoActors.OnFoot(actor) || actor.CoreStats == null || actor.CoreMovement == null)
            {
                // Seated on the boat, dead or not spawned: never counts as swimming.
                m_InWater = false;
                m_CanClimbOut = false;
                return;
            }

            Vector3 pos = actor.transform.position;
            float surfaceFeetY = LevelTwoRiverCarver.WaterSurfaceY - floatDepth;
            bool inWater = LevelTwoRiverCarver.InRiver(pos.x, pos.z) &&
                           pos.y < LevelTwoRiverCarver.WaterSurfaceY - submergeThreshold;
            if (!inWater)
            {
                m_InWater = false;
                m_CanClimbOut = false;
                return;
            }

            if (!m_InWater)
            {
                m_InWater = true;
                m_EnteredAt = Time.time;
                m_DamageCarry = 0f;
                m_MessageUntil = Time.time + 3f;
            }

            Swim(actor, pos, surfaceFeetY);
            DrainHealth(actor);
        }

        private void Swim(CorePlayerManager actor, Vector3 pos, float surfaceFeetY)
        {
            var movement = actor.CoreMovement;
            bool atSurface = pos.y >= surfaceFeetY - 0.3f;
            if (!atSurface) m_CanClimbOut = false;
            else if (Time.time >= m_NextBankProbe)
            {
                m_NextBankProbe = Time.time + 0.2f;
                m_CanClimbOut = TryFindBank(pos, actor.transform, out _);
            }

            if (atSurface && SpacePressedThisFrame() && TryFindBank(pos, actor.transform, out var bank))
            {
                // Next to a bank: climb straight out onto dry ground.
                movement.ResetMovementForces();
                movement.SetPosition(bank);
                m_InWater = false;
                m_CanClimbOut = false;
                return;
            }

            float desired;
            if (SpaceHeld()) desired = pos.y < surfaceFeetY ? swimUpSpeed : 0f;
            else desired = pos.y >= surfaceFeetY - 0.05f ? -sinkSpeed * 0.5f : -sinkSpeed;
            // Don't rise above the floating height (head stays just above the water).
            if (pos.y >= surfaceFeetY && desired > 0f) desired = 0f;

            // CoreMovement adds gravity once before moving: pre-compensate so the net speed is "desired".
            movement.SetVerticalVelocity(desired - movement.gravity * Time.deltaTime);
        }

        private void DrainHealth(CorePlayerManager actor)
        {
            if (Time.time - m_EnteredAt < damageGracePeriod || damagePerSecond <= 0f) return;
            m_DamageCarry += damagePerSecond * Time.deltaTime;
            if (m_DamageCarry < 1f) return;
            float whole = Mathf.Floor(m_DamageCarry);
            m_DamageCarry -= whole;
            if (actor.CoreStats.GetCurrentValue(StatKeys.Health) <= 0f) return;
            actor.CoreStats.ModifyStat(StatKeys.Health, -whole, actor.OwnerClientId, ModificationSource.Damage);
        }

        /// <summary>Nearest dry, walkable, unobstructed ground within climbOutRadius of the swimmer.</summary>
        private bool TryFindBank(Vector3 pos, Transform self, out Vector3 landing)
        {
            landing = default;
            const int directions = 16;
            float best = float.PositiveInfinity;
            for (float radius = 0.75f; radius <= climbOutRadius + 0.01f; radius += 0.5f)
            {
                for (int i = 0; i < directions; i++)
                {
                    float angle = i * Mathf.PI * 2f / directions;
                    Vector3 probe = pos + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
                    if (!TryGetDryGround(probe, self, out var point)) continue;
                    float d = (point - pos).sqrMagnitude;
                    if (d < best) { best = d; landing = point; }
                }
                if (best < float.PositiveInfinity) return true;
            }
            return false;
        }

        private static bool TryGetDryGround(Vector3 probe, Transform self, out Vector3 point)
        {
            point = default;
            float water = LevelTwoRiverCarver.WaterSurfaceY;
            var hits = Physics.RaycastAll(new Vector3(probe.x, water + 6f, probe.z), Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore);
            RaycastHit top = default;
            bool found = false;
            foreach (var hit in hits)
            {
                if (IsIgnored(hit.collider)) continue;
                if (!found || hit.point.y > top.point.y) { top = hit; found = true; }
            }
            if (!found || top.point.y < water + 0.15f || top.point.y > water + 3f || top.normal.y < 0.65f) return false;
            if (top.collider.GetComponentInParent<RiverRockHazard>() != null) return false;

            Vector3 feet = top.point + Vector3.up * 0.1f;
            foreach (var blocker in Physics.OverlapCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.6f, 0.35f, ~0, QueryTriggerInteraction.Ignore))
                // Other players are obstacles: never stack two CharacterControllers (they pop/fall through).
                if (!blocker.transform.IsChildOf(self) && (blocker is CharacterController ||
                    blocker.GetComponentInParent<CorePlayerManager>() != null || !IsIgnored(blocker))) return false;
            point = feet;
            return true;
        }

        // Players and the boat are never "dry ground" to climb onto.
        private static bool IsIgnored(Collider col) => col == null || col is CharacterController ||
            col.GetComponentInParent<CorePlayerManager>() != null || col.GetComponentInParent<CoopWoodenBoat>() != null;

        private static bool SpaceHeld()
        {
#if UNITY_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.spaceKey.isPressed;
#else
            return Input.GetKey(KeyCode.Space);
#endif
        }

        private static bool SpacePressedThisFrame()
        {
#if UNITY_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Space);
#endif
        }

        private GUIStyle m_WaterBoxStyle;

        private void OnGUI()
        {
            if (!m_InWater) return;
            var swimmer = LevelTwoActors.Local;
            if (swimmer != null) GameplayHudRouter.PlayerWorldPrompt(this, swimmer.transform, "Space", m_CanClimbOut ? "leo lên bờ" : "ngoi lên mặt nước", hold: !m_CanClimbOut, priority: 40);
            string text = m_CanClimbOut ? "[SPACE] Leo lên bờ"
                : Time.time < m_MessageUntil ? "Rơi xuống nước! Giữ [SPACE] để ngoi lên"
                : "Đang bơi... Giữ [SPACE] để ngoi lên, bơi vào bờ để leo lên";
            if (GameplayHudRouter.IsAlertBannerActive)
            {
                if (m_CanClimbOut && GameplayHudRouter.IsUnifiedHudActive)
                {
                    GameplayHudRouter.SetContextPrompt(this, 30, text, HudNoticeKind.Action);
                }
                else
                {
                    GameplayHudRouter.SetContinuousRedAlert(this, 80, text);
                }
                return;
            }
            m_WaterBoxStyle ??= new GUIStyle(GUI.skin.box) { fontSize = 20, alignment = TextAnchor.MiddleCenter };
            GUI.Box(new Rect(Screen.width * 0.5f - 230, Screen.height * 0.2f, 460, 44), GameLocalization.Tr(text), m_WaterBoxStyle);
        }
    }
}
