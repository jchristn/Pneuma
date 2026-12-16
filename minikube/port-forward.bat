@echo off
REM Forward the Pneuma services to the same localhost ports docker compose publishes (docker/PORTS.md).
REM Only services the release has are forwarded. Each forward runs in its own minimized window titled
REM "pneuma-pf-<component>" and restarts if its pod restarts.
REM
REM Usage: minikube\port-forward.bat         start the forwards
REM        minikube\port-forward.bat stop    close every forward window
REM
REM Environment overrides: MINIKUBE_PROFILE (pneuma; also the kubectl context), KUBE_CONTEXT, PNEUMA_NAMESPACE
REM (pneuma), PNEUMA_RELEASE (pneuma).

setlocal EnableDelayedExpansion

if not defined MINIKUBE_PROFILE set "MINIKUBE_PROFILE=pneuma"
if not defined KUBE_CONTEXT set "KUBE_CONTEXT=%MINIKUBE_PROFILE%"
if not defined PNEUMA_NAMESPACE set "PNEUMA_NAMESPACE=pneuma"
if not defined PNEUMA_RELEASE set "PNEUMA_RELEASE=pneuma"

if "%~1"==":forward" goto :forward
if /I "%~1"=="stop" (
  taskkill /FI "WINDOWTITLE eq pneuma-pf-*" /T /F >nul 2>&1
  echo port-forwards stopped
  exit /b 0
)

set "STARTED=0"
call :start_one server 8080
call :start_one admin-ui 3010
call :start_one subject-ui 3011
call :start_one user-ui 3012
call :start_one litegraph-ui 3001
call :start_one documentatom-ui 3002
call :start_one less3-ui 3003
call :start_one recalldb-dashboard 8601
call :start_one litegraph 8701
call :start_one documentatom 8000
call :start_one recalldb 8600
call :start_one less3 8100
call :start_one ollama 11434
call :start_one postgres 15432

if "%STARTED%"=="0" (
  echo no services found for release '%PNEUMA_RELEASE%' in namespace '%PNEUMA_NAMESPACE%' ^(context '%KUBE_CONTEXT%'^)
  exit /b 1
)
echo.
echo port-forwards running in minimized windows; run "%~nx0 stop" to close them
exit /b 0

:start_one
set "SVC="
set "PORT="
for /f "delims=" %%s in ('kubectl --context %KUBE_CONTEXT% -n %PNEUMA_NAMESPACE% get svc -l app.kubernetes.io/instance^=%PNEUMA_RELEASE%^,app.kubernetes.io/component^=%1 -o jsonpath^="{.items[0].metadata.name}" 2^>nul') do set "SVC=%%s"
if not defined SVC exit /b 0
for /f "delims=" %%p in ('kubectl --context %KUBE_CONTEXT% -n %PNEUMA_NAMESPACE% get svc !SVC! -o jsonpath^="{.spec.ports[0].port}"') do set "PORT=%%p"
echo   %1  http://localhost:%2  -^> svc/!SVC!:!PORT!
start "pneuma-pf-%1" /MIN cmd /c ""%~f0" :forward !SVC! %2 !PORT!"
set "STARTED=1"
exit /b 0

:forward
kubectl --context %KUBE_CONTEXT% -n %PNEUMA_NAMESPACE% port-forward svc/%2 %3:%4
timeout /t 2 /nobreak >nul
goto :forward
