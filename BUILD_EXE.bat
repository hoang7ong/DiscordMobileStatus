@echo off
chcp 65001 >nul
setlocal
cd /d "%~dp0"
title Build DiscordMobileStatus.exe
echo ==============================================================
echo   BUILD DiscordMobileStatus.exe  (dung trinh bien dich co san trong Windows,
echo   khong can cai gi them, mat vai giay)
echo ==============================================================
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
set "CSC=%FW%\csc.exe"
if not exist "%CSC%" (
  echo [LOI] Khong thay csc.exe cua .NET Framework 4. Windows 10/11 deu co san -
  echo       neu thieu, bat ".NET Framework 4.8 Advanced Services" trong "Turn Windows features on or off".
  pause & exit /b 1
)

rem --- build ra thu muc tam truoc: hong thi ban dang chay van con nguyen
set "NEW=%TEMP%\dms_build"
if not exist "%NEW%" mkdir "%NEW%"
if exist "%NEW%\DiscordMobileStatus.exe" del /f "%NEW%\DiscordMobileStatus.exe"
"%CSC%" /nologo /target:winexe /optimize+ /platform:anycpu /codepage:65001 ^
  /win32icon:"pc\DiscordMobileStatus.ico" /out:"%NEW%\DiscordMobileStatus.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  /lib:"%FW%\WPF" /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /r:WindowsBase.dll ^
  @"pc\nhung.rsp" "pc\DiscordMobileStatus.cs" > build-log.txt 2>&1
if errorlevel 1 goto bad

echo Mo thu giao dien va chup anh vao thu muc docs ...
start /wait "" "%NEW%\DiscordMobileStatus.exe" --chup docs
if errorlevel 1 goto bad

rem --- dat roi: tat ban dang chay (file bi khoa), thay file, bat lai. Tat ca ban cu YTStatus.exe.
taskkill /im YTStatus.exe /f >nul 2>nul
set "WASRUN="
tasklist /fi "imagename eq DiscordMobileStatus.exe" 2>nul | find /i "DiscordMobileStatus.exe" >nul && set "WASRUN=1"
if defined WASRUN (
  echo Dang tat DiscordMobileStatus.exe dang chay ...
  taskkill /im DiscordMobileStatus.exe /f >nul 2>nul
  timeout /t 2 /nobreak >nul
)
copy /y "%NEW%\DiscordMobileStatus.exe" "DiscordMobileStatus.exe" >nul
if errorlevel 1 (
  echo [LOI] Khong ghi de duoc DiscordMobileStatus.exe. Tat app o khay roi bam lai file nay.
  pause & exit /b 1
)
echo XONG >> build-log.txt
echo.
echo XONG: DiscordMobileStatus.exe
start "" "%~dp0DiscordMobileStatus.exe"
pause
exit /b 0

:bad
echo.
type build-log.txt
echo.
echo [LOI] Chua build duoc. Ban dang chay van giu nguyen. Gui file build-log.txt lai de sua.
pause
exit /b 1
