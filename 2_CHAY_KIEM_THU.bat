@echo off
chcp 65001 >nul
title Kiem thu tu dong - De 2509
setlocal
set "ROOT=%~dp0"
set "APP=%ROOT%app\PhanKhuc.Tests.exe"

if not exist "%APP%" (
  echo [LỖI] Không tìm thấy chương trình: %APP%
  echo Hãy giải nén đầy đủ thư mục bài, không xoá thư mục "app".
  pause
  exit /b 1
)
set "PHANKHUC_HOME=%ROOT%source"
cd /d "%ROOT%source"

echo ============================================================
echo   Chạy 71 test tự động (dữ liệu, thuật toán, đánh giá, web)
echo ============================================================
"%APP%" --results-directory "%TEMP%\phankhuc-tests"
if errorlevel 1 (
  echo.
  echo [KẾT QUẢ] CÓ TEST KHÔNG ĐẠT - xem chi tiết phía trên.
  pause
  exit /b 1
)

set "COVFILE=%ROOT%source\data\artifacts\coverage.xml"
echo.
echo [ĐỘ PHỦ] Số liệu dưới đây là kết quả đo của nhóm, lưu tại source\data\artifacts\coverage.xml
if exist "%COVFILE%" "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command "$x=[xml](Get-Content -LiteralPath $env:COVFILE);$c=[int]$x.coverage.'lines-covered';$v=[int]$x.coverage.'lines-valid';if($v -gt 0){Write-Host ('Do phu dong lenh da do: {0:N1}%% ({1}/{2} dong)' -f (100*$c/$v),$c,$v)}"
if not exist "%COVFILE%" echo [LƯU Ý] Không thấy tệp độ phủ: %COVFILE%
echo.
echo [KẾT QUẢ] TẤT CẢ TEST ĐỀU ĐẠT.
pause
