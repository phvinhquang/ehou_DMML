# PhanKhuc - phân khúc khách hàng bằng phân cụm (đề 2509)

Ứng dụng .NET 10 phân khúc khách của một nhà bán lẻ trực tuyến trên dữ liệu UCI Online Retail II và tích hợp vào hệ thống nội bộ "Sổ Khách Quen".

## Cấu trúc

| Thư mục | Nội dung |
|---|---|
| `src/PhanKhuc/Data` | đọc xlsx, làm sạch, đặc trưng khách tại mốc |
| `src/PhanKhuc/Cluster` | phép biến đổi, K-means, Ward, hỗn hợp Gauss, đại số tuyến tính |
| `src/PhanKhuc/Eval` | chỉ số, luật đối chứng, hồi quy đối chứng |
| `src/PhanKhuc/Pipeline` | chọn cấu hình, kiểm tra, phân tích, đo chi phí |
| `src/PhanKhuc/Web` | ứng dụng web và API |
| `tests/PhanKhuc.Tests` | kiểm thử xunit.v3 |
| `data/raw` | `online_retail_ii.zip` (UCI) |
| `data/artifacts` | mô hình và số liệu của lần chạy |

## Chạy trên máy phát triển

Cần .NET SDK 10. Chạy lệnh từ thư mục này, hoặc đặt biến `PHANKHUC_HOME` trỏ tới nó.

```bash
./build.sh
dotnet src/PhanKhuc/bin/Release/net10.0/PhanKhuc.dll serve 5000   # mở http://127.0.0.1:5000
dotnet src/PhanKhuc/bin/Release/net10.0/PhanKhuc.dll all          # chạy lại toàn bộ pipeline
./test.sh                                                          # kiểm thử và độ phủ
```

Các lệnh: `prepare`, `train`, `quick` (huấn luyện lại cấu hình đã chọn), `analyze`, `benchmark`, `all`, `serve [cổng]`.

## API

| Đường dẫn | Ý nghĩa |
|---|---|
| `GET /api/segments` | các nhóm khách |
| `GET /api/customers/{mã}` | nhóm, độ chắc, đặc trưng, lý do |
| `GET /api/model` | cấu hình đang chạy, mốc, số khách, số đơn ghi thêm |
| `POST /api/assign` | gán nhóm cho 8 đặc trưng gửi dạng form |

Mọi phản hồi có dạng `{success, data, error}`. Máy chủ chỉ nghe trên 127.0.0.1 và không có đăng nhập.

## Dữ liệu

Chen, D. (2019). Online Retail II. UCI Machine Learning Repository. https://archive.ics.uci.edu/dataset/502/online+retail+ii
