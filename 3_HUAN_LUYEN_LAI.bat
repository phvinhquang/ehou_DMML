@echo off
chcp 65001 >nul
title Huan luyen lai mo hinh - De 2509
setlocal
set "ROOT=%~dp0"
set "APP=%ROOT%app\PhanKhuc.exe"

if not exist "%APP%" (
  echo [LỖI] Không tìm thấy chương trình: %APP%
  echo Hãy giải nén đầy đủ thư mục bài, không xoá thư mục "app".
  pause
  exit /b 1
)
set "PHANKHUC_HOME=%ROOT%source"
cd /d "%ROOT%source"

if not exist "data\raw\online_retail_ii.zip" (
  echo [THIẾU DỮ LIỆU] Không thấy source\data\raw\online_retail_ii.zip
  echo Tải "Online Retail II" từ https://archive.ics.uci.edu/dataset/502/online+retail+ii
  pause
  exit /b 1
)

echo ============================================================
echo   Chọn chế độ:
echo     1 - Nhanh  : huấn luyện lại cấu hình đã chọn
echo     2 - Đầy đủ : quét 108 cấu hình, đo chi phí, phân tích
echo                  (vài phút)
echo ============================================================
choice /C 12 /N /M "Nhập 1 hoặc 2: "
set "MODE=quick"
if errorlevel 2 set "MODE=all"
"%APP%" %MODE%
if errorlevel 1 (
  echo [LỖI] Huấn luyện thất bại - xem thông báo phía trên.
) else (
  echo [XONG] Mô hình mới nằm trong source\data\artifacts. Chạy lại 1_CHAY_WEB.bat để dùng.
)
pause
