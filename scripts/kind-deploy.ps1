param([string]$ImageTag = "1.0.0")

$ErrorActionPreference = 'Stop'
kind create cluster --name scm-4220 2>$null
if ($LASTEXITCODE -ne 0) { throw 'kind create cluster failed.' }

docker build -f Dockerfile.service-a -t "scm-4220-service-a:$ImageTag" .
if ($LASTEXITCODE -ne 0) { throw 'Service A image build failed.' }
docker build -f Dockerfile.service-b -t "scm-4220-service-b:$ImageTag" .
if ($LASTEXITCODE -ne 0) { throw 'Service B image build failed.' }

kind load docker-image "scm-4220-service-a:$ImageTag" --name scm-4220
kind load docker-image "scm-4220-service-b:$ImageTag" --name scm-4220

kubectl apply -f k8s/namespace.yaml
$key = -join ((1..64) | ForEach-Object { [char](Get-Random -Minimum 65 -Maximum 91) })
kubectl -n scm-4220 create secret generic scm-4220-jwt `
  --from-literal=JWT_SIGNING_KEY="$key" `
  --from-literal=JWT_ISSUER="scm-4220-k8s" `
  --from-literal=JWT_AUDIENCE="scm-4220-api" `
  --dry-run=client -o yaml | kubectl apply -f -

kubectl apply -f k8s/service-a.yaml
kubectl apply -f k8s/service-b.yaml
kubectl -n scm-4220 rollout status deployment/service-a --timeout=120s
kubectl -n scm-4220 rollout status deployment/service-b --timeout=120s
kubectl -n scm-4220 get pods,svc
