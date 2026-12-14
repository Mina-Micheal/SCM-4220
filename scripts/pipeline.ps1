param([string]$KindName = "scm-4220")
$ErrorActionPreference = 'Stop'
$log = "docs/pipeline-execution.txt"
"Checkout: repository $((Get-Location).Path)" | Tee-Object -FilePath $log

dotnet build SCM-4220.sln | Tee-Object -FilePath $log -Append
if ($LASTEXITCODE -ne 0) { throw 'Build failed; pipeline stopped.' }

dotnet test SCM-4220.sln --no-build | Tee-Object -FilePath $log -Append
if ($LASTEXITCODE -ne 0) { throw 'Tests failed; Docker/Kubernetes stages were not run.' }

docker build -f Dockerfile.service-a -t scm-4220-service-a:1.0.0 . | Tee-Object -FilePath $log -Append
if ($LASTEXITCODE -ne 0) { throw 'Service A image build failed.' }
docker build -f Dockerfile.service-b -t scm-4220-service-b:1.0.0 . | Tee-Object -FilePath $log -Append
if ($LASTEXITCODE -ne 0) { throw 'Service B image build failed.' }

kind load docker-image scm-4220-service-a:1.0.0 --name $KindName | Tee-Object -FilePath $log -Append
kind load docker-image scm-4220-service-b:1.0.0 --name $KindName | Tee-Object -FilePath $log -Append
kubectl apply -f k8s/namespace.yaml | Tee-Object -FilePath $log -Append
kubectl apply -f k8s/service-a.yaml | Tee-Object -FilePath $log -Append
kubectl apply -f k8s/service-b.yaml | Tee-Object -FilePath $log -Append
