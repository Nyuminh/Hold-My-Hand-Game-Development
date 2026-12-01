# 📋 TASK-002: LEVEL 3 ENDING SEQUENCE — BƯỚC QUA `AnimatedPortal` → SÁNG TRẮNG → NHẮM/MỞ MẮT → KHÔNG GIAN KÝ ỨC ĐEN

> **Dành cho**: OpenAI Codex  
> **Dự án**: Hold My Hand · Nắm tay cha (Unity 6 URP / Netcode for GameObjects 2.13.1)  
> **Scene mục tiêu**: `Assets/Core/Scenes/PlayScene4.unity`  
> **Cánh cổng mục tiêu (từ ảnh Unity Scene thực tế)**:  
> `LVL3_Castle/Clocktower Summit/Twin Altars/Portal of Light/AnimatedPortal`  
> **Mục tiêu**: Khi hai cha con kích hoạt `Dad Altar` + `Child Altar` để mở cánh cổng xoáy tím `AnimatedPortal` và **cùng bước vào/qua cánh cổng `AnimatedPortal` đó**, màn hình của cả 2 player sẽ đồng bộ chạy chuỗi Ending:  
> **Bước qua `AnimatedPortal` → Chói sáng trắng toàn màn hình → Hiệu ứng nhắm mắt → Đổi ngầm sang không gian màu đen → Mở mắt (chớp nhẹ) → Các màn hình nhỏ viền sáng trắng chiếu lại ký ức 2 cha con trong không gian đen → Lời kết & Quay về Lobby.**

---

## ⚠️ 0. CẢNH BÁO QUAN TRỌNG VỀ SCENE `PlayScene4.unity` (ĐỌC KỸ TRƯỚC KHI LÀM)

Trong `Assets/Core/Scenes/PlayScene4.unity`, người dùng đã **tự đặt và căn chỉnh thủ công** cánh cổng `AnimatedPortal` (asset `Assets/Core/Prefabs/Environment/animated-magic-portal/source/AnimatedPortal/AnimatedPortal.fbx`, GUID `e87eba5448f1dbb45b5ff74b452fec2a`, có `Animation` component, hình vòng xoáy tím lớn) làm con trực tiếp của `Portal of Light`, đồng thời đã tắt (`inactive`) 3 khối placeholder cũ (`Lintel`, `Pillar`, `Pillar`):

```text
LVL3_Castle
 └── Clocktower Summit                  (world pos: 0, 95, 340)
      ├── Altar Terrace                 (top y = 96, z = 419 .. 431)
      └── Twin Altars                   (DualAltarPortal + NetworkObject)
           ├── Dad Altar                (local: -2, 1.1, 85  | world: -2, 96.1, 425)
           ├── Child Altar              (local:  2, 1.1, 85  | world:  2, 96.1, 425)
           └── Portal of Light          (local:  0, 2.5, 89  | world:  0, 97.5, 429)
                ├── AnimatedPortal      <-- CÁNH CỔNG MỤC TIÊU (GIỮ NGUYÊN!)
                ├── Lintel              (disabled)
                ├── Pillar              (disabled)
                └── Pillar              (disabled)
```

> **TUYỆT ĐỐI KHÔNG** chạy `LevelThreeSceneBuilder.Build()` đè lên `PlayScene4.unity` theo kiểu xóa toàn bộ `LVL3_Castle`, vì sẽ **làm mất `AnimatedPortal` đã căn chỉnh trong scene**!  
> Mọi wiring trong `PlayScene4.unity` phải **giữ nguyên `AnimatedPortal`** (tốt nhất là tạo runtime/auto-wire trong `LevelThreeManager` / `DualAltarPortal` / `LevelThreeEndingDirector` + thêm MenuItem wire không phá hủy vào `PlayScene4.unity`).

---

## 🎯 1. NGỮ CẢNH CODEBASE HIỆN TẠI

Đọc các file sau trước khi sửa:
- `Assets/Core/Scripts/Runtime/Components/DualAltarPortal.cs`: Hiện tại khi Ba đứng `dadPad` và Con đứng `childPad`, `lit.Value = true` và `portal.SetActive(Lit)` bật `Portal of Light` (kèm `AnimatedPortal`). Hiện chưa có vùng bước qua cổng.
- `Assets/Core/Scripts/Runtime/Components/LevelThreeManager.cs`: Quản lý `NetworkVariable<int> progress` (`0..4`). Khi `altar.Lit == true`, `progress.Value = 4`, lưu `HMH.Level3.Completed = 1` và `CampaignProgress.Save(3, 4)`.
- `Assets/Core/Scripts/Runtime/Components/CoopTetherChain.cs`: Có `SetChainEnabled(bool enabled)` và `AbyssFallTrigger abyss`. **Bắt buộc tắt** khi Ending kích hoạt để 2 player không bị tính là rơi vực.
- `Assets/Core/Scripts/Runtime/Components/CampaignStoryCutscene.cs`: Tham khảo cách khóa input local player (`CorePlayerManager.CoreInput.enabled = false`, `SetMovementInputEnabled(false)`), mở khóa con trỏ chuột, và cách load ảnh theo thứ tự số tự nhiên từ `Resources.LoadAll<Texture2D>(folder)`.
- `Assets/Core/Scripts/Runtime/Components/InGameEscapeMenuManager.cs`: Có `InGameEscapeMenuManager.EnsureInstanceInScene().ReturnToLobby()`.
- Ảnh ký ức có sẵn trong `Assets/Resources/`:
  - `CutScene 1` (`hmh1`..`hmh7`)
  - `CutScene 2` (`hmh`)
  - `CutScene3` (`hmh1`..`hmh4`)
  - Hỗ trợ đọc ưu tiên thư mục `Assets/Resources/EndingMemories` nếu có ảnh; nếu chưa có thì tự động tổng hợp từ `CutScene 1`, `CutScene 2`, `CutScene3`.

---

## 🚪 2. CHI TIẾT CƠ CHẾ BƯỚC QUA CÁNH CỔNG `AnimatedPortal`

Đây là điểm mấu chốt của trải nghiệm — xử lý mượt mà, không bị rơi khỏi mép bệ đá phía sau cổng:

### 2.1. Vùng phát hiện bước vào cổng (`PortalEntryZone`)
- Gắn trực tiếp trên `Portal of Light` (tọa độ world `(0, 97.5, 429)`, ngay tâm của `AnimatedPortal`):
  - **Trigger Collider** (hoặc kiểm tra khoảng cách/bounding box theo `portal.transform` để chạy 100% tin cậy dù `PlayScene4.unity` chưa kịp re-bake):
    - Vùng vào cổng tính theo local space của `Portal of Light`:
      - Ngang (`|localPos.x|`): `<= 3.0f` (bao trọn bề ngang vòng xoáy `AnimatedPortal`).
      - Cao (`localPos.y`): từ `-2.8f` tới `+3.5f` (từ mặt sàn `Altar Terrace` `y=96` lên tới đỉnh cổng).
      - Sâu (`localPos.z`): từ `-1.8f` (mặt trước vòng xoáy) tới `+2.5f` (xuyên qua cổng).
  - **Tường chắn vô hình phía sau cổng (Safety Backstop)**:
    - Vì `Portal of Light` ở `z = 429` và mép sau của `Altar Terrace` ở `z = 431` (chỉ cách `2m`), khi `Portal of Light` được bật (`Lit == true`), tự động tạo/bật 1 `BoxCollider` không phải trigger (`isTrigger = false`) nằm ở phía sau mặt cổng (`localPosition = (0, 0, 1.35f)`, `size = (7f, 6f, 0.5f)`).
    - Mục đích: Khi người chơi đầu tiên bước vào vòng xoáy `AnimatedPortal`, nhân vật **không bị trượt thẳng ra sau mép đá rơi xuống vực** trong lúc chờ người thứ 2 bước vào!

### 2.2. Trạng thái đồng bộ khi 2 player bước vào `AnimatedPortal`
Thêm vào `DualAltarPortal.cs` (hoặc `LevelThreeEndingDirector.cs`):
- 2 `NetworkVariable<bool>` (hoặc bitmask `NetworkVariable<int>`):
  - `dadEnteredPortal`
  - `childEnteredPortal`
- **Chỉ kiểm tra khi `altar.Lit == true` và `!endingDirector.HasStarted`**.
- Trên **Server**, mỗi frame trong `Update()`:
  - Duyệt `LevelTwoActors.All`:
    - Nếu Ba nằm trong vùng `PortalEntryZone` của `Portal of Light` → `dadEnteredPortal = true`.
    - Nếu Con nằm trong vùng `PortalEntryZone` của `Portal of Light` → `childEnteredPortal = true`.
  - **Cập nhật Objective HUD (`LevelThreeManager.objective`) theo trạng thái thực tế**:
    - `altar.Lit && !dadEnteredPortal && !childEnteredPortal`:  
      `"Cổng Ánh Sáng đã mở! Hai cha con hãy cùng bước qua cánh cổng."`
    - `dadEnteredPortal && !childEnteredPortal`:  
      `"Ba đã bước vào Cổng! Đang chờ Con bước vào cùng..."`
    - `!dadEnteredPortal && childEnteredPortal`:  
      `"Con đã bước vào Cổng! Đang chờ Ba bước vào cùng..."`
  - **Điều kiện kích hoạt Ending trên Server**:
    - **Chế độ 2 người chơi**: `dadEnteredPortal && childEnteredPortal` (hoặc 1 người đã đi xuyên tâm cổng `localPos.z >= -0.4f` và người kia đang đứng rất sát trong phạm vi `localPos.z >= -3.0f && |localPos.x| <= 3.5f` — phòng trường hợp 2 nhân vật chạm collider nhau ở miệng cổng).
    - **Chế độ Solo / Test 1 người**: Nếu `LevelTwoActors.All` chỉ có 1 player thật, chỉ cần 1 player bước vào `PortalEntryZone` là kích hoạt ngay.
- **Ngay khi kích hoạt**:
  1. Server tắt `CoopTetherChain.SetChainEnabled(false)` và tắt `tether.abyss.enabled = false`.
  2. Server lưu tiến độ và gọi `BeginEndingClientRpc(double serverStartTime)` (`SendTo.Everyone`).
  3. Trên cả 2 máy: khóa input (`CoreInput.enabled = false`, `SetMovementInputEnabled(false)`), đẩy sáng đèn `Portal of Light` tăng mạnh (từ `intensity = 8` → `35` trong `0.6s`) để tạo cảm giác ánh sáng từ `AnimatedPortal` bùng lên nuốt trọn màn hình!

---

## 🎬 3. CHI TIẾT 6 PHA CỦA CHUỖI ENDING

### Pha 1 — Bùng sáng từ Cổng & Chói sáng trắng toàn màn hình (`1.6s`)
- Đèn trên `Portal of Light` tăng cường độ nhanh (`8 → 35`) trong `0.5s`.
- `EndingTransitionOverlay`: `WhiteFlashImage` (`Image` màu trắng tinh `#FFFFFF`, `Canvas` `ScreenSpaceOverlay`, `sortingOrder = 500`) tăng `alpha` từ `0 → 1` theo `EaseInCubic` trong `1.0s`.
- Giữ màn hình **trắng xóa hoàn toàn (`alpha = 1.0`) trong `0.6s`** (khớp Hình 1).
- Ẩn `Objective HUD` và các UI gameplay trong lúc màn hình đã trắng hoàn toàn.

### Pha 2 — Hiệu ứng Nhắm Mắt trên nền trắng (`1.0s` đóng + `0.6s` nhắm kín)
- **Shader mới `Assets/Core/Shaders/EyelidTransition.shader`** (`UI/HMH/EyelidTransition`, tương thích Unity 6 URP):
  - Properties: `_Color` `(0,0,0,1)`, `_OpenAmount` (`0..1`), `_Softness` (`0.12`), `_Curvature` (`0.16`).
  - Mí trên & mí dưới có độ cong parabol mềm mại (`dx = (uv.x - 0.5) * 2`, `curve = _Curvature * dx * dx * _OpenAmount`, `halfGap = max(0, _OpenAmount * 0.62 - curve)`, `lidAlpha = smoothstep(halfGap - _Softness, halfGap + _Softness, abs(uv.y - 0.5))`).
  - Khi `_OpenAmount <= 0.001` → ép `lidAlpha = 1.0` (đen tuyệt đối); khi `_OpenAmount >= 0.999` → `lidAlpha = 0.0`.
  - **Fallback an toàn**: Nếu `Shader.Find("UI/HMH/EyelidTransition")` trả về `null` (ví dụ shader bị strip trong build), `EndingTransitionOverlay` tự động fallback sang 2 `RectTransform` panel đen `TopEyelid` & `BottomEyelid` đóng/mở bằng `anchorMin/anchorMax`.
- **Chuyển động nhắm mắt**: `_OpenAmount: 1.0 → 0.0` trong `1.0s` (`SmoothStep`) phủ lên trên lớp trắng.
- **Đúng khoảnh khắc `_OpenAmount == 0.0` (giữ nhắm kín `0.6s`)**:
  - Đặt `WhiteFlashImage.alpha = 0`.
  - Lưu trạng thái cũ và tắt `RenderSettings.fog = false`, tắt tạm `Directional Light` của `PlayScene4`.
  - Bật `MemoryVoidStage` tại tọa độ `(0, -500, 0)` và bật `EndingCamera` (`depth = 50`, `clearFlags = SolidColor`, màu đen sâu `#020308`).
  - **Không dùng `SceneManager.LoadScene`**, nên cả Host và Client chuyển sang không gian đen tức thì, 0ms khựng hình, 100% đồng bộ.

### Pha 3 — Hiệu ứng Mở Mắt vào Không Gian Màu Đen (`1.8s`)
- Tạo cảm giác tỉnh giấc tự nhiên bằng 1 nhịp chớp nhẹ:
  - `_OpenAmount: 0.0 → 0.35` (`0.45s`)
  - `_OpenAmount: 0.35 → 0.15` (`0.25s`, chớp nhẹ)
  - `_OpenAmount: 0.15 → 1.0` (`1.10s`, mở hẳn)
- Người chơi thấy không gian màu đen sâu thẳm với hàng trăm hạt sao lấp lánh trôi chậm hiện ra trước mắt.

### Pha 4 — Không Gian Đen & Các Màn Hình Nhỏ Chiếu Lại Ký Ức (`~3.5s / màn hình`)
- **`MemoryVoidStage.cs`** (tại `(0, -500, 0)`):
  - **Starfield**: `ParticleSystem` tạo bằng code hình cầu bán kính `45m`, ~400 hạt sao li ti (`size 0.04..0.14`, màu trắng/xanh nhạt/vàng ấm, `Prewarm = true`, trôi chậm).
  - **Các màn hình nhỏ (`MemoryScreenNode.cs`)**:
    - Tự dựng bằng code, tỷ lệ `16:9` (`3.2m x 1.8m` cho các màn hình nhỏ, `4.6m x 2.6m` cho màn hình kết cuối ở chính giữa).
    - **Khung viền phát sáng trắng mỏng** (giống Hình 2): 4 thanh viền mảnh bao quanh khung, Material `Universal Render Pipeline/Unlit` với màu trắng/xanh HDR `Color(2.2f, 2.5f, 3.0f, 1f)`.
    - **Mặt chiếu nội dung (`Quad`)**: Hỗ trợ cả `Texture2D` (ảnh tĩnh có hiệu ứng zoom chậm nhẹ) và `VideoClip` (`VideoPlayer` → `RenderTexture`), hỗ trợ fade `alpha` mượt mà.
    - Xếp thành **vòng cung / hành lang 3D trong bóng tối** (xen kẽ trái/phải với góc nghiêng nhẹ hướng về camera).
  - **Trình diễn**:
    - Lần lượt bật sáng từng màn hình (`alpha: 0 → 1`, scale `0.90 → 1.0`, nổi bồng bềnh nhẹ theo `Mathf.Sin`).
    - `EndingCamera` lướt và xoay mượt (`SmoothDamp` / `Slerp`) hướng tới màn hình đang chiếu.
    - Các màn hình đã chiếu trước đó **giữ lại ở mức mờ dịu (`alpha = 0.28`)** trôi lơ lửng xung quanh trong không gian đen, tạo hiệu ứng nhiều màn hình ký ức bao quanh.
    - Hiển thị phụ đề cảm xúc ngắn phía dưới (`SubtitleGroup`) ứng với từng ký ức của 2 cha con.
  - **Nguồn dữ liệu ký ức**:
    - Ưu tiên load từ `Resources.LoadAll<Texture2D>("EndingMemories")` (sắp xếp theo số tự nhiên).
    - Nếu rỗng, tự động lấy các ảnh tiêu biểu từ `CutScene 1`, `CutScene 2`, `CutScene3` kèm phụ đề tiếng Việt cho từng chặng hành trình.

### Pha 5 — Lời Kết & Quay Về Lobby
- Sau màn hình ký ức cuối cùng (hoặc khi người chơi bấm nút nhỏ `"Bỏ qua [Space / ESC]"` xuất hiện sau `3s`):
  - Mở khóa con trỏ chuột (`Cursor.lockState = CursorLockMode.None; Cursor.visible = true;`).
  - Fade-in bảng kết thúc (`FinalCreditsGroup`) trên nền không gian đen & các màn hình ký ức lung linh phía sau:
    - Tiêu đề: `"HOLD MY HAND · NẮM TAY CHA"`
    - Lời kết: `"Cảm ơn hai cha con đã nắm tay nhau đi đến cuối hành trình."`
    - Nút **"Quay về Lobby"** → gọi `InGameEscapeMenuManager.EnsureInstanceInScene().ReturnToLobby()` (hoặc fallback `NetworkManager.Singleton.Shutdown()` + `SceneManager.LoadScene("Lobby")`).
    - Nút **"Xem lại ký ức"** → tua lại phần Memory Void.
- Trong `OnDestroy()` của `LevelThreeEndingDirector`: luôn khôi phục `RenderSettings.fog` và ánh sáng gốc để không làm ảnh hưởng các scene sau.

---

## 📁 4. DANH SÁCH FILE CẦN TẠO & CHỈNH SỬA

| File | Hành động | Mô tả ngắn |
|---|---|---|
| `Assets/Core/Shaders/EyelidTransition.shader` | Tạo mới | Shader UI URP tạo hiệu ứng mí mắt cong mềm đóng/mở |
| `Assets/Core/Scripts/Runtime/Components/Ending/EndingTransitionOverlay.cs` | Tạo mới | Canvas Overlay: Whiteout Flash, Eyelid (có fallback uGUI), Phụ đề, Credits & nút Lobby |
| `Assets/Core/Scripts/Runtime/Components/Ending/MemoryScreenNode.cs` | Tạo mới | Màn hình nhỏ 3D viền phát sáng trắng, chiếu `Texture2D` hoặc `VideoClip`, fade & float |
| `Assets/Core/Scripts/Runtime/Components/Ending/MemoryVoidStage.cs` | Tạo mới | Không gian đen `(0, -500, 0)`, EndingCamera, Starfield, bố trí cụm màn hình & lướt camera |
| `Assets/Core/Scripts/Runtime/Components/Ending/LevelThreeEndingDirector.cs` | Tạo mới | `NetworkBehaviour` điều phối 6 pha, đồng bộ `ClientRpc`, khóa input, tắt Tether/Abyss |
| `Assets/Core/Scripts/Runtime/Components/DualAltarPortal.cs` | Chỉnh sửa | Thêm vùng `PortalEntryZone` quanh `Portal of Light`/`AnimatedPortal`, thêm tường chắn sau cổng (Safety Backstop) khi `Lit == true`, tracking `dadEnteredPortal`/`childEnteredPortal` |
| `Assets/Core/Scripts/Runtime/Components/LevelThreeManager.cs` | Chỉnh sửa | Kết nối `LevelThreeEndingDirector`, cập nhật objective hướng dẫn bước qua cổng & trạng thái chờ người còn lại, chặn `Recover()`/`RestartRpc` khi Ending đã chạy |
| `Assets/Core/Scripts/Editor/LevelThreeSceneBuilder.cs` | Chỉnh sửa | **KHÔNG phá hủy `AnimatedPortal` trong `PlayScene4.unity`**; thêm MenuItem non-destructive `"Hold My Hand/Level 3/Wire Ending Director (Keep AnimatedPortal)"` và `"Hold My Hand/Level 3/Test Ending Sequence (Play Mode)"` |
| `Assets/Core/Scenes/PlayScene4.unity` | Chỉnh sửa (non-destructive) | Gắn `LevelThreeEndingDirector` (NetworkObject) và link vào `LevelThreeManager`, giữ nguyên 100% `Portal of Light/AnimatedPortal` |

---

## 🧪 5. KẾ HOẠCH KIỂM THỬ (VERIFICATION PLAN)

1. **Bảo toàn Scene `PlayScene4.unity`**:
   - Xác nhận object `LVL3_Castle/Clocktower Summit/Twin Altars/Portal of Light/AnimatedPortal` vẫn còn nguyên vẹn (active, đúng PrefabInstance GUID `e87eba5448f1dbb45b5ff74b452fec2a`, `Lintel`/`Pillar` vẫn tắt).
2. **Test luồng bước qua `AnimatedPortal`**:
   - Đứng lên `Dad Altar` + `Child Altar` → `Portal of Light` & `AnimatedPortal` bật sáng, Objective hiện `"Cổng Ánh Sáng đã mở! Hai cha con hãy cùng bước qua cánh cổng."`.
   - 1 người bước vào vòng xoáy `AnimatedPortal` → Không bị rơi ra sau mép đá (nhờ Safety Backstop), Objective đổi thành đang chờ người còn lại.
   - Người thứ 2 bước vào `AnimatedPortal` → Cả 2 máy đồng thời:
     1. Màn hình sáng dần lên trắng tinh toàn màn hình.
     2. Mí mắt đen khép kín trên nền trắng.
     3. Chuyển ngầm sang không gian đen không lộ load/giật.
     4. Mí mắt mở ra (có nhịp chớp nhẹ) vào không gian đen có sao lấp lánh.
     5. Các màn hình nhỏ viền trắng phát sáng lần lượt xuất hiện chiếu ký ức 2 cha con kèm phụ đề.
     6. Kết thúc hiện lời kết + nút **Quay về Lobby** hoạt động sạch sẽ.
3. **Test nhanh trong Editor**:
   - Vào Play Mode `PlayScene4`, chạy MenuItem `Hold My Hand/Level 3/Test Ending Sequence (Play Mode)` để kiểm tra toàn bộ hiệu ứng ngay lập tức.
4. **Regression**:
   - Không làm hỏng logic `DualAltarPortal.Lit` và `LevelThreeManager.Checkpoint == 4` đang được `LevelThreePeerValidation` / `LevelThreeTransitionValidation` sử dụng.

---

## 🏁 6. ACCEPTANCE CRITERIA

1. [ ] `LVL3_Castle/Clocktower Summit/Twin Altars/Portal of Light/AnimatedPortal` trong `PlayScene4.unity` được giữ nguyên vẹn 100%, không bị ghi đè hay xóa mất.
2. [ ] Sau khi `DualAltarPortal.Lit == true`, người chơi bước vào cánh cổng `AnimatedPortal` sẽ được giữ an toàn bởi Safety Backstop (không rơi khỏi mép sau `Altar Terrace`) và nhận đúng thông báo chờ người còn lại nếu mới có 1 người vào.
3. [ ] Khi cả 2 player cùng bước vào `AnimatedPortal` (hoặc 1 player khi test Solo), `LevelThreeEndingDirector` đồng bộ kích hoạt Ending trên cả Host & Client qua `ClientRpc`.
4. [ ] Chuỗi hiệu ứng chạy đúng thứ tự: **Sáng trắng toàn màn hình → Nhắm mắt kín → Chuyển ngầm sang không gian đen → Mở mắt (chớp nhẹ) → Chiếu lần lượt nhiều màn hình nhỏ viền trắng phát sáng chứa ký ức 2 cha con → Lời kết & nút Quay về Lobby**.
5. [ ] `CoopTetherChain` và `AbyssFallTrigger` bị tắt hoàn toàn khi Ending bắt đầu; không có lỗi rơi vực hay respawn xen ngang.
6. [ ] `EyelidTransition.shader` biên dịch sạch trên Unity 6 URP và có fallback uGUI tự động.
7. [ ] Có MenuItem non-destructive để wire Ending vào `PlayScene4.unity` và MenuItem test nhanh trong Play Mode.
