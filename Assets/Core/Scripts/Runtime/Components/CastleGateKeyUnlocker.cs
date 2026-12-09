using System;
using System.Collections;
using UnityEngine;
using Unity.Netcode;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Blocks.Gameplay.Core
{
    /// <summary>
    /// Cơ Chế Khóa Cửa Lâu Đài Bằng Chìa Khóa Cổ Thành (Castle Gate Key Unlocker).
    /// Yêu cầu người chơi phải lấy được Chìa Khóa Cổ Thành từ dưới xác thuyền (CastleKeyPickup)
    /// thì mới có thể mở cánh cổng đôi bằng gỗ sồi kiên cố để tiến vào Sân Lâu Đài Hoàng Gia.
    /// Hỗ trợ Netcode for GameObjects đồng bộ hoàn toàn giữa Host và Client.
    /// </summary>
    public class CastleGateKeyUnlocker : NetworkBehaviour
    {
        public static CastleGateKeyUnlocker Instance { get; private set; }

        private readonly NetworkVariable<bool> netIsUnlocked = new(
            false,
            NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Server
        );

        [Header("Door References")]
        [SerializeField] private Transform doorLeft;
        [SerializeField] private Transform doorRight;
        [SerializeField] private Transform lockObject;

        [Header("Door Hinges / Transforms")]
        [SerializeField] private float openAngle = 95.0f;
        [SerializeField] private float swingSpeed = 1.8f;
        [SerializeField] private float interactRadius = 4.5f;

        [Header("Audio & Effects")]
        [SerializeField] private AudioSource unlockAudio;
        [SerializeField] private ParticleSystem unlockParticles;

        private bool isLocalUnlocked = false;
        private bool isSwinging = false;
        private bool showPrompt = false;
        private string promptText = "";
        private Color promptColor = Color.yellow;

        private Quaternion doorLeftClosedRot;
        private Quaternion doorRightClosedRot;
        private Quaternion doorLeftOpenRot;
        private Quaternion doorRightOpenRot;

        private readonly System.Collections.Generic.List<Transform> portcullisParts = new System.Collections.Generic.List<Transform>();
        private readonly System.Collections.Generic.List<Vector3> portcullisClosedPositions = new System.Collections.Generic.List<Vector3>();
        private readonly System.Collections.Generic.List<Vector3> portcullisOpenPositions = new System.Collections.Generic.List<Vector3>();

        public bool IsUnlocked => (IsSpawned ? netIsUnlocked.Value : isLocalUnlocked);

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            FindReferencesIfNull();
            InitDoorRotations();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            netIsUnlocked.OnValueChanged += OnNetUnlockedChanged;
            if (netIsUnlocked.Value)
            {
                ApplyDoorsInstantlyOpen();
            }
        }

        public override void OnNetworkDespawn()
        {
            netIsUnlocked.OnValueChanged -= OnNetUnlockedChanged;
            base.OnNetworkDespawn();
        }

        private void OnNetUnlockedChanged(bool previousValue, bool newValue)
        {
            if (newValue && !isLocalUnlocked)
            {
                ExecuteUnlockGateVisuals();
            }
        }

        private void FindReferencesIfNull()
        {
            if (doorLeft == null)
            {
                var dl = GameObject.Find("Castle_Gate_Door_L");
                if (dl != null) doorLeft = dl.transform;
            }
            if (doorRight == null)
            {
                var dr = GameObject.Find("Castle_Gate_Door_R");
                if (dr != null) doorRight = dr.transform;
            }
            if (lockObject == null)
            {
                var lk = GameObject.Find("Castle_Gate_Ancient_Lock");
                if (lk != null) lockObject = lk.transform;
            }
        }

        private void InitDoorRotations()
        {
            if (doorLeft != null)
            {
                doorLeftClosedRot = doorLeft.rotation;
                doorLeftOpenRot = doorLeftClosedRot * Quaternion.Euler(0f, 0f, openAngle);
            }
            if (doorRight != null)
            {
                doorRightClosedRot = doorRight.rotation;
                doorRightOpenRot = doorRightClosedRot * Quaternion.Euler(0f, 0f, -openAngle);
            }

            // Thu thập toàn bộ thanh song sắt & chốt cổng kéo (Portcullis) ở (0, ~26.5, -105.25) để nhấc lên khi mở khóa!
            portcullisParts.Clear();
            portcullisClosedPositions.Clear();
            portcullisOpenPositions.Clear();
            foreach (var t in FindObjectsByType<Transform>(FindObjectsSortMode.None))
            {
                if (t == null) continue;
                string n = t.name;
                if (n.StartsWith("Castle_Gate_IronBar_") ||
                    n.StartsWith("Castle_Gate_CrossBar_") ||
                    n.StartsWith("Castle_Gate_BarTip_") ||
                    n.StartsWith("Castle_Gate_LiftRod"))
                {
                    portcullisParts.Add(t);
                    portcullisClosedPositions.Add(t.position);
                    portcullisOpenPositions.Add(t.position + Vector3.up * 4.4f);
                }
            }
        }

        private void Update()
        {
            if (!IsUnlocked)
            {
                CheckPlayerDistance();
            }

            if (isSwinging)
            {
                UpdateDoorSwing();
            }
        }

        private void CheckPlayerDistance()
        {
            Vector3 center = transform.position;
            if (doorLeft != null && doorRight != null)
            {
                center = (doorLeft.position + doorRight.position) * 0.5f;
            }

            var cols = Physics.OverlapSphere(center, interactRadius);
            bool playerNear = false;

            foreach (var col in cols)
            {
                if (col.isTrigger) continue;
                Transform p = col.transform;
                while (p != null)
                {
                    string n = p.name.ToLower();
                    if (n.Contains("dad") || n.Contains("son") || n.Contains("child") || n.Contains("player") || n.Contains("character"))
                    {
                        playerNear = true;
                        break;
                    }
                    p = p.parent;
                }
                if (playerNear) break;
            }

            foreach (var cc in FindObjectsByType<CharacterController>(FindObjectsSortMode.None))
            {
                if (cc != null && cc.gameObject.activeInHierarchy && Vector3.Distance(cc.transform.position, center) <= interactRadius)
                {
                    playerNear = true;
                    break;
                }
            }

            if (playerNear)
            {
                showPrompt = true;
                bool hasKey = CastleKeyPickup.HasKey ||
                              (ShipwreckCoopController.Instance != null && ShipwreckCoopController.Instance.HasCaptainKey);
                if (hasKey)
                {
                    promptText = "🔑 [E] Tra Chìa Khóa Cổ Thành để Mở Cửa Lâu Đài";
                    promptColor = new Color(1f, 0.85f, 0.2f);

                    if (IsInteractPressed())
                    {
                        UnlockCastleGate();
                    }
                }
                else
                {
                    promptText = "🔒 Cửa khóa chặt! Cần Chìa Khóa Cổ Thành (ở dưới xác thuyền)";
                    promptColor = new Color(1f, 0.35f, 0.35f);
                }
            }
            else
            {
                showPrompt = false;
            }
        }

        private bool IsInteractPressed()
        {
#if ENABLE_INPUT_SYSTEM
            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame) return true;
            if (Gamepad.current != null && (Gamepad.current.buttonSouth.wasPressedThisFrame || Gamepad.current.buttonWest.wasPressedThisFrame)) return true;
            return false;
#else
            return Input.GetKeyDown(KeyCode.E);
#endif
        }

        public void UnlockCastleGate()
        {
            if (IsUnlocked) return;

            if (IsSpawned && NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening)
            {
                UnlockCastleGateServerRpc();
            }
            else
            {
                ExecuteUnlockGateVisuals();
            }
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void UnlockCastleGateServerRpc()
        {
            if (netIsUnlocked.Value) return;
            netIsUnlocked.Value = true;
            UnlockCastleGateClientRpc();
        }

        [Rpc(SendTo.Everyone)]
        private void UnlockCastleGateClientRpc()
        {
            ExecuteUnlockGateVisuals();
        }

        private void ExecuteUnlockGateVisuals()
        {
            if (isLocalUnlocked) return;
            isLocalUnlocked = true;
            isSwinging = true;

            var gateLight = GameObject.Find("CastleGate_KeyLight")?.GetComponent<Light>();
            if (gateLight != null) gateLight.enabled = true;

            Debug.Log("<color=green>🔓 [CastleGateKeyUnlocker] CỔNG LÂU ĐÀI ĐÃ ĐƯỢC MỞ KHÓA THÀNH CÔNG (SYNCHRONIZED)!</color>");

            if (unlockAudio != null) unlockAudio.Play();
            if (unlockParticles != null) unlockParticles.Play();

            // Disable lock visual & gate blocking colliders
            if (lockObject != null)
            {
                lockObject.gameObject.SetActive(false);
            }
            foreach (var p in portcullisParts)
            {
                if (p == null) continue;
                foreach (var col in p.GetComponentsInChildren<Collider>(true))
                {
                    if (col != null) col.enabled = false;
                }
            }
            foreach (var blockerName in new[] { "FrontHarrow", "BackHarrow", "WallGate" })
            {
                var b = GameObject.Find(blockerName);
                if (b != null && Mathf.Abs(b.transform.position.z - (-105.15f)) < 2.5f)
                {
                    foreach (var col in b.GetComponentsInChildren<Collider>(true))
                    {
                        if (col != null) col.enabled = false;
                    }
                }
            }
        }

        private void ApplyDoorsInstantlyOpen()
        {
            isLocalUnlocked = true;
            isSwinging = false;
            if (doorLeft != null) doorLeft.rotation = doorLeftOpenRot;
            if (doorRight != null) doorRight.rotation = doorRightOpenRot;
            if (lockObject != null) lockObject.gameObject.SetActive(false);
            for (int i = 0; i < portcullisParts.Count; i++)
            {
                if (portcullisParts[i] == null) continue;
                portcullisParts[i].position = portcullisOpenPositions[i];
                foreach (var col in portcullisParts[i].GetComponentsInChildren<Collider>(true))
                {
                    if (col != null) col.enabled = false;
                }
            }
        }

        private void UpdateDoorSwing()
        {
            bool leftDone = true;
            bool rightDone = true;
            bool barsDone = true;

            if (doorLeft != null)
            {
                doorLeft.rotation = Quaternion.Slerp(doorLeft.rotation, doorLeftOpenRot, Time.deltaTime * swingSpeed);
                if (Quaternion.Angle(doorLeft.rotation, doorLeftOpenRot) > 1.0f) leftDone = false;
            }

            if (doorRight != null)
            {
                doorRight.rotation = Quaternion.Slerp(doorRight.rotation, doorRightOpenRot, Time.deltaTime * swingSpeed);
                if (Quaternion.Angle(doorRight.rotation, doorRightOpenRot) > 1.0f) rightDone = false;
            }

            for (int i = 0; i < portcullisParts.Count; i++)
            {
                var p = portcullisParts[i];
                if (p == null) continue;
                p.position = Vector3.Lerp(p.position, portcullisOpenPositions[i], Time.deltaTime * swingSpeed);
                if (Vector3.Distance(p.position, portcullisOpenPositions[i]) > 0.05f) barsDone = false;
            }

            if (leftDone && rightDone && barsDone)
            {
                isSwinging = false;
            }
        }

        private void OnGUI()
        {
            if (showPrompt && !IsUnlocked)
            {
                GUIStyle promptStyle = new GUIStyle(GUI.skin.box);
                promptStyle.fontSize = 17;
                promptStyle.fontStyle = FontStyle.Bold;
                promptStyle.normal.textColor = promptColor;
                promptStyle.alignment = TextAnchor.MiddleCenter;

                float w = 560f;
                float h = 52f;
                float x = (Screen.width - w) * 0.5f;
                float y = Screen.height - 180f;

                GUI.backgroundColor = new Color(0.08f, 0.10f, 0.14f, 0.92f);
                GUI.Box(new Rect(x, y, w, h), promptText, promptStyle);
            }
        }
    }
}
