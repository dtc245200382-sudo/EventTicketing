Đề tài 03 - Hệ thống đặt vé sự kiện phân tán
1. Mô tả đề tài
Xây dựng hệ thống đặt vé cho các sự kiện. Người dùng có thể xem sự kiện, đặt vé và theo dõi trạng thái xử lý. Việc xác nhận vé được thực hiện bất đồng bộ để mô phỏng quá trình kiểm tra và xử lý phía sau.
Kiến trúc tối thiểu của hệ thống:
Client -> Ticket API -> RabbitMQ -> Booking Worker -> Database
             |                           |
             +-------- Database <--------+
2. Chức năng chính
Tra cứu danh sách sự kiện và số vé còn lại.
Gửi yêu cầu đặt vé.
Tạo yêu cầu đặt vé với trạng thái Pending.
Đưa yêu cầu xác nhận vé vào RabbitMQ.
Worker kiểm tra số lượng vé và xác nhận hoặc từ chối yêu cầu.
Cập nhật số vé còn lại khi đặt vé thành công.
Tra cứu trạng thái yêu cầu đặt vé.
Tra cứu danh sách vé của một người dùng.
3. API tối thiểu
GET  /events
GET  /events/{id}
POST /bookings
GET  /bookings/{id}
GET  /users/{userId}/bookings
Dữ liệu tối thiểu gồm sự kiện, số lượng vé, người đặt, yêu cầu đặt vé và trạng thái xử lý.
