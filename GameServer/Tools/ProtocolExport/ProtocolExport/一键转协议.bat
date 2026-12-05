@echo off
chcp 65001 >nul
setlocal

cd /d "%~dp0"

echo ==========================================
echo Fantasy 协议一键导出
echo ==========================================
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
    echo 错误：未检测到 .NET SDK。
    echo 请安装 .NET 10 SDK 后重试。
    goto :failed
)

for /f "tokens=1 delims=." %%v in ('dotnet --version 2^>nul') do set "DOTNET_MAJOR=%%v"
if not defined DOTNET_MAJOR (
    echo 错误：无法读取 .NET SDK 版本。
    goto :failed
)

if %DOTNET_MAJOR% LSS 10 (
    echo 错误：当前 .NET SDK 版本过低，需要 .NET 10 SDK。
    dotnet --version
    goto :failed
)

echo 当前 .NET SDK：
dotnet --version
echo.
echo 正在导出协议，请稍候...
echo.

dotnet run --no-launch-profile -- ^
    -p "../NetworkProtocol" ^
    -o "s:cs=../../../Server/Entity/Generate/NetworkProtocol" ^
    -o "c:cs=../../../../GameUnity/Assets/Scripts/HotFix/GameProto/Generate/NetworkProtocol"

if errorlevel 1 (
    echo.
    echo ==========================================
    echo 协议导出失败
    echo ==========================================
    goto :failed
)

echo.
echo ==========================================
echo 协议导出完成
echo ==========================================
echo 服务端和 Unity 客户端生成代码已更新。
echo.
pause
exit /b 0

:failed
echo.
pause
exit /b 1