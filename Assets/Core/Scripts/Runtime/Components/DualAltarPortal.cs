using System.Linq;
using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    public sealed class DualAltarPortal : NetworkBehaviour
    {
        public Transform dadPad, childPad;
        public GameObject portal;
        public LevelThreeEndingDirector endingDirector;
        readonly NetworkVariable<bool> lit = new();
        readonly NetworkVariable<bool> dadEnteredPortal = new();
        readonly NetworkVariable<bool> childEnteredPortal = new();
        public bool Lit => lit.Value;
        public bool DadEnteredPortal => dadEnteredPortal.Value;
        public bool ChildEnteredPortal => childEnteredPortal.Value;
        public bool Armed { get; set; } = true;
        BoxCollider safetyBackstop;

        public void Restore(bool completed)
        {
            if (!IsServer) return;
            lit.Value = completed;
            if (!completed) dadEnteredPortal.Value = childEnteredPortal.Value = false;
        }

        public override void OnNetworkSpawn()
        {
            EnsurePortalSafety();
            if (endingDirector == null) endingDirector = FindAnyObjectByType<LevelThreeEndingDirector>();
        }

        void Update()
        {
            if (!IsSpawned) return;
            if (portal != null) portal.SetActive(Lit);
            if (safetyBackstop != null) safetyBackstop.enabled = Lit && (endingDirector == null || !endingDirector.HasStarted);
            if (!IsServer || !Armed) return;
            if (!Lit)
            {
                bool dad = false, child = false;
                foreach (var actor in LevelTwoActors.All)
                {
                    if (LevelOnePlayer.IsDad(actor)) dad |= LevelTwoActors.Near(actor, dadPad, 1.35f);
                    else child |= LevelTwoActors.Near(actor, childPad, 1.35f);
                }
                if (dad && child) lit.Value = true;
                return;
            }

            if (endingDirector == null) endingDirector = FindAnyObjectByType<LevelThreeEndingDirector>();
            if (endingDirector != null && endingDirector.HasStarted) return;
            TrackPortalEntry();
        }

        void TrackPortalEntry()
        {
            if (portal == null) return;
            var actors = LevelTwoActors.All.ToArray();
            int realPlayers = actors.Count(actor => actor.GetComponent<SoloCompanionDummy>() == null);
            bool dadNear = false, childNear = false;
            bool dadCrossed = false, childCrossed = false;
            foreach (var actor in actors)
            {
                Vector3 local = portal.transform.InverseTransformPoint(actor.transform.position);
                bool inside = Mathf.Abs(local.x) <= 3f && local.y >= -2.8f && local.y <= 3.5f && local.z >= -1.8f && local.z <= 2.5f;
                bool nearMouth = Mathf.Abs(local.x) <= 3.5f && local.y >= -2.8f && local.y <= 3.5f && local.z >= -3f && local.z <= 2.5f;
                if (LevelOnePlayer.IsDad(actor))
                {
                    if (inside) dadEnteredPortal.Value = true;
                    dadNear |= nearMouth;
                    dadCrossed |= inside && local.z >= -.4f;
                }
                else
                {
                    if (inside) childEnteredPortal.Value = true;
                    childNear |= nearMouth;
                    childCrossed |= inside && local.z >= -.4f;
                }
            }

            bool pairReady = DadEnteredPortal && ChildEnteredPortal || dadCrossed && childNear || childCrossed && dadNear;
            bool soloReady = realPlayers <= 1 && actors.Any(actor =>
            {
                Vector3 local = portal.transform.InverseTransformPoint(actor.transform.position);
                return Mathf.Abs(local.x) <= 3f && local.y >= -2.8f && local.y <= 3.5f && local.z >= -1.8f && local.z <= 2.5f;
            });
            if ((pairReady || soloReady) && endingDirector != null) endingDirector.ServerBeginEnding();
        }

        void EnsurePortalSafety()
        {
            if (portal == null) return;
            var existing = portal.transform.Find("Ending Safety Backstop");
            var safety = existing != null ? existing.gameObject : new GameObject("Ending Safety Backstop");
            safety.transform.SetParent(portal.transform, false);
            safety.transform.localPosition = new Vector3(0, 0, 1.35f);
            safety.transform.localRotation = Quaternion.identity;
            safetyBackstop = safety.GetComponent<BoxCollider>();
            if (safetyBackstop == null) safetyBackstop = safety.AddComponent<BoxCollider>();
            safetyBackstop.isTrigger = false;
            safetyBackstop.size = new Vector3(7f, 6f, .5f);
            safetyBackstop.enabled = Lit;
        }
    }
}
