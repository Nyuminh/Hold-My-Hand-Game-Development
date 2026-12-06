using Unity.Netcode;
using UnityEngine;

namespace Blocks.Gameplay.Core
{
    public sealed class ClocktowerGearHazard : NetworkBehaviour
    {
        public Transform gear, pendulum;
        public Collider bob, blade;
        // Inspector fallbacks; moderator level params (LevelTuning) override them when present.
        public float gearRotationSpeed = 120f, pendulumAmplitude = 48f, pendulumFrequency = 1.8f, knockback = 58f;
        Collider[] contacts;
        float immuneUntil;
        void Awake()
        {
            contacts = GetComponentsInChildren<Collider>();
        }
        void Update()
        {
            if (!IsSpawned) return;
            float t = (float)(NetworkManager.ServerTime.Time % 3600);
            // Angle from shared server time keeps both peers in phase; wrap keeps float precision.
            float spin = LevelTuning.Get("gearRotationSpeed", gearRotationSpeed);
            float swing = LevelTuning.Get("pendulumAmplitude", pendulumAmplitude);
            float rate = LevelTuning.Get("pendulumFrequency", pendulumFrequency);
            if (gear) gear.localRotation = Quaternion.Euler(0, spin * t % 360f, 0);
            if (pendulum) pendulum.localRotation = Quaternion.Euler(0, 0, swing * Mathf.Sin(t * rate));
            var actor = LevelTwoActors.Local;
            if (!actor || Time.time < immuneUntil) return;
            if (!actor.TryGetComponent<CharacterController>(out var capsule) || !capsule.enabled) return;
            foreach (var part in contacts)
            {
                if (!part || !part.enabled || !part.gameObject.activeInHierarchy || !Physics.ComputePenetration(capsule, capsule.transform.position,
                    capsule.transform.rotation, part, part.transform.position, part.transform.rotation, out _, out _)) continue;
                immuneUntil = Time.time + 1.2f;
                // Send the player across the edge even at the turnaround of the pendulum.
                var pivot = gear ? gear : pendulum;
                float centreX = pivot ? pivot.position.x : part.bounds.center.x;
                float side = actor.transform.position.x >= centreX ? 1 : -1;
                actor.CoreMovement.SetVerticalVelocity(8f);
                actor.CoreMovement.ApplyExternalForce(Vector3.right * (side * LevelTuning.Get("hazardKnockback", knockback)), ForceMode.Impulse);
                break;
            }
        }
    }
}
