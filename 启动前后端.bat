@echo off
setlocal
chcp 65001 >nul
cd /d "%~dp0"

where uv >nul 2>nul
if errorlevel 1 (
    echo [错误] 找不到 uv。请先安装 uv，并确保它已加入 PATH。
    pause
    exit /b 1
)

where npm >nul 2>nul
if errorlevel 1 (
    echo [错误] 找不到 npm。请先安装 Node.js，并确保它已加入 PATH。
    pause
    exit /b 1
)

if not exist "%~dp0frontend\node_modules\vite\bin\vite.js" (
    echo 首次启动：正在安装前端依赖……
    pushd "%~dp0frontend"
    call npm install
    if errorlevel 1 (
        popd
        echo [错误] 前端依赖安装失败。
        pause
        exit /b 1
    )
    popd
)

REM 8000 端口上后端已在运行就不再启动第二个
curl -s -o nul http://127.0.0.1:8000/api/status
if not errorlevel 1 goto ready

start "PixelPipe 后端" /D "%~dp0backend" cmd /d /k "set PYTHONUTF8=1&& uv run uvicorn pixelpipe.api:app --host 127.0.0.1 --port 8000 --reload --reload-dir pixelpipe"
echo 等待后端就绪（首次启动要同步 Python 环境，可能需要一两分钟）……
set /a TRIES=0

:wait
curl -s -o nul http://127.0.0.1:8000/api/status
if not errorlevel 1 goto ready
set /a TRIES+=1
if %TRIES% geq 180 (
    echo [错误] 等了 3 分钟后端仍未就绪，请看「PixelPipe 后端」窗口里的报错。
    pause
    exit /b 1
)
timeout /t 1 /nobreak >nul
goto wait

:ready
start "PixelPipe 前端" /D "%~dp0frontend" cmd /d /k "npm run dev"

echo 已启动 PixelPipe 前后端：
echo 前端：http://localhost:5173
echo 后端：http://127.0.0.1:8000
endlocal
