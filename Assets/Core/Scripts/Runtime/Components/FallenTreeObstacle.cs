using UnityEngine;

namespace Blocks.Gameplay.Core
{
    public sealed class FallenTreeObstacle : LevelOneObstacle
    {
        public Transform trunk;
        public Transform dadGrip;
        public Transform childWedge;
        public CoopCrawlVolume crawl;
        public GameObject wedge;
        private Vector3 closedPosition;
        private LevelOneBracePose brace;
        protected override string QuestKey => "tree";
        public override bool Solved => Phase == 2;

        private Collider[] trunkColliders = System.Array.Empty<Collider>();

        private void Awake()
        {
            if (trunk == null) return;
            closedPosition = trunk.localPosition;
            trunkColliders = trunk.GetComponentsInChildren<Collider>(true);
        }

        public override bool TryInteract(CorePlayerManager player)
        {
            if (!CanInteract(player)) return false;
            if (LevelOnePlayer.IsDad(player) && Near(player, dadGrip) && Phase < 2)
            { phase.Value = Phase == 0 ? 1 : 0; return true; }
            if (!LevelOnePlayer.IsDad(player) && Phase == 1 && Near(player, childWedge, 1.8f))
            { phase.Value = 2; return true; }
            return false;
        }

        protected override void ServerTick()
        {
            if (Phase == 1 && !Near(FindRole(true), dadGrip, 3f)) phase.Value = 0;
        }

        protected override void Present()
        {
            if (trunk != null)
                trunk.localPosition = Vector3.MoveTowards(trunk.localPosition, closedPosition + Vector3.up * (Phase == 1 ? 1.05f : Phase == 2 ? 3f : 0f), Time.deltaTime * 3f);
            // Once wedged, the raised trunk is scenery: Dad's prefab is scaled ×2 (capsule ≈3.7 m tall) and would
            // hit its collider, which hangs only ≈3.4 m above the path. Closed/held, it still blocks as before.
            foreach (var col in trunkColliders)
                if (col != null) col.enabled = !Solved;
            if (crawl != null) crawl.gameObject.SetActive(Phase == 1);
            if (wedge != null) wedge.SetActive(Solved);
            if (Phase == 1 && brace == null)
            {
                var dad = FindRole(true);
                if (dad != null) { brace = dad.gameObject.AddComponent<LevelOneBracePose>(); brace.Begin(dad); }
            }
            if (Phase != 1 && brace != null) { Destroy(brace); brace = null; }
        }

        protected override string Objective(CorePlayerManager local)
        {
            if (Solved) return null;
            bool dad = LevelOnePlayer.IsDad(local);
            if (Phase == 1) return dad ? "Giữ chặt cây gỗ cho Con chui qua" : "Chui dưới thân cây và chèn đá giữ cây";
            return dad ? "Nâng cây gỗ đổ và cho Con chui qua" : "Chờ Ba nâng cây gỗ rồi chui qua";
        }

        protected override void Guide(CorePlayerManager local)
        {
            if (Solved) return;
            if (LevelOnePlayer.IsDad(local))
                GameplayHudRouter.WorldPromptNear(this, dadGrip, local.transform, 2.5f, "E", Phase == 1 ? "thả cây gỗ" : "nâng cây gỗ");
            else if (Phase == 1)
                GameplayHudRouter.WorldPromptNear(this, childWedge, local.transform, 1.8f, "E", "chèn đá giữ cây", height: 1.2f);
        }

        protected override void Cleanup() { if (brace != null) Destroy(brace); brace = null; }
        protected override string Hint(CorePlayerManager player) => Solved ? "Đá đã chèn chắc! Cùng chạy tiếp." :
            LevelOnePlayer.IsDad(player) ? (Phase == 1 ? "Ba đang gồng giữ cây. Chờ Con chèn đá; [E] để buông." : "Ba: đến chỗ tay nắm, bấm [E] nâng cây.") :
            Phase == 1 ? "Con: chui dưới thân cây, tới đá phía bên kia và bấm [E] chèn chốt." : "Con: chờ Ba nâng cây rồi chui qua.";
    }
}
