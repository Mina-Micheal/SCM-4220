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

## Tests

```powershell
dotnet test SCM-4220.sln
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/run-assignment-tests.ps1
```

The runner covers REST/JWT/business boundaries, but both services must be running first. xUnit coverage includes REST CRUD, boundaries, duplicate active enrolment, cancellation/re-enrolment, JWT 401/403, and state preservation.

## Docker and kind

```powershell
$env:JWT_SIGNING_KEY="at-least-32-local-compose-characters"
docker compose up --build -d
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/kind-deploy.ps1 -ImageTag 1.0.0
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/pod-and-rollout-demo.ps1
```

Kubernetes instructions: create/load/apply/port-forward as described in `docs/deployment.txt`.

## Limit-change demo

Edit `maxSeatsPerEnrolment` in `src/ServiceA/assignment-config.json`, restart both services, reset, and rerun `scripts/run-assignment-tests.ps1`.

## Evidence

- `docs/openapi.json`
- `docs/api.txt` and `docs/security.txt`
- `docs/phase1-test.txt` through `docs/phase5-test.txt`
- `docs/phase2-test.txt`, `docs/phase3-test.txt`, `docs/phase4-test.txt`
- `docs/deployment.txt`, `docs/pipeline-execution.txt`, `docs/pod-and-rollout.txt`

## External code

No third-party application source was copied. Packages are official .NET/NuGet dependencies listed above.
