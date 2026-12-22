using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Blocks.Gameplay.Core.QuestTools
{
    public sealed class QuestNavigator
    {
        private struct QuestKind
        {
            public Type type;
            public string label;
            public QuestKind(Type type, string label) { this.type = type; this.label = label; }
        }

        public sealed class QuestEntry
        {
            public string scene;
            public string kind;
            public string name;
            public Transform target;
            public Transform approach;
            public Component quest;
            public int order;
        }

        // Order = rough gameplay order inside a level; the list is sorted by it.
        private static readonly QuestKind[] Kinds =
        {
            // Tutorial
            new QuestKind(typeof(TutorialJumpPad), "Tutorial · Jump Pad"),
            // Level 1
            new QuestKind(typeof(FallenTreeObstacle), "Cây đổ"),
            new QuestKind(typeof(BrokenChasmObstacle), "Vực gãy"),
            new QuestKind(typeof(MudslideRunTrigger), "Lở bùn"),
            new QuestKind(typeof(CastleCourtyardNPC), "NPC sân thành"),
            new QuestKind(typeof(CastleRearGateKey), "Chìa khóa cổng sau"),
            new QuestKind(typeof(CastleRearGateExitTrigger), "Cổng sau"),
            new QuestKind(typeof(CastleWallFallBossTrigger), "Tường sập (Boss)"),
            new QuestKind(typeof(CastleGateClimaxManager), "Cổng thành (Climax)"),
            // Level 2
            new QuestKind(typeof(RiverSlalomGate), "Cổng phao"),
            new QuestKind(typeof(SluiceGateObstacle), "Thủy môn"),
            new QuestKind(typeof(LighthouseTurnWheel), "Bánh lái hải đăng"),
            new QuestKind(typeof(LighthouseFallenLog), "Khúc gỗ hải đăng"),
            new QuestKind(typeof(LighthousePrismSocket), "Ổ lăng kính"),
            new QuestKind(typeof(MarshBeaconTrigger), "Hải đăng đầm lầy"),
            new QuestKind(typeof(LuminaMillSensor), "Cảm biến cối xay"),
            new QuestKind(typeof(GiantWatermillObstacle), "Cối xay nước"),
            new QuestKind(typeof(ShipwreckCoopController), "Khu tàu đắm"),
            new QuestKind(typeof(CoveDrawbridgeCoopController), "Cầu cửa vịnh"),
            new QuestKind(typeof(Stage3ZiplineCoopController), "Zipline"),
            new QuestKind(typeof(CraneElevatorController), "Thang cẩu"),
            new QuestKind(typeof(GiantGearTurntableController), "Bàn xoay bánh răng"),
            new QuestKind(typeof(LevelTwoClimaxManager), "Điểm cuối Màn 2 (Climax)"),
            // Level 3
            new QuestKind(typeof(LevelThreeDrawbridgePulley), "Tời hạ cầu"),
            new QuestKind(typeof(LevelThreeCryptCrawlGate), "Cổng hầm mộ"),
            new QuestKind(typeof(CollapsingPlatform), "Cọc đá sụp"),
            new QuestKind(typeof(DualAltarPortal), "Bệ thờ đôi"),
            // Shared
            new QuestKind(typeof(CoopLevelExitPortal), "Cổng thoát màn"),
        };

        public readonly List<QuestEntry> Entries = new List<QuestEntry>();

        public void Refresh(Comparison<string> compareNames)
        {
            Entries.Clear();
            for (int k = 0; k < Kinds.Length; k++)
            {
                foreach (var component in UnityEngine.Object.FindObjectsByType(Kinds[k].type, FindObjectsInactive.Include))
                {
                    var behaviour = component as Component;
                    if (behaviour == null || !behaviour.gameObject.scene.IsValid()) continue;
                    Add(behaviour.transform, Kinds[k].label, behaviour.name, k * 100, Approach(behaviour), behaviour);
                }
            }

            // Explicit checkpoint transforms authored on the level managers.
            foreach (var manager in UnityEngine.Object.FindObjectsByType<LevelThreeManager>(FindObjectsInactive.Include))
            {
                if (manager.checkpoints == null) continue;
                for (int i = 0; i < manager.checkpoints.Length; i++)
                    Add(manager.checkpoints[i], "Checkpoint", "Màn 3 · Checkpoint " + i, -1000 + i);
            }
            foreach (var boss in UnityEngine.Object.FindObjectsByType<ChaseBossController>(FindObjectsInactive.Include))
            {
                if (boss.checkpoints == null) continue;
                for (int i = 0; i < boss.checkpoints.Length; i++)
                    Add(boss.checkpoints[i].dad != null ? boss.checkpoints[i].dad : boss.checkpoints[i].child,
                        "Checkpoint", "Rừng sâu · Checkpoint " + i, -1000 + i);
            }

            Entries.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.scene, b.scene);
                if (c != 0) return c;
                c = a.order.CompareTo(b.order);
                return c != 0 ? c : compareNames(a.name, b.name);
            });
        }

        /// <summary>
        /// Where players should stand to start a quest. The quest root is often the middle of the obstacle
        /// (e.g. the bottom of a chasm), so obstacles with a known start marker teleport there instead.
        /// </summary>
        private static Transform Approach(Component quest)
        {
            switch (quest)
            {
                case BrokenChasmObstacle chasm: return chasm.throwPad;          // throw pad before the raised bridge
                case FallenTreeObstacle tree: return tree.dadGrip;
                case CastleGateClimaxManager gate: return gate.dadGrip;
                case LevelThreeDrawbridgePulley pulley: return pulley.launch;
                case DualAltarPortal altar: return altar.dadPad;
                // Level 3 quest roots sit at their parent's origin (near the watchtower); the real geometry is in children.
                case LevelThreeCryptCrawlGate crypt: return crypt.gate;
                case CollapsingPlatform pillar: return pillar.stone;
                default: return null;
            }
        }

        /// <summary>World position to land at, resolved at teleport time because some markers move (gates, pillars).</summary>
        private static Vector3 ApproachPosition(QuestEntry entry, Transform point)
        {
            if (entry.quest is LevelThreeCryptCrawlGate crypt && crypt.gate != null)
            {
                // Stand in front of the gate on Dad's side (the approach side, opposite the lever), at floor level.
                var p = crypt.gate.position - crypt.gate.forward * 2.5f;
                if (crypt.lever != null) p.y = crypt.lever.position.y;
                return p;
            }
            return point.position;
        }

        private void Add(Transform target, string kind, string name, int order, Transform approach = null, Component quest = null)
        {
            if (target == null) return;
            Entries.Add(new QuestEntry
            {
                scene = target.gameObject.scene.name,
                kind = kind,
                name = name,
                target = target,
                approach = approach != null ? approach : target,
                quest = quest,
                order = order
            });
        }

        public static string Teleport(QuestEntry entry, bool bringPartner)
        {
            if (entry.target == null || !entry.target.gameObject.activeInHierarchy)
                return "Quest không còn hoạt động.";

            var local = LevelTwoActors.Local;
            if (local == null || local.CoreMovement == null)
            {
                return "Chưa có player local (đợi spawn xong rồi thử lại).";
            }

            var point = entry.approach != null && entry.approach.gameObject.activeInHierarchy ? entry.approach : entry.target;
            Vector3 origin = ApproachPosition(entry, point);
            Vector3 landing = FindLanding(origin);
            var movers = bringPartner ? LevelTwoActors.AllPlayers.Where(p => p != null && p.CoreMovement != null).ToList()
                                        : new List<CorePlayerManager> { local };
            if (!movers.Contains(local)) movers.Add(local);

            foreach (var player in movers)
            {
                float side = player == local ? 0f : (LevelOnePlayer.IsDad(player) ? -1.2f : 1.2f);
                player.CoreMovement.RequestTeleport(FindLanding(origin + point.right * side, landing.y));
            }
            return "Đã teleport " + movers.Count + " player tới: " + entry.name;
        }

        /// <summary>Drops a ray from just above the point and returns a standable spot on the first solid surface.</summary>
        private static Vector3 FindLanding(Vector3 point, float fallbackY = float.NaN)
        {
            var origin = point + Vector3.up * 2f;
            var hits = Physics.RaycastAll(origin, Vector3.down, 40f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var hit in hits.OrderBy(h => h.distance))
            {
                if (hit.collider.GetComponentInParent<CorePlayerManager>() != null) continue;
                return hit.point + Vector3.up * 0.15f;
            }
            return new Vector3(point.x, float.IsNaN(fallbackY) ? point.y + 1f : fallbackY, point.z);
        }
    }
}
