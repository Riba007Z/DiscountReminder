@echo off
setlocal
cd /d "%~dp0"

if not exist "web\dist\index.html" (
  echo Building WishPal Web App...
  pushd web
  if not exist "node_modules" call npm install
  call npm run build
  if errorlevel 1 (
    popd
    echo Failed to build web app.
    pause
    exit /b 1
  )
  popd
)

echo Starting WishPal Web App on http://localhost:5088 ...
set WISHPAL_SINGLE_USER=1
start "" cmd /c "timeout /t 3 /nobreak >nul && start http://localhost:5088"
dotnet run --project src\WishPal.Api --urls http://0.0.0.0:5088
