# Web Portal: Chỉnh tham số màn chơi (cho Mod và Admin)

Tài liệu cho agent/dev frontend làm trang **Tham số màn chơi** trên web portal. Backend đã có sẵn API (task `TUNE-001`), frontend không cần sửa backend. Base URL, mẫu client `api()`, refresh token và định dạng lỗi xem [WEB_PORTAL_API_GUIDE.md](WEB_PORTAL_API_GUIDE.md) mục 1. Đặc tả đầy đủ xem [API_CONTRACT.md](API_CONTRACT.md), mục "Tham số màn chơi".

## Ai được dùng

- Menu chỉ hiện với role `Moderator` và `Admin`. Player gọi API sẽ nhận 403.
- Route gợi ý: `/mod/level-params`.

## Trải nghiệm cần đạt

1. Trang chia theo màn: **Màn 1 · Forest Chase**, **Màn 2 · River Journey**, **Màn 3 · Castle Ruins**, sắp theo `orderIndex`.
2. Mỗi màn có:
   - Khối **Tham số chung của màn** (từ `chapter.params`).
   - Một khối cho **mỗi quest có tham số** (từ `quest.params`), tiêu đề là `quest.name`.
   - Ẩn quest có `params` rỗng (ví dụ `tree`, `slalom`, `crypt`).
3. Mỗi tham số là một dòng gồm:
   - **Tên tiếng Việt** (`label`) kèm đơn vị (`unit`, bỏ qua nếu rỗng).
   - Slider và ô nhập số, giới hạn trong `min`–`max`, bước 0.05 (hoặc 1 khi `max − min ≥ 50`).
   - Dòng phụ: `description` và "Mặc định: `default`".
   - Huy hiệu **"Đã chỉnh"** khi giá trị đang sửa khác `default`.
   - Nút **Về mặc định**.
   - Tooltip hiện `key` cho dev.
4. Màn hoặc quest đang tắt (`isActive: false`) vẫn hiện và vẫn chỉnh được, kèm nhãn "Đang tắt".
5. Mỗi khối có nút **Lưu** (hiện số thay đổi, ví dụ "Lưu (2)") và nút **Huỷ thay đổi**. Chỉ gửi các key đã đổi.
6. Ở khối quest **Vượt cối xay nước** (`questKey: "mill"`), hiện thêm dòng tính sẵn:
   `Tốc độ xoay ≈ 360 / (millCycleSeconds − millOpeningSeconds) °/giây`. Mặc định là ≈ 65.5 °/giây.
7. Sau khi lưu thành công, hiện toast "Đã lưu. Áp dụng từ lần vào màn tiếp theo." Thay đổi không ảnh hưởng tới trận đang chơi.

## API

### Tải dữ liệu

```ts
const chapters = await api('/mod/chapters');   // mỗi chapter có scene, orderIndex, isActive, params[]
const quests   = await api('/mod/quests');     // mỗi quest có chapterId, questKey, orderIndex, isActive, params[]
```

Mỗi phần tử trong `params`:

```json
{ "key": "millCycleSeconds", "label": "Chu kỳ quay của cối xay nước", "unit": "giây",
  "description": "Một vòng gồm thời gian quay và khoảng hở. ...",
  "default": 8, "min": 4, "max": 16, "value": 10, "overridden": true }
```

- Chỉ lấy các chapter có `scene` (đó là các màn chơi thật). Ghép quest vào chapter theo `quest.chapterId === chapter.id`, rồi sắp theo `orderIndex`.
- `value` là giá trị đang áp dụng. Dùng `value` để khởi tạo form, không dùng `default`.
- Không viết cứng danh sách tham số ở frontend. Luôn vẽ form từ `params`, vì backend có thể thêm key mới.
- `GET /mod/level-params/schema` trả cùng định nghĩa nhưng không có `value`. Chỉ dùng endpoint này khi cần danh sách key mà không cần giá trị hiện tại.

### Lưu

```ts
// Tham số chung của màn
await api(`/mod/chapters/${chapterId}`, { method: 'PUT', body: JSON.stringify({ params: { bossBaseSpeed: 5.5 } }) });
// Tham số của quest
await api(`/mod/quests/${questId}`, { method: 'PUT', body: JSON.stringify({ params: { millCycleSeconds: 10, millOpeningSeconds: 3 } }) });
// Về mặc định: gửi null (hoặc gửi đúng giá trị default)
await api(`/mod/quests/${questId}`, { method: 'PUT', body: JSON.stringify({ params: { millCycleSeconds: null } }) });
```

- Response là chapter hoặc quest mới, cùng schema như GET. Thay object cũ trong state bằng object này, không cần tải lại cả trang.
- **Không** gửi kèm `name`, `isActive` hay các trường khác khi chỉ lưu tham số.

### Lỗi cần xử lý

| Mã | Khi nào | Frontend làm gì |
|---|---|---|
| 400 | Ngoài khoảng, không phải số, key lạ, hoặc vi phạm ràng buộc chéo | Hiện `message` cạnh khối đó và giữ nguyên giá trị đang sửa. `message` đã là tiếng Việt và có tên tham số. |
| 403 | Không phải Mod/Admin | Về trang chủ. |
| 404 | Màn hoặc quest đã bị xoá | Toast lỗi rồi tải lại danh sách. |
| 409 | Mod khác vừa lưu cùng mục | Toast "Dữ liệu vừa thay đổi, đã tải lại". Tải lại khối đó và giữ lại các giá trị người dùng đang sửa để họ lưu lại. |

Kiểm tra trước ở frontend để báo lỗi sớm. Backend vẫn kiểm tra lại các điều kiện này:

- `min ≤ value ≤ max`.
- `bossSlowdownSpeed ≤ bossBaseSpeed` (khối "Tham số chung" của Màn 1).
- `millOpeningSeconds ≤ millCycleSeconds − 1.5` (quest `mill`).

## Danh sách tham số hiện có

Bảng này để tham khảo và test. Giao diện phải vẽ từ API, không chép bảng này vào code.

| Màn | Mức | Key | Tên tiếng Việt | Đơn vị | Mặc định | Khoảng |
|---|---|---|---|---|---|---|
| 1 (PlayScene1) | chapter | `bossBaseSpeed` | Tốc độ chạy của boss | m/s | 4.5 | 2 – 9 |
| 1 (PlayScene1) | chapter | `bossSlowdownSpeed` | Tốc độ boss khi bị chướng ngại cản | m/s | 1.8 | 0.5 – 9 |
| 1 (PlayScene1) | chapter | `bossDangerRadius` | Bán kính cảnh báo boss đến gần | m | 8 | 4 – 15 |
| 1 (PlayScene1) | chapter | `bossCatchDistance` | Khoảng cách boss bắt được người chơi | m | 2.2 | 1 – 4 |
| 1 (PlayScene1) | chapter | `bossStartGrace` | Thời gian chờ trước khi boss xuất phát | giây | 5 | 0 – 15 |
| 1 (PlayScene1) | chapter | `bossOffRouteDamagePerSecond` | Sát thương mỗi giây khi chạy lệch đường | HP/giây | 30 | 0 – 100 |
| 1 (PlayScene1) | chapter | `castleBossChargeSpeed` | Tốc độ boss lao tới khi rơi khỏi tường thành | m/s | 16 | 8 – 30 |
| 1 (PlayScene1) | quest `chasm` | `bridgeLowerDuration` | Thời gian hạ cầu qua vực | giây | 1.2 | 0.5 – 5 |
| 1 (PlayScene1) | quest `mud` | `childSpeedMultiplier` | Hệ số tốc độ của Con trong bùn | lần | 0.4 | 0.05 – 1 |
| 2 (PlayScene2) | chapter | `boatMaxRowSpeed` | Tốc độ chèo thuyền tối đa | m/s | 7.5 | 6.5 – 12 |
| 2 (PlayScene2) | chapter | `boatMinStrokeSpeed` | Tốc độ khởi đầu mỗi nhịp chèo | m/s | 2.2 | 1 – 5 |
| 2 (PlayScene2) | chapter | `boatSpeedBoostPerSpam` | Tốc độ cộng thêm mỗi lần nhấn Space | m/s | 1.2 | 0.3 – 3 |
| 2 (PlayScene2) | chapter | `boatWaterDrag` | Lực cản của nước | — | 1.6 | 0.5 – 4 |
| 2 (PlayScene2) | chapter | `boatTillerTurnSpeed` | Tốc độ bẻ lái của Con | °/giây | 75 | 30 – 150 |
| 2 (PlayScene2) | chapter | `boatTurnSensitivity` | Độ nhạy quay mũi thuyền | — | 40 | 20 – 80 |
| 2 (PlayScene2) | chapter | `riverCurrentMultiplier` | Hệ số sức mạnh dòng chảy | lần | 1 | 0 – 3 |
| 2 (PlayScene2) | chapter | `whirlpoolPullMultiplier` | Hệ số lực hút của xoáy nước | lần | 1 | 0.5 – 2 |
| 2 (PlayScene2) | quest `mill` | `millCycleSeconds` | Chu kỳ quay của cối xay nước | giây | 8 | 4 – 16 |
| 2 (PlayScene2) | quest `mill` | `millOpeningSeconds` | Thời gian khoảng hở để thuyền qua cối xay | giây | 2.5 | 1.5 – 14.5 |
| 3 (PlayScene4) | chapter | `gearRotationSpeed` | Tốc độ xoay của bánh răng | °/giây | 120 | 30 – 300 |
| 3 (PlayScene4) | chapter | `pendulumAmplitude` | Biên độ lắc của con lắc | ° | 48 | 15 – 75 |
| 3 (PlayScene4) | chapter | `pendulumFrequency` | Tốc độ lắc của con lắc | rad/giây | 1.8 | 0.5 – 4 |
| 3 (PlayScene4) | chapter | `hazardKnockback` | Lực hất văng khi trúng bánh răng hoặc con lắc | — | 58 | 20 – 90 |
| 3 (PlayScene4) | quest `drawbridge` | `drawbridgeLowerDuration` | Thời gian hạ cầu kéo lâu đài | giây | 1.2 | 0.5 – 5 |
| 3 (PlayScene4) | quest `pillars` | `pillarCollapseDelay` | Thời gian trước khi cọc đá sụp | giây | 1.5 | 0.5 – 4 |

Lưu ý khi test:

- `boatMaxRowSpeed` có min là 6.5 vì muốn qua cối xay nước, thuyền phải đạt 6 m/s.
- `castleBossChargeSpeed` là boss lao tới ở chặng sân lâu đài của màn 1, khác với `bossBaseSpeed` của chặng rừng.

## Checklist nghiệm thu

- [ ] Đăng nhập `moderator`: thấy menu và đủ 3 màn. Đăng nhập Player: không thấy menu, và gọi thẳng URL thì bị chặn.
- [ ] Đổi "Tốc độ chạy của boss" thành 6 rồi Lưu: tải lại trang vẫn thấy 6 và huy hiệu "Đã chỉnh".
- [ ] Bấm "Về mặc định" rồi Lưu: giá trị về 4.5 và mất huy hiệu.
- [ ] Đặt "Thời gian khoảng hở" của cối xay = 7 khi chu kỳ = 8: frontend báo lỗi trước khi gửi. Nếu vẫn gửi, backend trả 400 và `message` hiện đúng.
- [ ] Dòng "Tốc độ xoay ≈ … °/giây" cập nhật ngay khi kéo slider.
- [ ] `GET /game/campaign` trả `params` và `questParams` với giá trị mới.
