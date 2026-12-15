# SCM-4220 — Training Enrolment / Seat Capacity

Assignment **4220**. This repository contains Service A (REST/SOAP/WebSocket) and Service B (gRPC).

## Assignment data

- Project: Training: Enrolment (Service A, transactions) / Seat capacity (Service B, capacity)
- Courses: `4220-R1` 4240 seats, `4220-R2` 4245 seats, `4220-R3` 4250 seats
- Maximum seats per enrolment: 5
- Namespace: `scm-4220`
- Images: `scm-4220-service-a:1.0.0`, `scm-4220-service-b:1.0.0`

Runtime seed and limits are loaded from `src/ServiceA/assignment-config.json`. Change `maxSeatsPerEnrolment` or initial capacities there, then restart/rebuild.

## Interfaces

- Service A REST: `POST/GET/PUT/DELETE /api/enrolments`, `POST /admin/reset`
- Service A SOAP 1.1: `/soap/enrolments.svc`, WSDL through `?wsdl`
- Service A WebSocket: `/ws`
- Service B gRPC: `/protos/capacity.proto`, HTTP/2 h2c, port 5081
- One active enrolment per team and course; cancelled enrolments do not count.
- A maximum of 5 seats per enrolment.
- Service A never changes capacity directly; every read/change uses Service B.

## Requirements

- .NET 10 SDK / ASP.NET Core 10
- Swashbuckle 11.0.1
- gRPC 2.85.0 / Google.Protobuf 3.37.0 / Grpc.Tools 2.86.0
- CoreWCF Http/Primitives 1.9.2
- JWT Bearer 10.0.15
- xUnit 2.9.3 / Mvc.Testing 10.0.15
- Docker/Compose, kind, kubectl, and Jenkins only when deploying.

## Local setup

```powershell
dotnet restore SCM-4220.sln
dotnet build SCM-4220.sln
```

Set JWT environment variables, then start the services:

```powershell
$env:JWT_SIGNING_KEY="at-least-32-local-demo-characters"
$env:JWT_ISSUER="scm-4220-local"
$env:JWT_AUDIENCE="scm-4220-api"
dotnet run --project src/ServiceB
dotnet run --project src/ServiceA
```

Local addresses use launch settings: A <http://localhost:5080>, B <http://localhost:5081>. Running `dotnet exec` without launch settings uses A <http://localhost:5000>.

Generate tokens:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/generate-tokens.ps1 -SigningKey $env:JWT_SIGNING_KEY
```

Use `USER_TOKEN` for POST/GET. Use `ADMIN_TOKEN` for PUT/DELETE/reset. HTTP 401 means missing/invalid/expired/wrong audience; 403 means valid non-admin role.

## REST example

```powershell
curl.exe -X POST http://localhost:5080/api/enrolments -H "Authorization: Bearer <user-token>" -H "Content-Type: application/json" -d '{"teamId":"team-1","courseId":"4220-R1","seats":2}'
```

## SOAP

Endpoint: `http://localhost:5080/soap/enrolments.svc`

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/soap-demo.ps1
dotnet run --project src/SoapClient -- http://localhost:5080/soap/enrolments.svc 4220-R1
```

## WebSocket

```powershell
dotnet run --project src/WsClient -- ws://localhost:5080/ws 4220-R1
```

Send `{"action":"subscribe","resourceId":"4220-R1"}`. It returns an ack and later create/update/cancel events.

WebSocket authentication accepts `Authorization: Bearer <token>` or `?access_token=<token>`.

## Tests and CI pipeline

```powershell
# Recommended on Windows machines with Smart App Control / Application Control
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/run-tests.ps1

# Full build, Docker tests, image build, kind load and deploy (Docker tests by default)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/pipeline.ps1

# Optional host test mode for machines without Application Control
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/pipeline.ps1 -TestMode host
```

`run-tests.ps1` copies the repository to a temporary directory, excluding `.vs`, `.git`, `bin`, and `obj`, then runs the full solution test suite inside `mcr.microsoft.com/dotnet/sdk:10.0`. Windows Smart App Control can block the host from loading built test DLLs (`FileLoadException`, `0x800711C7`), even when the tests themselves are valid. The pipeline therefore runs this Docker test path by default; use `-TestMode host` only on machines where host execution is allowed. Docker Desktop (or another Docker daemon) must be running for Docker mode. The test runner writes actual test output to `docs/test-results.txt`; the complete full-pipeline transcript is saved to `docs/pipeline-log.txt`. A test or Docker failure stops the pipeline before image build, kind load, and Kubernetes deployment.

The Jenkinsfile is written for a **Windows Jenkins agent** and uses Jenkins `powershell` steps (Windows PowerShell 5.1); it does not require `sh` or PowerShell 7. Its `TEST_MODE` choice defaults to `docker` and runs `scripts/run-tests.ps1`; `host` runs `dotnet test` directly. Each stage checks native-command `$LASTEXITCODE`, and a failed stage stops all later stages. Configure Docker, the .NET 10 SDK, kind, and kubectl on the agent. The deploy stage calls `scripts/kind-deploy.ps1 -ImageTag 1.0.0`, which creates the Kubernetes Secret and performs image loading, deployment, and rollout checks. If Service A needs a persistent JWT signing key, provide `JWT_SIGNING_KEY` through the Jenkins agent/job process environment as a protected secret; the scripts do not print it. If unset, kind-deploy generates a random runtime key. Jenkins timestamps are optional and are not required.

The tests start an in-process Service B gRPC server using a dynamically assigned loopback port; they do not depend on sleeps, an external network, or a separately running service. SOAP tests start a local CoreWCF HTTP endpoint. Test outcomes cover CRUD/rules, insufficient capacity with unchanged state, injected gRPC Unavailable failures for POST/PUT/DELETE, gRPC reserve/adjust/release and duplicate release, SOAP response/fault, WebSocket validation/events, and JWT 401/403.

## Docker Compose live demo and kind

For the live demo, use PowerShell from the repository root. Prerequisites: Docker with Compose, PowerShell, and the .NET 10 SDK (to build and run `WsClient`). Set the same JWT signing key used when starting the Compose stack; it must be at least 32 characters. Do not put the key in the script or evidence file.

```powershell
$env:JWT_SIGNING_KEY = '<your-local-key-of-at-least-32-characters>'
docker compose up --build -d
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/demo.ps1
```

The script targets Service A at `http://localhost:18080`, generates role tokens using `scripts/generate-tokens.ps1`, and saves the labelled live REST/SOAP/WebSocket/gRPC-outage transcript to `docs/demo-evidence.txt`. It stops `service-b` for the availability-failure demonstration and starts it again; allow the script to finish cleanup if interrupted. The WebSocket console client reads its bearer token from `WS_ACCESS_TOKEN`, which the demo supplies only to that process. Ensure the running Compose stack was started with the same `JWT_SIGNING_KEY`.

For Kubernetes deployment (supported by Windows PowerShell 5.1 and PowerShell 7):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/kind-deploy.ps1 -ImageTag 1.0.0
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/pod-and-rollout-demo.ps1
```

The scripts check native tool exit codes, log output to the console and `docs/deployment.txt` / `docs/pod-and-rollout.txt`, and skip cluster creation when kind already lists `scm-4220`. Kubernetes instructions: create/load/apply as described in `docs/deployment.txt`.

## Limit-change demo

Edit `maxSeatsPerEnrolment` in `src/ServiceA/assignment-config.json`, restart both services, reset, and rerun `scripts/run-assignment-tests.ps1`.

## Evidence

- `docs/openapi.json`
- `docs/api.txt` and `docs/security.txt`
- `docs/phase1-test.txt` through `docs/phase5-test.txt`
- `docs/phase2-test.txt`, `docs/phase3-test.txt`, `docs/phase4-test.txt`
- `docs/deployment.txt`, `docs/pipeline-log.txt`, `docs/pod-and-rollout.txt`
- `docs/test-results.txt` (generated by `scripts/run-tests.ps1`)
- `docs/demo-evidence.txt` (generated by `scripts/demo.ps1` against the running Compose stack)

## External code

No third-party application source was copied. Packages are official .NET/NuGet dependencies listed above.
