# Unity Game — Checklist test Unhappy Case

Tài liệu này dùng để **chạy test trực tiếp trên game**. Danh mục phân tích đầy đủ nằm trong `UNHAPPY_CASES_DEFENSE.md`.

## Cách ghi kết quả

| Trạng thái | Ý nghĩa |
|---|---|
| ⬜ | Chưa chạy |
| ✅ | Pass đúng kết quả mong đợi |
| ❌ | Fail, cần ghi Actual Result và bằng chứng |
| ⛔ | Blocked do thiếu môi trường/tài khoản/2 máy |

Với mỗi case nên chụp: màn hình lỗi, Console/Network log liên quan và trạng thái dữ liệu sau test.

## A. Login và session

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-A01 | Bấm Login khi username trống | “Vui lòng nhập username!” | Không gọi API; nút Login vẫn dùng được. |
| ⬜ | UG-A02 | Có username nhưng password trống | “Vui lòng nhập password!” | Không gọi API. |
| ⬜ | UG-A03 | Nhập sai username hoặc password | “Sai username hoặc password!” | Không tạo/lưu session mới. |
| ⬜ | UG-A04 | Login bằng tài khoản bị ban | “Tài khoản đã bị khóa.” | Không cho vào Lobby. |
| ⬜ | UG-A05 | Tắt backend rồi Login | “Không thể kết nối server!” | UI không treo; nút Login được bật lại. |
| ⬜ | UG-A06 | Dùng access token hết hạn, refresh token còn hạn rồi gọi API | Có thể hiện loading ngắn, không đá về Login | Refresh đúng một lần; request cũ chạy lại thành công. |
| ⬜ | UG-A07 | Cho cả access và refresh token hết hạn | “Phiên đăng nhập đã hết hạn…” | Token local bị xóa; hiện lại form Login. |
| ⬜ | UG-A08 | Login thành công nhưng chặn API character stats | “Không thể tải dữ liệu nhân vật.” | Không chuyển sang Lobby; nút Play dùng lại được. |
| ⬜ | UG-A09 | Tắt backend rồi Logout | “Đã đăng xuất.” | Token local vẫn bị xóa dù API logout lỗi. |

## B. Lobby, role và Ready

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-L01 | Unity Services chưa khởi tạo rồi tạo phòng | Lỗi kết nối Unity Services/tạo phòng thất bại | Không tạo lobby context giả. |
| ⬜ | UG-L02 | Nhập mã phòng rỗng hoặc dưới 6 ký tự | Yêu cầu nhập đủ mã | Không gửi join request. |
| ⬜ | UG-L03 | Nhập mã 6 ký tự không tồn tại | “Không tìm thấy phòng…” | Vẫn ở Lobby và cho nhập lại. |
| ⬜ | UG-L04 | Join một phòng đã đủ hai người | “Phòng đã đầy!” | Không thêm player thứ ba. |
| ⬜ | UG-L05 | Join phòng đã đóng/hết hạn | Phòng không tồn tại hoặc đã đóng | Không giữ membership lỗi. |
| ⬜ | UG-L06 | Hai client cùng tranh slot cuối | Một máy join; máy còn lại báo đầy/conflict | Player count không vượt maxPlayers=2. |
| ⬜ | UG-L07 | Host bấm Start khi chỉ có một người | Yêu cầu đủ hai người | Không load gameplay scene. |
| ⬜ | UG-L08 | Đủ hai người nhưng một người chưa Ready | Chỉ rõ chưa sẵn sàng | Không Start. |
| ⬜ | UG-L09 | Hai người cùng chọn Dad hoặc cùng swap role | Một thao tác bị từ chối/role được điều phối | Cuối cùng luôn có đúng một Dad và một Child. |
| ⬜ | UG-L10 | Non-host thử Start | Không có quyền/nút Start không hoạt động | Chỉ Host được Start. |
| ⬜ | UG-L11 | Client rời ở màn chờ | Host thấy slot trống/player list cập nhật | Slot được giải phóng, Ready được reset phù hợp. |
| ⬜ | UG-L12 | Host rời ở màn chờ | Client còn lại nhận thông báo phòng đóng | Không chờ vô hạn trong lobby chết. |
| ⬜ | UG-L13 | Moderator force-close phòng đang chờ | Thông báo phòng đã đóng | Không thể Ready/Start/join lại phòng đó. |
| ⬜ | UG-L14 | Mất mạng trong lúc poll lobby rồi có mạng lại | Cảnh báo tạm thời nếu có | Không xóa phòng chỉ vì một lần poll lỗi; dữ liệu cập nhật lại. |

## C. Kết nối gameplay, EOS, Relay và reconnect

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-N01 | Xóa/sai EOS credentials rồi Start | Cảnh báo EOS chưa sẵn sàng | Fallback Unity Relay, game không crash. |
| ⬜ | UG-N02 | Làm preferred Relay region không khả dụng | Trạng thái kết nối/fallback | Thử auto QoS/region khác. |
| ⬜ | UG-N03 | Làm Relay allocation hết hạn | Cảnh báo và reconnect | Allocation cũ được bỏ; gameplay không tạo nhiều transport. |
| ⬜ | UG-N04 | Chiếm port LAN trước khi Host | Báo không mở được Host/đổi port phù hợp | Không báo Host thành công giả. |
| ⬜ | UG-N05 | Client dùng sai IP/Host chưa mở | Không kết nối được chủ phòng | Dọn NetworkManager và quay về trạng thái an toàn. |
| ⬜ | UG-N06 | Rút mạng Client trong gameplay dưới 20 giây rồi cắm lại | Cảnh báo mất kết nối rồi phục hồi | Client rejoin và xuất hiện tại checkpoint/vị trí hợp lệ. |
| ⬜ | UG-N07 | Rút mạng Client quá 20 giây | “Không kết nối được tới chủ phòng…” | Client về Lobby; không auto-rejoin mãi. |
| ⬜ | UG-N08 | Client mất mạng và không quay lại trong 120 giây | Host thấy thông báo partner không quay lại | Host về Lobby; checkpoint gần nhất còn lưu. |
| ⬜ | UG-N09 | Host tắt game đột ngột | Client báo mất Host | Client không tiếp tục phiên host-authoritative giả. |
| ⬜ | UG-N10 | Partner chủ động Quit | Thông báo “người chơi cùng đã thoát” | Không coi như mạng chập chờn để rejoin vô hạn. |
| ⬜ | UG-N11 | Ngắt/nối mạng liên tục 5–10 lần | UI không nhân nhiều popup/coroutine | Chỉ có một luồng reconnect; không double spawn. |
| ⬜ | UG-N12 | Một máy load scene rất chậm | Wait room/loading phù hợp | Máy nhanh không điều khiển gameplay trước khi peer sẵn sàng. |

## D. Voice chat

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-V01 | Máy không có microphone | “Không tìm thấy micro”/MIC lỗi | Gameplay và network game vẫn chạy. |
| ⬜ | UG-V02 | Chặn quyền microphone trong Windows | Micro bị chặn/không khả dụng | Thử lại có giới hạn; không spam lỗi. |
| ⬜ | UG-V03 | Rút microphone khi đang nói | Cảnh báo và thử restart mic | Không crash VoiceChatManager. |
| ⬜ | UG-V04 | Micro bị ứng dụng khác chiếm | MIC lỗi sau các lần retry | Cho tiếp tục chơi không voice. |
| ⬜ | UG-V05 | Ngắt Voice Relay nhưng giữ gameplay network | Voice reconnecting/lỗi riêng | Ping/gameplay không bị nghẽn hoặc disconnect theo. |
| ⬜ | UG-V06 | Dùng token Unity sai/hết hạn để auth voice | Voice không Ready | Server đóng kết nối 1008; audio không được forward. |
| ⬜ | UG-V07 | Hai máy ở hai mạng khác nhau trên bản deployed | Trạng thái MIC/voice chính xác | Hai chiều thực sự nghe được; handshake đơn thuần chưa được tính là Pass. |
| ⬜ | UG-V08 | Rời Lobby/Game khi mic đang mở | Không còn trạng thái thu âm | Microphone và voice socket được đóng. |

## E. Gameplay, puzzle và checkpoint

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-G01 | Dad đi vào khe/crawl volume của Child | Hướng dẫn Dad quá lớn/để Child thực hiện | Dad không xuyên qua hoặc kích hoạt puzzle. |
| ⬜ | UG-G02 | Child dùng tương tác chỉ dành cho Dad | Hướng dẫn đúng role | Puzzle không chuyển state. |
| ⬜ | UG-G03 | Một người thao tác khi partner chưa đúng vị trí | Hiện điều kiện còn thiếu | Không hoàn tất cơ chế co-op. |
| ⬜ | UG-G04 | Cả hai spam Interact/RPC cùng lúc | Chỉ có một feedback hoàn tất | Puzzle chỉ đổi state một lần. |
| ⬜ | UG-G05 | Một người rơi vực | Cảnh báo/respawn | Nhân vật trở lại checkpoint, camera và input hoạt động. |
| ⬜ | UG-G06 | Một người chết | “Một người đã ngã xuống…” | Cả hai cùng quay lại checkpoint; hazard reset đúng. |
| ⬜ | UG-G07 | Làm thuyền hết HP | Feedback fail/reset | Thuyền và hai người khôi phục tại checkpoint. |
| ⬜ | UG-G08 | Làm thuyền mắc cạn | Cảnh báo thuyền mắc cạn | Người chơi có thể rời/reset, không kẹt vĩnh viễn. |
| ⬜ | UG-G09 | Chèo/kéo tới khi Dad hết stamina | Thông báo hết thể lực | Action dừng; stamina không âm và có thể hồi. |
| ⬜ | UG-G10 | Boss bắt người chơi/chạy khỏi route | Feedback damage/fail | Khôi phục checkpoint, không mất tiến trình trước checkpoint. |
| ⬜ | UG-G11 | Một người vào exit portal, người kia chưa tới | Chờ partner/điều kiện chưa đủ | Không chuyển scene một phía. |
| ⬜ | UG-G12 | Xóa scene tiếp theo khỏi Build Settings ở test build | “Không tìm thấy màn tiếp theo” | Không load scene rỗng/crash. |
| ⬜ | UG-G13 | Tắt quest/chapter từ Web trước khi Host Start | Nội dung không khả dụng/bị bỏ qua đúng thiết kế | Host dùng campaign config mới. |
| ⬜ | UG-G14 | Tắt backend campaign/tuning | Không chặn chơi nếu có fallback | Game dùng Inspector default; hai client có cùng tuning. |
| ⬜ | UG-G15 | Thay tuning trên Web giữa trận | Trận hiện tại không đổi đột ngột | Giá trị mới chỉ áp dụng lần vào màn tiếp theo. |
| ⬜ | UG-G16 | Disconnect rồi rejoin sau khi đã qua checkpoint | Thông báo reconnect | Cả đội đặt tại checkpoint hiện hành, không về đầu sai. |
| ⬜ | UG-G17 | Save slot bị xóa/hỏng rồi chọn Continue | Báo save không tồn tại/không hợp lệ | Không load dữ liệu rác; cho chọn/tạo save khác. |
| ⬜ | UG-G18 | Thiếu ảnh/waypoint cutscene | Warning/fallback phù hợp | Input được trả lại; không khóa player vô hạn. |
| ⬜ | UG-G19 | Mở Pause online | Menu chỉ hiện local | Partner vẫn chơi; server không bị pause. |
| ⬜ | UG-G20 | Return Lobby trong lúc API/leave lobby lỗi | Có thể hiện warning ngắn | Vẫn cleanup network và về Lobby. |

## F. Store, coin, skin và telemetry

| Run | ID | Thao tác/Dữ liệu test | Game phải hiển thị | Dữ liệu/hành vi phải đúng |
|---|---|---|---|---|
| ⬜ | UG-S01 | Chặn API catalog/balance | Thông báo offline fallback rõ ràng | Không coi coin mock là coin thật. |
| ⬜ | UG-S02 | Mua skin khi coin thấp hơn giá | “Không đủ Coin” | Balance, inventory và stock không đổi. |
| ⬜ | UG-S03 | Gửi hai request mua cùng skin | Một thành công, một báo đã sở hữu | Chỉ trừ coin và stock một lần. |
| ⬜ | UG-S04 | Hai account tranh skin stock=1 | Một mua thành công; một báo hết hàng | Stock về 0, không âm. |
| ⬜ | UG-S05 | Admin ẩn skin ngay trước khi Player bấm mua | Mua thất bại/skin không còn bán | Không trừ coin; catalog được refresh. |
| ⬜ | UG-S06 | Equip skin chưa sở hữu | “Trang bị thất bại” | Giữ skin đang dùng. |
| ⬜ | UG-S07 | Xóa model/material của skin trong test build | Warning/fallback model | Collider, Animator và gameplay không mất. |
| ⬜ | UG-S08 | Mất mạng ngay sau khi backend mua thành công | Trạng thái chưa chắc chắn, không báo mua lại ngay | Reload inventory/ledger xác định kết quả; không trừ kép. |
| ⬜ | UG-S09 | Equip rồi vào game/reconnect | Hai máy thấy cùng skin cuối cùng | NetworkVariable đồng bộ đúng role. |
| ⬜ | UG-D01 | Chặn API tạo game session | Có thể có warning trong log | Gameplay không bị chặn. |
| ⬜ | UG-D02 | Admin abort session đang chơi | Client dừng heartbeat cho session đó | Không tự tạo session/ranking giả. |
| ⬜ | UG-D03 | Hai client cùng gửi Complete | Không có thông báo/reward lặp | Chỉ một kết quả và một achievement/ranking hợp lệ. |
| ⬜ | UG-D04 | Crash giữa trận | Khi xem Web: session Abandoned/Aborted | Không tính full-game ranking. |
| ⬜ | UG-D05 | Log chứa Bearer token/password | Không cần hiện trong game | Web/backend lưu bản đã che thông tin nhạy cảm. |

## Kết quả tổng

| Tổng case | Pass | Fail | Blocked | Chưa chạy |
|---:|---:|---:|---:|---:|
| 77 |  |  |  |  |
