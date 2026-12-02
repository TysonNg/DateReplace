# Lịch Word và phân tích ngày bằng Ollama

1. Quét màu đỏ trong các run Word và ánh xạ màu vào từng vị trí ngày. Kiểm thử ngày cùng đoạn có màu khác nhau và ngày trải qua nhiều run.
2. Thêm chế độ duyệt theo kỳ, tải model cục bộ và yêu cầu Ollama trả vai trò ngày theo JSON. Kiểm thử vai trò không hợp lệ, mất kết nối, tháng nhuận và ngày tham chiếu.
3. Bổ sung lịch Word nhận diện bảng có dãy cột ngày và hàng thứ tùy chọn. Cập nhật bản sao theo kỳ, giữ bố cục, phục hồi nền cột cũ và áp dụng nền xanh Chủ nhật mới. Kiểm thử mẫu chuyển giữa tháng 30 và 31 ngày.
4. Chạy kiểm thử Word, Core và build ứng dụng. Kiểm tra kết quả trên bản sao mẫu của người dùng.
