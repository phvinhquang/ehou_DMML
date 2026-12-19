@echo off
chcp 65001 >nul
title So Khach Quen - Web De 2509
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

set "PORT=5000"
netstat -ano | findstr /R /C:":5000 .*LISTENING" >nul && set "PORT=5050"

echo ============================================================
echo   Sổ Khách Quen - Phân khúc khách hàng (Đề 2509, N19)
echo   Địa chỉ: http://127.0.0.1:%PORT%
echo   Khởi động mất vài giây, sau đó trình duyệt tự mở.
echo   Chờ dòng "WEB ĐÃ SẴN SÀNG" hiện ra rồi hãy mở trình duyệt.
echo   Đừng bấm chuột vào cửa sổ đen này: Windows sẽ tạm dừng chương trình
echo   (tiêu đề đổi thành "Select..."). Lỡ bấm thì nhấn phím Esc.
echo   Đóng cửa sổ này (hoặc bấm Ctrl+C) để tắt web.
echo ============================================================

start "" /b %SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%_MO_TRINH_DUYET.ps1" -Port %PORT%
"%APP%" serve %PORT%
echo.
echo Web đã dừng.
pause
