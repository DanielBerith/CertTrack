# CertTrack

Training and certification compliance. Employees hold roles, and each role requires certifications
from a catalogue. Recording a certificate works out its expiry from the certification's validity
period. CertTrack then reports compliance per employee (compliant, expiring soon or non-compliant,
with what is missing or expired), and per role and department. A daily job marks expired certificates.

Backend only: a .NET 10 minimal API with EF Core and SQLite, split into Domain, Application,
Infrastructure and Api projects, with xUnit unit and integration tests.

## What is built

- **Departments**: create, rename and list. Every employee belongs to one, and the compliance
  report is broken down by department.
- **Certification catalogue**: each certification has a unique code, a name, a validity period and a
  renewal window.
  - The validity is in months, from 1 to 120, or none for a certification that never expires.
  - The renewal window is how many days before expiry a certificate counts as expiring soon. It
    defaults to 30 days, must be shorter than the validity, and is 0 for certifications that never
    expire.
  - A certification can be retired and reinstated. A retired certification cannot be required or
    recorded, and one that a role still requires cannot be retired.
  - Changing the renewal window reassesses everyone who needs the certification. A new validity
    applies to certificates recorded from then on.
- **Roles and required certifications**: a role requires up to 50 certifications, each since a
  given day.
  - Adding or removing a requirement reassesses everyone in the role straight away.
  - A role that someone holds cannot be deleted.
- **Employees**: each has an employee number, a name, an email address (both unique), a department
  and up to 10 roles.
  - Roles can be assigned and removed.
  - Deactivating an employee (for example one who left) takes them out of compliance tracking, and
    activating them brings them back.
- **Certification records**: a certificate held by an employee, with its issue date and an optional
  certificate number, unique per certification.
  - The expiry is calculated. A certificate is valid until the day before the anniversary of its
    issue date, or until the end of that month when the day does not exist. For example, a 12-month
    certificate issued on 16 March 2026 is valid until 15 March 2027, and a 1-month certificate
    issued on 31 January is valid until the end of February.
  - Issue dates cannot be in the future.
  - A certificate whose validity already ended is kept as history and starts as expired.
  - Statuses: `Active`, `Expired`, `Superseded` and `Revoked`.
  - **Renewals**: of an employee's certificates for one certification, only the one valid the
    longest stays active. Recording a renewal therefore supersedes the old certificate.
  - **Revoking** needs a reason, for example a certificate recorded in error. Revoking a renewal
    brings back the certificate it replaced.
  - Any other status change is rejected with `409 Conflict`.
- **Compliance status per employee**, as of today or any day up to a year ahead:
  - **compliant**: every certification their roles require is held and valid;
  - **expiring soon**: everything is held, but at least one certificate is inside its renewal window;
  - **non-compliant**: at least one required certification is missing or expired.

  The answer lists each requirement with the roles that require it, the certificate that covers it,
  its last valid day and the days left. It also lists what is missing, expired and expiring soon.
  Revoked certificates do not count. The latest status of each employee is stored and kept up to
  date on every change, so employees can be listed by status.
- **Compliance report** per department and per role, for today or a day up to a year ahead,
  optionally for one department or role. For each department and role it gives the number of
  employees in each status and the percentage holding everything they need today. Each role also
  shows every required certification split into valid, expiring soon, expired and missing.
  Inactive employees are left out.
- **Compliance gaps**: a paged list of every required certification that is missing, expired or
  expiring soon, worst first. It can be filtered by department, role, certification and state.
- **Daily job**: a background job, also available as `POST /api/compliance/runs`, runs once a day
  over the active employees.
  - It marks certificates past their last valid day as expired and raises `CertificationExpired`.
  - It raises `CertificationExpiring` once for each certificate that enters its renewal window.
  - It reassesses every employee and raises `EmployeeNonCompliant` for those who just became
    non-compliant.
  - Each run is stored with its totals.
  - Repeating a run raises no event twice, and superseded or revoked certificates are never
    warned about.
- **Audit trail**: every insert, update and delete is written to an audit table in the same
  transaction. That includes the owned items, such as an employee's roles and a role's required
  certifications. Each entry records the changed values, the actor (from the `X-Actor` header) and
  the time.
  - Status changes are summarised as "Status changed from X to Y".
  - Compliance changes are summarised as "Compliance changed from X to Y".
- **Domain events**: `CertificationExpiring`, `CertificationExpired` and `EmployeeNonCompliant`
  (with the missing and expired certifications). They are dispatched after the transaction
  commits to any registered `IDomainEventHandler<TEvent>`. No handlers are registered yet; they
  are the hook for the features below.
- **Lists**: every list endpoint supports filters plus `page` and `pageSize` (max 100). Each
  returns `items`, `page`, `pageSize`, `totalCount`, `totalPages`, `hasPreviousPage` and
  `hasNextPage`.
- **Optimistic concurrency**: every aggregate has a version number, which also moves on when only
  its owned items change. Saving a stale copy, such as two role changes for the same employee at
  once, returns `409 Conflict`.
- **Seed data** covering each case above. It is entered as of 30 days ago, and today's run follows.
  - Compliant employees, two employees with a certificate expiring soon, and an employee whose
    certificate the run marks as expired.
  - An employee missing a required certification.
  - A renewal that superseded the old certificate.
  - A revoked renewal that brought the old certificate back.
  - Expired history entered after the fact.
  - A certification that never expires.
  - An employee without roles and an inactive employee.
  - A retired certification.

## Not built yet

These are deliberately left for later. The domain events above leave room for them, and so does
the design: certificates keep their history, and the renewal window decides when a renewal is due.

- Course bookings
- Document upload
- Notifications
- Renewal workflow
- Import from training providers

Authentication is also outside the current scope: the `X-Actor` header only labels audit
entries and records.

## Requirements

- .NET 10 SDK (10.0.100 or later)

## Build, run and test

From the repository root:

```bash
dotnet build
dotnet test
dotnet run --project src/CertTrack.Api --launch-profile http
```

The API listens on `http://localhost:5084`. On start-up it:

- applies the EF Core migrations to a SQLite file named `certtrack.db`, created in
  `src/CertTrack.Api` when started with `dotnet run`;
- loads the seed data if the database is empty, with dates relative to today.

Delete the file to start over. The OpenAPI document is at `http://localhost:5084/openapi/v1.json`.

Settings in `src/CertTrack.Api/appsettings.json`:

| Setting | Default | Meaning |
| --- | --- | --- |
| `ConnectionStrings:CertTrack` | `Data Source=certtrack.db` | SQLite database file |
| `Database:ApplyMigrations` | `true` | Apply migrations on start-up |
| `Database:SeedSampleData` | `true` | Load sample data into an empty database |
| `ComplianceJob:Enabled` | `true` | Run the daily compliance run in the background |
| `ComplianceJob:CheckInterval` | `01:00:00` | How often the job checks whether today's run has happened |

To add a migration after changing the model:

```bash
dotnet tool restore
dotnet ef migrations add <Name> -p src/CertTrack.Infrastructure -s src/CertTrack.Api -o Persistence/Migrations
```

## Example requests

The ids refer to the seed data in a new database.

```bash
# Compliance report for today, and what is missing, expired or expiring soon
curl "http://localhost:5084/api/compliance/report"
curl "http://localhost:5084/api/compliance/gaps"

# One employee's compliance today, and 60 days ahead
curl "http://localhost:5084/api/employees/3/compliance"
curl "http://localhost:5084/api/employees/2/compliance?asOf=$(date -d '+60 days' +%F)"

# Employees who are not compliant
curl "http://localhost:5084/api/employees?complianceStatus=NonCompliant"

# Record the missing hazardous materials certificate for employee 4
curl -X POST http://localhost:5084/api/records -H "X-Actor: hr1" \
     -H "Content-Type: application/json" \
     -d "{\"employeeId\":4,\"certificationId\":5,\"issueDate\":\"$(date +%F)\",\"certificateNumber\":\"HZ-3004\"}"

# Renew employee 2's forklift licence; the old certificate is superseded
curl -X POST http://localhost:5084/api/records -H "X-Actor: hr1" \
     -H "Content-Type: application/json" \
     -d "{\"employeeId\":2,\"certificationId\":3,\"issueDate\":\"$(date +%F)\"}"
curl "http://localhost:5084/api/records?employeeId=2&certificationId=3"

# Make fire warden training a requirement for office staff; employee 6 becomes non-compliant
curl -X POST http://localhost:5084/api/roles/4/requirements -H "X-Actor: hr1" \
     -H "Content-Type: application/json" -d '{"certificationId":4}'

# Run the daily job by hand, then read an employee's audit history
curl -X POST http://localhost:5084/api/compliance/runs -H "X-Actor: officer1"
curl "http://localhost:5084/api/audit?entityType=Employee&entityId=3"
```

## Endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/departments` | List (`search`, paging) |
| GET | `/api/departments/{id}` | Get one |
| POST | `/api/departments` | Create (`code`, `name`) |
| PUT | `/api/departments/{id}` | Rename |
| GET | `/api/certifications` | List (`search`, `isActive`, `expires`, paging) |
| GET | `/api/certifications/{id}` | Get one with the number of roles requiring it |
| POST | `/api/certifications` | Create (`code`, `name`, optional `validityMonths`, `renewalWindowDays`) |
| PUT | `/api/certifications/{id}` | Change name, validity and renewal window |
| POST | `/api/certifications/{id}/retire`, `/reinstate` | Retire or bring back |
| GET | `/api/roles` | List (`search`, `certificationId`, paging) |
| GET | `/api/roles/{id}` | Role with its requirements and number of employees |
| POST | `/api/roles` | Create (`code`, `name`, optional `description`, `certificationIds`) |
| PUT | `/api/roles/{id}` | Change name and description |
| DELETE | `/api/roles/{id}` | Delete a role nobody holds |
| POST | `/api/roles/{id}/requirements` | Require a certification (`certificationId`) |
| DELETE | `/api/roles/{id}/requirements/{certificationId}` | Drop a requirement |
| GET | `/api/employees` | List (`search`, `departmentId`, `roleId`, `isActive`, `complianceStatus`, paging) |
| GET | `/api/employees/{id}` | Employee with roles and compliance status |
| POST | `/api/employees` | Create (`employeeNumber`, `displayName`, `email`, `departmentId`, optional `roleIds`) |
| PUT | `/api/employees/{id}` | Change name, email and department |
| POST | `/api/employees/{id}/roles` | Assign a role (`roleId`) |
| DELETE | `/api/employees/{id}/roles/{roleId}` | Remove a role |
| POST | `/api/employees/{id}/deactivate`, `/activate` | Change the active flag |
| GET | `/api/employees/{id}/compliance` | Compliance per requirement (`asOf`) |
| GET | `/api/records` | List (`employeeId`, `certificationId`, `status`, `validUntilFrom`, `validUntilTo`, paging) |
| GET | `/api/records/{id}` | One certificate with its validity and allowed next statuses |
| POST | `/api/records` | Record a certificate (`employeeId`, `certificationId`, `issueDate`, optional `certificateNumber`) |
| POST | `/api/records/{id}/revoke` | Revoke (`reason` required) |
| GET | `/api/compliance/report` | Report per department and role (`asOf`, `departmentId`, `roleId`) |
| GET | `/api/compliance/gaps` | Missing, expired and expiring certifications (`asOf`, `departmentId`, `roleId`, `certificationId`, `state`, paging) |
| POST | `/api/compliance/runs` | Run the daily job now |
| GET | `/api/compliance/runs` | List runs (`from`, `to`, `trigger`, paging) |
| GET | `/api/compliance/runs/{id}` | One run |
| GET | `/api/audit` | Audit entries (`entityType`, `entityId`, `action`, `actor`, `from`, `to`, paging) |

Errors use problem details:

- `400` for invalid input, with field errors, and for unreadable bodies or query values.
- `404` for unknown records.
- `409` for invalid status changes, duplicates and stale updates.
- `422` for broken business rules, with a `code` such as `certification_still_required`.

## Project layout

```
src/
  CertTrack.Domain          Certifications, roles, employees, records, validity, compliance and report calculations
  CertTrack.Application     Use cases, validation, paging, DTOs
  CertTrack.Infrastructure  EF Core context, audit trail, event dispatch, daily job, migrations, seed data
  CertTrack.Api             Minimal API endpoints and error mapping
tests/
  CertTrack.UnitTests         Domain and validation rules, no database
  CertTrack.IntegrationTests  The HTTP API against a real SQLite database
```

Calculation and rule logic lives in plain classes without database access:

- `CertificationValidity`, `ComplianceCalculator`, `RequirementCatalogue` and
  `ComplianceReportBuilder`;
- `RecordHistory`, which handles renewals and revocations;
- the status transition table.

Endpoints only bind the request and call an application service. Times come from `TimeProvider`,
so tests use a fake clock.

## License

Released under the MIT License. See [LICENSE](LICENSE).
