using System;
using UnityEngine;
using Unity.Netcode;

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Chìa Khóa Cổ Thành (Castle Gate Key) đặt dưới xác thuyền (Shipwreck Boat).
    /// Người chơi nhặt chìa khóa này để đem lên mở cổng Lâu Đài.
    /// Hỗ trợ Netcode for GameObjects đồng bộ hoàn toàn giữa Host và Client.
    /// </summary>
    public class CastleKeyPickup : NetworkBehaviour
    {
        public static CastleKeyPickup Instance { get; private set; }

        private readonly NetworkVariable<bool> netIsPickedUp = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        public static bool HasKey =>
            (Instance != null && (Instance.netIsPickedUp.Value || Instance.isLocalPickedUp)) || s_OfflineHasKey;

        private static bool s_OfflineHasKey = false;

        [Header("Visual & Light")]
        [SerializeField] private Light keyLight;
        [SerializeField] private float bobSpeed = 2.5f;
        [SerializeField] private float bobHeight = 0.2f;
        [SerializeField] private float rotateSpeed = 65.0f;

        private Vector3 startPos;
        private bool isLocalPickedUp = false;
        private float bannerTimer = 0f;

        private void Awake()
        {
            Instance = this;
            s_OfflineHasKey = false;
        }

        private void Start()
        {
            startPos = transform.position;
            if (keyLight == null) keyLight = GetComponentInChildren<Light>();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            netIsPickedUp.OnValueChanged += OnNetPickedUpChanged;
            if (netIsPickedUp.Value)
            {
                ApplyPickedUpVisuals();
            }
        }

        public override void OnNetworkDespawn()
        {
            netIsPickedUp.OnValueChanged -= OnNetPickedUpChanged;
            base.OnNetworkDespawn();
        }

        private void OnNetPickedUpChanged(bool previousValue, bool newValue)
        {
            if (newValue && !isLocalPickedUp)
            {
                ExecuteKeyPickupVisuals();
            }
        }

        private void Update()
        {
            bool picked = (IsSpawned ? netIsPickedUp.Value : isLocalPickedUp);
            if (!picked)
            {
                // The castle key is available only after the shipwreck chest opens.
                if (ShipwreckCoopController.Instance != null && !ShipwreckCoopController.Instance.IsChestOpened) return;

                // Hover and rotate
                float newY = startPos.y + Mathf.Sin(Time.time * bobSpeed) * bobHeight;
                transform.position = new Vector3(startPos.x, newY, startPos.z);
                transform.Rotate(Vector3.up, rotateSpeed * Time.deltaTime, Space.World);

                CheckPlayerDistance();
            }

            if (bannerTimer > 0f)
            {
                bannerTimer -= Time.deltaTime;
            }
        }

        private void CheckPlayerDistance()
        {
            var colliders = Physics.OverlapSphere(transform.position, 2.2f);
            foreach (var col in colliders)
            {
                if (col.isTrigger) continue;
                string colName = col.gameObject.name.ToLower();
                Transform p = col.transform;
                bool isPlayer = false;
                while (p != null)
                {
                    string pName = p.name.ToLower();
                    if (pName.Contains("dad") || pName.Contains("son") || pName.Contains("child") || pName.Contains("player") || pName.Contains("character"))
                    {
                        isPlayer = true;
                        break;
                    }
                    p = p.parent;
                }

                if (isPlayer || col.CompareTag("Player"))
                {
                    CollectKey();
                    break;
                }
            }
        }

        public void CollectKey()
        {
            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                if (!netIsPickedUp.Value)
                {
                    CollectKeyServerRpc();
                }
            }
            else
            {
                if (!isLocalPickedUp)
                {
                    s_OfflineHasKey = true;
                    ExecuteKeyPickupVisuals();
                }
            }
        }

        [Rpc(SendTo.Server)]
        private void CollectKeyServerRpc()
        {
            if (netIsPickedUp.Value) return;
            netIsPickedUp.Value = true;
            s_OfflineHasKey = true;
            CollectKeyClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void CollectKeyClientRpc()
        {
            ExecuteKeyPickupVisuals();
        }

        private void ExecuteKeyPickupVisuals()
        {
            if (isLocalPickedUp) return;
            isLocalPickedUp = true;
            s_OfflineHasKey = true;
            bannerTimer = 6.0f;

            Debug.Log("<color=gold>🔑 [CastleKeyPickup] ĐÃ THU THẬP CHÌA KHÓA CỔ THÀNH TỪ DƯỚI THUYỀN (SYNCHRONIZED)!</color>");

            if (keyLight != null)
            {
                keyLight.range = 10f;
                keyLight.intensity = 3f;
            }
            StartCoroutine(LiftCollector());

            if (PlayScene3ObjectiveDirector.Instance != null)
            {
                Debug.Log("<color=green>[ObjectiveDirector] Đã có chìa khóa lâu đài!</color>");
            }
        }

        private void ApplyPickedUpVisuals()
        {
            isLocalPickedUp = true;
            s_OfflineHasKey = true;
            var r = GetComponent<Renderer>() ?? GetComponentInChildren<Renderer>();
            if (r != null) r.enabled = false;
            if (keyLight != null) keyLight.enabled = false;
        }

        private System.Collections.IEnumerator LiftCollector()
        {
            var visual = GetComponent<Renderer>() ?? GetComponentInChildren<Renderer>();
            Vector3 start = transform.position;
            if (visual != null) visual.enabled = true;
            float elapsed = 0f;
            while (elapsed < 0.5f)
            {
                elapsed += Time.deltaTime;
                transform.position = start + Vector3.up * (0.5f * Mathf.Clamp01(elapsed / 0.5f));
                yield return null;
            }
            if (visual != null) visual.enabled = false;
        }

        private void OnGUI()
        {
            if (bannerTimer > 0f)
            {
                GUIStyle bannerStyle = new GUIStyle(GUI.skin.box);
                bannerStyle.fontSize = 18;
                bannerStyle.fontStyle = FontStyle.Bold;
                bannerStyle.alignment = TextAnchor.MiddleCenter;
                bannerStyle.normal.textColor = new Color(1f, 0.88f, 0.2f);

                float width = 520f;
                float height = 55f;
                float x = (Screen.width - width) * 0.5f;
                float y = 90f;

                GUI.backgroundColor = new Color(0.1f, 0.12f, 0.16f, 0.92f);
                GUI.Box(new Rect(x, y, width, height), "🔑 ĐÃ THU THẬP CHÌA KHÓA CỔ THÀNH!\n(Hãy mang chìa khóa lên đỉnh tháp canh để mở cổng Lâu Đài)", bannerStyle);
            }
        }
    }
}
