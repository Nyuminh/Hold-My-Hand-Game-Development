# 📜 Hold My Hand — API Contract

> **Social friend stats:** mỗi phần tử friendship do `GET /api/social/inbox` trả về có thêm
> `stats: { "matchesPlayed": 30, "wins": 18, "winRate": 60.0 }`. `matchesPlayed` là số
> trận tổng cộng của người bạn; `wins` là số trận thắng của người bạn; `winRate` là phần trăm
> đã được backend làm tròn từ `0` đến `100`. Backend đổi account ID của người bạn sang profile ID
> trước khi tổng hợp, bỏ qua session đang `Active`; `Completed` được tính là thắng, còn
> `Abandoned`/`Aborted` được tính là không thắng. Người chưa có trận nhận `{0, 0, 0}`.

## 1. Quy Chuẩn Chung
- **Base URL**: `http://localhost:5181/api`
- **Authentication**: `Authorization: Bearer <JWT_TOKEN>`
- **Content-Type**: `application/json`
- **Mã lỗi chuẩn**:
  - `400 Bad Request`: Thiếu tham số hoặc dữ liệu không hợp lệ.
  - `401 Unauthorized`: Chưa đăng nhập hoặc token hết hạn.
  - `403 Forbidden`: Không đủ quyền (ví dụ Player gọi endpoint Moderator).
  - `404 Not Found`: Không tìm thấy tài nguyên (Lobby không tồn tại).
  - `409 Conflict`: Thao tác lặp lại hoặc trạng thái tài nguyên xung đột.

---

## 2. Authentication Endpoints (`/api/auth`)
| Method | Endpoint | Quyền | Mô tả |
|---|---|---|---|
| `POST` | `/api/auth/login` | Public | Đăng nhập tài khoản, trả về JWT Token và Role. |
| `POST` | `/api/auth/register` | Public | Đăng ký tài khoản người chơi mới. |

---

## 3. Lobby Endpoints (`/api/game/lobby`)
| Method | Endpoint | Quyền | Mô tả |
|---|---|---|---|
| `GET` | `/api/game/lobby/current` | Player | Lấy thông tin lobby hiện tại của người chơi. |
| `POST` | `/api/game/lobby/create` | Player | Tạo lobby mới (sinh mã 6 ký tự). |
| `POST` | `/api/game/lobby/join` | Player | Tham gia lobby với `lobbyCode`. |
| `GET` | `/api/game/lobby/:code` | Player, Mod | Lấy chi tiết trạng thái lobby theo mã. |
| `POST` | `/api/game/lobby/:code/swap` | Player | Đổi vai trò Dad ↔ Child trong lobby. |
| `POST` | `/api/game/lobby/:code/ready` | Player | Đánh dấu người chơi sẵn sàng. |
| `DELETE` | `/api/game/lobby/:code` | Player | Rời khỏi lobby. |

---

## 4. Moderator Endpoints (`/api/mod`) — Bao gồm MOD-001
Cần quyền: `Role == "Moderator"` hoặc `"Admin"`.

### 4.1. Đóng Lobby Đang Hoạt Động (`MOD-001`)
- **Endpoint**: `POST /api/mod/lobby/:code/close`
- **Mục đích**: Moderator cưỡng chế đóng hoặc hủy một lobby đang hoạt động hoặc bị treo.
- **Request Headers**:
  ```http
  Authorization: Bearer <MODERATOR_JWT_TOKEN>
  Content-Type: application/json
  ```
- **Request Body (JSON)**:
  ```json
  {
    "reason": "Lobby idle timeout / Inappropriate behavior / Server maintenance",
    "notifyPlayers": true
  }
  ```
- **Response Success (`200 OK`)**:
  ```json
  {
    "success": true,
    "lobbyCode": "AB12CD",
    "previousStatus": "WAITING",
    "currentStatus": "CLOSED",
    "closedBy": "670f...",
    "closedAt": "2026-10-17T01:30:00.000Z",
    "reason": "Lobby idle timeout / Inappropriate behavior / Server maintenance",
    "affectedPlayers": [
      { "playerId": "670e...", "username": "player1", "role": "Dad" },
      { "playerId": "670d...", "username": "player2", "role": "Child" }
    ]
  }
  ```
- **Xử lý ca biên (Edge Cases)**:
  - `404 Not Found`: Lobby không tồn tại hoặc đã bị xóa.
  - `409 Conflict`: Lobby đã ở trạng thái `CLOSED` từ trước (thao tác lặp).
  - `403 Forbidden`: Người gửi request không có quyền Moderator hoặc Admin.
  - Lobby rỗng (0 người chơi): Đóng bình thường, ghi nhận audit log.
  - Người chơi bị mất kết nối: Hệ thống giải phóng slot và đánh dấu hủy session.

### 4.2. Unity Client Contract (`ModApiClient.cs`)
```csharp
[Serializable]
public class CloseLobbyRequest
{
    public string reason;
    public bool notifyPlayers;
}

[Serializable]
public class CloseLobbyResponse
{
    public bool success;
    public string lobbyCode;
    public string previousStatus;
    public string currentStatus;
    public string closedAt;
    public string reason;
}

public static async Task<CloseLobbyResponse> CloseLobbyAsync(string lobbyCode, CloseLobbyRequest req);
```

---

## 5. Voice relay for Unity Lobby (`VOICE-001`–`VOICE-005`)

- Deployed endpoint: `wss://hold-my-hand-backend.vercel.app/voice`. Vercel routes it to a dedicated WebSocket Function. Local development can use `ws://127.0.0.1:5181/voice` after starting the backend.
- Unity Lobby remains the source of room membership. The client sends the **first WebSocket text frame** after connecting:

  ```json
  {"type":"auth","lobbyId":"<Unity lobby ID>","lobbyCode":"ABC123","playerId":"<Unity Authentication PlayerId>","token":"<Unity Authentication AccessToken>"}
  ```

- The backend verifies the token's RS256 signature, expiry, issuer and `project_id` against Unity JWKS, then calls Unity Lobby `GET /v1/{lobbyId}` using that token. It checks that the verified `sub` equals `playerId`, that this player is in the lobby, and that the lobby's code matches. The backend's `UNITY_PROJECT_ID` must match the Unity project (default `7b831d30-2f9b-4ac8-93d5-15760c6be5b9`). Do not log or place the token in the URL.
- On success the server sends `{"type":"ready","playerId":"...","lobbyCode":"..."}`. The client sends audio only after this frame. Unauthorized connections close with WebSocket code `1008`.
- Each following binary frame is 644 bytes: 4-byte unsigned sequence number in little-endian order followed by 320 signed 16-bit little-endian PCM samples, mono at 16 kHz (20 ms). The server forwards each frame to the other authenticated player in the same Unity Lobby ID, never back to its sender. No audio is persisted.
- The client reconnects after a disconnect and re-authenticates with its current Unity token. Leaving the lobby closes the socket and stops the microphone. The WebSocket stays attached to `VoiceChatManager` across lobby-to-game scene changes.
- The current relay stores room sockets in Function memory. Vercel may place two clients on different instances, so production two-client delivery requires shared room fan-out (for example Redis pub/sub) and must be verified on the deployed endpoint. A successful WebSocket handshake alone does not establish that audio will reach the peer.

## Đăng ký và cấu hình chiến dịch

- `POST /api/auth/register` nhận `username`, `email`, `password` (từ 8 ký tự, tối đa 72 byte) và `displayName` tùy chọn. Trả 201 cùng `userId`, `username`, `role: Player`, `displayName`. Dữ liệu sai trả 400, trùng username hoặc email trả 409. Đăng nhập qua `/api/auth/login`.
- `GET /api/game/campaign` công khai trả `{"chapters":[{"scene":"PlayScene1","quests":["tree","chasm","mud"]}]}` với các màn và quest đang mở. Màn 1, 2, 3 lần lượt dùng PlayScene1, PlayScene2, PlayScene4.
- Mod hoặc Admin gọi `PUT /api/mod/chapters/{id}` hoặc `PUT /api/mod/quests/{id}` với `{"isActive":false}` để tắt và `true` để bật lại. Dùng danh sách mod để lấy ID, kể cả nội dung đang tắt. Cấu hình màn được kiểm tra trước khi host bắt đầu hoặc chuyển màn. Quest được áp dụng khi vào màn.

## Tham số màn chơi (level params, `TUNE-001`)

Mod và Admin chỉnh được một số tham số gameplay theo **màn** (`chapter.params`) và theo **quest** (`quest.params`). Backend chỉ chấp nhận các key trong whitelist `HoldMyHand.Backend/src/utils/levelParams.js`. Mỗi key có tên tiếng Việt, đơn vị, mặc định, min và max. Database chỉ lưu những giá trị khác mặc định.

| Method và endpoint | Gửi lên | Trả về (200) |
|---|---|---|
| GET /api/mod/level-params/schema (Admin, Moderator) | — | `{"chapters":[{"scene":"PlayScene2","chapterId":"<id>","params":[{"key":"boatMaxRowSpeed","label":"Tốc độ chèo thuyền tối đa","unit":"m/s","default":7.5,"min":6.5,"max":12,"description":"..."}]}],"quests":[{"questKey":"mill","questId":"<id>","scene":"PlayScene2","params":[...]}]}` |
| GET /api/mod/chapters, /api/mod/chapters/{id}, /api/mod/quests, /api/mod/quests/{id} | — | Mỗi chapter và quest có thêm `params`: `[{key,label,unit,description,default,min,max,value,overridden}]`. `value` là giá trị đang áp dụng. `overridden` cho biết có khác mặc định hay không. Màn hoặc quest không có tham số trả `[]`. Quest có thêm `questKey`. |
| PUT /api/mod/chapters/{id} và PUT /api/mod/quests/{id} (Admin, Moderator) | `{"params":{"bossBaseSpeed":5.5,"bossStartGrace":null}}` hoặc `{"params":[{"key":"bossBaseSpeed","value":5.5}]}` | Chapter hoặc quest sau khi lưu, cùng schema như GET. |
| GET /api/game/campaign (công khai) | — | Mỗi chapter có thêm `params:[{key,value}]` và `questParams:[{quest,key,value}]`. Đây là giá trị đã ghép mặc định, chỉ tính quest đang bật. `quests` vẫn là mảng chuỗi như trước. |

Quy tắc khi PUT:

- Chỉ đổi các key được gửi lên. Các key khác giữ nguyên.
- Gửi `null` hoặc gửi đúng giá trị mặc định thì key đó quay về mặc định (override bị xoá).
- Lỗi 400 khi: key không thuộc màn hoặc quest đó, giá trị không phải số, giá trị ngoài `[min, max]`, hoặc vi phạm ràng buộc chéo:
  - `bossSlowdownSpeed` ≤ `bossBaseSpeed`.
  - `millOpeningSeconds` ≤ `millCycleSeconds` − 1.5.
- Lỗi 409 khi một mod khác vừa đổi `params` của cùng mục đó. Tải lại rồi thử lại.
- Player gọi PUT nhận 403. Mỗi lần lưu thành công ghi audit log (`mod_action_logs`, action `UPDATE`).
- `params` có thể gửi chung với `isActive` và các trường khác trong cùng một request.

Áp dụng trong game: host đọc `/game/campaign` trước khi bắt đầu hoặc chuyển màn, rồi đồng bộ bộ tham số cho người chơi còn lại qua Netcode (`LevelTuning`). Thay đổi chỉ có hiệu lực từ lần vào màn tiếp theo, không áp dụng cho trận đang chơi. Nếu không tải được, game dùng giá trị trong Inspector, vốn trùng với mặc định trong bảng dưới.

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

## Ví Coin và cửa hàng skin

Các endpoint sau yêu cầu Bearer JWT và phiên đăng nhập còn hiệu lực. Account ID được lấy từ phiên. ID skin dùng 1–61 ký tự ASCII thường, chữ số, dấu gạch ngang hoặc gạch dưới và bắt đầu bằng chữ hoặc số. Giá và số dư là số nguyên Coin.

| Method và endpoint | JSON gửi lên | JSON trả về khi thành công (200) |
|---|---|---|
| GET /api/wallet/packages (công khai, không cần JWT) | — | `{"packages":[{"packageId":"vnd_50000","name":"Gói 50.000đ","amountVnd":50000,"coins":550,"isActive":true,"sortOrder":2}],"sandboxEnabled":true}` |
| GET /api/wallet/balance | — | `{"coins":0,"packages":[...cùng schema như trên...],"sandboxEnabled":true}` |
| POST /api/wallet/topup | `{"packageId":"vnd_50000","requestId":"<uuid>"}` | `{"coins":550,"transactionId":"<id>"}` |
| GET /api/store/catalog | — | `{"skins":[{"skinId":"dad_skin_flannel_01","name":"Flannel Dad","role":"Dad","price":500,"isActive":true,"stock":null}]}` (`stock`: `null` = không giới hạn, số nguyên `>= 0` = số lượng tồn kho còn lại) |
| POST /api/store/buy | `{"skinId":"dad_skin_flannel_01"}` | `{"coins":50,"transactionId":"<id>"}` (tự động trừ `stock` đi 1 nếu skin có giới hạn số lượng) |
| GET /api/store/inventory | — | `{"skins":[],"equippedDadSkinId":null,"equippedChildSkinId":null}`. Mỗi skin có cùng schema như catalog, bao gồm cả skin đã mua và sau đó ngừng bán. |
| POST /api/store/equip | `{"skinId":"dad_skin_flannel_01"}` | `{"equippedDadSkinId":"dad_skin_flannel_01","equippedChildSkinId":null}` |

Gói nạp lưu trong collection `coin_packages`, do Admin chỉnh (xem mục Admin — Gói nạp). Backend luôn tính coin và VND theo giá gói đang lưu tại thời điểm nạp. Frontend chỉ gửi `packageId`, không gửi số tiền hay số coin. Gói bị ẩn không còn trong danh sách, và nạp vào gói đó trả 400 `Unknown coin package.`.

Sandbox cần `STORE_SANDBOX_ENABLED=true` trên backend development/test. Production trả 403. Backend định giá từng gói và trả danh sách gói qua balance. Mỗi lần nạp mới dùng một requestId mới (8–80 ký tự chữ, số, gạch ngang/gạch dưới). Khi retry phải gửi lại cùng ID và gói. Ví và lệnh mua sử dụng MongoDB replica set hoặc sharded cluster hỗ trợ transaction. Số dư và ledger được commit trong cùng giao dịch.

Catalog chỉ trả skin đang bán, với role `Dad` hoặc `Child`, kèm trường `stock` (`null` = không giới hạn, số nguyên `>= 0` = số lượng còn lại). Mua thiếu Coin trả 400 cùng message `Insufficient balance`, mua trùng trả 409 `Skin already owned.`, hết hàng (`stock === 0`) trả 409 `Skin is out of stock.`, skin ngừng bán trả 404. Trang bị skin chưa sở hữu trả 400. Response lỗi có dạng `{"statusCode":400,"message":"Insufficient balance"}`.

### Admin Store

Tất cả endpoint dưới đây yêu cầu role `Admin`. Player và Moderator nhận 403. Mọi thay đổi danh mục và điều chỉnh ví đều ghi audit với Admin ID trong cùng MongoDB transaction.

| Method và endpoint | JSON gửi lên | Kết quả |
|---|---|---|
| GET /api/admin/store/skins | — | 200, `{"skins":[...]}` gồm cả skin đã ẩn, cùng schema với catalog (kèm `stock`). |
| GET /api/admin/store/skins/{skinId} | — | 200, chi tiết 1 skin (kèm `stock`), hoặc 404 nếu không tồn tại. |
| POST /api/admin/store/skins | `{"skinId":"new_outfit","name":"New Outfit","role":"Child","price":500,"isActive":true,"stock":100}` | 201, object skin mới (`isActive` mặc định `true`, `stock` mặc định `null`). Trùng `skinId` trả 409. |
| PUT /api/admin/store/skins/{skinId} | `{"name":"New Name","price":450,"isActive":false,"stock":50}` | 200, object skin sau khi sửa. Chỉ gửi các trường muốn đổi (`stock: null` để gỡ giới hạn). |
| DELETE /api/admin/store/skins/{skinId} | — | 204, ẩn khỏi danh mục bán (chủ sở hữu vẫn trang bị được). Thêm `?permanent=true` để xóa vĩnh viễn khỏi DB (trả 409 nếu đã có người mua/sở hữu). |
| POST /api/admin/wallets/{accountId}/adjust | `{"amount":-50,"reason":"Wallet correction","requestId":"<uuid>"}` | 200, `{"coins":450,"transactionId":"<id>"}`. amount là số nguyên khác 0, reason dài 1–500 ký tự. Cùng requestId và tham số trả lại kết quả ban đầu. |
| GET /api/admin/store/transactions | — | 200, `{"transactions":[{"transactionId":"<id>","accountId":"<id>","type":"ADJUSTMENT","amount":-50,"coins":450,"reason":"Wallet correction","adminId":"<id>","status":"COMPLETED","createdAt":"2026-01-01T00:00:00.000Z"}]}` |

Lịch sử trả tối đa 500 giao dịch mới nhất. Loại TOPUP có packageId và amountVnd, PURCHASE có skinId, ADJUSTMENT có reason và adminId. Giá skin và số dư sau giao dịch nằm trong khoảng 0–2.147.483.647.

### Admin — Gói nạp coin

Chỉ role `Admin` được dùng (Player và Moderator nhận 403). Mọi thay đổi đều ghi audit log (`targetType: "coinPackage"`) trong cùng transaction.

| Method và endpoint | JSON gửi lên | Kết quả |
|---|---|---|
| GET /api/admin/coin-packages | — | 200, `{"packages":[...]}` gồm cả gói đã ẩn. |
| POST /api/admin/coin-packages | `{"packageId":"vnd_100000","name":"Gói 100.000đ","amountVnd":100000,"coins":1200,"sortOrder":3,"isActive":true}` | 201, object gói. Trùng `packageId` trả 409. |
| PUT /api/admin/coin-packages/{packageId} | `{"amountVnd":45000,"coins":600}` | 200, object gói sau khi sửa. Chỉ gửi các trường muốn đổi: `name`, `amountVnd`, `coins`, `isActive`, `sortOrder`. |
| DELETE /api/admin/coin-packages/{packageId} | — | 204, ẩn gói (ngừng bán). Muốn bán lại thì gửi PUT `{"isActive":true}`. |

- `packageId` gồm chữ thường, số, `_` hoặc `-`, tối đa 41 ký tự, và không đổi được sau khi tạo vì giao dịch cũ tham chiếu tới nó.
- `amountVnd` là số nguyên từ 1.000 đến 100.000.000. `coins` là số nguyên dương. Danh sách sắp xếp theo `sortOrder`, sau đó theo `amountVnd`.
- Đổi giá không làm thay đổi giao dịch đã ghi. Nếu client retry một lần nạp cũ với cùng `requestId` sau khi giá đổi, server vẫn trả kết quả ban đầu.
- Hai gói mặc định (`vnd_10000`, `vnd_50000`) chỉ được tạo khi database chưa có. Seed lại không ghi đè giá Admin đã chỉnh.

### Hướng dẫn frontend: luồng nạp coin

1. Hiển thị danh sách gói: gọi `GET /api/wallet/packages` (không cần đăng nhập). Hiển thị `name`, `amountVnd` (định dạng VND) và `coins`.
2. Hiển thị số dư khi đã đăng nhập: gọi `GET /api/wallet/balance` với header `Authorization: Bearer <accessToken>`. Response trả `coins`, kèm danh sách gói.
3. Khi người dùng bấm mua gói:
   - Tạo một `requestId` mới, ví dụ `crypto.randomUUID()` (8–80 ký tự gồm chữ, số, `-`, `_`), rồi gọi `POST /api/wallet/topup` với body `{"packageId":"vnd_50000","requestId":"<uuid>"}`.
   - Thành công trả 200 `{"coins":<số dư mới>,"transactionId":"<id>"}`.
4. Nếu mạng lỗi hoặc timeout, gửi lại **cùng** `requestId` và `packageId`. Server không cộng coin lần hai mà trả lại kết quả cũ. Chỉ tạo `requestId` mới cho lần mua mới.
5. Xử lý lỗi theo bảng sau. Body lỗi có dạng `{"statusCode":...,"message":"..."}`.

| Mã | Nguyên nhân | Frontend nên làm |
|---|---|---|
| 400 `Unknown coin package.` | Gói không tồn tại hoặc vừa bị ẩn | Tải lại danh sách gói |
| 400 `Invalid requestId.` | requestId sai định dạng | Lỗi code: tạo UUID mới |
| 401 | Token hết hạn | Gọi `POST /api/auth/refresh` rồi thử lại với cùng requestId |
| 403 `Sandbox payments are disabled.` | Môi trường không bật nạp thử | Ẩn nút nạp khi `sandboxEnabled` là `false` |
| 409 | requestId đã dùng cho gói khác | Lỗi code: tạo requestId mới cho lần mua mới |

> `POST /api/wallet/topup` là nạp **sandbox** (cộng coin ngay), chỉ chạy khi `STORE_SANDBOX_ENABLED` khác `false`. Nạp thật dùng luồng SePay bên dưới.

### Nạp coin thật qua chuyển khoản (SePay + VietQR)

Bật khi server có đủ `SEPAY_API_KEY`, `SEPAY_BANK_ACCOUNT`, `SEPAY_BANK_CODE`; khi đó `GET /api/wallet/packages` và `/balance` trả `"paymentEnabled": true`.

| Endpoint | Body | Response |
|---|---|---|
| POST /api/wallet/orders (JWT) | `{"packageId":"vnd_50000"}` | 201 `{"orderId","orderCode":"HMHAB23CD45","packageId","amountVnd":50000,"coins":550,"status":"PENDING","expiresAt","transferContent":"HMHAB23CD45","qrUrl":"https://qr.sepay.vn/img?...","bank":{"code","accountNumber","accountName"}}`. Bấm lại cùng gói khi đơn cũ còn hạn trả lại đơn cũ. 503 nếu chưa cấu hình SePay. |
| GET /api/wallet/orders/{orderCode} (JWT) | — | Như trên, `status` là `PENDING`, `PAID` hoặc `EXPIRED`. Khi `PAID` có thêm `balance` (số dư mới). |
| GET /api/wallet/orders (JWT) | — | `{"orders":[...]}`, 20 đơn mới nhất. |
| POST /api/wallet/sepay/webhook | Payload SePay | Chỉ SePay gọi, header `Authorization: Apikey <SEPAY_API_KEY>`. Trả `{"success":true}`. |

Luồng frontend: tạo đơn → hiện ảnh `qrUrl` kèm số tài khoản, số tiền và nội dung `transferContent` → poll `GET /api/wallet/orders/{orderCode}` mỗi 3–5 giây cho tới khi `PAID` (cập nhật số dư) hoặc `EXPIRED` (cho tạo đơn mới). Webhook chỉ cộng coin khi nội dung chứa đúng mã đơn và số tiền ≥ giá đơn; một giao dịch SePay chỉ cộng coin một lần, chuyển khoản trùng cho đơn đã trả được ghi lại trong `payment_orders.payments` để Admin xử lý tay. Giao dịch cộng coin là `TOPUP` có `provider: "SEPAY"`, nên báo cáo doanh thu hiện có tự tính vào.

### Game Session — kết thúc trận và thời gian hoàn thành màn

> Hướng dẫn gọi API cho web portal (Admin dashboard, stats, ranking): xem [WEB_PORTAL_API_GUIDE.md](WEB_PORTAL_API_GUIDE.md).

Game hiện dùng Unity Lobby nên không gọi `/api/game/lobby/*`. Thay vào đó, khi vào màn chơi mỗi máy tự gọi `POST /api/game/sessions/join` với body `{"lobbyCode":"<mã Unity Lobby>","role":"Dad|Child","scene":"PlayScene1"}`. Hai máy cùng `lobbyCode` dùng chung một session `Active`. Gọi lại khi sang màn mới sẽ trả về đúng session đó và cập nhật màn hiện tại. Nếu vai đã có người khác, API trả 409. Session cùng mã nhưng im lặng quá 10 phút được coi là trận cũ. Khi về Lobby giữa chừng, client gọi `POST /api/game/sessions/{id}/leave` để chuyển trận sang `Abandoned` (trận `Completed` giữ nguyên). Phía Unity, `MatchTracker.cs` tự làm toàn bộ việc này.

Unity client gọi các endpoint sau với `sessionId` lấy từ `join` (hoặc từ `POST /api/game/lobby/{code}/ready` ở luồng lobby backend cũ). Chỉ 2 người chơi của session được gọi (người khác nhận 403). Session không còn `Active` trả 409.

| Method và endpoint | JSON gửi lên | Kết quả |
|---|---|---|
| POST /api/game/sessions/{id}/heartbeat | `{"scene":"PlayScene1"}` (tùy chọn) | `{"sessionId":"<id>","status":"Active","serverTime":"..."}`. Gửi 15–30 giây/lần. Quá 120 giây không có heartbeat thì phòng hiển thị `stale` cho Admin. |
| POST /api/game/sessions/{id}/chapters/complete | `{"scene":"PlayScene1","durationSec":312.5,"stats":{"deaths":2}}` | `{"chapterId":"<id>","scene":"PlayScene1","durationSec":312.5,"timeSource":"client","alreadyRecorded":false,"pairBestSec":298.1,"isPairRecord":false,...}` |
| POST /api/game/sessions/{id}/complete | `{"stats":{"revives":5}}` | Chi tiết trận (như `GET /api/game/me/matches/{id}`) với `status:"Completed"`. |

- Gửi `scene` hoặc `chapterId`. `durationSec` là thời gian client tự đo cho màn (đã trừ loading). Giá trị phải lớn hơn 0 và không vượt quá thời gian thực từ lúc hoàn thành màn trước (hoặc từ lúc bắt đầu session) cộng 5 giây. Nếu bỏ trống, server tự tính (`timeSource:"server"`).
- Ghi màn là idempotent theo (session, màn). Dad và Child đều có thể gọi, server giữ lần ghi đầu tiên.
- `stats` là object gồm tối đa 30 khóa (chữ, số, `_`), mỗi giá trị là số trong khoảng 0–1e9.
- Trận được tính **full game** khi đã hoàn thành mọi màn campaign trong cùng một session. `fullRunTimeSec` là tổng `durationSec` của các màn.
- Sau khi `complete`, lobby chuyển sang `Finished`, nên khi rời phòng trận không bị đánh dấu `Abandoned`. Cùng lobby đó có thể gọi `ready` lại để chơi trận mới.

### Player Stats

| Method và endpoint | Kết quả |
|---|---|
| GET /api/game/me/stats | `{"totalMatches":12,"completedMatches":8,"abandonedMatches":3,"abortedMatches":1,"activeMatches":0,"completionRate":0.6667,"totalOnlineSec":18234,"chaptersCleared":3,"totalChapterClears":20,"fullGameClears":2,"bestFullGameTimeSec":1520.4,"bestChapterTimes":[{"chapterId":"<id>","scene":"PlayScene1","name":"Forest Chase","bestTimeSec":298.1,"clears":8}],"firstPlayedAt":"...","lastPlayedAt":"..."}` |
| GET /api/game/me/matches?status=&page=1&limit=20 | `{"page":1,"limit":20,"total":12,"totalPages":1,"items":[{"sessionId":"<id>","status":"Completed","myRole":"Dad","partner":{"displayName":"..."},"startedAt":"...","endedAt":"...","durationSec":1800,"chaptersCompleted":3,"chapterTimeSec":1520.4,"fullRun":true,"fullRunTimeSec":1520.4}]}` |
| GET /api/game/me/matches/{id} | Chi tiết: `players`, `chapters[]` (scene, durationSec, completedAt, stats), `totals` (chapterTimeSec, chapterStats cộng dồn, sessionStats), `quests[]`. |

`totalOnlineSec` là tổng thời gian trong trận: `endedAt − startedAt`. Với trận chưa kết thúc, mốc cuối là heartbeat gần nhất.

### Tiến trình campaign (lưu theo tài khoản)

| Method và endpoint | Kết quả |
|---|---|
| GET /api/game/me/campaign | `{"lastScene":"PlayScene2","chapters":[{"chapterId":"<id>","scene":"PlayScene1","name":"Forest Chase","orderIndex":1,"checkpoint":4,"completed":true,"completedAt":"...","unlocked":true},{"scene":"PlayScene2","checkpoint":2,"completed":false,"unlocked":true},{"scene":"PlayScene4","checkpoint":0,"completed":false,"unlocked":false}]}` |
| PUT /api/game/me/campaign | Body `{"scene":"PlayScene1","checkpoint":2,"completed":false}` → trả về giống GET. 400 nếu `scene`/`checkpoint` (0–100)/`completed` sai kiểu, 404 nếu màn không tồn tại hoặc đang tắt. |

- Màn chỉ `unlocked` khi mọi màn đứng trước (theo `orderIndex`, chỉ tính màn đang bật) đã `completed`. Màn đầu luôn mở.
- `completed` là cờ một chiều: chơi lại từ đầu (checkpoint 0) không làm mất trạng thái hoàn thành.
- PUT không chặn màn đang khóa, vì người vào phòng vẫn chơi màn chủ phòng chọn. Khóa được áp dụng khi chủ phòng chọn màn trong lobby. Màn khóa không được dùng làm `lastScene`.
- Unity (`CampaignProgress`) tải tiến trình khi vào lobby, ghi lần lượt theo thứ tự. Nếu lưu chiến thắng thất bại, client sẽ gửi lại ở lần tải sau.

### Thành tựu (achievements)

Thành tựu mở khóa theo **chỉ số (stat)**. Game client báo chỉ số lên, server cộng dồn và mở khóa những thành tựu đã đạt `target`. Thành tựu không có `stat` là loại **thủ công**: chỉ mở khi Moderator cấp.

| Stat | Kiểu | Ý nghĩa |
|---|---|---|
| `hand_hold_count` | cộng dồn | Số lần nắm tay |
| `hand_hold_seconds` | cộng dồn | Tổng số giây nắm tay |
| `hand_hold_longest_seconds` | lớn nhất | Lần nắm tay liên tục lâu nhất (giây) |
| `hand_hold_calm_fear` | cộng dồn | Số lần nắm tay khi Con đang sợ (`ChildFearHesitation`) |
| `level_hold_percent` | lớn nhất | % thời gian nắm tay của màn vừa phá đảo (0–100) |
| `boost_throw_count` | cộng dồn | Ba tung bổng / Con được tung bổng |
| `chapter_1_completed` … `chapter_3_completed` | lớn nhất | 1 = đã hoàn thành màn |

Danh mục stat nằm ở `HoldMyHand.Backend/src/utils/achievementStats.js`. Thêm stat mới thì Unity (`AchievementTracker.cs`) cũng phải báo stat đó.

**Người chơi (cần đăng nhập)**

| Method và endpoint | Kết quả |
|---|---|
| GET /api/game/me/achievements | `{"total":13,"unlockedCount":2,"achievements":[{"id":"<id>","code":"ACH_HAND_FIRST","name":"Đừng sợ, có Ba đây","description":"Nắm tay nhau lần đầu tiên.","hidden":false,"stat":"hand_hold_count","target":1,"progress":1,"unlocked":true,"unlockedAt":"..."}],"stats":{"hand_hold_count":3,"hand_hold_seconds":95.2}}` |
| POST /api/game/me/achievements/progress | Body `{"stats":{"hand_hold_count":1,"hand_hold_seconds":12.5}}` → `{"unlocked":[{"id","code","name","description"}],"stats":{...},"ignored":["stat_la"]}`. 400 nếu `stats` không phải object hoặc có giá trị âm / không phải số. |

- Stat cộng dồn: gửi **phần tăng thêm**. Stat lớn nhất: gửi **giá trị hiện tại**. Mỗi lần gửi bị giới hạn trên (vd. tối đa 3600 giây nắm tay mỗi lần).
- Stat lạ bị bỏ qua và trả trong `ignored`.
- Thành tựu ẩn (`hidden`) chưa mở khóa: tên là `???`, mô tả bị che, `stat`/`target`/`progress` = `null`.
- Thành tựu đang tắt (`isActive=false`) không hiện cho người chơi.
- Moderator tạo thành tựu mới mà người chơi đã đủ chỉ số thì lần GET kế tiếp sẽ tự mở khóa.

**Moderator / Admin**

| Method và endpoint | Kết quả |
|---|---|
| GET /api/mod/achievements/stats | `[{"key":"hand_hold_count","mode":"add","label":"Số lần nắm tay"}, ...]` |
| GET /api/mod/achievements | Mọi thành tựu (kể cả đang tắt) + `unlockedCount` (số người đã mở khóa). |
| GET /api/mod/achievements/{id} | Chi tiết 1 thành tựu. 404 nếu không có. |
| POST /api/mod/achievements | Body `{"code":"ACH_HAND_TWO","name":"...","description":"...","stat":"hand_hold_count","target":2,"hidden":false,"orderIndex":20,"isActive":true}` → 201. Bắt buộc `code` (A-Z, 0-9, `_`, 3–64 ký tự, tự viết hoa, không trùng), `name`, `description`. Có `stat` thì bắt buộc `target > 0`. |
| PUT /api/mod/achievements/{id} | Gửi field nào sửa field đó (vd. `{"isActive":false}` để tắt). `stat: null` → thành tựu thủ công. |
| DELETE /api/mod/achievements/{id} | 204. Xóa luôn bản ghi mở khóa của người chơi. |
| GET /api/mod/accounts/{accountId}/achievements | Thành tựu + chỉ số của 1 người chơi (không che thành tựu ẩn): `progress`, `unlocked`, `unlockedAt`, `grantedBy`, `revokedAt`. |
| POST /api/mod/accounts/{accountId}/achievements/{achievementId} | Cấp thành tựu → trả về như GET ở trên. |
| DELETE /api/mod/accounts/{accountId}/achievements/{achievementId} | Thu hồi → trả về như GET ở trên. Thành tựu đã thu hồi **không tự mở lại** dù chỉ số vẫn đạt, chỉ mở lại khi Moderator cấp. |

Mọi thao tác của Moderator đều ghi `mod_action_logs` (`targetType` = `achievement` hoặc `player_achievement`). Seed tạo sẵn 13 thành tựu (nắm tay, tung bổng, hoàn thành màn) đúng một lần; Moderator sửa hay xóa thì seed không tạo lại.

### Sắp xếp danh sách quản trị

Các API GET danh sách của Admin/Moderator sắp theo tên, không theo id (không phân biệt hoa thường, theo thứ tự tiếng Việt): `/api/admin/store/skins` và `/api/admin/coin-packages` theo `name`, `/api/admin/accounts` theo `username`, `/api/mod/chapters`, `/api/mod/quests` (khi không lọc `chapterId`), `/api/mod/characters`, `/api/mod/bosses`, `/tools`, `/puzzles`, `/minigames`, `/collectibles` theo `name`; `/api/mod/achievements` theo `orderIndex` rồi `name`. `/api/mod/quests?chapterId=` vẫn theo `orderIndex` (thứ tự quest trong màn). Danh sách log, giao dịch, phiên chơi vẫn sắp theo thời gian, mới nhất trước.

### Ranking (web portal)

Bảng xếp hạng tính theo **cặp Bố–Con** và phân biệt vai: A làm Dad với B làm Child khác cặp B làm Dad với A làm Child. Mỗi cặp xuất hiện một lần với kỷ lục tốt nhất. Thời gian thấp hơn xếp trên. Nếu bằng thời gian, cặp đạt trước xếp trên. Cặp có tài khoản bị ban hoặc vô hiệu hóa không hiển thị. Các endpoint bảng xếp hạng công khai, trừ `/me`.

| Method và endpoint | Kết quả |
|---|---|
| GET /api/ranking/overview?top=3 | `{"fullGame":{"totalPairs":5,"top":[...]},"chapters":[{"chapterId":"<id>","scene":"PlayScene1","name":"Forest Chase","totalPairs":9,"top":[...]}]}` |
| GET /api/ranking/full-game?page=1&limit=50 | `{"type":"fullGame","page":1,"limit":50,"total":5,"items":[{"rank":1,"pairKey":"<dadProfileId>_<childProfileId>","dad":{"profileId":"<id>","displayName":"...","avatarUrl":null},"child":{...},"bestTimeSec":1520.4,"achievedAt":"...","sessionId":"<id>","clears":2}]}` |
| GET /api/ranking/chapters/{chapterId hoặc scene}?page=1&limit=50 | Như trên với `"type":"chapter","chapter":{...}`. Scene không tồn tại trả 404. |
| GET /api/ranking/me (JWT) | `{"fullGame":{"rank":3,"bestTimeSec":1520.4,"role":"Dad","partnerDisplayName":"...","sessionId":"<id>"},"chapters":[{"scene":"PlayScene1","best":{...}|null}]}` |

### Admin — Phòng realtime, giao dịch và doanh thu

`rooms/*`, `sessions/{id}` và `players/*` cho phép Admin và Moderator. Các endpoint còn lại chỉ dành cho Admin.

| Method và endpoint | Kết quả |
|---|---|
| GET /api/admin/rooms/live?includeStale=true | `{"generatedAt":"...","staleAfterSec":120,"summary":{"totalRooms":3,"inGame":2,"staleInGame":0,"waiting":1,"playersInRooms":5},"rooms":[{"roomType":"session","state":"InGame","sessionId":"<id>","lobbyCode":"A1B2C3","elapsedSec":640,"idleSec":12,"stale":false,"currentChapter":{"scene":"PlayScene2","name":"River Journey"},"chaptersCompleted":1,"lastChapterCompleted":{...},"players":[{"accountId":"<id>","username":"player1","displayName":"...","role":"Dad","lastPing":"..."}]},{"roomType":"lobby","state":"Waiting","lobbyCode":"...","waitingSec":30,"players":[...]}]}` |
| GET /api/admin/rooms/live/stream?intervalSec=3 | Server-Sent Events. Server gửi event `rooms` (cùng JSON như trên) mỗi `intervalSec` giây (2–30). Sau 10 phút (50 giây trên Vercel), server gửi `reconnect` rồi đóng kết nối. Client kết nối lại để token được xác thực lại. Phải dùng `fetch` với header `Authorization` (hoặc `@microsoft/fetch-event-source`), vì `EventSource` gốc không gửi được header. |
| GET /api/admin/ugs/lobbies (Admin, Moderator) | Phòng public đang mở trên Unity Lobby (UGS). Backend đổi token bằng Service Account rồi gọi Lobby API. `{"generatedAt":"...","summary":{"totalLobbies":1,"playersInLobbies":1,"fullLobbies":0},"lobbies":[{"id":"g6VxJRFSfn5oc9MzJp39Vh","lobbyCode":"9W7HHB","name":"HoldMyHand","hostId":"<ugsPlayerId>","maxPlayers":2,"playerCount":1,"availableSlots":1,"isPrivate":false,"isLocked":false,"hasPassword":false,"data":{"<key>":"<value>"},"players":[{"id":"<ugsPlayerId>","isHost":true,"joined":"...","lastUpdated":"...","data":{}}],"created":"...","lastUpdated":"..."}]}`. Chưa cấu hình Service Account thì trả 503; UGS lỗi thì trả 502. |
| GET /api/admin/ugs/lobbies/{lobbyId} (Admin, Moderator) | Một phần tử `lobbies[]` như trên. Không có thì trả 404. |
| DELETE /api/admin/ugs/lobbies/{lobbyId} (Admin, Moderator) | Force đóng phòng UGS (không cần là host) và ghi audit log `ugsLobby / FORCE_CLOSE`. Trả 204. |
| GET /api/admin/sessions/{id} | Chi tiết trận (như phía player, không có `myRole`). |
| GET /api/admin/transactions/purchases?username=&accountId=&skinId=&role=Dad\|Child&from=&to=&page=&limit= | Lịch sử mua vật phẩm trong game (chỉ PURCHASE). `{"summary":{"purchaseCount":1,"coinsSpent":500,"uniqueBuyers":1,"bySkin":[{"skinId":"dad_skin_flannel_01","skinName":"Flannel Dad","role":"Dad","count":1,"coinsSpent":500}]},"page":1,"limit":50,"total":1,"totalPages":1,"items":[{"transactionId":"<id>","status":"COMPLETED","account":{"accountId":"<id>","username":"player1","displayName":"..."},"skinId":"dad_skin_flannel_01","skinName":"Flannel Dad","skinRole":"Dad","price":500,"balanceAfter":50,"createdAt":"..."}]}`. `type` khác `PURCHASE` hoặc có `packageId` thì trả 400. |
| GET /api/admin/transactions/wallet?type=TOPUP\|ADJUSTMENT&username=&accountId=&packageId=&status=&from=&to=&page=&limit= | Giao dịch ví: nạp tiền và điều chỉnh của Admin. `{"summary":{"byType":{"TOPUP":{"count":2,"coins":650,"amountVnd":60000,"uniqueAccounts":2},"ADJUSTMENT":{...}},"revenueVnd":60000,"topupCount":2,"payingUsers":2,"coinsIssued":650,"coinsAdjusted":0,"adjustmentCount":0},"page":1,"limit":50,"total":2,"totalPages":1,"items":[{"transactionId":"<id>","type":"TOPUP","status":"COMPLETED","account":{...},"amount":550,"balanceAfter":550,"amountVnd":50000,"packageId":"vnd_50000","reason":null,"admin":null,"createdAt":"..."}]}`. `type=PURCHASE` hoặc có `skinId` thì trả 400. |
| (Cũ) GET /api/admin/transactions?type=&username=&accountId=&skinId=&packageId=&from=&to=&page=&limit= | `{"summary":{"byType":{"TOPUP":{"count":2,"coins":650,"amountVnd":60000,"uniqueAccounts":2},"PURCHASE":{...},"ADJUSTMENT":{...}},"revenueVnd":60000},"page":1,"limit":50,"total":2,"items":[{"transactionId":"<id>","type":"PURCHASE","account":{"accountId":"<id>","username":"player1","displayName":"..."},"amount":-500,"balanceAfter":50,"skinId":"...","skinName":"Flannel Dad","createdAt":"..."}]}` |
| GET /api/admin/wallets/{accountId} | Số dư, skin đang trang bị, `totals` (topupVnd, coinsSpent...), `ownedSkins[]` (kèm `pricePaid`, `purchasedAt`), 20 giao dịch gần nhất. |
| GET /api/admin/store/stats?from=&to= | `skins[]` gồm purchases, coinsSpent, uniqueBuyers, ownersAllTime, sắp xếp theo lượt mua. `packages[]` gồm topups, revenueVnd, uniqueBuyers. Kèm `totals`. |
| GET /api/admin/dashboard/revenue?from=&to=&groupBy=day\|week\|month | `summary` gồm revenueVnd, topupCount, payingUsers, arppuVnd, coinsIssued, coinsSpent, purchaseCount, totalPlayers, newPlayers, payingRate. Kèm `previousPeriod`, `growthPercent`, `timeseries[]` (đã lấp các kỳ trống), `byPackage`, `topSkins` (top 5), `topSpenders` (top 10). |
| GET /api/admin/players/{accountId}/stats · /matches | Giống `/api/game/me/stats` và `/me/matches` nhưng xem cho một người chơi bất kỳ. |

- **Doanh thu** chỉ tính `amountVnd` của giao dịch TOPUP có trạng thái COMPLETED. PURCHASE (tiêu coin) và ADJUSTMENT (Admin điều chỉnh) được báo cáo riêng.
- `from`/`to` nhận ISO datetime hoặc `YYYY-MM-DD` theo giờ Việt Nam (UTC+7). Với dạng ngày, `to` tính hết ngày đó. Mặc định là 30 ngày gần nhất. Kỳ trước dùng để so sánh có cùng độ dài, nằm liền trước khoảng đã chọn. Tuần bắt đầu từ thứ Hai.
- Endpoint cũ `GET /api/admin/store/transactions` (500 giao dịch mới nhất) được giữ nguyên.

### Client Logs (log console Unity theo game session)

Unity gửi log console (`Debug.Log`, `LogWarning`, `LogError`, `Exception`) theo lô. Backend tự lưu ID người chơi (accountId, profileId, username) lấy từ JWT. MongoDB TTL index tự xóa log sau **7 ngày** (cấu hình bằng biến môi trường `CLIENT_LOG_RETENTION_DAYS`; giá trị mới chỉ áp dụng cho log ghi sau đó).

| Method và endpoint | JSON gửi lên | Kết quả |
|---|---|---|
| POST /api/game/logs (mọi role đã đăng nhập) | `{"sessionId":"<id hoặc null>","platform":"WindowsPlayer","appVersion":"0.9.1","entries":[{"level":"Error","message":"[ApiClient] API Error [403] ...","stackTrace":"UnityEngine.Debug:LogError (object)","scene":"PlayScene1","timestamp":"2026-11-30T15:27:17Z"}]}` | 201, `{"accepted":1,"sessionId":"<id>","retentionDays":7}` |
| GET /api/mod/sessions/{id}/logs?level=Error,Exception&accountId=&search=&order=asc&page=&limit= (Admin, Moderator) | — | `{"session":{"sessionId":"<id>","status":"Active","players":[{"accountId":"<id>","displayName":"...","sessionRole":"Dad"}]},"retentionDays":7,"levelCounts":{"Log":10,"Warning":2,"Error":1,"Exception":0,"Assert":0},"page":1,"limit":100,"total":13,"items":[{"id":"<id>","sessionId":"<id>","player":{"accountId":"<id>","profileId":"<id>","username":"player1","displayName":"...","accountRole":"Player","sessionRole":"Dad"},"level":"Error","message":"...","stackTrace":"...","scene":"PlayScene1","platform":"WindowsPlayer","appVersion":"0.9.1","loggedAt":"...","receivedAt":"..."}]}` |
| GET /api/mod/logs?accountId=&username=&sessionId=&level=&search=&from=&to=&page=&limit= (Admin, Moderator) | — | Tìm log của mọi session, mới nhất trước. `sessionId=none` chỉ lấy log ngoài trận (ví dụ ở màn hình đăng nhập). |

- `level` thuộc `Log`, `Warning`, `Error`, `Exception`, `Assert` (mặc định `Log`). Mỗi lô tối đa 100 dòng. `message` dài hơn 4000 ký tự và `stackTrace` dài hơn 8000 ký tự bị cắt bớt.
- Chỉ người chơi của session mới được gắn `sessionId`. Người khác gắn sẽ nhận 403. Log gửi không kèm `sessionId` vẫn được lưu.
- `timestamp` là giờ client. Nếu giá trị lệch quá 1 ngày về trước hoặc 1 phút về sau so với server, hoặc không hợp lệ, server dùng giờ của mình. Log trong session được sắp xếp theo thời gian để xem xen kẽ log của Dad và Child.
- Server tự che token và mật khẩu (`Bearer ...`, chuỗi JWT, `"accessToken"/"refreshToken"/"password":"..."`) trước khi lưu.
