using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Blocks.Gameplay.Core
{
    [RequireComponent(typeof(NetworkObject), typeof(AudioSource))]
    public sealed class CoopTetherChain : NetworkBehaviour
    {
        // Rút ngắn dây xích 3m (từ 9.5m xuống 6.5m) theo yêu cầu người dùng
        public const float Length = 6.5f;
        const float RespawnDelay = 3f;
        // After a checkpoint teleport, the teleport RPC lands before the replicated `suspended` value and the
        // partner's new position. Ignore the tether for a moment so stale data can't drag a player back.
        const float RespawnGrace = 1.5f;
        // Per-frame displacement above this is treated as a teleport, not movement.
        const float TeleportJump = 5f;
        // Both players must stay settled this long before the chain is re-attached.
        const float StableSeconds = .75f;
        float graceUntil = -1f;
        bool detached = true;
        float stableSince = -1f;
        Vector3 lastDadPos, lastChildPos;
        CorePlayerManager trackedDad, trackedChild;
        /// <summary>True while the chain is temporarily detached after a respawn/teleport.</summary>
        public bool IsDetached => detached;
        [Header("Dải lụa (thay cho xích sắt)")]
        [Tooltip("Vẽ dây nối 2 cha con dạng dải tơ lụa mềm. Tắt để dùng lại mô hình xích sắt (chainModel).")]
        public bool silkRibbon = true;
        [Tooltip("Vật liệu tùy chọn cho dải lụa. Để trống sẽ tự tạo vật liệu bóng mịn theo silkColor.")]
        public Material silkMaterial;
        public Color silkColor = new(0.80f, 0.13f, 0.22f, 1f);
        [Range(0.02f, 0.2f)] public float silkWidth = 0.075f;
        [Header("Xích sắt (legacy)")]
        public GameObject chainModel;
        public AudioClip clink;
        [Tooltip("Tiếng xích loop: càng căng/càng lắc càng to và gắt (3D, đặt ở giữa dây).")]
        public AudioClip rattleLoop;
        [Range(0f, 1f)] public float rattleMaxVolume = 0.55f;
        public UnityEngine.Audio.AudioMixerGroup rattleMixerGroup;
        AudioSource rattle;
        Vector3 lastRattleMid;
        float rattleLevel;
        public AbyssFallTrigger abyss;
        public event System.Action CrewFell;
        readonly NetworkVariable<int> suspended = new(); // 2: Child hanging, 3: Dad has pulled the pair into the abyss
        readonly NetworkVariable<float> deployedLength = new(Length);
        public float DeployedLength => deployedLength.Value;
        bool pullKeyWasDown;
        CorePlayerManager bracedDad;
        readonly NetworkVariable<bool> hauling = new();
        readonly NetworkVariable<bool> isChainEnabled = new(true);
        public bool IsChainEnabled => isChainEnabled.Value;
        public bool IsSuspended => suspended.Value == 2;
        public bool CrewIsFalling => suspended.Value == 3;
        public void RequestHaul() { RequestSetHauling(true); }

        public void SetChainEnabled(bool enabled)
        {
            if (!IsSpawned) return;
            if (IsServer)
            {
                isChainEnabled.Value = enabled;
                if (!enabled)
                {
                    chain?.Hide();
                    ClearCatch();
                }
            }
            else
            {
                SetChainEnabledRpc(enabled);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void SetChainEnabledRpc(bool enabled, RpcParams rpc = default)
        {
            SetChainEnabled(enabled);
        }

        public void RequestSetHauling(bool isPulling)
        {
            if (!IsSpawned || !dad || !dad.IsOwner || (isPulling && !IsSuspended)) return;
            if (IsServer)
            {
                SetHaulingInternal(isPulling);
            }
            else
            {
                SetHaulingRpc(isPulling);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void SetHaulingRpc(bool isPulling, RpcParams rpc = default)
        {
            var anchor = dad;
            if (anchor && anchor.OwnerClientId == rpc.Receive.SenderClientId)
            {
                SetHaulingInternal(isPulling);
            }
        }

        void SetHaulingInternal(bool isPulling)
        {
            if (isPulling && (!IsChainEnabled || !IsSuspended || !dad || !Supported(dad))) return;
            if (hauling.Value != isPulling)
            {
                hauling.Value = isPulling;
                if (isPulling)
                {
                    ClinkRpc();
                    nextSound = Time.time + 0.45f;
                }
            }
        }
        CorePlayerManager dad, child;
        Transform dadHand, childHand;
        HangingChain chain;
        public bool ChainVisible => chain != null && chain.Visible;
        Vector3? caughtEdge;
        Vector3 edgeInward;
        bool wasTaut;
        float recoverAt;
        float nextSound;
        // Seconds Dad has been hauling the current catch (Child owner side); see ForceLandingAfter.
        float haulHeld;
        const float ForceLandingAfter = 2.5f;

        /// <summary>Segments currently simulated/drawn; shrinks while Dad reels the tether in.</summary>
        public int ActiveSegments => chain?.ActiveSegments ?? 0;
        bool wasEnabled;

        public override void OnNetworkSpawn()
        {
            if (silkRibbon) chain = new HangingChain(transform, silkMaterial ? silkMaterial : CreateSilkMaterial(silkColor), silkWidth, Length);
            else if (chainModel) chain = new HangingChain(transform, chainModel, Length);
        }

        static Material CreateSilkMaterial(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard") ?? Shader.Find("Sprites/Default");
            var material = new Material(shader) { name = "Silk Ribbon (runtime)" };
            material.color = color;
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", .72f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .72f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            // The ribbon mesh already carries its own back face, so default back-face culling stays on.
            return material;
        }

        public override void OnNetworkDespawn()
        {
            ReleaseStance();
            chain?.Hide();
        }

        void ReleaseStance()
        {
            if (bracedDad && LevelOnePlayer.IsAlive(bracedDad)) bracedDad.SetMovementInputEnabled(true);
            bracedDad = null;
        }

        void LateUpdate()
        {
            if (!IsSpawned || !isChainEnabled.Value)
            {
                wasEnabled = false;
                FadeRattle();
                ReleaseStance();
                if (dad) dad.GetComponentInChildren<CoreAnimator>()?.SetPullingRope(false);
                chain?.Hide();
                return;
            }
            if (!wasEnabled)
            {
                // Just switched on (K): never yank players together; attach once they are settled and close enough.
                wasEnabled = true;
                Detach(0f);
            }
            if (!LevelOnePlayer.IsAlive(dad) || !LevelOnePlayer.IsAlive(child))
            {
                dad = child = null;
                foreach (var actor in LevelTwoActors.All)
                {
                    if (!LevelOnePlayer.IsAlive(actor)) continue;
                    if (LevelOnePlayer.IsDad(actor)) dad = actor;
                    else child = actor;
                }
                chain?.Hide();
                if (!dad || !child) { FadeRattle(); if (IsServer) ClearCatch(); return; }
                dadHand = Hand(dad, HumanBodyBones.RightHand);
                childHand = Hand(child, HumanBodyBones.LeftHand);
                // A player (re)spawned: detach the chain until the pair is settled again.
                Detach(RespawnGrace);
            }

            // Any sudden position jump (checkpoint respawn, debug/tool teleport, late network snap)
            // detaches the chain; it is only re-attached once both players are stable.
            DetectTeleport();
            if (detached && !TryReattach())
            {
                caughtEdge = null;
                wasTaut = false;
                pullKeyWasDown = false;
                if (IsServer && (suspended.Value != 0 || hauling.Value)) ClearCatch();
                ReleaseStance();
                dad.GetComponentInChildren<CoreAnimator>()?.SetPullingRope(false);
                chain?.Hide();
                FadeRattle();
                return;
            }

            Vector3 a = Anchor(dad, dadHand), b = Anchor(child, childHand);
            float distance = Vector3.Distance(a, b);
            UpdateRattle(a, b, distance);
            if (IsServer)
            {
                bool dadBelow = abyss != null && abyss.Below(dad.transform);
                bool childBelow = (abyss != null && abyss.Below(child.transform)) ||
                                  (dad.transform.position.y - child.transform.position.y > .8f);
                childBelow &= !Supported(child);
                if (dadBelow && suspended.Value != 3)
                {
                    suspended.Value = 3;
                    hauling.Value = false;
                    recoverAt = Time.time + RespawnDelay;
                }
                if (suspended.Value == 3 && Time.time >= recoverAt)
                {
                    CrewFell?.Invoke();
                    return;
                }
                if (suspended.Value == 0 && childBelow && Supported(dad)) suspended.Value = 2;
                if (distance > Length && !wasTaut && Time.time >= nextSound)
                { ClinkRpc(); nextSound = Time.time + .65f; }
                wasTaut = distance > Length;
            }

            if (!IsSuspended) caughtEdge = null;
            else if (!caughtEdge.HasValue && TryFindCliffEdge(dad.transform.position, child.transform.position, out var edge, out var normal))
            {
                caughtEdge = edge;
                edgeInward = -Vector3.ProjectOnPlane(normal, Vector3.up).normalized;
            }
            Vector3? cliffEdge = caughtEdge;

            if (IsServer && hauling.Value && IsSuspended)
            {
                if (!Supported(dad)) SetHaulingInternal(false);
                else
                {
                    float minimum = cliffEdge.HasValue ? Vector3.Distance(a, cliffEdge.Value) + .25f : .5f;
                    deployedLength.Value = Mathf.MoveTowards(DeployedLength, Mathf.Min(DeployedLength, minimum), 5f * Time.deltaTime);
                }
            }
            UpdateCrew(cliffEdge);

            if (!IsSuspended)
            {
                ConstrainHands(b - a);
            }

            float? groundY = null;
            if (suspended.Value == 0 && TryFloor(dad, out var dadFloor) && TryFloor(child, out var childFloor) &&
                Mathf.Abs(dadFloor.point.y - childFloor.point.y) < .08f)
                groundY = (dadFloor.point.y + childFloor.point.y) * .5f;
            chain?.Step(Anchor(dad, dadHand), Anchor(child, childHand), Time.deltaTime, DeployedLength, cliffEdge, groundY);

            // Cập nhật Animation kéo dây (Pulling A Rope / Pull Chain) trên Ba
            UpdateDadPullAnimation();
        }

        void UpdateDadPullAnimation()
        {
            if (bracedDad && (!hauling.Value || !IsSuspended || bracedDad != dad)) ReleaseStance();
            if (dad == null) return;
            if (hauling.Value && IsSuspended && dad.IsOwner && dad.MovementInputEnabled)
            {
                dad.SetMovementInputEnabled(false);
                bracedDad = dad;
            }
            var dadAnimator = dad.GetComponentInChildren<CoreAnimator>();
            if (dadAnimator != null)
            {
                dadAnimator.SetPullingRope(hauling.Value);
            }

            // Xoay mặt Ba hướng về phía Con khi đang kéo
            if (hauling.Value && child != null)
            {
                Vector3 toChild = child.transform.position - dad.transform.position;
                toChild.y = 0;
                if (toChild.sqrMagnitude > 0.05f)
                {
                    dad.transform.rotation = Quaternion.Slerp(dad.transform.rotation, Quaternion.LookRotation(toChild), 10f * Time.deltaTime);
                }
            }
        }

        void UpdateCrew(Vector3? cliffEdge)
        {
            if (suspended.Value == 3)
            {
                if (child.IsOwner)
                {
                    var fallTarget = dad.transform.position + Vector3.down;
                    child.CoreMovement.SetPosition(Vector3.MoveTowards(child.transform.position, fallTarget, 30f * Time.deltaTime), false);
                    child.CoreMovement.SetVerticalVelocity(-9f);
                }
                return;
            }

            var fallen = child;
            var anchor = dad;

            if (!IsSuspended)
            {
                pullKeyWasDown = false;
                return;
            }
            if (anchor.IsOwner && !anchor.TryGetComponent<SoloCompanionDummy>(out _))
            {
                GameplayHudRouter.PlayerWorldPrompt(this, anchor.transform, "G", "kéo Con lên", hold: true, priority: 45);
                bool pullPressed = false;
#if ENABLE_INPUT_SYSTEM
                if (Keyboard.current != null)
                {
                    pullPressed = Keyboard.current.gKey.isPressed;
                }
#else
                pullPressed = Input.GetKey(KeyCode.G);
#endif

                if (pullPressed != pullKeyWasDown)
                {
                    pullKeyWasDown = pullPressed;
                    RequestSetHauling(pullPressed);
                }
            }

            if (hauling.Value && anchor.IsOwner)
                anchor.CoreMovement.ResetMovementForces();
            if (IsServer && hauling.Value && Time.time >= nextSound)
            {
                ClinkRpc();
                nextSound = Time.time + .35f;
            }

            // Reeling the full ribbon takes ~1.3 s. If Dad has been hauling much longer than that the Child is
            // snagged on geometry (corner, lip, wall): lift them out anyway so a rescue can never get stuck.
            haulHeld = hauling.Value ? haulHeld + Time.deltaTime : 0f;
            bool forceLanding = haulHeld >= ForceLandingAfter;

            if (!fallen.IsOwner || !fallen.TryGetComponent<CharacterController>(out var cc) || !cc.enabled) return;
            Vector3 hand = Anchor(anchor, dadHand);
            Vector3 pivot = cliffEdge ?? hand;
            Vector3 inward = cliffEdge.HasValue ? edgeInward : Vector3.zero;
            if (inward == Vector3.zero)
                inward = Vector3.ProjectOnPlane(anchor.transform.position - fallen.transform.position, Vector3.up).normalized;
            if (inward == Vector3.zero) inward = -anchor.transform.forward;
            float floorY = cliffEdge?.y ?? anchor.transform.position.y;
            Vector3 feet = fallen.transform.position;
            float horizontal = Vector3.ProjectOnPlane(feet - pivot, Vector3.up).magnitude;
            float hangingLength = Mathf.Max(.25f, DeployedLength - Vector3.Distance(hand, pivot));
            if (forceLanding || ((hauling.Value || hangingLength < 1.5f) && feet.y >= floorY - 1.2f && horizontal < 2f))
            {
                bool found = TryFindLanding(anchor, cliffEdge, inward, cc, out var landing);
                if (found || forceLanding)
                {
                    // Last resort: right next to Dad; the CharacterController resolves any small overlap.
                    if (!found) landing = anchor.transform.position + inward * .6f + Vector3.up * .1f;
                    fallen.CoreMovement.SetPosition(landing);
                    fallen.CoreMovement.ResetMovementForces();
                    haulHeld = 0f;
                    FinishRpc();
                    return;
                }
            }

            // Leave room for the capsule outside the wall as the free span shortens.
            Vector3 target = pivot - inward * (cc.radius + cc.skinWidth + .08f)
                - Vector3.up * hangingLength;
            if (cliffEdge.HasValue && hangingLength < 1.2f)
                target.y += (1.2f - hangingLength);
            // Keep the whole capsule outside the lip. The animated hand can be
            // closer to the wall than its centre, especially on the tutorial bot.
            Vector3 correction = target - cc.bounds.center;
            correction.y = target.y - Anchor(fallen, childHand).y;
            fallen.CoreMovement.SetVerticalVelocity(0f);
            cc.Move(Vector3.ClampMagnitude(correction, 12f * Time.deltaTime));
        }

        /// <summary>
        /// Finds the lip of Dad's floor the ribbon hangs over. Always measured by walking Dad's own floor outward
        /// (never from the Child, whose capsule may be pressed into a wall and would put the lip inside the rock).
        /// When the drop is not on the straight Dad→Child line (Child almost under Dad, inner corners) the nearest
        /// drop around Dad is used, biased toward the Child's side.
        /// </summary>
        bool TryFindCliffEdge(Vector3 dadPos, Vector3 childPos, out Vector3 cliffEdge, out Vector3 cliffNormal)
        {
            cliffEdge = Vector3.zero;
            cliffNormal = Vector3.zero;

            // Xác định cao độ sàn thực tế dưới chân Ba
            float floorY = dadPos.y;
            if (CastSolid(dadPos + Vector3.up * 0.5f, Vector3.down, 1.5f, out var floorHit)) floorY = floorHit.point.y;

            // Chỉ tìm mép vực khi Con đang ở thấp hơn sàn của Ba
            if (childPos.y >= floorY - 0.25f) return false;

            Vector3 toChildH = new Vector3(childPos.x - dadPos.x, 0f, childPos.z - dadPos.z);
            float distH = toChildH.magnitude;
            Vector3 preferred = distH > .1f ? toChildH / distH : Vector3.zero;

            bool found = false;
            Vector3 bestDir = Vector3.zero;
            float bestDistance = 0f;
            if (preferred != Vector3.zero && TryEdgeAlong(dadPos, preferred, floorY, Mathf.Max(distH + 1f, 2f), out float direct))
            {
                found = true; bestDir = preferred; bestDistance = direct;
            }
            else
            {
                float bestScore = float.MaxValue;
                for (int k = 0; k < 16; k++)
                {
                    Vector3 dir = Quaternion.Euler(0f, k * 22.5f, 0f) * Vector3.forward;
                    if (!TryEdgeAlong(dadPos, dir, floorY, 4f, out float d)) continue;
                    float score = d - Vector3.Dot(dir, preferred) * 1.5f;
                    if (score < bestScore) { bestScore = score; found = true; bestDir = dir; bestDistance = d; }
                }
            }
            if (!found) return false;

            cliffNormal = bestDir;
            cliffEdge = dadPos + bestDir * (bestDistance + .04f);
            cliffEdge.y = floorY + .035f;
            // A thin lip or rounded rim can still overlap the pivot: lift it until it is in open air.
            for (int i = 0; i < 8 && Blocked(cliffEdge, cliffEdge, .04f); i++) cliffEdge.y += .05f;
            return true;
        }

        /// <summary>Walks Dad's floor along <paramref name="dir"/>; returns the distance of the last floor point before a drop.</summary>
        static bool TryEdgeAlong(Vector3 origin, Vector3 dir, float floorY, float maxDistance, out float edge)
        {
            edge = 0f;
            float low = 0f, high = -1f;
            Vector3 previous = new Vector3(origin.x, floorY + .3f, origin.z);
            for (float d = .25f; d <= maxDistance; d += .25f)
            {
                Vector3 p = origin + dir * d;
                Vector3 waist = new Vector3(p.x, floorY + .3f, p.z);
                // A wall before any drop: this is not the side the Child fell off.
                if (CastSolid(previous, waist - previous, Vector3.Distance(previous, waist), out _)) return false;
                previous = waist;
                if (HasFloor(p, floorY)) { low = d; continue; }
                high = d;
                break;
            }
            if (high < 0f) return false;
            for (int i = 0; i < 6; i++)
            {
                float mid = (low + high) * .5f;
                if (HasFloor(origin + dir * mid, floorY)) low = mid; else high = mid;
            }
            edge = low;
            return true;
        }

        static bool HasFloor(Vector3 p, float floorY) =>
            CastSolid(new Vector3(p.x, floorY + .35f, p.z), Vector3.down, .7f, out var hit) && Mathf.Abs(hit.point.y - floorY) < .35f;

        /// <summary>Safe standing spot on Dad's level: just inside the lip first, then around Dad.</summary>
        static bool TryFindLanding(CorePlayerManager dadActor, Vector3? edge, Vector3 inward, CharacterController cc, out Vector3 spot)
        {
            Vector3 dadPos = dadActor.transform.position;
            Vector3 side = Vector3.Cross(Vector3.up, inward).normalized;
            float minY = dadPos.y - .5f;
            float slope = Mathf.Cos(cc.slopeLimit * Mathf.Deg2Rad);
            float radius = Mathf.Max(.1f, cc.radius);
            float height = Mathf.Max(cc.height, radius * 2f);
            int count = 0;
            if (edge.HasValue)
            {
                Vector3 e = edge.Value;
                LandingCandidates[count++] = e + inward;
                LandingCandidates[count++] = e + inward * .7f;
                LandingCandidates[count++] = e + inward + side * .7f;
                LandingCandidates[count++] = e + inward - side * .7f;
            }
            LandingCandidates[count++] = dadPos + inward * .9f;
            LandingCandidates[count++] = dadPos + side * .9f;
            LandingCandidates[count++] = dadPos - side * .9f;
            LandingCandidates[count++] = dadPos - inward * .9f;
            for (int i = 0; i < count; i++)
            {
                Vector3 c = LandingCandidates[i];
                if (!CastSolid(new Vector3(c.x, dadPos.y + 1.5f, c.z), Vector3.down, 3f, out var top)) continue;
                if (top.point.y < minY || top.normal.y < slope) continue;
                Vector3 bottom = top.point + Vector3.up * (radius + .06f);
                Vector3 head = top.point + Vector3.up * (height - radius + .02f);
                if (Blocked(bottom, head, radius * .9f)) continue;
                spot = top.point + Vector3.up * .08f;
                return true;
            }
            spot = default;
            return false;
        }

        static readonly Vector3[] LandingCandidates = new Vector3[8];
        static readonly RaycastHit[] HitBuffer = new RaycastHit[16];
        static readonly Collider[] OverlapBuffer = new Collider[16];

        /// <summary>Nearest non-player hit (players' CharacterControllers are ignored, unlike a plain Raycast).</summary>
        static bool CastSolid(Vector3 origin, Vector3 direction, float distance, out RaycastHit hit)
        {
            hit = default;
            if (distance <= 0f || direction == Vector3.zero) return false;
            int n = Physics.RaycastNonAlloc(origin, direction.normalized, HitBuffer, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < n; i++)
            {
                if (HitBuffer[i].collider is CharacterController) continue;
                if (!found || HitBuffer[i].distance < hit.distance) { hit = HitBuffer[i]; found = true; }
            }
            return found;
        }

        static bool Blocked(Vector3 bottom, Vector3 top, float radius)
        {
            int n = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, OverlapBuffer,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (OverlapBuffer[i] is not CharacterController) return true;
            return false;
        }

        static Transform Hand(CorePlayerManager actor, HumanBodyBones bone)
        {
            foreach (var animator in actor.GetComponentsInChildren<Animator>())
                if (animator.isHuman && animator.GetBoneTransform(bone) is Transform hand) return hand;
            return null;
        }

        static bool Supported(CorePlayerManager actor) => TryFloor(actor, out _);

        static bool TryFloor(CorePlayerManager actor, out RaycastHit hit) =>
            Physics.Raycast(actor.transform.position + Vector3.up * .15f, Vector3.down, out hit, .65f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && hit.collider is not CharacterController;

        static Vector3 Anchor(CorePlayerManager actor, Transform hand) =>
            hand ? hand.position : actor.transform.position + Vector3.up;

        /// <summary>
        /// Giảm độ giật/thòng đột ngột của xích khi di chuyển trên mặt đất:
        /// Áp dụng lực đàn hồi mượt mà thay vì giật giật 100% trong 1 frame đơn lẻ.
        /// </summary>
        void ConstrainHands(Vector3 span)
        {
            float distance = span.magnitude;
            if (distance <= Length) return;

            var direction = span / distance;
            float excess = distance - Length;
            var first = dad.GetComponent<CharacterController>();
            var second = child.GetComponent<CharacterController>();
            bool moveDad = dad.IsOwner && first.enabled && !IsSuspended && !hauling.Value;
            bool moveChild = child.IsOwner && second.enabled;

            // Lực kéo đàn hồi êm dịu, chống giật mạnh đột ngột
            float pullSpeed = Mathf.Clamp(excess * 7.5f, 2.0f, 16.0f);
            float pullAmount = Mathf.Min(excess, pullSpeed * Time.deltaTime + 0.10f * excess);

            if (moveDad && moveChild)
            {
                var before = dad.transform.position;
                float halfPull = pullAmount * 0.5f;
                first.Move(direction * halfPull);
                excess -= Vector3.Dot(dad.transform.position - before, direction);
                second.Move(-direction * halfPull);
            }
            else if (moveChild)
            {
                second.Move(-direction * pullAmount);
            }
            else if (moveDad)
            {
                first.Move(direction * pullAmount);
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void FinishRpc(RpcParams rpc = default)
        {
            if (IsSuspended && child && child.OwnerClientId == rpc.Receive.SenderClientId) ClearCatch();
        }

        void ClearCatch()
        {
            caughtEdge = null;
            deployedLength.Value = Length;
            suspended.Value = 0;
            hauling.Value = false;
            UpdateDadPullAnimation();
        }

        /// <summary>Call on every peer right before a checkpoint teleport.</summary>
        public void BeginRespawnGrace() => Detach(RespawnGrace);

        /// <summary>Detach the chain locally; it re-attaches by itself once both players are stable.</summary>
        public void Detach(float minSeconds)
        {
            detached = true;
            stableSince = -1f;
            graceUntil = Mathf.Max(graceUntil, Time.time + minSeconds);
        }

        void DetectTeleport()
        {
            Vector3 d = dad.transform.position, c = child.transform.position;
            if (trackedDad == dad && trackedChild == child &&
                ((d - lastDadPos).sqrMagnitude > TeleportJump * TeleportJump ||
                 (c - lastChildPos).sqrMagnitude > TeleportJump * TeleportJump))
                Detach(.5f);
            trackedDad = dad; trackedChild = child;
            lastDadPos = d; lastChildPos = c;
        }

        bool TryReattach()
        {
            bool stable = Time.time >= graceUntil &&
                // Wait for the server's reset to replicate, so a stale "falling" state can't grab anyone.
                suspended.Value == 0 && !hauling.Value &&
                Supported(dad) && Supported(child) &&
                (abyss == null || (!abyss.Below(dad.transform) && !abyss.Below(child.transform))) &&
                Vector3.Distance(dad.transform.position, child.transform.position) <= Length - .5f;
            if (!stable) { stableSince = -1f; return false; }
            if (stableSince < 0f) { stableSince = Time.time; return false; }
            if (Time.time - stableSince < StableSeconds) return false;
            detached = false;
            ResetDeployedLength();
            return true;
        }

        void ResetDeployedLength()
        {
            if (IsServer && !Mathf.Approximately(deployedLength.Value, Length)) deployedLength.Value = Length;
        }

        public void ResetForCheckpoint()
        {
            BeginRespawnGrace();
            if (IsServer) ClearCatch();
            chain?.Hide();
            UpdateDadPullAnimation();
        }

        // Chạy trên mọi client từ vị trí 2 nhân vật đã đồng bộ: không cần thêm networking.
        void UpdateRattle(Vector3 a, Vector3 b, float distance)
        {
            if (!rattleLoop || silkRibbon) return; // Tiếng xích kim loại không hợp với dải lụa.
            if (!rattle)
            {
                var go = new GameObject("ChainRattleAudio");
                go.transform.SetParent(transform, false);
                rattle = go.AddComponent<AudioSource>();
                rattle.clip = rattleLoop;
                rattle.loop = true;
                rattle.playOnAwake = false;
                rattle.spatialBlend = .7f;
                rattle.minDistance = 4f;
                rattle.maxDistance = 30f;
                rattle.rolloffMode = AudioRolloffMode.Linear;
                rattle.dopplerLevel = 0f;
                rattle.volume = 0f;
                rattle.outputAudioMixerGroup = rattleMixerGroup;
                rattle.time = Random.Range(0f, rattleLoop.length);
                rattle.Play();
                lastRattleMid = (a + b) * .5f;
            }

            Vector3 mid = (a + b) * .5f;
            float dt = Mathf.Max(Time.deltaTime, .0001f);
            float speed = Vector3.Distance(mid, lastRattleMid) / dt;
            lastRattleMid = mid;
            rattle.transform.position = mid;

            // Độ căng: 0 khi dây chùng (< 60% chiều dài), 1 khi kéo căng hết cỡ hoặc đang treo người dưới vực.
            float tension = Mathf.Clamp01((distance - Length * .6f) / (Length * .4f));
            if (IsSuspended || hauling.Value || CrewIsFalling) tension = 1f;
            float motion = Mathf.Clamp01(speed / 5f) * .5f;
            float target = Mathf.Max(tension, motion);

            rattleLevel = Mathf.MoveTowards(rattleLevel, target, dt * (target > rattleLevel ? 4f : 1.5f));
            rattle.volume = rattleLevel * rattleLevel * rattleMaxVolume;
            rattle.pitch = Mathf.Lerp(.85f, 1.2f, tension);
        }

        void FadeRattle()
        {
            if (!rattle) return;
            rattleLevel = Mathf.MoveTowards(rattleLevel, 0f, Time.deltaTime * 2f);
            rattle.volume = rattleLevel * rattleLevel * rattleMaxVolume;
        }

        [Rpc(SendTo.Everyone)]
        void ClinkRpc()
        {
            if (clink && !silkRibbon) GetComponent<AudioSource>().PlayOneShot(clink, .65f);
        }
    }
}
