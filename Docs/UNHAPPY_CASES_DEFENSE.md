# Hold My Hand — Sổ tay Unhappy Case bảo vệ đồ án

> **239 unhappy case · 2 ứng dụng · 13 nhóm nghiệp vụ**  
> Rà từ source Unity hiện tại, đặc tả API trong `Docs/` và source công khai của `bmphu04/Frontend_HoldMyHand_Webportal` (nhánh `main`, ngày 17/12/2026).

## Đọc tài liệu này như thế nào?

Bạn **không cần học thuộc cả 239 case**. Hãy đọc theo thứ tự sau:

1. Đọc phần **Bản học nhanh** bên dưới để nắm khung trả lời.
2. Học **10 case nên demo** ở mục 6.
3. Nhớ **7 điểm cần sửa** ở mục 7 để không bị động khi hội đồng hỏi.
4. Chỉ mở danh mục chi tiết Unity/Web khi cần tra cứu. Các nhóm dài đã được thu gọn.

### Bộ tài liệu test theo từng project

- **Unity Game:** [`GAME_UNHAPPY_TEST_CHECKLIST.md`](GAME_UNHAPPY_TEST_CHECKLIST.md) — thao tác test, nội dung game phải hiển thị và trạng thái dữ liệu/network mong đợi.
- **Web Portal:** [`WEB_UNHAPPY_TEST_CHECKLIST.md`](WEB_UNHAPPY_TEST_CHECKLIST.md) — thao tác trên từng màn hình, toast/error/empty state mong đợi và kết quả API/state.
- **Danh mục đầy đủ:** tài liệu hiện tại — 239 case dùng để tra cứu và trả lời hội đồng.

### Ký hiệu

| Nhãn | Hiểu đơn giản |
|---|---|
| **Có xử lý** | Source hoặc API contract đã có nhánh xử lý. |
| **Cần test** | Có thiết kế nhưng cần demo/test để chứng minh. |
| **Khoảng trống** | Chưa hoàn thiện hoặc source đang khác tài liệu. |

## Bản học nhanh trong 15 phút

### Công thức trả lời mọi unhappy case

> **Phát hiện lỗi → chặn thao tác sai → báo cho người dùng → bảo toàn dữ liệu → cho khôi phục/thử lại.**

Ví dụ:

> Khi access token hết hạn, client chỉ refresh một lần và cho các request khác cùng chờ. Nếu refresh thành công, request cũ được gửi lại. Nếu refresh token cũng hết hạn, hệ thống xóa phiên và đưa người dùng về đăng nhập; không tiếp tục dùng token cũ.

### 20 case quan trọng nhất cần nhớ

| # | Tình huống | Ý trả lời ngắn |
|---:|---|---|
| 1 | Sai tài khoản/mật khẩu | Trả 401, báo chung, không tiết lộ tài khoản có tồn tại. |
| 2 | Tài khoản bị khóa | Trả 403, không cho vào game/portal. |
| 3 | Token hết hạn | Refresh đúng một lần; thất bại thì logout. |
| 4 | Backend/mạng bị lỗi | Không giả thành công; giữ state và cho thử lại. |
| 5 | Mã phòng sai/hết hạn | Không join, giữ người dùng tại Lobby để nhập lại. |
| 6 | Phòng đầy | Backend quyết định slot cuối; request đến sau bị từ chối. |
| 7 | Chưa đủ hai người/chưa Ready | Host không thể Start. |
| 8 | Tranh cùng role | Cập nhật nguyên tử, không cho hai Dad hoặc hai Child. |
| 9 | Partner mất mạng | Cảnh báo, chờ reconnect; quá timeout thì về Lobby và giữ checkpoint. |
| 10 | EOS/Relay lỗi | Dọn trạng thái cũ và fallback; không làm game crash. |
| 11 | Không có micro | Voice báo lỗi riêng, gameplay vẫn tiếp tục. |
| 12 | Một người chết/rơi vực | Cả đội quay lại checkpoint hợp lệ. |
| 13 | Không đủ coin | Không mua, không trừ tiền, hướng dẫn nạp thêm. |
| 14 | Mua trùng/stock cuối | Transaction nguyên tử; chỉ một request thành công. |
| 15 | Package vừa bị ẩn | Trả 400, tải lại danh sách, không tạo order. |
| 16 | Payment timeout | Retry cùng request ID để không cộng coin hai lần. |
| 17 | Sai số tiền/nội dung chuyển khoản | Không cộng tự động; Admin đối soát bằng orderCode. |
| 18 | Player mở trang Admin | Frontend redirect, backend vẫn trả 403. |
| 19 | Hai Moderator sửa cùng dữ liệu | Trả 409, tải bản mới nhất, không ghi đè mù. |
| 20 | Dữ liệu dashboard rỗng | Phân biệt empty với lỗi; kiểm tra game và portal có cùng backend. |

### Bản đồ tra cứu

| Bạn đang ôn phần nào? | Mở mục |
|---|---|
| Login, token, tài khoản khóa | 3.1 và 4.1 |
| Lobby, Ready, role | 3.2 |
| Mất mạng, EOS, Relay | 3.3 |
| Voice chat | 3.4 |
| Puzzle, chết, checkpoint | 3.5 |
| Coin, store, skin | 3.6 và 4.5 |
| Payment QR | 4.3 |
| Admin dashboard/phòng realtime | 4.4 |
| Moderator/tuning/log | 4.6 |
| Security, concurrency | 5 |

## 1. Khung trình bày khi bảo vệ

Với mỗi case, trả lời lần lượt bốn câu sau:

| Câu hỏi | Nội dung cần nói |
|---|---|
| **Lỗi gì xảy ra?** | Điều kiện đầu vào, trạng thái hoặc dịch vụ gây lỗi. |
| **Ai phát hiện?** | Client chặn sớm hay backend/service trả lỗi. |
| **Người dùng thấy gì?** | Message, trạng thái UI và hành động có thể thực hiện tiếp. |
| **Dữ liệu có an toàn không?** | Rollback, idempotency, checkpoint, retry hoặc cleanup. |

Mẫu một câu:

> Khi X xảy ra, client chặn sớm nếu có thể và backend vẫn kiểm tra lại; hệ thống báo rõ nguyên nhân, không ghi dữ liệu dở dang, sau đó cho thử lại hoặc quay về trạng thái an toàn.

## 2. Ma trận HTTP dùng chung

| Mã | Ý nghĩa | Hành vi client kỳ vọng |
|---|---|---|
| 400 | Input/parameter không hợp lệ | Giữ dữ liệu đang nhập, hiện `message`, không submit lại tự động. |
| 401 | Thiếu/hết hạn access token | Chỉ refresh một lần, gộp các request cùng chờ; retry request; refresh thất bại thì xóa phiên và về login. |
| 403 | Sai role, tài khoản bị khóa, hoặc tính năng bị tắt | Không retry vô hạn; ẩn/chặn chức năng và báo đúng nguyên nhân. |
| 404 | Tài nguyên không tồn tại/đã bị xóa | Báo không tìm thấy, tải lại danh sách hoặc quay về trang an toàn. |
| 409 | Xung đột trạng thái/concurrency/idempotency | Không ghi đè mù; tải bản mới nhất hoặc báo thao tác đã thực hiện. |
| 429 | Quá nhiều request | Disable thao tác ngắn hạn/backoff, không spam API. |
| 5xx/502/503 | Backend, dịch vụ ngoài hoặc cấu hình tạm lỗi | Báo lỗi tạm thời; cho retry; không giả vờ thành công. |
| Network/CORS/timeout | Không nhận được response | Giữ state cần thiết để retry, phân biệt “chưa biết kết quả” với “thất bại chắc chắn”. |

## 3. Unity Game Client

<details>
<summary><strong>3.1 Khởi động, cấu hình và đăng nhập</strong> — 12 case</summary>

### 3.1 Khởi động, cấu hình và đăng nhập

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-AUTH-01 | Bỏ trống username | Chặn tại client, báo “Vui lòng nhập username”, không gọi API. | Có xử lý |
| G-AUTH-02 | Bỏ trống password | Chặn tại client, báo “Vui lòng nhập password”, không gọi API. | Có xử lý |
| G-AUTH-03 | Sai username/password | Backend trả 401; hiện thông báo sai thông tin, không tiết lộ tài khoản có tồn tại hay không. | Có xử lý |
| G-AUTH-04 | Tài khoản bị ban/khóa | Backend trả 403; không cho vào Lobby, hiện “Tài khoản đã bị khóa”. | Có xử lý |
| G-AUTH-05 | Backend tắt, DNS/CORS/TLS/mất Internet | Hiện “Không thể kết nối server”, bật lại nút đăng nhập để thử lại. | Có xử lý |
| G-AUTH-06 | Access token hết hạn nhưng refresh token còn hợp lệ | Refresh một lần, retry request ban đầu; các request đồng thời dùng chung một refresh. | Có xử lý |
| G-AUTH-07 | Refresh token thiếu/hết hạn/đã bị rotate | Xóa session cục bộ, phát sự kiện hết phiên, quay lại form đăng nhập. | Có xử lý |
| G-AUTH-08 | Response refresh thiếu access hoặc refresh token | Xem phiên không hợp lệ, không tiếp tục dùng token cũ. | Có xử lý |
| G-AUTH-09 | Logout API lỗi/mất mạng | Vẫn xóa token local để người dùng thoát an toàn. | Có xử lý |
| G-AUTH-10 | Dữ liệu nhân vật không tải được sau login | Không vào Lobby; hiện lỗi tải dữ liệu; cho bấm lại. | Có xử lý |
| G-AUTH-11 | Thiếu reference UI Login trong scene | Ghi `Debug.LogError`; đây là lỗi cấu hình build, phải bắt bằng validation trước release. | Cần test |
| G-AUTH-12 | `VITE_API_URL`/backend URL hoặc môi trường trỏ sai | Unity/web không kết nối đúng backend, dữ liệu dashboard rỗng; kiểm tra build config và cùng environment. | Cần test |

</details>

<details>
<summary><strong>3.2 Tạo, tham gia và vận hành Lobby</strong> — 20 case</summary>

### 3.2 Tạo, tham gia và vận hành Lobby

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-LOB-01 | Unity Services chưa khởi tạo/chưa đăng nhập anonymous | Không tạo/join phòng; báo lỗi kết nối Unity Services, không treo UI. | Có xử lý |
| G-LOB-02 | Tạo phòng thất bại | Bật lại nút, hiện lỗi, không lưu lobby context giả. | Có xử lý |
| G-LOB-03 | Mã phòng trống, thiếu hoặc không đúng 6 ký tự | Chặn trước khi gọi dịch vụ. | Có xử lý/Cần test UI |
| G-LOB-04 | Mã phòng sai/không tồn tại/đã hết hạn | Hiện “Không tìm thấy phòng”, giữ người dùng ở Lobby để nhập lại. | Có xử lý |
| G-LOB-05 | Phòng đã đầy | Không join, báo “Phòng đã đầy”. | Có xử lý |
| G-LOB-06 | Phòng đã khóa/đã đóng/đang bắt đầu | Không join, báo phòng không còn khả dụng. | Có xử lý/Cần test |
| G-LOB-07 | Người chơi đã ở một lobby khác/stuck lobby | Leave/cleanup lobby cũ hoặc báo lỗi kẹt phòng; không tạo membership kép. | Có xử lý/Cần test |
| G-LOB-08 | Hai người join gần như đồng thời vào slot cuối | Chỉ một request thành công; người còn lại nhận conflict/full. | Cần test concurrency |
| G-LOB-09 | Player thường gọi hành động của Host | Service/server từ chối; UI không hiện nút Start/đóng phòng cho non-host. | Có xử lý/Cần test |
| G-LOB-10 | Start khi chỉ có một người | Chặn; yêu cầu đủ hai người. | Có xử lý |
| G-LOB-11 | Start khi một hoặc cả hai chưa Ready | Chặn và chỉ rõ ai chưa sẵn sàng. | Có xử lý |
| G-LOB-12 | Hai người chọn/tranh cùng một role/seat | Không để hai Dad hoặc hai Child; swap phải cập nhật nguyên tử hoặc báo seat đã có người. | Có xử lý/Cần test race |
| G-LOB-13 | Swap role khi game đã bắt đầu | Từ chối vì trạng thái lobby không còn cho phép. | Cần test |
| G-LOB-14 | Host rời ở màn chờ | Phòng bị đóng hoặc host migration theo chính sách; client còn lại nhận thông báo, không chờ vô hạn. | Cần test |
| G-LOB-15 | Client rời ở màn chờ | Giải phóng slot, reset Ready phù hợp, host thấy danh sách mới. | Cần test |
| G-LOB-16 | Poll/heartbeat lobby lỗi tạm thời | Giữ UI hiện tại, log warning và thử lại; không xóa phòng ngay vì một lần lỗi. | Có xử lý |
| G-LOB-17 | Lobby bị Moderator/Admin force-close | Người chơi nhận trạng thái đóng, dừng start/rejoin và quay về trạng thái an toàn. | Cần test E2E |
| G-LOB-18 | Campaign/chapter bị Moderator tắt ngay trước Start | Host tải campaign mới, không vào chapter đã tắt; báo nội dung không khả dụng. | Có thiết kế/Cần test |
| G-LOB-19 | Không copy được room code vào clipboard | Vẫn hiển thị mã để copy thủ công; không làm hỏng lobby. | Cần test |
| G-LOB-20 | Quick Join hết timeout, không tìm thấy phòng | Theo cấu hình: tạo phòng mới hoặc báo không tìm thấy; không quay vô hạn. | Có xử lý trong session block |

</details>

<details>
<summary><strong>3.3 Transport, Relay, EOS/LAN và mất kết nối</strong> — 17 case</summary>

### 3.3 Transport, Relay, EOS/LAN và mất kết nối

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-NET-01 | EOS credentials chưa cấu hình/EOSManager không tạo được | Ghi nguyên nhân và fallback sang Unity Relay thay vì làm game crash. | Có xử lý |
| G-NET-02 | EOS CreateDeviceId/Login timeout hoặc thất bại | Fallback Relay; không giữ trạng thái P2P nửa vời. | Có xử lý |
| G-NET-03 | Không nhận được Host PUID từ Lobby | Không start client sai; báo/fallback hoặc quay Lobby. | Có xử lý một phần |
| G-NET-04 | Preferred Relay region không khả dụng | Thử auto QoS/region mặc định. | Có xử lý |
| G-NET-05 | Tạo/join Relay allocation thất bại hoặc allocation hết hạn | Dọn transport cũ, thử lại/fallback, báo lỗi nếu không phục hồi. | Có xử lý |
| G-NET-06 | Port LAN đang bị chiếm | Host không khởi động; thử port khác ở Solo hoặc báo lỗi ở LAN co-op. | Có xử lý một phần |
| G-NET-07 | IP LAN không lấy được/quyền NetworkInterface bị hạn chế | Thử DNS fallback; nếu vẫn lỗi dùng địa chỉ fallback và báo rõ. | Có xử lý |
| G-NET-08 | Client không kết nối được Host LAN/EOS | Không vào gameplay giả; dọn NetworkManager và quay về Lobby. | Có xử lý một phần |
| G-NET-09 | NetworkManager đã listening từ phiên trước | Shutdown trước rồi mới start phiên mới để tránh double host/client. | Có xử lý |
| G-NET-10 | Mất ping trên 6 giây | Chuyển trạng thái mất kết nối, khóa/đưa gameplay về trạng thái an toàn. | Có xử lý |
| G-NET-11 | Client không gặp lại Host sau 20 giây | Client ngừng auto-rejoin, về Lobby với thông báo. | Có xử lý |
| G-NET-12 | Host chờ partner quá 120 giây | Kết thúc chờ, lưu checkpoint gần nhất và về Lobby. | Có xử lý |
| G-NET-13 | Partner reconnect trong thời gian chờ | Khôi phục kết nối, đặt lại nhân vật tại checkpoint/vị trí hợp lệ, tránh spawn ngoài map. | Có xử lý |
| G-NET-14 | Partner chủ động Quit thay vì rớt mạng | Phân biệt lý do, không auto-rejoin vô hạn; thông báo “đã thoát game”. | Có xử lý |
| G-NET-15 | Host crash hoàn toàn | Client không thể tiếp tục phiên host-authoritative; về Lobby và giữ checkpoint. | Có xử lý/Cần demo |
| G-NET-16 | Mạng chập chờn disconnect/reconnect liên tục | Debounce trạng thái, không tạo nhiều transport/rejoin coroutine cùng lúc. | Cần stress test |
| G-NET-17 | Cảnh gameplay tải không đồng bộ giữa hai máy | Wait room giữ người chơi; chỉ mở gameplay khi peer/spawn sẵn sàng hoặc timeout an toàn. | Cần test |

</details>

<details>
<summary><strong>3.4 Voice chat</strong> — 10 case</summary>

### 3.4 Voice chat

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-VOICE-01 | Không có microphone | Hiện “Không tìm thấy micro”, gameplay vẫn hoạt động. | Có xử lý |
| G-VOICE-02 | Micro bị chặn quyền, rút ra hoặc bị app khác chiếm | Thử restart; sau ba lần báo micro không khả dụng. | Có xử lý |
| G-VOICE-03 | Micro mở được nhưng chỉ thu im lặng | Cảnh báo kiểm tra Windows Privacy/default device; không crash. | Có xử lý |
| G-VOICE-04 | Không bind/listen được voice Relay | Báo lỗi voice riêng; không làm nghẽn hoặc dừng Netcode gameplay. | Có xử lý |
| G-VOICE-05 | Voice Relay region lỗi/allocation expired | Fallback region/reconnect và xác thực lại. | Có xử lý |
| G-VOICE-06 | Unity token sai/hết hạn, player không thuộc lobby, lobby code không khớp | Server đóng WebSocket code 1008; không forward audio trái phép. | Có thiết kế/Cần test bảo mật |
| G-VOICE-07 | Frame không đúng 644 bytes/không phải binary | Server bỏ/từ chối frame, không phát dữ liệu rác cho peer. | Cần test |
| G-VOICE-08 | Không nhận voice update đủ lâu | Chủ động reconnect voice; gameplay vẫn chạy. | Có xử lý |
| G-VOICE-09 | Hai người bị đưa vào hai Vercel instances | Handshake có thể thành công nhưng không nghe nhau; cần shared pub/sub hoặc dedicated relay. | Khoảng trống đã được tài liệu thừa nhận |
| G-VOICE-10 | Rời lobby/game nhưng microphone còn chạy | Đóng socket và stop microphone để bảo vệ riêng tư/tài nguyên. | Có thiết kế/Cần test |

</details>

<details>
<summary><strong>3.5 Gameplay, role, puzzle và checkpoint</strong> — 20 case</summary>

### 3.5 Gameplay, role, puzzle và checkpoint

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-GAME-01 | Dad cố chui qua crawl volume dành cho Child | Chặn bằng collider/role guard và hiện hướng dẫn đúng vai. | Có xử lý |
| G-GAME-02 | Child thực hiện tương tác chỉ Dad được phép, hoặc ngược lại | Không kích hoạt puzzle; HUD hướng dẫn đúng người thực hiện. | Có xử lý/Cần test từng puzzle |
| G-GAME-03 | Một người tương tác khi partner chưa đứng đúng vị trí | Không hoàn tất cơ chế co-op; hiển thị điều kiện còn thiếu. | Có xử lý/Cần test |
| G-GAME-04 | Tương tác liên tục/spam hoặc hai RPC cùng lúc | Server-authoritative/idempotent; puzzle chỉ chuyển trạng thái một lần. | Cần stress test |
| G-GAME-05 | Người chơi rơi khỏi map/abyss | Respawn tại checkpoint hợp lệ; không spawn lặp hoặc mất camera/input. | Có xử lý |
| G-GAME-06 | Một người chết/HP cạn | Cả đội quay lại checkpoint sau thông báo; reset hazard cần thiết. | Có xử lý |
| G-GAME-07 | Thuyền va chạm/hết máu/mắc cạn | Cảnh báo, reset checkpoint hoặc cho rời thuyền; không kẹt vĩnh viễn. | Có xử lý |
| G-GAME-08 | Dad hết stamina khi chèo/kéo | Dừng tác vụ, báo nghỉ để hồi stamina; không cho giá trị âm. | Có xử lý |
| G-GAME-09 | Boss bắt người chơi/chạy lệch route | Gây damage/fail theo tuning, rồi khôi phục checkpoint. | Có xử lý/Cần test |
| G-GAME-10 | Cả hai kích hoạt cổng chuyển màn không đồng thời | Chỉ chuyển khi đủ điều kiện; không để một máy sang scene trước. | Cần test E2E |
| G-GAME-11 | Scene tiếp theo thiếu trong Build Settings/danh sách scene sai | Không load scene rỗng; báo “Không tìm thấy màn tiếp theo”. | Có xử lý |
| G-GAME-12 | Quest hiện tại bị tắt/không tìm thấy | Không chặn campaign vô lý; bỏ qua theo cấu hình hoặc báo quest không hoạt động. | Có xử lý/Cần test |
| G-GAME-13 | Backend campaign/tuning không tải được | Dùng default trong Inspector, vốn phải khớp schema backend. | Có thiết kế |
| G-GAME-14 | Mod đổi tuning khi trận đang diễn ra | Không thay nóng giữa trận; chỉ áp dụng lần vào màn tiếp theo. | Có thiết kế |
| G-GAME-15 | Checkpoint lưu giá trị ngoài phạm vi/scene khác | Clamp theo level và khôi phục checkpoint hợp lệ. | Có xử lý |
| G-GAME-16 | Người chơi chọn Continue nhưng save slot không còn/hỏng/không hợp lệ | Báo rõ, không load dữ liệu rác; cho tạo/ chọn save khác. | Có xử lý thông báo/Cần test |
| G-GAME-17 | Xóa save thất bại | Giữ save trên UI và báo lỗi; không giả định đã xóa. | Có xử lý thông báo |
| G-GAME-18 | Cutscene thiếu waypoint/ảnh/timeline hoặc partner spawn timeout | Log warning và trả input cho người chơi; không khóa nhân vật vĩnh viễn. | Có xử lý |
| G-GAME-19 | Pause trong online mode | Chỉ mở menu local, không pause partner/server. | Có thiết kế/Cần test |
| G-GAME-20 | Return to Lobby khi gửi message/leave API lỗi | Best effort cleanup NetworkManager và vẫn về Lobby an toàn. | Có xử lý |

</details>

<details>
<summary><strong>3.6 Store, ví và skin trong game</strong> — 12 case</summary>

### 3.6 Store, ví và skin trong game

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-STORE-01 | Không tải được catalog/balance/inventory | Có offline fallback cho demo; phải gắn nhãn rõ và không coi mock là dữ liệu thật. | Có xử lý; cần giải thích giới hạn |
| G-STORE-02 | Không đủ coin | Chặn mua/báo “Không đủ Coin”, hướng người dùng sang web nạp. | Có xử lý |
| G-STORE-03 | Mua cùng skin hai lần/2 request đồng thời | Một request thành công, request còn lại 409; chỉ trừ coin một lần. | Có thiết kế và test plan |
| G-STORE-04 | Skin hết stock | Backend trả 409, không trừ coin; tải lại catalog/stock. | Có thiết kế/Cần test client |
| G-STORE-05 | Skin bị Admin ẩn giữa lúc người dùng xem và bấm mua | Backend trả 404; không trừ coin; refresh catalog. | Có thiết kế/Cần test client |
| G-STORE-06 | Giá skin thay đổi sau khi mở UI | Backend dùng giá hiện tại; client refresh balance/catalog, không tự tin vào giá cache. | Cần test |
| G-STORE-07 | Equip skin chưa sở hữu | Backend trả 400; giữ skin đang mặc. | Có thiết kế |
| G-STORE-08 | Equip skin sai role Dad/Child | Từ chối hoặc chỉ ghi slot đúng role; không làm hỏng avatar. | Cần test |
| G-STORE-09 | Model/material skin thiếu | Log warning, giữ model mặc định; collider và gameplay không được mất. | Có xử lý |
| G-STORE-10 | Mua thành công nhưng response/UI bị mất mạng | Tải lại inventory và ledger trước khi cho mua lại; tránh trừ kép. | Cần test |
| G-STORE-11 | Store mở khi một người đã Ready | Ready guard phải ngăn đổi trang bị gây trạng thái hai client không nhất quán. | Có test plan/Cần demo |
| G-STORE-12 | Skin sync đến muộn khi spawn/reconnect | NetworkVariable cuối cùng phải áp đúng skin cho cả hai máy. | Có thiết kế/Cần test |

</details>

<details>
<summary><strong>3.7 Session tracking, ranking, achievement và log</strong> — 12 case</summary>

### 3.7 Session tracking, ranking, achievement và log

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| G-DATA-01 | Không đăng ký được game session | Gameplay vẫn tiếp tục vì tracking là best-effort; log warning. | Có xử lý |
| G-DATA-02 | Heartbeat trả 404/403/409 vì session đã đóng/abort | Dừng report session đó, không tự mở session mới sai. | Có xử lý |
| G-DATA-03 | Heartbeat lỗi mạng | Thử lại tick sau; không kết thúc gameplay. | Có xử lý |
| G-DATA-04 | Hai client cùng gửi complete chapter/session | Backend phải idempotent; không tạo hai kết quả/ranking. | Cần test concurrency |
| G-DATA-05 | Rời/crash giữa trận | Đánh dấu Abandoned/Aborted theo nguồn; không tính full-game ranking. | Có thiết kế/Cần test |
| G-DATA-06 | Chưa hoàn tất trọn chapter/full game | Không xuất hiện trong ranking tương ứng. | Có thiết kế |
| G-DATA-07 | Achievement event bị gửi lặp | Chỉ unlock một lần, không nhân đôi reward. | Cần test |
| G-DATA-08 | Log batch >100 hoặc message/stack quá dài | Backend giới hạn/cắt 4000 và 8000 ký tự; không làm nghẽn API. | Có thiết kế |
| G-DATA-09 | Client gắn sessionId không thuộc mình | Backend trả 403; log không được giả mạo sang trận khác. | Có thiết kế |
| G-DATA-10 | Timestamp client sai quá xa/không parse được | Dùng thời gian server để tránh phá thứ tự log. | Có thiết kế |
| G-DATA-11 | Log chứa JWT/password | Backend redact trước khi lưu. | Có thiết kế/Cần test security |
| G-DATA-12 | Client log upload lỗi | Không chặn gameplay; retry/batch sau và tránh vòng lặp log tự sinh. | Cần test |

</details>

## 4. Frontend_HoldMyHand_Webportal

<details>
<summary><strong>4.1 Route guard, đăng nhập, đăng ký và Google Sign-In</strong> — 20 case</summary>

### 4.1 Route guard, đăng nhập, đăng ký và Google Sign-In

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-AUTH-01 | Truy cập route bảo vệ khi chưa login | Redirect về trang công khai/login; không render dữ liệu nhạy cảm. | Có xử lý |
| W-AUTH-02 | Player mở `/admin`, Mod mở trang Admin, hoặc role sai | Redirect về dashboard đúng role; backend vẫn trả 403 nếu gọi API trực tiếp. | Có xử lý |
| W-AUTH-03 | Role trong token/state bị sửa ở localStorage | Route guard không đủ là bảo mật; backend RBAC mới là lớp quyết định. | Cần test security |
| W-AUTH-04 | Sai username/password | Báo chung “không chính xác”, không tiết lộ tài khoản. | Có xử lý |
| W-AUTH-05 | Access token hết hạn trong lúc nhiều widget cùng gọi API | Chỉ một refresh chạy, request còn lại chờ rồi retry. | Có xử lý |
| W-AUTH-06 | Refresh token one-time bị reuse/refresh trả 400, 401 hoặc 403 | Logout, xóa cache/token, chuyển `/login`. | Có xử lý |
| W-AUTH-07 | Refresh lỗi mạng/5xx | Không nên loop redirect/refresh vô hạn; hiện lỗi tạm thời và cho retry. | Có xử lý một phần |
| W-AUTH-08 | Thiếu `VITE_API_URL` | App throw lúc khởi tạo; deployment phải fail-fast thay vì gọi URL mơ hồ. | Có xử lý |
| W-AUTH-09 | Backend không cho origin portal qua CORS | Mọi request browser thất bại; kiểm tra `CORS_ORIGINS`, không phải lỗi password. | Cần test deploy |
| W-AUTH-10 | Register thiếu display name/username/email/password | Chặn tại form, focus trường lỗi. | Có xử lý |
| W-AUTH-11 | Email sai định dạng | Chặn client; backend kiểm tra lại. | Có xử lý |
| W-AUTH-12 | Password ngắn | Frontend hiện yêu cầu tối thiểu 6 nhưng API contract yêu cầu tối thiểu 8 ký tự. | **Khoảng trống: phải đồng bộ thành 8** |
| W-AUTH-13 | Password và confirm không khớp | Chặn trước API. | Có xử lý |
| W-AUTH-14 | Username/email đã tồn tại | Backend 409; giữ form và hiện message. | Có xử lý qua message/Cần test |
| W-AUTH-15 | Password >72 byte hoặc ký tự Unicode làm vượt byte | Backend trả 400; frontend nên mô tả giới hạn byte, không chỉ số ký tự. | Cần test |
| W-AUTH-16 | Google Client ID thiếu/sai/unregistered origin | Không tải/khởi tạo GIS; hiện lỗi cấu hình, vẫn cho login thường. | Có xử lý một phần |
| W-AUTH-17 | Google popup bị chặn/đóng; One Tap bị ITP/third-party cookies chặn | Không coi là login fail nghiêm trọng; giữ nút login/password và nút Google. | Có thiết kế |
| W-AUTH-18 | GIS script không tải được hoặc credential rỗng | Hiện lỗi Google, không gửi token rỗng về backend. | Có xử lý |
| W-AUTH-19 | Logout API lỗi | Vẫn xóa local token/cache và về public/login. | Có xử lý |
| W-AUTH-20 | URL không tồn tại | Fallback về homepage; không để trang trắng. | Có xử lý |

</details>

<details>
<summary><strong>4.2 Player portal: dữ liệu cá nhân, lịch sử, ranking, achievement</strong> — 17 case</summary>

### 4.2 Player portal: dữ liệu cá nhân, lịch sử, ranking, achievement

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-PLY-01 | Stats/history/ranking chưa có dữ liệu | Hiện empty state, không hiển thị lỗi hoặc số ảo. | Có xử lý |
| W-PLY-02 | Game build cũ/khác backend nên dashboard rỗng | Giải thích dữ liệu chỉ có khi build có MatchTracker, Player login và cùng backend. | Có tài liệu |
| W-PLY-03 | Admin/Moderator login vào game nên không có player profile | Không tạo match/player stats; portal không được giả dữ liệu. | Có tài liệu |
| W-PLY-04 | Match detail ID sai/không thuộc user | 404/403; đóng modal hoặc báo không thể tải chi tiết. | Có xử lý |
| W-PLY-05 | duration/date/null field không hợp lệ | Dùng placeholder `--:--`, `—`; không crash format. | Có xử lý |
| W-PLY-06 | Ranking page rỗng/chapter không có người hoàn thành | Hiện empty state rõ điều kiện xếp hạng. | Có xử lý |
| W-PLY-07 | Achievement API 404/chưa được triển khai | Hiện thông báo phù hợp thay vì trang trắng. | Có xử lý |
| W-PLY-08 | Tìm achievement không có kết quả | Empty state theo bộ lọc, không nhầm với lỗi tải. | Có xử lý |
| W-PLY-09 | Transaction/order history không tải được | Hiện lỗi và cho tải lại; không xóa dữ liệu cũ nếu chỉ refresh lỗi. | Có xử lý một phần |
| W-PLY-10 | Profile load API lỗi | Source hiện chỉ log console rồi spinner vô hạn vì `!profile`. | **Khoảng trống: cần error state + retry** |
| W-PLY-11 | Đổi password nhưng confirm sai | Chặn và báo không khớp. | Có xử lý |
| W-PLY-12 | Nhập new password nhưng bỏ current password/sai current password | Backend trả message; giữ form để sửa. | Có xử lý qua backend |
| W-PLY-13 | New password yếu/ngắn/quá dài | Backend từ chối; frontend hiện chưa validate đầy đủ. | Khoảng trống/Cần bổ sung |
| W-PLY-14 | Avatar URL sai/ảnh 404/URL nguy hiểm | Validate protocol, fallback avatar chữ cái, không nhúng scheme nguy hiểm. | Khoảng trống/Cần test |
| W-PLY-15 | Trang Profile và Lobby có file nhưng không có route trong `App.tsx` | Người dùng không truy cập được qua router hiện tại. | **Khoảng trống** |
| W-PLY-16 | Web Lobby “Create/Join” được kỳ vọng gọi API | Source hiện chỉ toast hướng dẫn mở Unity, không thật sự create/join. Phải gọi đây là preview, không demo như tính năng hoàn chỉnh. | **Khoảng trống/giới hạn phạm vi** |
| W-PLY-17 | Join code web chứa ký tự đặc biệt nhưng đủ 6 ký tự | UI chỉ uppercase/slice, chưa whitelist alphanumeric; hiện cũng không gọi API. | Khoảng trống |

</details>

<details>
<summary><strong>4.3 Nạp coin QR/Sandbox và lịch sử giao dịch</strong> — 24 case</summary>

### 4.3 Nạp coin QR/Sandbox và lịch sử giao dịch

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-PAY-01 | Chưa login vào trang nạp | Chỉ tải package public; không gọi balance; yêu cầu login trước khi tạo đơn. | Có xử lý |
| W-PAY-02 | Không tải được balance nhưng package public còn hoạt động | Vẫn hiển thị package, báo không tải được số dư. | Có xử lý |
| W-PAY-03 | Không tải được cả package list | Hiện lỗi và retry, không hiển thị package hardcode. | Có xử lý |
| W-PAY-04 | Payment bị backend tắt/503 | Disable nút và báo “Nạp coin đang bảo trì”. | Có xử lý một phần; kiểm tra mapping 503 |
| W-PAY-05 | Sandbox bị tắt/production gọi `/wallet/topup` | 403, disable sandbox; không retry. | Có xử lý |
| W-PAY-06 | Package vừa bị Admin ẩn | 400 `Unknown coin package`; reload danh sách, không tạo đơn. | Có xử lý |
| W-PAY-07 | Double click nút Nạp | Disable khi submitting; backend nên trả cùng pending order cho cùng package theo contract. | Có xử lý/Cần test |
| W-PAY-08 | Tạo QR order lỗi mạng/5xx | Báo chưa tạo được; không hiển thị QR giả. | Có xử lý |
| W-PAY-09 | QR image không tải được | Vẫn hiển thị bank/account/amount/content và nút copy thủ công. | Cần test UI |
| W-PAY-10 | Clipboard API bị chặn/HTTP context | Báo không copy tự động và cho chọn/copy thủ công. | Có xử lý |
| W-PAY-11 | Người dùng chuyển sai số tiền/thiếu tiền | Không cộng coin tự động; hướng dẫn liên hệ Admin với orderCode và ảnh giao dịch. | Có thiết kế |
| W-PAY-12 | Sai/thiếu transfer content | Không cộng tự động; lưu payment để Admin đối soát. | Có thiết kế |
| W-PAY-13 | Chuyển hai lần cùng một order | Chỉ lần đầu cộng coin; lần hai cần Admin xử lý. | Có thiết kế |
| W-PAY-14 | Order PENDING lâu | Poll mỗi 3 giây; manual check báo chưa nhận giao dịch, không tạo coin sớm. | Có xử lý |
| W-PAY-15 | Poll lỗi mạng/5xx | Im lặng ở poll nền và thử vòng sau; manual check mới báo lỗi. | Có xử lý |
| W-PAY-16 | Order PAID | Dừng poll, cập nhật balance/receipt một lần, không cộng coin ở frontend. | Có xử lý |
| W-PAY-17 | Order EXPIRED/CANCELLED/FAILED | Dừng trạng thái chờ, ẩn/không dùng QR cũ và cho tạo order mới. | Có xử lý một phần |
| W-PAY-18 | F5 hoặc mở lại URL thanh toán | Contract yêu cầu route chứa `orderCode`; source hiện dùng một trang `/transaction` và `activeOrder` state. | **Khoảng trống: chưa bảo đảm resume sau F5** |
| W-PAY-19 | Mở order của tài khoản khác/mã sai | Backend trả 404; contract yêu cầu quay về Wallet. | Cần test; source cần mapping rõ 404 |
| W-PAY-20 | Phiên hết hạn ở trang thanh toán | Refresh; thất bại thì login và giữ `returnTo` để quay lại order. | Có refresh chung; **returnTo chưa rõ** |
| W-PAY-21 | Tab quay lại từ app ngân hàng | Contract yêu cầu check ngay khi `visibilitychange`; source hiện chủ yếu poll interval. | **Khoảng trống cần kiểm tra/bổ sung** |
| W-PAY-22 | Sandbox request timeout nhưng server có thể đã cộng | Retry bằng cùng `requestId`, tránh cộng hai lần. | Có xử lý |
| W-PAY-23 | `requestId` dùng cho package khác | 409; tạo requestId mới và yêu cầu xác nhận lại. | Có xử lý |
| W-PAY-24 | Số coin/giá package bị sửa trên DevTools | Backend bỏ qua số do client tự tính, chỉ nhận packageId; dùng amount/coins từ response. | Có thiết kế |

</details>

<details>
<summary><strong>4.4 Admin: tài khoản, phòng realtime, giao dịch và doanh thu</strong> — 26 case</summary>

### 4.4 Admin: tài khoản, phòng realtime, giao dịch và doanh thu

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-ADM-01 | Danh sách account tải lỗi | Toast lỗi, không biến thành danh sách rỗng giả. | Có xử lý |
| W-ADM-02 | Tạo account thiếu/sai username, email, password, role | Form/backend chặn; giữ modal. Source admin còn phụ thuộc nhiều vào backend validation. | Cần test |
| W-ADM-03 | Tạo trùng username/email | Backend 409; hiện message, không đóng modal. | Có xử lý qua message |
| W-ADM-04 | Ban không có reason | Nút xác nhận bị disable. | Có xử lý |
| W-ADM-05 | Ban/unban/delete account đã bị thay đổi bởi Admin khác | Backend 404/409; reload list và báo xung đột. | Cần test concurrency |
| W-ADM-06 | Admin tự ban/xóa chính mình hoặc xóa Admin cuối cùng | Backend phải chặn để tránh khóa hệ thống. | Cần test backend |
| W-ADM-07 | Xóa account còn session/payment/audit | Không orphan dữ liệu; ưu tiên soft-delete/deactivate và giữ audit. | Cần xác nhận backend |
| W-ADM-08 | Search/filter ra 0 kết quả | Hiện empty state, không nhầm là lỗi tải. | Có xử lý |
| W-ADM-09 | Trang hiện tại vượt total pages sau filter/delete | Reset/clamp page về hợp lệ. | Cần test UI |
| W-ADM-10 | UGS credentials/service account chưa cấu hình | API 503; hiện lỗi cấu hình, không báo “không có phòng”. | Có contract/Có UI error |
| W-ADM-11 | Unity UGS trả lỗi | API 502; hiện lỗi tạm thời và cho refresh. | Có contract/Có UI error |
| W-ADM-12 | Lobby detail vừa bị xóa | 404; đóng detail/reload list. | Cần test |
| W-ADM-13 | Force-close lobby đã đóng/không tồn tại | 404/409; không toast thành công, refresh list. | Có xử lý message/Cần test |
| W-ADM-14 | Force-close khi người chơi mất mạng | Vẫn giải phóng lobby và ghi audit. | Có thiết kế |
| W-ADM-15 | Live room stream thiếu token | Hiện disconnected/error; không mở stream anonymous. | Có xử lý |
| W-ADM-16 | SSE trả 401 | Refresh token một lần rồi reconnect. | Có xử lý |
| W-ADM-17 | SSE bị Vercel đóng sau khoảng 50 giây | Tự reconnect, UI chuyển trạng thái reconnecting. | Có xử lý |
| W-ADM-18 | SSE event JSON lỗi/heartbeat comment | Bỏ event lỗi, không crash stream. | Có xử lý |
| W-ADM-19 | Room stale/mất heartbeat | Gắn nhãn mất kết nối, không tính như phòng khỏe mạnh. | Có thiết kế |
| W-ADM-20 | `players` tạm chỉ có một người | UI phải render được, không truy cập cứng phần tử thứ hai. | Có tài liệu/Cần test |
| W-ADM-21 | from > to ở bộ lọc giao dịch | Chặn client và báo ngày bắt đầu không lớn hơn ngày kết thúc. | Có xử lý |
| W-ADM-22 | Date/time không parse được hoặc timezone lệch | Dùng placeholder; query theo UTC+7 và `to` hết ngày. | Có xử lý một phần |
| W-ADM-23 | Filter/type không hợp lệ, `limit` vượt max | Backend 400; client giữ filter và hiện message. | Cần test |
| W-ADM-24 | Dashboard không có dữ liệu | Phân biệt loading, empty và error; không hiển thị 0 như dữ liệu đã xác nhận khi API lỗi. | Cần test |
| W-ADM-25 | Tính doanh thu gồm PURCHASE/ADJUSTMENT | Sai nghiệp vụ; doanh thu chỉ là TOPUP COMPLETED. | Có contract/Cần test |
| W-ADM-26 | Moderator gọi revenue/accounts/audit Admin | 403; frontend Mod không gọi các endpoint đó. | Có route guard/contract |

</details>

<details>
<summary><strong>4.5 Admin Store: package và skin</strong> — 14 case</summary>

### 4.5 Admin Store: package và skin

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-CAT-01 | packageId/tên trống | Chặn client. | Có xử lý |
| W-CAT-02 | amountVnd hoặc coins rỗng, NaN, bằng 0 hoặc âm | Chặn và báo phải lớn hơn 0. | Có xử lý |
| W-CAT-03 | sortOrder NaN | Chặn và báo không hợp lệ. | Có xử lý |
| W-CAT-04 | Tạo packageId trùng | Backend 409; giữ form và hiện message. | Cần test |
| W-CAT-05 | Edit nhưng không thay đổi gì | Disable Save/không gọi API. | Có xử lý |
| W-CAT-06 | Hide package đang có order PENDING | Không làm mất order cũ; chỉ ngăn tạo order mới. | Cần test nghiệp vụ |
| W-CAT-07 | Bật/ẩn package lỗi hoặc đã bị Admin khác sửa | Hiện message, reload row/list. | Có xử lý một phần |
| W-CAT-08 | Skin name trống | Chặn client. | Có xử lý |
| W-CAT-09 | Giá skin âm/không nguyên | Chặn client. | Có xử lý |
| W-CAT-10 | Stock âm/không nguyên | Chặn client; chuỗi rỗng mang nghĩa không giới hạn. | Có xử lý |
| W-CAT-11 | skinId sai regex hoặc trùng | Backend 400/409; hiện message. UI hiện tại chủ yếu là edit, cần test create API. | Cần test |
| W-CAT-12 | Xóa vĩnh viễn skin đã có owner/transaction | Backend nên chặn hoặc giữ snapshot lịch sử; soft-hide là mặc định an toàn. | Cần xác nhận backend |
| W-CAT-13 | Hide skin đang được trang bị | Inventory vẫn giữ skin đã mua; gameplay vẫn render được; chỉ catalog ngừng bán. | Có contract/Cần test |
| W-CAT-14 | Hai người mua item stock=1 cùng lúc | Chỉ một transaction commit; người kia nhận 409 out-of-stock; không âm stock. | Cần test concurrency |

</details>

<details>
<summary><strong>4.6 Moderator: content, achievement, level params và client logs</strong> — 23 case</summary>

### 4.6 Moderator: content, achievement, level params và client logs

| ID | Unhappy case | Kết quả mong đợi / cách trả lời | Trạng thái |
|---|---|---|---|
| W-MOD-01 | Chapter/quest list hoặc detail tải lỗi | Hiện error/retry, không render form từ object null. | Có xử lý |
| W-MOD-02 | Quest name/description/type trống hoặc quá dài | HTML/backend validation; không lưu dữ liệu rỗng. | Có xử lý một phần |
| W-MOD-03 | orderIndex âm/không nguyên | Chặn input/backend; không làm hỏng thứ tự. | Có xử lý một phần |
| W-MOD-04 | Xóa chapter còn quest/session phụ thuộc | Xác nhận rõ và backend phải chặn/cascade có kiểm soát. | Cần test |
| W-MOD-05 | Xóa/update quest vừa bị Mod khác xóa | 404; reload list, không báo thành công. | Cần test concurrency |
| W-MOD-06 | Tắt chapter/quest đang có trận active | Không thay nóng trận hiện tại; ảnh hưởng lần load sau. | Có thiết kế |
| W-MOD-07 | Achievement thiếu tên/statKey/ngưỡng | Chặn; ngưỡng phải là số hữu hạn >=0. | Có xử lý |
| W-MOD-08 | Achievement code trùng hoặc statKey không còn tồn tại | Backend 400/409; giữ form và hiện message. | Cần test |
| W-MOD-09 | Player gọi CRUD achievement/content | 403; route/API chặn. | Có xử lý |
| W-MOD-10 | Param rỗng/NaN | Chặn và giữ draft. | Có xử lý |
| W-MOD-11 | Param ngoài min/max | Chặn và nêu đúng label/range. | Có xử lý |
| W-MOD-12 | `bossSlowdownSpeed > bossBaseSpeed` | Chặn frontend; backend trả 400 nếu bypass. | Có xử lý/contract |
| W-MOD-13 | `millOpeningSeconds > millCycleSeconds - 1.5` | Chặn frontend; backend trả 400 nếu bypass. | Có xử lý/contract |
| W-MOD-14 | Param key lạ/sai entity | Backend 400; UI phải vẽ từ schema, không hardcode key. | Có contract |
| W-MOD-15 | Entity param vừa bị xóa | 404; toast rồi reload danh sách. | Có xử lý |
| W-MOD-16 | Hai Mod cùng sửa một block | 409; reload dữ liệu mới nhất và cảnh báo. Contract còn yêu cầu giữ draft của người dùng. | Có xử lý một phần; cần test giữ draft |
| W-MOD-17 | Player truy cập trực tiếp level params | 403 và về trang chủ. | Có contract |
| W-MOD-18 | Admin cần chỉnh level params | Contract cho Admin+Mod, nhưng frontend chỉ route dưới `/moderator` và guard chỉ cho Moderator. | **Khoảng trống: Admin chưa truy cập được** |
| W-MOD-19 | Account ID/Session ID log không đủ 24 hex | Chặn tại client. | Có xử lý |
| W-MOD-20 | Search log >100 ký tự | Chặn tại client. | Có xử lý |
| W-MOD-21 | from > to khi lọc log toàn hệ thống | Chặn tại client. | Có xử lý |
| W-MOD-22 | Session log không tồn tại/đã hết retention 7 ngày | 404/empty state và giải thích retention. | Cần test |
| W-MOD-23 | Filter level/order/page/limit không hợp lệ | Backend 400; giữ filter và hiện message. | Cần test |

</details>

## 5. Các case phi chức năng dễ bị hội đồng hỏi

| ID | Unhappy case | Ý trả lời cần có |
|---|---|---|
| NF-01 | Double-click/spam nút | Disable khi request đang chạy + backend idempotency/transaction. |
| NF-02 | Hai người/Admin thao tác đồng thời | Unique index, optimistic conflict 409, atomic transaction; không chỉ dựa vào UI. |
| NF-03 | Refresh/F5/Back giữa quy trình | State quan trọng nằm trong URL/backend; không chỉ React memory. Hiện payment đang có khoảng trống ở điểm này. |
| NF-04 | Màn hình nhỏ/mobile/zoom 200% | Form/modal/table phải scroll, nút xác nhận không bị che. |
| NF-05 | Keyboard-only/Enter/Escape/focus modal | Có label, focus trap, focus error, không thao tác nhầm phía sau modal. |
| NF-06 | Mạng chậm/out-of-order response | Loading state, hủy request cũ hoặc chỉ nhận response mới nhất. |
| NF-07 | XSS qua displayName/reason/log message | React escape text; không dùng raw HTML; backend sanitize và giới hạn độ dài. |
| NF-08 | Token/password bị log hoặc lưu lộ | Không log token; backend redact; cân nhắc httpOnly cookie thay localStorage để giảm rủi ro XSS. |
| NF-09 | API bị gọi trực tiếp bỏ qua frontend | Mọi validation và RBAC đều phải lặp lại ở backend. |
| NF-10 | Backend/Mongo/UGS/SePay lỗi giữa transaction | Atomic commit/rollback; response lỗi không được để coin, stock, ledger lệch nhau. |
| NF-11 | Clock/timezone client sai | Trạng thái/order/expiry dùng thời gian server; báo cáo ngày theo UTC+7. |
| NF-12 | Build Unity và portal trỏ hai backend khác nhau | Không có room/stats dù game chạy; kiểm tra environment/version trong dashboard/log. |

## 6. Top case nên demo trực tiếp khi bảo vệ

| Ưu tiên | Demo | Điều cần chứng minh |
|---:|---|---|
| 1 | Login sai và tài khoản bị ban | Phân biệt 401 và 403; không vào hệ thống. |
| 2 | Token hết hạn | Refresh thành công; refresh hết hạn thì tự logout. |
| 3 | Lobby lỗi | Sai code, phòng đầy, thiếu người/chưa Ready đều không Start. |
| 4 | Rút mạng một client | Có cảnh báo và reconnect; quá timeout về Lobby, giữ checkpoint. |
| 5 | Chặn quyền microphone | Voice lỗi nhưng gameplay vẫn chạy. |
| 6 | Store | Thiếu coin, mua trùng và hai người tranh item stock=1. |
| 7 | Nạp QR | Package bị ẩn, bảo trì, order expired và retry idempotent. |
| 8 | Player mở URL Admin/Mod | Bị chặn ở cả frontend và backend. |
| 9 | Hai Mod sửa cùng param | Nhận 409, không ghi đè mù và tải dữ liệu mới. |
| 10 | Admin force-close room | Player nhận trạng thái đóng và hệ thống ghi audit log. |

## 7. Những điểm nên sửa trước ngày bảo vệ

| Mức | Việc cần làm | Rủi ro nếu chưa sửa |
|---|---|---|
| **P0** | Đồng bộ password frontend từ **6** lên **8 ký tự**. | Demo đăng ký có thể bị frontend cho qua nhưng backend từ chối. |
| **P0** | Thêm error state + Retry cho Profile. | API lỗi làm trang quay spinner vô hạn. |
| **P0** | Payment dùng route có `orderCode`; xử lý F5, 404, 503, `visibilitychange` và `returnTo`. | Mất luồng thanh toán khi refresh/chuyển app ngân hàng. |
| **P1** | Chốt scope Profile/Lobby web; thêm route hoặc ghi rõ “preview”. | README và demo không khớp chức năng thật. |
| **P1** | Cho Admin truy cập Level Parameters nếu giữ contract Admin + Moderator. | Quyền trong portal không khớp API. |
| **P1** | Test race: stock cuối, double top-up, hai Mod cùng sửa, hai người join slot cuối. | Chưa chứng minh tính nhất quán khi đồng thời. |
| **P1** | Demo voice deployed bằng hai máy/mạng khác nhau. | Handshake thành công nhưng audio có thể không tới peer khi Vercel tách instance. |

## 8. Câu trả lời chốt khi bị hỏi “đã cover hết chưa?”

> Nhóm em phân loại unhappy case theo validation, authentication/authorization, resource state, concurrency, network/external service và data consistency. Client xử lý trải nghiệm và recovery, nhưng backend luôn là lớp kiểm tra cuối. Các thao tác tiền/coin/stock dùng idempotency và transaction; realtime có timeout/reconnect; tracking không được phép chặn gameplay. Nhóm cũng xác định các khoảng trống hiện tại như resume payment sau F5, route Profile/Lobby và quyền Admin ở Level Parameters, và đã đưa chúng vào backlog ưu tiên trước release.
