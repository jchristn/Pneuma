@echo off
REM Stop the Pneuma minikube cluster.
REM
REM Usage: minikube\stop.bat              stop the cluster; data and the release are kept
REM        minikube\stop.bat --uninstall  uninstall the Helm release first (PVCs are kept), then stop
REM        minikube\stop.bat --delete     delete the minikube profile and all of its data
REM
REM Environment overrides: MINIKUBE_PROFILE (pneuma), PNEUMA_NAMESPACE (pneuma), PNEUMA_RELEASE (pneuma).

setlocal

if not defined MINIKUBE_PROFILE set "MINIKUBE_PROFILE=pneuma"
if not defined PNEUMA_NAMESPACE set "PNEUMA_NAMESPACE=pneuma"
if not defined PNEUMA_RELEASE set "PNEUMA_RELEASE=pneuma"

if "%~1"=="" (
  minikube stop -p %MINIKUBE_PROFILE%
  goto :done
)
if /I "%~1"=="--uninstall" (
  helm uninstall %PNEUMA_RELEASE% --kube-context %MINIKUBE_PROFILE% --namespace %PNEUMA_NAMESPACE%
  minikube stop -p %MINIKUBE_PROFILE%
  goto :done
)
if /I "%~1"=="--delete" (
  minikube delete -p %MINIKUBE_PROFILE%
  goto :done
)
echo usage: %~nx0 [--uninstall^|--delete]
exit /b 1

:done
endlocal
