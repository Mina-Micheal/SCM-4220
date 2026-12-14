# SCM-4220 — Training: Enrolment / Seat capacity

Assignment **4220**. Service A handles enrolments (transactions). Service B will own seat capacity (phase 2).

| Course | Initial capacity |
| --- | --- |
| 4220-R1 | 4240 |
| 4220-R2 | 4245 |
| 4220-R3 | 4250 |

Business rules (the seat limit is **not** hard-coded; it is read from `src/ServiceA/assignment-config.json`):

1. A team may have only one **active** enrolment per course. A cancelled enrolment does not count.
2. An enrolment has at most **5** seats (`maxSeatsPerEnrolment`). Seats must be at least 1.

Phase 1 enforces both rules on create and update. The large seat pool (4240 / 4245 / 4250) is stored as seed data. Service B will check it over gRPC in phase 2.

## What works in phase 1

- Service A REST: `POST /api/enrolments`, `GET /api/enrolments/{id}`, `PUT /api/enrolments/{id}`, `DELETE /api/enrolments/{id}`.
- `DELETE` **cancels** the enrolment (`status: Cancelled`). The row stays so it can be read, and the team can enrol on that course again.
- `POST /admin/reset` clears enrolments and returns the seed loaded at startup. It is open until phase 5, when it becomes admin-only.
- Swagger UI and `docs/openapi.json` (request and response examples).
- Service B is a placeholder process so the solution layout builds. It does not take gRPC calls yet.

Status codes:

| Situation | Code |
| --- | --- |
| Created | 201 |
| Read, update, or cancel succeeded | 200 |
| Missing field, unknown course, seats outside 1..max, bad JSON | 400 |
| Unknown enrolment id | 404 |
| Second active enrolment for the same team and course, or cancelling/updating when that is not allowed | 409 |

A rejected create or update does not write anything.

## Layout

```
src/ServiceA     REST API
src/ServiceB     placeholder (gRPC in phase 2)
protos           empty until phase 2
tests            xUnit integration tests
k8s              empty until phase 6
docs             exported OpenAPI
scripts          empty until phase 5
```

## Dependencies

- Target framework: **.NET 10** (latest LTS). Built with the .NET 11 SDK, which can compile `net10.0`. Shared framework used by the machine: ASP.NET Core 10.0.15.
- Swashbuckle.AspNetCore 11.0.1
- xUnit 2.9.3, Microsoft.NET.Test.Sdk 17.14.1, Microsoft.AspNetCore.Mvc.Testing 10.0.15

No application source was copied from elsewhere. `.gitignore` was generated with `dotnet new gitignore`.

## Run

```powershell
dotnet test SCM-4220.slnx
dotnet run --project src/ServiceA
```

Swagger: <http://localhost:5080/swagger>

Service B placeholder (optional, not called by Service A yet):

```powershell
dotnet run --project src/ServiceB
```

It listens on <http://localhost:5081>.

Create an enrolment (no auth in phase 1):

```powershell
curl.exe -X POST http://localhost:5080/api/enrolments -H "Content-Type: application/json" -d "{\"teamId\":\"team-1\",\"courseId\":\"4220-R1\",\"seats\":2}"
```

Reset:

```powershell
curl.exe -X POST http://localhost:5080/admin/reset
```

## Changing the seat limit for the demo

Edit `maxSeatsPerEnrolment` in `src/ServiceA/assignment-config.json`, then run:

```powershell
dotnet test SCM-4220.slnx --filter SeatLimit_FollowsAssignmentConfig
```

That test reads the limit from the running API (which loaded the file). It accepts `max` seats and rejects `max + 1`.

`Reset_ClearsEnrolments_AndEchoesAssignmentConfig` checks that the file on disk still matches the assignment brief (4220, limit 5, capacities 4240 / 4245 / 4250). Change it back before running the full suite.

## Later phases

SOAP, WebSocket, gRPC capacity, JWT, Docker, and Kubernetes are not in this commit.
