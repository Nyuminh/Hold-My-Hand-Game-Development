# Web Portal API Guide (Admin dashboard, Player stats, Ranking)

Tài liệu cho agent/dev frontend dựng web portal Hold My Hand. Mọi response là JSON, thời gian là chuỗi ISO 8601 (UTC), số tiền là VND nguyên, thời lượng tính bằng giây (`...Sec`).

- Base URL production: `https://hold-my-hand-backend.vercel.app/api`
- Local: `http://localhost:<PORT>/api`
- Swagger (thử API trực tiếp): `<host>/swagger`, spec JSON `<host>/swagger/v1/swagger.json`
- Nạp coin bằng chuyển khoản (SePay): xem [WEB_PORTAL_PAYMENT_GUIDE.md](WEB_PORTAL_PAYMENT_GUIDE.md)
- Chỉnh tham số màn chơi (Mod/Admin): xem [WEB_PORTAL_LEVEL_PARAMS.md](WEB_PORTAL_LEVEL_PARAMS.md)
- CORS: origin của portal phải nằm trong biến môi trường `CORS_ORIGINS` của backend (mặc định chỉ có `http://localhost:3000`, `:5173`, `:8080`). Domain deploy thật phải báo team backend thêm vào.

---

## 1. Xác thực

### Đăng nhập
`POST /auth/login` body `{ "username": "admin", "password": "..." }`

```json
{ "accessToken": "eyJ...", "refreshToken": "eyJ...", "sessionId": "…", "userId": "665f…",
  "username": "admin", "role": "Admin", "displayName": null }
```

- Gửi `Authorization: Bearer <accessToken>` cho mọi API cần đăng nhập.
- `role` ∈ `Admin` | `Moderator` | `Player`. Dùng để ẩn/hiện menu:
  - **Admin**: mọi trang.
  - **Moderator**: Phòng realtime, Chi tiết trận, Thống kê người chơi (không có doanh thu, giao dịch, ví, store).
  - **Player**: trang cá nhân (stats, lịch sử trận, ranking của tôi).

### Làm mới token
`POST /auth/refresh` body `{ "refreshToken": "..." }` → `{ "accessToken", "refreshToken" }`.

- Refresh token **dùng một lần**: luôn lưu cặp token mới trả về. Gửi lại token cũ → 401.
- Khi một API trả `401`, gọi refresh **một lần** (gộp các request đang chờ vào cùng một lần refresh), rồi thử lại. Nếu refresh cũng 401 → về màn đăng nhập.

### Đăng xuất
`POST /auth/logout` (có Bearer) → `{ "message": "Logged out successfully." }`.

### Lỗi
Mọi lỗi có dạng `{ "statusCode": 400, "message": "…" }`.
`400` tham số sai · `401` chưa đăng nhập / token hết hạn · `403` sai role · `404` không tìm thấy · `409` xung đột trạng thái · `500` lỗi server. Hiển thị `message` cho người dùng.

### Mẫu client
```ts
const BASE = import.meta.env.VITE_API_BASE ?? 'https://hold-my-hand-backend.vercel.app/api';
let tokens = JSON.parse(localStorage.getItem('hmh.tokens') ?? 'null');
let refreshing: Promise<void> | null = null;

async function refresh() {
  const r = await fetch(`${BASE}/auth/refresh`, { method: 'POST',
    headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ refreshToken: tokens?.refreshToken }) });
  if (!r.ok) { tokens = null; localStorage.removeItem('hmh.tokens'); throw new Error('SESSION_EXPIRED'); }
  tokens = { ...tokens, ...(await r.json()) };
  localStorage.setItem('hmh.tokens', JSON.stringify(tokens));
}

export async function api<T>(path: string, init: RequestInit = {}, retry = true): Promise<T> {
  const res = await fetch(BASE + path, { ...init, headers: { 'Content-Type': 'application/json',
    ...(tokens && { Authorization: `Bearer ${tokens.accessToken}` }), ...init.headers } });
  if (res.status === 401 && retry && tokens) {
    await (refreshing ??= refresh().finally(() => { refreshing = null; }));
    return api<T>(path, init, false);
  }
  if (res.status === 204) return undefined as T;
  const body = await res.json();
  if (!res.ok) throw Object.assign(new Error(body.message), { status: res.status });
  return body as T;
}
```

---

## 2. Bảng tham chiếu nhanh

| Trang portal | Endpoint | Role |
|---|---|---|
| Phòng co-op realtime | `GET /admin/rooms/live`, `GET /admin/rooms/live/stream` (SSE) | Admin, Moderator |
| Chi tiết 1 trận | `GET /admin/sessions/{sessionId}` | Admin, Moderator |
| Danh sách trận (raw) | `GET /admin/sessions?status=Active` | Admin, Moderator |
| Log Unity client (tìm kiếm) | `GET /mod/logs` | Admin, Moderator |
| Log Unity client theo trận | `GET /mod/sessions/{sessionId}/logs` | Admin, Moderator |
| Quản lý skin (CRUD + số lượng `stock`) | `GET/POST /admin/store/skins`, `GET/PUT/DELETE /admin/store/skins/{skinId}` | Admin |
| Dashboard doanh thu | `GET /admin/dashboard/revenue` | Admin |
| Giao dịch | `GET /admin/transactions` | Admin |
| Ví 1 người chơi | `GET /admin/wallets/{accountId}` | Admin |
| Thống kê store | `GET /admin/store/stats` | Admin |
| Stats / lịch sử trận của 1 người chơi | `GET /admin/players/{accountId}/stats`, `/matches` | Admin, Moderator |
| Tài khoản | `GET /admin/accounts`, `GET /admin/accounts/{id}` | Admin |
| Ranking công khai | `GET /ranking/overview`, `/ranking/full-game`, `/ranking/chapters/{chapter}` | Không cần đăng nhập |
| Trang cá nhân | `GET /game/me/stats`, `/game/me/matches`, `/game/me/matches/{id}`, `/ranking/me`, `/game/me/campaign` | Player |

`{accountId}` là `id` trong `GET /admin/accounts` (không phải profileId).

---

## 3. Phòng co-op realtime

### `GET /admin/rooms/live?includeStale=true`
Snapshot các trận đang diễn ra. `includeStale=false` để ẩn phòng mất kết nối.

```json
{
  "generatedAt": "2026-12-01T08:00:00.000Z",
  "staleAfterSec": 120,
  "summary": { "totalRooms": 2, "inGame": 1, "staleInGame": 1, "waiting": 0, "playersInRooms": 4 },
  "rooms": [
    {
      "roomType": "session", "state": "InGame",
      "sessionId": "6750…", "lobbyCode": "K7QX2P",
      "startedAt": "…", "elapsedSec": 845, "lastActivityAt": "…", "idleSec": 12, "stale": false,
      "startChapter":   { "chapterId": "…", "scene": "PlayScene1", "name": "Forest Chase" },
      "currentChapter": { "chapterId": "…", "scene": "PlayScene2", "name": "River Journey" },
      "chaptersCompleted": 1,
      "lastChapterCompleted": { "chapterId": "…", "scene": "PlayScene1", "name": "Forest Chase", "durationSec": 402.5, "completedAt": "…" },
      "players": [
        { "accountId": "…", "username": "player1", "displayName": "Ba Minh", "avatarUrl": null,
          "profileId": "…", "role": "Dad", "lastPing": "…" },
        { "accountId": "…", "username": "player2", "displayName": "Bé Na", "avatarUrl": null,
          "profileId": "…", "role": "Child", "lastPing": "…" }
      ]
    }
  ]
}
```

Hiển thị gợi ý: mỗi phòng một thẻ gồm mã phòng, 2 người chơi kèm vai (Ba / Con), màn hiện tại, thời gian đã chơi (`elapsedSec` → `mm:ss`) và số màn đã qua. Nếu `stale: true`, hiện nhãn "Mất kết nối" và `idleSec`.

- `stale` = không nhận heartbeat quá `staleAfterSec` giây (game crash/mất mạng).
- `roomType: "lobby"` (phòng đang chờ) chỉ có khi phòng được tạo qua lobby của backend. Game hiện dùng Unity Lobby nên **phòng đang chờ trong sảnh chưa hiển thị**; phòng xuất hiện ngay khi 2 người vào màn chơi. Code vẫn nên xử lý `roomType: "lobby"` (`waitingSec`, `createdAt`, không có `sessionId`).
- `players` có thể chỉ có 1 người trong vài giây đầu (máy thứ hai chưa kịp báo).

### `GET /admin/rooms/live/stream?intervalSec=3` (SSE)
Đẩy cùng payload như trên mỗi `intervalSec` giây (2–30, mặc định 3).

- Event `rooms`: `data` = payload snapshot.
- Event `error`: `data` = `{ "message": "…" }` (snapshot lỗi, stream vẫn tiếp tục).
- Event `reconnect`: server chủ động đóng (sau ~50 giây trên Vercel, 10 phút khi chạy local). Client **phải kết nối lại** ngay.

`EventSource` gốc của trình duyệt **không gửi được header Authorization**, nên phải dùng `fetch` + stream:

```ts
export function watchRooms(onRooms: (s: LiveRooms) => void, signal: AbortSignal) {
  const loop = async () => {
    while (!signal.aborted) {
      try {
        const res = await fetch(`${BASE}/admin/rooms/live/stream?intervalSec=3`,
          { headers: { Authorization: `Bearer ${tokens.accessToken}` }, signal });
        if (res.status === 401) { await refresh(); continue; }
        if (!res.ok || !res.body) throw new Error(String(res.status));
        const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
        let buf = '';
        for (;;) {
          const { value, done } = await reader.read();
          if (done) break;
          buf += value;
          let i;
          while ((i = buf.indexOf('\n\n')) >= 0) {
            const chunk = buf.slice(0, i); buf = buf.slice(i + 2);
            const event = /^event: (.*)$/m.exec(chunk)?.[1];
            const data = /^data: (.*)$/m.exec(chunk)?.[1];
            if (event === 'rooms' && data) onRooms(JSON.parse(data));
          }
        }
      } catch (e) {
        if (signal.aborted) return;
        await new Promise(r => setTimeout(r, 3000)); // mất mạng: thử lại sau 3 giây
      }
    }
  };
  loop();
}
```
Phương án dự phòng nếu proxy chặn SSE: gọi `GET /admin/rooms/live` 5 giây một lần.

### `GET /admin/sessions/{sessionId}`
Chi tiết 1 trận (bấm vào thẻ phòng): `players[]` (role, lastPing), `chapters[]` (scene, name, durationSec, completedAt, stats), `totals` (chaptersCompleted, chapterTimeSec), `quests[]`, `status`, `fullRun`, `fullRunTimeSec`. Response giống `GET /game/me/matches/{id}` nhưng `myRole` = null.

### `GET /admin/sessions?status=Active|Completed|Aborted|Abandoned`
100 trận mới nhất dạng raw từ DB (id dạng `_id`). Nên dùng `rooms/live` cho trang realtime và `players/{id}/matches` cho lịch sử.

### `POST /admin/sessions/{sessionId}/abort`
Admin, Moderator. Hủy trận đang chạy (status → `Aborted`).

---

## 4. Dashboard doanh thu (Admin)

### `GET /admin/dashboard/revenue?groupBy=day|week|month&from=YYYY-MM-DD&to=YYYY-MM-DD`
- Mặc định 30 ngày gần nhất, `groupBy=day`. Ngày tính theo giờ Việt Nam (UTC+7), tuần bắt đầu thứ Hai, `to` lấy trọn ngày. Khoảng tối đa 731 ngày.
- Doanh thu chỉ tính giao dịch nạp tiền (`TOPUP`) thành công. Coin tiêu mua skin không phải doanh thu.

```json
{
  "from": "…", "to": "…", "groupBy": "day", "timezone": "+07:00",
  "summary": {
    "revenueVnd": 60000, "topupCount": 2, "payingUsers": 1, "arppuVnd": 60000, "averageTopupVnd": 30000,
    "coinsIssued": 650, "coinsSpent": 500, "purchaseCount": 1, "purchasers": 1,
    "coinsAdjusted": 0, "adjustmentCount": 0,
    "totalPlayers": 25, "newPlayers": 4, "payingRate": 0.04
  },
  "previousPeriod": { "from": "…", "to": "…", "revenueVnd": 0, "...": "cùng các trường như summary (trừ totalPlayers/newPlayers/payingRate)" },
  "growthPercent": { "revenueVnd": null, "topupCount": null, "payingUsers": null, "coinsSpent": 25.5 },
  "timeseries": [
    { "period": "2026-11-02", "periodStart": "…", "revenueVnd": 0, "topups": 0, "payingUsers": 0,
      "coinsIssued": 0, "purchases": 0, "coinsSpent": 0 }
  ],
  "byPackage":  [ { "packageId": "vnd_50000", "topups": 1, "revenueVnd": 50000, "coins": 550, "uniqueBuyers": 1 } ],
  "topSkins":   [ { "skinId": "dad_skin_flannel_01", "name": "…", "role": "Dad", "currentPrice": 500, "isActive": true,
                    "purchases": 1, "coinsSpent": 500, "uniqueBuyers": 1, "lastPurchasedAt": "…", "ownersAllTime": 1 } ],
  "topSpenders":[ { "accountId": "…", "username": "player1", "displayName": "…", "avatarUrl": null, "revenueVnd": 60000, "topups": 2 } ]
}
```

Gợi ý UI:
- KPI: `revenueVnd`, `payingUsers`, `arppuVnd`, `payingRate` (×100 %), `newPlayers`, mỗi ô kèm `growthPercent` tương ứng.
- `growthPercent.* = null` nghĩa là kỳ trước bằng 0. Hiện "—", **không** hiện 0 % hay ∞.
- Biểu đồ: trục X dùng `timeseries[].period`, trục Y dùng `revenueVnd`. Server đã lấp đủ các kỳ trống.
- Bảng: `byPackage`, `topSkins` (tối đa 5), `topSpenders` (tối đa 10).

### `GET /admin/transactions?page=1&limit=50&type=TOPUP|PURCHASE|ADJUSTMENT&username=&accountId=&skinId=&packageId=&from=&to=`
```json
{ "summary": { "byType": { "TOPUP": { "count": 2, "coins": 650, "amountVnd": 60000, "uniqueAccounts": 1 }, "PURCHASE": {…}, "ADJUSTMENT": {…} }, "revenueVnd": 60000 },
  "page": 1, "limit": 50, "total": 3, "totalPages": 1,
  "items": [ { "transactionId": "…", "type": "PURCHASE", "status": "COMPLETED",
               "account": { "accountId": "…", "username": "player1", "displayName": "…" },
               "amount": -500, "balanceAfter": 150, "amountVnd": null, "packageId": null,
               "skinId": "dad_skin_flannel_01", "skinName": "…", "reason": null, "admin": null, "createdAt": "…" } ] }
```
`amount` âm = tiêu coin. `limit` tối đa 200. `username` tìm gần đúng, không phân biệt hoa thường.

### `GET /admin/wallets/{accountId}`
Số coin, skin đang mặc, `totals` (topupVnd, coinsSpent…), `ownedSkins[]`, 20 giao dịch gần nhất (`recentTransactions[]`).

### `GET /admin/store/stats?from=&to=`
`totals` (purchases, coinsSpent, topups, revenueVnd), `skins[]` (sắp theo lượt mua), `packages[]` (sắp theo doanh thu).

---

## 5. Thống kê người chơi

Cùng một dạng dữ liệu, khác người xem:
- Player tự xem: `GET /game/me/stats`, `GET /game/me/matches`, `GET /game/me/matches/{sessionId}`
- Admin/Mod xem người khác: `GET /admin/players/{accountId}/stats`, `GET /admin/players/{accountId}/matches`

### Stats
```json
{ "profileId": "…", "displayName": "Ba Minh",
  "totalMatches": 12, "completedMatches": 8, "abandonedMatches": 3, "abortedMatches": 1, "activeMatches": 0,
  "completionRate": 0.6667, "totalOnlineSec": 18234,
  "chaptersCleared": 3, "totalChapterClears": 20, "fullGameClears": 2, "bestFullGameTimeSec": 1520.4,
  "bestChapterTimes": [ { "chapterId": "…", "scene": "PlayScene1", "name": "Forest Chase", "orderIndex": 1, "bestTimeSec": 298.1, "clears": 8 } ],
  "firstPlayedAt": "…", "lastPlayedAt": "…" }
```
`completionRate` là tỉ lệ 0–1. `bestTimeSec: null` nghĩa là chưa qua màn đó.

### Lịch sử trận `?page=1&limit=20&status=Completed|Abandoned|Aborted|Active`
```json
{ "page": 1, "limit": 20, "total": 12, "totalPages": 1,
  "items": [ { "sessionId": "…", "lobbyCode": "K7QX2P", "status": "Completed", "myRole": "Dad",
    "partner": { "profileId": "…", "accountId": "…", "displayName": "Bé Na", "avatarUrl": null, "role": "Child" },
    "startChapter": { "chapterId": "…", "scene": "PlayScene1", "name": "Forest Chase" },
    "startedAt": "…", "endedAt": "…", "durationSec": 1800, "chaptersCompleted": 3, "chapterTimeSec": 1520.4,
    "fullRun": true, "fullRunTimeSec": 1520.4 } ] }
```
Mới nhất trước. `limit` tối đa 100.

### Tiến trình campaign (chỉ Player)
`GET /game/me/campaign` → `{ lastScene, chapters: [{ scene, name, orderIndex, checkpoint, completed, unlocked }] }`. Dùng để hiện màn đã mở khóa hoặc đã hoàn thành.

---

## 6. Ranking cặp Bố–Con (công khai)

Xếp theo **cặp** (Ba + Con, có phân biệt vai). Mỗi cặp chỉ xuất hiện một lần với thành tích tốt nhất. Thời gian thấp hơn xếp trên; hòa thì ai đạt trước xếp trên. Cặp có tài khoản bị ban bị loại.

- `GET /ranking/overview?top=3` (top 1–20): dùng cho trang tổng.
  ```json
  { "fullGame": { "totalPairs": 5, "top": [RankRow] },
    "chapters": [ { "chapterId": "…", "scene": "PlayScene1", "name": "Forest Chase", "orderIndex": 1, "totalPairs": 9, "top": [RankRow] } ] }
  ```
- `GET /ranking/full-game?page=1&limit=50`: bảng đầy đủ, `{ type: "fullGame", chapters, page, limit, total, totalPages, items: [RankRow] }`.
- `GET /ranking/chapters/{chapterId | scene}?page=1&limit=50`, ví dụ `/ranking/chapters/PlayScene1`, trả `{ type: "chapter", chapter, …paging, items }`.
- `GET /ranking/me` (Player): `{ profileId, fullGame: MyRank | null, chapters: [{ …chapter, best: MyRank | null }] }`.

```ts
type RankRow = { rank: number; pairKey: string; bestTimeSec: number; achievedAt: string; sessionId: string; clears: number;
  dad: { profileId: string; displayName: string | null; avatarUrl: string | null };
  child: { profileId: string; displayName: string | null; avatarUrl: string | null } };
type MyRank = { rank: number; bestTimeSec: number; pairKey: string; role: 'Dad' | 'Child';
  partnerProfileId: string; partnerDisplayName: string | null; sessionId: string; achievedAt: string };
```
Định dạng thời gian: `bestTimeSec` → `mm:ss.s`.

---

## 7. Danh sách quản trị khác

- `GET /admin/accounts` → `[{ id, username, email, role, isActive, isBanned, banReason, createdAt, lastLoginAt, displayName, avatarUrl }]`, sắp theo `username`.
- `GET /admin/store/skins`, `GET /admin/coin-packages`: sắp theo `name`. Mỗi skin có thêm trường `stock` (`null` = không giới hạn, số nguyên `>= 0` = số lượng tồn kho còn lại). Admin có thể đặt/sửa `stock` qua `POST /admin/store/skins` và `PUT /admin/store/skins/{skinId}` (`stock: null` để không giới hạn). Khi player mua skin có `stock`, backend tự trừ `1`; nếu `stock === 0` thì trả `409` (`Skin is out of stock.`).
- `GET /mod/chapters`, `/mod/quests`, `/mod/characters`, …: sắp theo `name`.
- `GET /admin/logs`: 500 audit log mới nhất.

### Log Unity client (Admin & Moderator)

Trang Client Logs chỉ chứa **3 nhóm** sự kiện (trường `category` của mỗi dòng). Log thường / Warning vô hại của Console (vd. `LogEOSRTC TickTracker`, `LobbyMusicPlayer`) **không còn được gửi hoặc lưu**.

| `category` | Nội dung | `event` tiêu biểu |
|---|---|---|
| `Session` | Phòng & trận | `RoomCreated`, `RoomJoined`, `RoomLeft`, `RoleSwapped`, `MatchStarted`, `MatchRejoined`, `ChapterCompleted`, `MatchCompleted`, `MatchAbandoned`, `PartnerDisconnected`, `HostConnectionLost`, `ConnectionRecovered`, `PartnerRejoined`, `DisconnectedToLobby`, `SessionClosedByServer` (Mod/Admin đóng phòng hoặc trận bị đóng phía server) |
| `Error` | Error / Exception / Assert | `ApiError` (API 4xx/5xx), `Exception`, `Error`, `AssertFailed`, `ModSupportReport` (người chơi bấm "Báo lỗi cho Mod") |
| `Moderation` | Hành vi bất thường | `ChatSpam` (>6 tin / 10 s), `RequestSpam` (>40 request / 10 s), `AfkInRoom` (5 phút không thao tác), `SuspiciousFastClear` (chơi từ đầu màn mà xong < 90 s), `StuckAtCheckpoint` (15 phút không lên checkpoint mới) |

`message` của sự kiện có dạng `[Event] user=… | lobby=… | role=Dad | host=true | session=… | key=value`: tách theo ` | ` và `key=value` để hiện cột (giống `[MOD_SUPPORT_REPORT]`).

- `GET /mod/logs?category=&event=&accountId=&username=&sessionId=&level=&search=&from=&to=&order=desc&page=1&limit=100`
  - Tìm log toàn hệ thống (mặc định mới nhất trước, `limit` tối đa 500, tự xóa sau `retentionDays = 7` ngày).
  - `category` phân cách dấu phẩy trong `Session,Error,Moderation` (bỏ trống = cả 3). `event` lọc đúng tên sự kiện. `sessionId=none` để chỉ lấy log ngoài trận. `level` phân cách dấu phẩy trong `Log,Warning,Error,Exception,Assert`. `order` ∈ `asc` | `desc`.
  - Gợi ý UI: 3 tab "Phòng & Trận" (`category=Session`), "Lỗi" (`category=Error`), "Cảnh báo hành vi" (`category=Moderation`).
- `GET /mod/sessions/{sessionId}/logs?category=&event=&level=&accountId=&search=&order=asc&page=1&limit=100`
  - Log của 1 game session (cả Dad và Child), mặc định theo thời gian tăng dần, kèm `session` (lobbyCode, status, players kèm `sessionRole`), `categoryCounts` (`{ Session, Error, Moderation }`) và `levelCounts`.
  - Response gồm `session`, `retentionDays`, `categoryCounts`, `levelCounts`, `page`, `limit`, `total`, `totalPages`, `items[]`. Mỗi item có thêm `category` và `event` (`null` với lỗi cũ chưa có tên sự kiện).
- Game client gửi lên `POST /game/logs` qua `ClientLogUploader` + `ClientEventLog` (gom lô mỗi 5 giây, gửi ngay khi có Error/Moderation, tự gắn `sessionId` khi đang trong trận). Response: `{ accepted, dropped, sessionId, retentionDays }`. Dòng Log/Warning không có `category` (bản build cũ) bị bỏ qua và tính vào `dropped`.

---

## 8. Trang "Tổng quan portal" (Admin): ghép từng ô với API

Trang dùng **4 request + 1 stream**. Gọi song song khi vào trang và khi bấm "Làm mới":

```ts
async function loadOverview(groupBy: 'day' | 'week' | 'month') {
  const [revenue, accounts, logs, rooms] = await Promise.all([
    api<RevenueDashboard>(`/admin/dashboard/revenue?groupBy=${groupBy}`), // dropdown "Theo ngày/tuần/tháng"
    api<Account[]>('/admin/accounts'),
    api<ModLog[]>('/admin/logs'),
    api<LiveRooms>('/admin/rooms/live?includeStale=false'),
  ]);
  return { revenue, accounts, logs, rooms };
}
// Sau đó mở watchRooms() (mục 3) để 2 ô phòng tự cập nhật; đóng stream khi rời trang.
```

| Ô trên giao diện | Nguồn dữ liệu | Ghi chú |
|---|---|---|
| **Doanh thu VND** | `revenue.summary.revenueVnd` | Định dạng `toLocaleString('vi-VN') + ' đ'`. |
| "x% so với kỳ trước" | `revenue.growthPercent.revenueVnd` | `null` = kỳ trước bằng 0 → hiện "—" hoặc "Kỳ trước chưa có doanh thu". **Không hiện "0%"**. Màu xanh/đỏ theo dấu. |
| **ARPPU** | `revenue.summary.arppuVnd` | Trung bình doanh thu mỗi người trả phí. |
| **Người chơi trả phí** | `revenue.summary.payingUsers` | Có thể thêm `growthPercent.payingUsers` và `summary.payingRate` (×100 %). |
| Dropdown "Theo ngày" / nút ⟳ cạnh | tham số `groupBy=day\|week\|month` | Muốn chọn khoảng thì thêm `from`/`to` (`YYYY-MM-DD`). Mặc định 30 ngày gần nhất. |
| **Biểu đồ doanh thu** | `revenue.timeseries[]`: X = `period`, Y = `revenueVnd` | Server đã lấp đủ các kỳ trống. Chỉ hiện "Chưa có dữ liệu trong kỳ" khi **mọi** `revenueVnd` = 0. Có thể vẽ thêm đường `purchases` hoặc `coinsSpent`. |
| **Top skin** | `revenue.topSkins[]`: `name`, `purchases` lượt | Chỉ chứa skin có lượt mua trong kỳ (tối đa 5). Mảng rỗng → "Chưa có lượt mua". **Không** lấy danh sách skin từ `/admin/store/skins` (đó là lý do đang hiện "0 lượt"). |
| **Top người nạp** | `revenue.topSpenders[]`: `displayName ?? username`, `revenueVnd`, `topups` | Tối đa 10. |
| **Tổng người chơi** | `revenue.summary.totalPlayers` | Chỉ đếm role `Player`. Đừng dùng `accounts.length` (có cả Admin/Mod). Phụ đề có thể dùng `summary.newPlayers` ("+n trong kỳ"). |
| **Đang trực tuyến** | `rooms.summary.playersInRooms` | Backend không theo dõi online ngoài trận, nên đây là **số người đang trong trận**. Nên đổi nhãn thành "Đang trong trận". Đừng đếm `isActive` (đó là cờ "tài khoản đang bật", không phải online). |
| **Phòng co-op** | `rooms.summary.inGame` | Phụ đề: `staleInGame` phòng mất kết nối (nếu gọi `includeStale=true`). |
| **Tài khoản bị khóa** | `accounts.filter(a => a.isBanned).length` | Có thể cộng thêm `!a.isActive` nếu muốn tính cả tài khoản bị vô hiệu hóa. |
| **Hoạt động gần đây** | `logs.slice(0, 5)`: `action`, `targetType`, `targetId`, `createdAt` | Mới nhất trước. `adminId` là id người thao tác: ghép với `accounts` để hiện username. "Xem tất cả" → trang "Hoạt động Mod" dùng chính API này. |
| **Phòng đang chơi (n)** | `rooms.rooms.filter(r => r.roomType === 'session')` | n = `rooms.summary.inGame`. Mỗi dòng: `lobbyCode`, 2 `players` (`displayName ?? username`, `role`), `currentChapter.name`, `elapsedSec`. Cập nhật qua stream. |
| "Vừa cập nhật" | `rooms.generatedAt` hoặc thời điểm gọi xong | |

Moderator không gọi được `/admin/dashboard/revenue`, `/admin/accounts`, `/admin/logs` (403). Nếu Mod dùng chung trang, ẩn các ô đó và chỉ gọi `rooms/live`.

## 9. Vì sao dashboard trống và cách kiểm tra

Rooms, stats, lịch sử trận và ranking **chỉ có dữ liệu khi game build mới** (có `MatchTracker`) chơi với **tài khoản Player đã đăng nhập**, trỏ vào **cùng backend** mà portal đang gọi.

- Game build cũ không gửi dữ liệu trận lên backend, nên mọi bảng đều rỗng. Đây không phải lỗi frontend.
- Tài khoản Admin/Moderator không có player profile, nên khi đăng nhập vào game sẽ không tạo trận.
- Phòng chỉ xuất hiện khi 2 người **đã vào màn chơi**, không phải lúc đang ở sảnh chờ.
- Ranking màn cần qua trọn màn đó. Ranking full game cần qua cả 3 màn trong **cùng một trận**.
- Kiểm tra nhanh: trong lúc 2 máy đang chơi, gọi `GET /admin/rooms/live` trên Swagger bằng token Admin. `summary.inGame` phải ≥ 1.

Dữ liệu trận do game gửi qua các API dưới đây (portal **không** gọi): `POST /game/sessions/join`, `/game/sessions/{id}/heartbeat` (20 giây một lần), `/chapters/complete`, `/complete`, `/leave`.
