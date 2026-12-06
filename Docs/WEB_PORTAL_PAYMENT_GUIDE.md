# Web Portal: Nạp coin bằng chuyển khoản (SePay)

Tài liệu cho dev frontend làm chức năng nạp coin trên web portal. Backend đã chạy production, không cần sửa backend để làm theo tài liệu này. Base URL, mẫu client `api()` và cách xử lý token xem [WEB_PORTAL_API_GUIDE.md](WEB_PORTAL_API_GUIDE.md) mục 1.

## Trải nghiệm cần đạt

1. Người chơi ở trang **Ví** (`/wallet`), chọn gói, bấm **Nạp**.
2. Portal chuyển sang **trang thanh toán** riêng (`/wallet/pay/:orderCode`): mã QR, số tài khoản, số tiền, nội dung chuyển khoản và đồng hồ đếm ngược.
3. Người chơi quét QR bằng app ngân hàng và chuyển khoản. Trang thanh toán tự kiểm tra, **không cần bấm gì**.
4. Tiền về → trang hiện "Nạp thành công +550 coin" khoảng 2 giây → tự quay về `/wallet?paid=<orderCode>`, trang Ví hiện thông báo và số dư mới.

Toàn bộ là route của portal. Không mở trang của bên thứ ba, không gọi SePay từ frontend.

## Cơ chế phía sau

```
Portal ──POST /wallet/orders──▶ Backend ──▶ trả orderCode + qrUrl
Người chơi ──chuyển khoản──▶ Ngân hàng ──▶ SePay ──webhook──▶ Backend: cộng coin, đơn = PAID
Portal ──GET /wallet/orders/{orderCode} mỗi 3 giây──▶ thấy PAID ──▶ báo thành công, quay về Ví
```

Webhook chỉ đi từ SePay tới backend, nên **portal phải tự hỏi trạng thái đơn** (polling). Không có cơ chế đẩy thông báo xuống trình duyệt.

## API

Mọi endpoint dưới đây, trừ `GET /wallet/packages`, cần `Authorization: Bearer <accessToken>`.

### `GET /wallet/packages` (công khai) và `GET /wallet/balance`

```json
{ "coins": 1200,
  "packages": [ { "packageId": "vnd_50000", "name": "Gói 50.000đ", "amountVnd": 50000, "coins": 550, "isActive": true, "sortOrder": 2 } ],
  "sandboxEnabled": false,
  "paymentEnabled": true }
```

- `coins` chỉ có ở `/wallet/balance`.
- Hiện nút **Nạp** khi `paymentEnabled` là `true`. Nếu `false`, hiện "Nạp coin đang bảo trì".
- **Không gọi `POST /wallet/topup`.** Đó là nạp thử (sandbox), production đã tắt và sẽ trả 403.

### `POST /wallet/orders`: tạo đơn nạp

Body `{ "packageId": "vnd_50000" }` → `201`:

```json
{
  "orderId": "6750a1…",
  "orderCode": "HMH4V9KHR73",
  "packageId": "vnd_50000",
  "amountVnd": 50000,
  "coins": 550,
  "status": "PENDING",
  "createdAt": "2026-12-03T13:00:00.000Z",
  "expiresAt": "2026-12-03T13:30:00.000Z",
  "paidAt": null,
  "transferContent": "HMH4V9KHR73",
  "qrUrl": "https://qr.sepay.vn/img?acc=5612092004&bank=MBBank&amount=50000&des=HMH4V9KHR73",
  "bank": { "code": "MBBank", "accountNumber": "5612092004", "accountName": "DOAN LY HONG MINH" }
}
```

- `qrUrl` là link ảnh PNG, đặt thẳng vào `<img src>`. QR đã chứa sẵn số tiền và nội dung.
- Bấm Nạp lại cùng gói khi đơn cũ còn hạn trên 5 phút → backend trả **lại đơn cũ** (cùng `orderCode`). Không cần chặn bấm nhiều lần.
- Đơn có hạn 30 phút (`expiresAt`).

### `GET /wallet/orders/{orderCode}`: trạng thái đơn

Trả cùng dạng như trên. `status` là một trong:

| `status` | Ý nghĩa | Portal làm gì |
|---|---|---|
| `PENDING` | Chưa nhận được tiền | Tiếp tục hiện QR và hỏi lại sau 3 giây |
| `PAID` | Đã cộng coin. Response có thêm `balance` (số dư mới) và `paidAt` | Hiện thành công, quay về Ví |
| `EXPIRED` | Quá hạn mà chưa nhận tiền | Ẩn QR, hiện nút "Tạo mã mới" |

`orderCode` không phân biệt hoa thường. Đơn của tài khoản khác trả 404.

### `GET /wallet/orders`: lịch sử nạp

`{ "orders": [ … ] }`, 20 đơn mới nhất, mỗi phần tử cùng dạng như trên. Dùng cho mục "Lịch sử nạp" và nút "Tiếp tục thanh toán" ở các đơn còn `PENDING`.

### Lỗi

| Lỗi | Khi nào | Portal làm gì |
|---|---|---|
| 400 `Unknown coin package.` | Gói vừa bị Admin ẩn | Tải lại danh sách gói |
| 401 | Hết phiên | Refresh token theo mẫu client, thất bại thì về đăng nhập (giữ `returnTo` là URL trang thanh toán) |
| 404 `Order not found.` | Sai mã hoặc đơn của người khác | Quay về `/wallet` |
| 503 `Bank payments are not configured.` | Backend tắt nạp | Hiện "Nạp coin đang bảo trì" |

## Trang thanh toán `/wallet/pay/:orderCode`

Trạng thái nằm trên URL nên **F5 hoặc mở lại link vẫn tiếp tục được**, không cần lưu gì vào `localStorage`.

Trang phải hiện:

- Ảnh QR (`qrUrl`), cỡ khoảng 260×260.
- Ngân hàng (`bank.code`), số tài khoản, chủ tài khoản, số tiền (định dạng `50.000 ₫`) và **nội dung chuyển khoản** (`transferContent`). Mỗi dòng có nút **Sao chép** cho người chuyển tay không quét QR.
- Cảnh báo in đậm: *"Giữ nguyên nội dung chuyển khoản `HMH4V9KHR73` và chuyển đúng số tiền. Sai nội dung hoặc chuyển thiếu, coin sẽ không được cộng tự động."*
- Đồng hồ đếm ngược tới `expiresAt`, dòng "Đang chờ thanh toán…" kèm spinner, và nút **Hủy** quay về `/wallet`. Hủy chỉ là rời trang; đơn tự hết hạn, không cần gọi API.

Quy tắc kiểm tra trạng thái:

- Gọi `GET /wallet/orders/{orderCode}` ngay khi vào trang, rồi **mỗi 3 giây**.
- Khi tab được mở lại (`visibilitychange` sang `visible`, ví dụ người chơi quay lại từ app ngân hàng) → gọi ngay, không chờ đủ 3 giây.
- Lỗi mạng hoặc 5xx → bỏ qua, lần sau gọi lại. Không hiện lỗi cho mỗi lần hỏi thất bại.
- Dừng hỏi khi `PAID`, `EXPIRED`, 404, hoặc khi rời trang.
- `PAID` → hiện "Nạp thành công +{coins} coin", sau 2 giây gọi `navigate('/wallet?paid=' + orderCode, { replace: true })`. Dùng `replace` để nút Back không quay lại trang thanh toán.
- `EXPIRED` → ẩn QR, hiện "Mã thanh toán đã hết hạn" và nút **Tạo mã mới**. Nút này gọi `POST /wallet/orders` với cùng `packageId` rồi `navigate('/wallet/pay/' + newCode, { replace: true })`. Thêm dòng: *"Nếu bạn đã chuyển khoản, coin vẫn được cộng, kiểm tra Lịch sử nạp."* Backend vẫn cộng coin khi tiền về muộn.

### Ví dụ (React + react-router)

```tsx
import { useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { api } from './api';

type Order = {
  orderCode: string; packageId: string; amountVnd: number; coins: number;
  status: 'PENDING' | 'PAID' | 'EXPIRED'; expiresAt: string; transferContent: string; qrUrl: string;
  bank: { code: string; accountNumber: string; accountName: string | null }; balance?: number;
};

const vnd = (n: number) => n.toLocaleString('vi-VN') + ' ₫';

export function PayPage() {
  const { orderCode = '' } = useParams();
  const navigate = useNavigate();
  const [order, setOrder] = useState<Order | null>(null);

  useEffect(() => {
    let stopped = false;
    let timer: ReturnType<typeof setTimeout> | undefined;

    async function check() {
      clearTimeout(timer);
      try {
        const o = await api<Order>(`/wallet/orders/${orderCode}`);
        if (stopped) return;
        setOrder(o);
        if (o.status === 'PAID') {
          setTimeout(() => navigate(`/wallet?paid=${o.orderCode}`, { replace: true }), 2000);
          return;
        }
        if (o.status === 'EXPIRED') return;
      } catch (e: any) {
        if (e.status === 404) return navigate('/wallet', { replace: true });
        // Lỗi mạng hoặc 5xx: thử lại ở vòng sau
      }
      if (!stopped) timer = setTimeout(check, 3000);
    }

    const onVisible = () => { if (document.visibilityState === 'visible' && !stopped) check(); };
    document.addEventListener('visibilitychange', onVisible);
    check();
    return () => { stopped = true; clearTimeout(timer); document.removeEventListener('visibilitychange', onVisible); };
  }, [orderCode, navigate]);

  async function renew() {
    const o = await api<Order>('/wallet/orders', { method: 'POST', body: JSON.stringify({ packageId: order!.packageId }) });
    navigate(`/wallet/pay/${o.orderCode}`, { replace: true });
  }

  if (!order) return <p>Đang tải…</p>;
  if (order.status === 'PAID') return <h2>Nạp thành công +{order.coins} coin</h2>;
  if (order.status === 'EXPIRED') return (
    <div>
      <h2>Mã thanh toán đã hết hạn</h2>
      <p>Nếu bạn đã chuyển khoản, coin vẫn được cộng, kiểm tra Lịch sử nạp.</p>
      <button onClick={renew}>Tạo mã mới</button>
    </div>
  );

  const copy = (text: string) => navigator.clipboard.writeText(text);
  return (
    <div>
      <img src={order.qrUrl} width={260} height={260} alt={`QR chuyển khoản ${vnd(order.amountVnd)}`} />
      <dl>
        <dt>Ngân hàng</dt><dd>{order.bank.code}</dd>
        <dt>Số tài khoản</dt><dd>{order.bank.accountNumber} <button onClick={() => copy(order.bank.accountNumber)}>Sao chép</button></dd>
        <dt>Chủ tài khoản</dt><dd>{order.bank.accountName}</dd>
        <dt>Số tiền</dt><dd>{vnd(order.amountVnd)} <button onClick={() => copy(String(order.amountVnd))}>Sao chép</button></dd>
        <dt>Nội dung</dt><dd><b>{order.transferContent}</b> <button onClick={() => copy(order.transferContent)}>Sao chép</button></dd>
      </dl>
      <p><b>Giữ nguyên nội dung chuyển khoản và chuyển đúng số tiền.</b></p>
      <p>Đang chờ thanh toán… (hết hạn lúc {new Date(order.expiresAt).toLocaleTimeString('vi-VN')})</p>
      <button onClick={() => navigate('/wallet')}>Hủy</button>
    </div>
  );
}
```

## Trang Ví `/wallet`

- Bấm **Nạp** ở một gói:
  ```ts
  const o = await api<Order>('/wallet/orders', { method: 'POST', body: JSON.stringify({ packageId }) });
  navigate(`/wallet/pay/${o.orderCode}`);
  ```
- Khi URL có `?paid=<orderCode>`: gọi lại `GET /wallet/balance`, hiện thông báo "Nạp thành công", rồi xóa query khỏi URL (`navigate('/wallet', { replace: true })`) để F5 không hiện lại.
- Mục **Lịch sử nạp** dùng `GET /wallet/orders`. Đơn `PENDING` có nút "Tiếp tục thanh toán" dẫn tới `/wallet/pay/:orderCode`.

## Kiểm thử

1. Gói 10.000đ: tạo đơn, quét QR bằng app ngân hàng thật. Trong vòng khoảng 10 giây sau khi tiền về, trang phải tự báo thành công và quay về Ví với số dư tăng 100 coin.
2. F5 trang thanh toán giữa chừng: QR và mã đơn không đổi.
3. Chuyển sang tab khác rồi quay lại sau khi đã chuyển tiền: trang cập nhật ngay.
4. Bấm Nạp hai lần cùng gói: cùng một `orderCode`.
5. Đơn quá 30 phút: hiện hết hạn, "Tạo mã mới" ra mã khác.
6. Đăng nhập tài khoản khác rồi mở link thanh toán của người khác: quay về Ví (404).

## Ca cần Admin xử lý

Backend ghi lại nhưng **không** cộng coin trong các trường hợp sau. Hướng dẫn người chơi liên hệ hỗ trợ kèm `orderCode` và ảnh chụp giao dịch:

- Chuyển **thiếu** tiền so với giá gói.
- Chuyển **sai hoặc thiếu nội dung** (không có mã `HMH…`).
- Chuyển **hai lần** cho cùng một đơn (lần thứ hai không được cộng).

Admin xem chi tiết trong collection `payment_orders` (trường `payments`) và bù coin bằng `POST /admin/wallets/{accountId}/adjust`.

## Lưu ý

- Domain portal phải nằm trong `CORS_ORIGINS` của backend.
- Không tự tính số coin hay số tiền ở frontend. Luôn dùng `amountVnd` và `coins` trong đơn backend trả về.
