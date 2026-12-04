@echo off
rem Starts the Sivayaan CRM locally: API on http://localhost:5100, web app on http://localhost:5173
cd /d "%~dp0"
if not exist web\node_modules\qrcode (
  echo Installing web packages...
  call npm --prefix web install
)
start "Sivayaan CRM API" cmd /k dotnet run --project api
start "Sivayaan CRM Web" cmd /k npm --prefix web run dev
echo Waiting for the servers to start...
timeout /t 25 /nobreak >nul
start "" http://localhost:5173
