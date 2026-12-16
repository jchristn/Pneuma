@echo off
REM Start (or reuse) a minikube cluster and install or upgrade Pneuma into it.
REM
REM Usage: minikube\start.bat [extra helm args...]
REM   set OLLAMA=1, then minikube\start.bat       also deploy Ollama (give minikube 12 GB or more)
REM   minikube\start.bat --set server.replicaCount=2
REM
REM Environment overrides: MINIKUBE_PROFILE (pneuma), MINIKUBE_MEMORY (8192), MINIKUBE_CPUS (4),
REM MINIKUBE_DISK (40g), MINIKUBE_DRIVER (minikube default), PNEUMA_NAMESPACE (pneuma), PNEUMA_RELEASE (pneuma),
REM HELM_TIMEOUT (20m).

setlocal

set "SCRIPT_DIR=%~dp0"
set "CHART=%SCRIPT_DIR%..\k8s\helm\pneuma"
set "VALUES=%SCRIPT_DIR%values-minikube.yaml"

if not defined MINIKUBE_PROFILE set "MINIKUBE_PROFILE=pneuma"
if not defined MINIKUBE_MEMORY set "MINIKUBE_MEMORY=8192"
if not defined MINIKUBE_CPUS set "MINIKUBE_CPUS=4"
if not defined MINIKUBE_DISK set "MINIKUBE_DISK=40g"
if not defined PNEUMA_NAMESPACE set "PNEUMA_NAMESPACE=pneuma"
if not defined PNEUMA_RELEASE set "PNEUMA_RELEASE=pneuma"
if not defined HELM_TIMEOUT set "HELM_TIMEOUT=20m"

for %%c in (minikube helm kubectl) do (
  where %%c >nul 2>&1
  if errorlevel 1 (
    echo error: %%c is not installed or not on PATH
    exit /b 1
  )
)

minikube status -p %MINIKUBE_PROFILE% >nul 2>&1
if errorlevel 1 (
  echo starting minikube profile '%MINIKUBE_PROFILE%' ^(memory %MINIKUBE_MEMORY% MB, %MINIKUBE_CPUS% CPUs, disk %MINIKUBE_DISK%^)
  if defined MINIKUBE_DRIVER (
    minikube start -p %MINIKUBE_PROFILE% --memory %MINIKUBE_MEMORY% --cpus %MINIKUBE_CPUS% --disk-size %MINIKUBE_DISK% --driver %MINIKUBE_DRIVER%
  ) else (
    minikube start -p %MINIKUBE_PROFILE% --memory %MINIKUBE_MEMORY% --cpus %MINIKUBE_CPUS% --disk-size %MINIKUBE_DISK%
  )
  if errorlevel 1 exit /b 1
) else (
  echo minikube profile '%MINIKUBE_PROFILE%' is already running
)

set "EXTRA_ARGS="
if "%OLLAMA%"=="1" set "EXTRA_ARGS=--set ollama.enabled=true"

echo installing release '%PNEUMA_RELEASE%' into namespace '%PNEUMA_NAMESPACE%' (this pulls images on first run)
helm upgrade --install %PNEUMA_RELEASE% "%CHART%" --kube-context %MINIKUBE_PROFILE% --namespace %PNEUMA_NAMESPACE% --create-namespace -f "%VALUES%" %EXTRA_ARGS% %* --wait --timeout %HELM_TIMEOUT%
if errorlevel 1 exit /b 1

kubectl --context %MINIKUBE_PROFILE% -n %PNEUMA_NAMESPACE% get pods -l app.kubernetes.io/instance=%PNEUMA_RELEASE%

echo.
echo Pneuma is installed. Run %SCRIPT_DIR%port-forward.bat, then open:
echo   admin    http://localhost:3010
echo   subject  http://localhost:3011
echo   user     http://localhost:3012
echo   API      http://localhost:8080 (login admin@pneuma / password)

endlocal
