# Web Portal — Checklist test Unhappy Case và hiển thị UI

Tài liệu này dùng để test trực tiếp `Frontend_HoldMyHand_Webportal`. Mỗi case kiểm tra cả **thông báo trên giao diện** và **trạng thái dữ liệu**.

## Cách ghi kết quả

| Trạng thái | Ý nghĩa |
|---|---|
| ⬜ Chưa chạy | Chưa có bằng chứng |
| ✅ Pass | UI và dữ liệu đều đúng |
| ❌ Fail | Ghi Actual Result, ảnh và request/response |
| ⛔ Blocked | Thiếu role, backend, UGS, SePay hoặc dữ liệu test |

## A. Route, Login, Register và token

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-A01 | Mở `/admin` khi chưa login | Redirect về trang public/login | Không gọi API Admin bằng token rỗng. |
| ⬜ | WEB-A02 | Player gõ trực tiếp `/admin/accounts` | Redirect về `/portal` | Nếu gọi API thủ công vẫn nhận 403. |
| ⬜ | WEB-A03 | Moderator gõ URL Admin | Redirect về `/moderator` | Không tải revenue/account Admin. |
| ⬜ | WEB-A04 | Admin gõ URL Player/Moderator không được phép | Redirect dashboard đúng role | Backend RBAC vẫn là lớp cuối. |
| ⬜ | WEB-A05 | Login sai username/password | Toast “không chính xác” | Không lưu access/refresh token. |
| ⬜ | WEB-A06 | Backend tắt hoặc CORS chặn | Toast đăng nhập thất bại/kết nối lỗi | Form không treo; nút Login dùng lại được. |
| ⬜ | WEB-A07 | Nhiều widget cùng nhận 401 | Loading/retry hợp lý, không hiện nhiều popup logout | Chỉ một refresh request; các request khác chờ. |
| ⬜ | WEB-A08 | Refresh token hết hạn/reuse | Redirect `/login` | Xóa token, auth state và request cache. |
| ⬜ | WEB-A09 | Register bỏ trống từng trường bắt buộc | Báo đúng trường thiếu | Không gửi request chưa hợp lệ. |
| ⬜ | WEB-A10 | Email sai định dạng | “Địa chỉ email không đúng định dạng” | Không gọi register. |
| ⬜ | WEB-A11 | Password 6–7 ký tự | Frontend phải yêu cầu tối thiểu 8 | Hiện source đang lệch contract; case này dự kiến Fail trước khi sửa. |
| ⬜ | WEB-A12 | Password và confirm khác nhau | “Mật khẩu xác nhận không khớp” | Không gọi register. |
| ⬜ | WEB-A13 | Username/email đã tồn tại | Hiện message 409 từ backend | Giữ dữ liệu form để sửa. |
| ⬜ | WEB-A14 | Thiếu/sai Google Client ID | Lỗi cấu hình Google nhưng login thường vẫn dùng được | Không gửi credential rỗng. |
| ⬜ | WEB-A15 | Đóng popup Google/One Tap bị chặn | Không coi là login thành công | Người dùng vẫn dùng nút/password login. |
| ⬜ | WEB-A16 | Logout khi backend đang tắt | Về public/login bình thường | Token local vẫn bị xóa. |
| ⬜ | WEB-A17 | Mở URL không tồn tại | Redirect homepage | Không có blank page. |

## B. Player Portal và các trạng thái hiển thị

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-P01 | Account chưa có stats/match | Empty state thân thiện | Không dùng dữ liệu mock/số ảo. |
| ⬜ | WEB-P02 | Chặn API stats/history | Error state và Retry | Không hiển thị 0 như dữ liệu đã tải thành công. |
| ⬜ | WEB-P03 | Match chứa duration/date null hoặc sai | `--:--`, `—` hoặc placeholder | Component không crash. |
| ⬜ | WEB-P04 | Mở match detail ID sai/không thuộc account | Báo không thể tải chi tiết | 404/403; không lộ dữ liệu account khác. |
| ⬜ | WEB-P05 | Ranking chưa có người hoàn thành | Empty state nêu điều kiện | Không tự xếp hạng session chưa hoàn tất. |
| ⬜ | WEB-P06 | Achievement API 404/chưa có dữ liệu | Thông báo phù hợp | Trang không trắng/crash. |
| ⬜ | WEB-P07 | Search achievement không khớp | “Không tìm thấy…” | Phân biệt với lỗi API. |
| ⬜ | WEB-P08 | Chặn API Profile | Error + Retry | Source hiện có nguy cơ spinner vô hạn; dự kiến Fail trước khi sửa. |
| ⬜ | WEB-P09 | Đổi password nhưng confirm sai | Toast không khớp | Không gửi update. |
| ⬜ | WEB-P10 | Sai current password | Hiện message backend | Profile cũ giữ nguyên. |
| ⬜ | WEB-P11 | Avatar URL sai/ảnh 404 | Fallback avatar | Không có ảnh vỡ hoặc script URL nguy hiểm. |
| ⬜ | WEB-P12 | Mở route Profile/Lobby | Trang phải truy cập được nếu thuộc scope | Source hiện chưa khai báo route; cần chốt scope. |
| ⬜ | WEB-P13 | Nhập join code rỗng/dưới 6 ký tự | Nút Join disabled/thông báo nhập mã | Không gọi API. |
| ⬜ | WEB-P14 | Nhập 6 ký tự đặc biệt | Chặn nếu contract chỉ cho alphanumeric | Source hiện mới uppercase/slice; cần bổ sung whitelist. |
| ⬜ | WEB-P15 | Bấm Create/Join trên Web Lobby | Hiển thị rõ đây là preview/mở Unity | Không tuyên bố đã tạo phòng nếu không gọi API. |
| ⬜ | WEB-P16 | Lịch sử giao dịch tải lỗi | Error + Retry | Không xóa nhầm dữ liệu trước đó. |

## C. Nạp coin QR/Sandbox

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-Q01 | Mở trang nạp khi chưa login | Package public + yêu cầu Login trước khi nạp | Không gọi balance protected. |
| ⬜ | WEB-Q02 | Balance lỗi nhưng package public tải được | Package vẫn hiện; cảnh báo không tải được balance | Không tự đặt balance=0. |
| ⬜ | WEB-Q03 | Cả package endpoint cũng lỗi | Error và nút Retry | Không hiển thị package hardcode. |
| ⬜ | WEB-Q04 | Backend đặt `paymentEnabled=false`/503 | “Nạp coin đang bảo trì”, nút bị khóa | Không gọi create order. |
| ⬜ | WEB-Q05 | Gọi Sandbox trên production | Tính năng Sandbox tắt | 403; không retry. |
| ⬜ | WEB-Q06 | Admin ẩn package ngay trước lúc bấm Nạp | “Gói nạp không khả dụng” | 400; reload package list; không tạo order. |
| ⬜ | WEB-Q07 | Double-click nút Nạp | Một trạng thái submitting | Không tạo nhiều order không cần thiết. |
| ⬜ | WEB-Q08 | Create order lỗi mạng/5xx | “Không thể tạo đơn…” | Không render QR giả. |
| ⬜ | WEB-Q09 | QR image 404 | Thông tin bank/account/amount/content vẫn đọc được | Người dùng có thể chuyển thủ công. |
| ⬜ | WEB-Q10 | Browser chặn Clipboard API | “Không thể sao chép tự động…” | Text vẫn chọn/copy thủ công được. |
| ⬜ | WEB-Q11 | Chuyển thiếu tiền | Trạng thái không tự thành PAID | Coin không cộng; Admin đối soát bằng orderCode. |
| ⬜ | WEB-Q12 | Chuyển sai/thiếu nội dung | Hướng dẫn liên hệ hỗ trợ | Coin không cộng tự động. |
| ⬜ | WEB-Q13 | Chuyển hai lần cùng order | Chỉ receipt lần đầu hợp lệ | Coin chỉ cộng một lần. |
| ⬜ | WEB-Q14 | Order vẫn PENDING và bấm kiểm tra thủ công | “Chưa nhận được giao dịch…” | Không tạo coin sớm. |
| ⬜ | WEB-Q15 | Poll nền gặp lỗi mạng | Không spam toast mỗi 3 giây | Lần poll sau tiếp tục. |
| ⬜ | WEB-Q16 | Backend chuyển order thành PAID | “Nạp thành công +X Coins” | Poll dừng; balance/receipt cập nhật một lần. |
| ⬜ | WEB-Q17 | Order EXPIRED/CANCELLED/FAILED | Trạng thái rõ và yêu cầu tạo QR mới | Không dùng lại QR hết hạn. |
| ⬜ | WEB-Q18 | F5 khi đang ở trang QR | Vẫn mở đúng order bằng `orderCode` trong URL | Source hiện có nguy cơ mất `activeOrder`; dự kiến Fail trước khi sửa. |
| ⬜ | WEB-Q19 | Login account khác rồi mở order cũ | Quay về Wallet/thông báo không tìm thấy | Backend trả 404; không lộ order. |
| ⬜ | WEB-Q20 | Token hết hạn giữa lúc chờ payment | Refresh; nếu fail thì Login và quay lại order | Cần giữ `returnTo`. |
| ⬜ | WEB-Q21 | Chuyển sang app ngân hàng rồi quay lại tab | Kiểm tra trạng thái ngay | Không chờ hết interval 3 giây. |
| ⬜ | WEB-Q22 | Sandbox timeout sau khi server có thể đã cộng coin | Hiện giao dịch chưa chắc chắn/cho Retry | Retry cùng requestId; không cộng hai lần. |
| ⬜ | WEB-Q23 | Dùng requestId cũ cho package khác | Toast trùng mã, yêu cầu xác nhận lại | 409; tạo requestId mới. |
| ⬜ | WEB-Q24 | Sửa price/coins trong DevTools | UI cuối dùng dữ liệu server | Backend chỉ tin packageId; coin/amount không bị thao túng. |

## D. Admin Account và Live Rooms

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-D01 | Chặn API accounts | Toast “Không thể tải danh sách tài khoản” | Không biến thành danh sách rỗng giả. |
| ⬜ | WEB-D02 | Tạo account thiếu/sai dữ liệu | Message validation | Modal giữ mở; không thêm row. |
| ⬜ | WEB-D03 | Tạo trùng username/email | Message 409 | Giữ form để sửa. |
| ⬜ | WEB-D04 | Ban nhưng reason trống | Nút xác nhận disabled | Không gọi API. |
| ⬜ | WEB-D05 | Hai Admin cùng ban/unban/delete account | Thông báo conflict/not found và reload | Không hiện trạng thái thành công giả. |
| ⬜ | WEB-D06 | Admin thử tự ban/xóa mình | Thông báo bị từ chối | Không khóa mất phiên Admin cuối. |
| ⬜ | WEB-D07 | Search/filter không có kết quả | Empty state theo filter | Không nhầm với API error. |
| ⬜ | WEB-D08 | Xóa item cuối ở trang cuối | Chuyển/clamp về page hợp lệ | Không để bảng trắng với page vượt total. |
| ⬜ | WEB-D09 | UGS service account chưa cấu hình | Lỗi cấu hình/503 | Không hiện “không có phòng”. |
| ⬜ | WEB-D10 | UGS upstream lỗi | Lỗi tạm thời/Retry | Backend trả 502. |
| ⬜ | WEB-D11 | Mở detail của lobby vừa bị xóa | Thông báo không tìm thấy, đóng detail/reload | 404. |
| ⬜ | WEB-D12 | Force-close lobby đã đóng | Thông báo conflict/not found | Không toast thành công; audit không ghi trùng sai. |
| ⬜ | WEB-D13 | SSE thiếu/hết token | Disconnected → refresh/reconnect | Không mở stream anonymous. |
| ⬜ | WEB-D14 | Vercel đóng SSE sau khoảng 50 giây | Reconnecting rồi Connected | Không cần F5 trang. |
| ⬜ | WEB-D15 | SSE gửi heartbeat/non-JSON | Không có lỗi UI | Stream tiếp tục đọc event sau. |
| ⬜ | WEB-D16 | Room quá hạn heartbeat | Nhãn “Mất kết nối” | Room được đánh dấu stale, không coi là khỏe mạnh. |
| ⬜ | WEB-D17 | Room tạm chỉ có một player | Card vẫn render được | Không crash vì thiếu player thứ hai. |

## E. Admin Finance, package và skin

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-F01 | Chọn from lớn hơn to | “Ngày bắt đầu không được lớn hơn ngày kết thúc” | Không gửi query. |
| ⬜ | WEB-F02 | API transactions/revenue lỗi | Error + Retry | Không hiển thị 0 như số đã xác nhận. |
| ⬜ | WEB-F03 | Kiểm tra dashboard revenue | Chỉ TOPUP COMPLETED là doanh thu | PURCHASE/ADJUSTMENT báo cáo riêng. |
| ⬜ | WEB-F04 | PackageId/tên trống | Toast đúng trường | Không gọi create. |
| ⬜ | WEB-F05 | amountVnd/coins <=0 hoặc NaN | Báo phải lớn hơn 0 | Không gọi create/update. |
| ⬜ | WEB-F06 | sortOrder NaN | “Thứ tự hiển thị không hợp lệ” | Không lưu. |
| ⬜ | WEB-F07 | Tạo packageId trùng | Message 409 | Giữ modal/form. |
| ⬜ | WEB-F08 | Edit package nhưng không đổi gì | Save disabled | Không gọi API. |
| ⬜ | WEB-F09 | Ẩn package có order PENDING | Package biến khỏi danh sách bán | Order cũ vẫn tra cứu/thanh toán theo policy. |
| ⬜ | WEB-F10 | Skin name trống | Toast lỗi | Không update. |
| ⬜ | WEB-F11 | Giá skin âm/không nguyên | “Giá phải là số nguyên không âm” | Không update. |
| ⬜ | WEB-F12 | Stock âm/không nguyên | “Tồn kho phải là số nguyên không âm” | Không update; rỗng vẫn mang nghĩa unlimited. |
| ⬜ | WEB-F13 | Hai Player tranh skin stock=1 | Admin thấy stock về 0, một giao dịch thành công | Không âm stock; request kia 409. |
| ⬜ | WEB-F14 | Ẩn skin đang được trang bị | Skin không còn ở catalog bán | Owner cũ vẫn giữ/equip/render được. |
| ⬜ | WEB-F15 | Xóa vĩnh viễn skin có lịch sử mua | Cảnh báo/từ chối rõ ràng | Không làm mất transaction history. |

## F. Moderator, Level Parameters và Client Logs

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | API/state phải đúng |
|---|---|---|---|---|
| ⬜ | WEB-M01 | Chapter/quest list/detail lỗi | Error + Retry | Không render form từ null. |
| ⬜ | WEB-M02 | Quest thiếu name/description/type hoặc orderIndex âm | Validation message | Không lưu dữ liệu sai. |
| ⬜ | WEB-M03 | Xóa quest vừa bị Mod khác xóa | Not found và reload | Không toast thành công. |
| ⬜ | WEB-M04 | Achievement thiếu tên/stat/ngưỡng hoặc ngưỡng âm | Warning nhập đủ dữ liệu | Không gọi API. |
| ⬜ | WEB-M05 | Achievement code trùng/statKey không tồn tại | Message backend | Giữ form. |
| ⬜ | WEB-M06 | Param rỗng/NaN/ngoài min-max | Message cạnh block | Giữ draft; không PUT. |
| ⬜ | WEB-M07 | `bossSlowdownSpeed > bossBaseSpeed` | Báo ràng buộc chéo | Backend cũng trả 400 nếu bypass. |
| ⬜ | WEB-M08 | `millOpeningSeconds > millCycleSeconds - 1.5` | Báo trước khi gửi | Backend cũng trả 400 nếu bypass. |
| ⬜ | WEB-M09 | Entity param vừa bị xóa | Toast lỗi và reload danh sách | 404. |
| ⬜ | WEB-M10 | Hai Mod cùng sửa một param | “Dữ liệu vừa thay đổi…” | 409; reload mới nhất, không ghi đè mù. |
| ⬜ | WEB-M11 | Player gõ URL Level Parameters | Redirect/403 | Không đọc hoặc sửa schema protected. |
| ⬜ | WEB-M12 | Admin mở Level Parameters | Phải truy cập được nếu theo contract | Source hiện guard chỉ cho Moderator; dự kiến Fail trước khi sửa. |
| ⬜ | WEB-M13 | Account/Session ID log không đủ 24 hex | Error ngay trên form | Không gửi request. |
| ⬜ | WEB-M14 | Search log >100 ký tự | Error giới hạn 100 | Không gửi request. |
| ⬜ | WEB-M15 | from > to trong filter logs | Error thời gian | Không gửi request. |
| ⬜ | WEB-M16 | Session log đã quá retention 7 ngày | Empty/not found + giải thích retention | Không hiển thị lỗi hệ thống giả. |
| ⬜ | WEB-M17 | Log chứa JWT/password | Nội dung đã được che | Không lộ secret trên portal. |

## G. Browser, UI và bảo mật

| Run | ID | Thao tác/Dữ liệu test | Web phải hiển thị | Điều kiện Pass |
|---|---|---|---|---|
| ⬜ | WEB-X01 | Double-click mọi nút submit quan trọng | Một loading state | Chỉ một tác vụ logic hoặc backend idempotent. |
| ⬜ | WEB-X02 | Mobile 320px và zoom 200% | Nội dung scroll được | Không mất nút Confirm/Cancel. |
| ⬜ | WEB-X03 | Chỉ dùng Tab/Enter/Escape | Focus nhìn thấy và đúng thứ tự | Modal không thao tác nhầm nền. |
| ⬜ | WEB-X04 | Mạng Slow 3G và đổi filter nhanh | Loading đúng, không nhảy về response cũ | Response cũ không ghi đè request mới. |
| ⬜ | WEB-X05 | displayName/reason/log chứa `<script>` | Hiển thị như text | Không thực thi script/XSS. |
| ⬜ | WEB-X06 | Sửa role/token trong localStorage | Có thể đổi UI tạm nhưng API bị chặn | Backend trả 401/403; không lộ dữ liệu. |
| ⬜ | WEB-X07 | Clock máy sai ngày/giờ | Order và expiry vẫn theo server | Báo cáo ngày dùng UTC+7 đúng contract. |
| ⬜ | WEB-X08 | Game và Web trỏ hai backend khác nhau | Dashboard rỗng nhưng có hướng chẩn đoán | Không kết luận sai rằng game không tạo dữ liệu. |

## Kết quả tổng

| Tổng case | Pass | Fail | Blocked | Chưa chạy |
|---:|---:|---:|---:|---:|
| 114 |  |  |  |  |
