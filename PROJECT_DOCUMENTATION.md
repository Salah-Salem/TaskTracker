# Project Task Tracker — Project Documentation

> User stories, data flow, task/milestone tracker, and as-built implementation summary.
> Generated 2026-11-30 from the code in `src/`, `web/`, `tests/` and the specs in `specs/`.
> **Source of truth for the contract:** `specs/SETUP_PRO.md` (merged with `specs/TASKS.md` on 2026-11-02).

---

## Table of contents

1. [What the product is](#1-what-the-product-is)
2. [Personas and roles](#2-personas-and-roles)
3. [User stories](#3-user-stories)
4. [Data flow](#4-data-flow)
5. [Tasks and milestones](#5-tasks-and-milestones)
6. [Implemented project (as built)](#6-implemented-project-as-built)
7. [Testing](#7-testing)
8. [How to run](#8-how-to-run)
9. [Deviations from the original TASKS.md](#9-deviations-from-the-original-tasksmd)

---

## 1. What the product is

A proof-of-concept **Project Task Tracker**: one ASP.NET Core Web API plus one React SPA. It demonstrates:

| Area | What it proves |
|---|---|
| **Authentication** | Register, login, JWT access token (15 min) + rotating refresh token (7 days), logout that kills every session, per-request session validation |
| **Authorization** | Two layers: a **global role** (`Admin` / `User`) and a **per-project role** (`Owner` / `Member` / `Viewer`), plus "author or Owner" checks on comments and time logs |
| **CRUD + search** | Projects, members, tasks, comments, time logs. Tasks support search, filter, sort and paging |

---

## 2. Personas and roles

### Global roles (ASP.NET Identity)

| Role | Who | Can |
|---|---|---|
| `Admin` | System administrator | Manage users (list, change role, activate/deactivate). Acts as **Owner on every project**. |
| `User` | Everyone else (default on registration) | Create projects. Everything else depends on their project role. |

### Per-project roles (`ProjectMember.Role`), ranked `Owner (3) > Member (2) > Viewer (1)`

| Role | Meaning |
|---|---|
| `Owner` | Exactly one per project. Manages project and members, deletes tasks, moderates comments and time logs. |
| `Member` | Contributor: creates and edits tasks, comments, logs time. Cannot delete tasks. |
| `Viewer` | Read-only. Cannot be assigned tasks. |

### Permission matrix

| Operation | Owner | Member | Viewer | Non-member |
|---|:--:|:--:|:--:|:--:|
| List my projects / create a project | ✅ | ✅ | ✅ | ✅ (creator becomes Owner) |
| View project, list members | ✅ | ✅ | ✅ | 404 |
| Update / delete project | ✅ | 403 | 403 | 404 |
| Add / change / remove member, transfer ownership | ✅ | 403 | 403 | 404 |
| List / view / search tasks | ✅ | ✅ | ✅ | 404 |
| Create / edit / assign task | ✅ | ✅ | 403 | 404 |
| Delete task | ✅ | 403 | 403 | 404 |
| List comments / time logs | ✅ | ✅ | ✅ | 404 |
| Add comment / log time | ✅ | ✅ | 403 | 404 |
| Edit / delete comment or time log | ✅ any | own only | own only | 404 |
| `GET /api/me/tasks` | any authenticated user, own assignments only | | | |
| `/api/users/*` | global `Admin` only (others 403) | | | |

**Rule of thumb:** not a member → **404** (the project's existence is hidden). Member with too low a role → **403**.

### Demo accounts (Development seed, password `Passw0rd!`)

| Email | Global role | In "Website Redesign" |
|---|---|---|
| `admin@example.com` | Admin | acts as Owner everywhere |
| `alice@example.com` | User | Owner |
| `bob@example.com` | User | Member |
| `carol@example.com` | User | Viewer |
| `dave@example.com` | User | not a member |

---

## 3. User stories

Stories are grouped by epic. Status reflects the code as it is today. Story IDs match `specs/SETUP_PRO.md` §13; the prioritized narrative versions are in `specs/001-task-tracker-baseline/spec.md`.

### Epic A — Authentication

| ID | Story | Key acceptance criteria | Status | Tests |
|---|---|---|---|---|
| **US-A1** | As a visitor, I want to register so I can use the app. | Unique email (case-insensitive) → else 400 "Email already registered"; display name ≤ 100; password ≥ 8; role `User`; password never returned. | ✅ | `Auth/US_A1_RegisterTests.cs` |
| **US-A2** | As a user, I want to log in. | Generic "Invalid email or password"; "Account disabled" for inactive users; lockout after 5 failures for 15 min. | ✅ | `Auth/US_A2_LoginTests.cs` |
| **US-A3** | As a user, I want to log out everywhere. | Rotates security stamp (kills access tokens) and revokes all refresh tokens → 204. | ✅ | `Auth/US_A3_LogoutTests.cs` |
| **US-A4** | As the system, I want protected routes. | Missing/invalid/expired token → 401; secrets never in responses or logs. | ✅ | `Auth/US_A4_ProtectedRoutesTests.cs` |
| **US-A6** | As a user, I want my session renewed silently. | Refresh token single-use with rotation; reuse → all tokens revoked + 401; 7-day expiry. | ✅ | `Auth/RefreshTokenTests.cs` |
| US-A5 | Change password | Optional | ⛔ Not built (out of scope) | — |

### Epic B — Authorization

| ID | Story | Key acceptance criteria | Status | Tests |
|---|---|---|---|---|
| **US-B1** | As an Owner, I want per-project roles so I control who does what. | Matrix in §2; resource-based policies; 404 vs 403 rule. | ✅ | `Projects/`, `Tasks/`, `Activity/`, `Acceptance/` |
| **US-B2** | As an Admin, I want to manage users. | Paged list ordered by email; change global role; activate/deactivate; last active Admin protected (400); audit-logged. | ✅ | `Users/US_B2_*.cs` |
| **US-B3** | As a user, I want the UI to only show what I can do. | Hiding is cosmetic; API is the source of truth. | ✅ | `web/src/lib/permissions.ts`, `logic.test.ts` |
| **US-B4** | As a user, I only see my own data. | Lists are scoped in the query (membership filter); Admin sees all projects. | ✅ | `Projects/ProjectAndMembershipTests.cs` |

### Epic C — CRUD

| ID | Story | Key acceptance criteria | Status | Tests |
|---|---|---|---|---|
| **US-C1** | As a contributor, I want to add a task. | Title required ≤ 200; description ≤ 4000; priority default Medium; status starts Todo; assignee must be Owner/Member (non-member → 400, Viewer → 422). | ✅ | `Tasks/TaskTests.cs` |
| **US-C2** | As a member, I want to view/list tasks. | Task from another project → 404. | ✅ | `Tasks/TaskTests.cs` |
| **US-C3** | As a contributor, I want to edit a task. | Partial PATCH via `Optional<T>`; `null` clears description/assignee/due date; entering Done sets `completedAt`, leaving clears it. | ✅ | `Tasks/TaskTests.cs`, S07 |
| **US-C4** | As an Owner, I want to delete a task. | Owner only; soft delete → 204; second call → 404. | ✅ | S08, S09 |
| **US-C5** | As a member, I want to search tasks. | Case-insensitive on title OR description; `%`, `_`, `\` matched literally. | ✅ | S16, `TaskTests.cs` |
| **US-C6** | As a member, I want to filter and sort. | Multi status/priority (repeated or comma list); `assigneeId` or `none`; due range; sort by 6 fields; paging 20/100; invalid → 400. | ✅ | `TaskTests.cs` |
| **US-C7** | As a user, I want projects and membership. | Create (caller becomes Owner); PATCH/soft delete; add member by email; change role; remove; transfer ownership; invariants → 409. | ✅ | `Projects/ProjectAndMembershipTests.cs` |
| **US-C8** | As a contributor, I want to comment on tasks. | Body 1–2000; newest first; author or Owner may edit/delete. | ✅ | `Activity/CommentAndTimeLogTests.cs`, S10–S13 |
| **US-C9** | As a contributor, I want to log time. | Minutes 1–1440; work date defaults today, not future; note ≤ 500; always the caller (body `userId` ignored). | ✅ | `Activity/CommentAndTimeLogTests.cs`, S14–S15 |
| **US-C10** | As a user, I want to see my tasks across projects. | Only tasks assigned to me in projects I still belong to; includes `projectName`; same filters minus assignee. | ✅ | S19 |

### Frontend story (Milestone 5)

| Story | Status |
|---|---|
| As a user, I can log in/register, browse and search projects, open a project to manage tasks and members, open a task to comment and log time, view My tasks, and (Admin) manage users. Sessions renew silently; a failed refresh returns me to login. Controls I cannot use are hidden. | ✅ |

---

## 4. Data flow

### 4.1 Architecture and layer dependencies

```
 ┌──────────────────────┐   /api/* (Vite proxy :5173 → :5050)   ┌────────────────────────────────────┐
 │  React SPA (web/)    │ ────────────────────────────────────► │ TaskTracker.Api                    │
 │  pages → endpoints → │ ◄──── { success, data, errors } ───── │ Program.cs, Controllers, Policies  │
 │  axios client        │                                       └───────────────┬────────────────────┘
 └──────────────────────┘                                                       │ calls interfaces
                                                                                ▼
                                    ┌──────────────────────────┐      ┌──────────────────────────────┐
                                    │ TaskTracker.Application  │ ◄─── │ TaskTracker.Infrastructure   │
                                    │ DTOs, validators,        │impl. │ Services, AppDbContext (EF), │
                                    │ service interfaces,      │      │ Identity, JWT, seeder        │
                                    │ ServiceResult, Optional  │      └──────────────┬───────────────┘
                                    └────────────┬─────────────┘                     │
                                                 ▼                                   ▼
                                    ┌──────────────────────────┐            ┌──────────────────┐
                                    │ TaskTracker.Domain       │            │ SQLite (app.db)  │
                                    │ Entities, enums, Roles   │            └──────────────────┘
                                    └──────────────────────────┘
```

Dependencies point inward: `Api → Infrastructure → Application → Domain`, and `Api → Application`.

### 4.2 Request pipeline (every API call)

```mermaid
flowchart TD
    A[HTTP request] --> B[Serilog request logging]
    B --> C[UseAuthentication: JWT Bearer]
    C --> D{Token valid? signature, issuer, audience, lifetime}
    D -- no --> X401[401 envelope via OnChallenge]
    D -- yes --> E[OnTokenValidated: IAuthService.IsSessionValidAsync]
    E -- user missing / inactive / stamp hash mismatch --> X401
    E -- ok --> F[UseAuthorization: Authorize / AdminOnly]
    F --> G[Model binding + FluentValidation auto-validation]
    G -- invalid --> X400[400 envelope with field errors]
    G -- valid --> H[Controller action]
    H --> I[AuthorizeProjectAsync: load ProjectAccess]
    I -- null, not a member --> X404[404 Project not found]
    I --> J[IAuthorizationService.AuthorizeAsync with policy]
    J -- fails --> X403[403 Forbidden]
    J -- ok --> K[Service in Infrastructure: EF Core query/update]
    K --> L[ServiceResult&lt;T&gt;]
    L --> M[ApiControllerBase.FromResult → 200/201/204/400/404/409/422]
    H -. unhandled exception .-> X500[500 envelope, logged]
```

### 4.3 Example: "Bob creates a task" end to end

1. **UI** — `ProjectPage` → `TaskFormModal` submits. `tasksApi.create(projectId, body)` in `web/src/api/endpoints.ts`.
2. **Client** — the axios request interceptor (`web/src/api/client.ts`) adds `Authorization: Bearer <accessToken>` from `session` (localStorage).
3. **Proxy** — Vite forwards `/api/...` to `http://localhost:5050`.
4. **Authentication** — JWT validated. `OnTokenValidated` checks the user exists, is active, and the token's `security_stamp` equals SHA-256 of the current stamp.
5. **Validation** — `CreateTaskRequest` validated by FluentValidation (title required ≤ 200, etc.) → 400 if invalid.
6. **Controller** — `TasksController.Create` calls `AuthorizeProjectAsync(projectId, Policies.ProjectContributor)`:
   - `ProjectService.GetAccessAsync` returns `ProjectAccess(ProjectId, Role, IsAdminOverride)` or `null` → 404.
   - `ProjectRoleHandler` succeeds if `Role >= Member` → otherwise 403 (Carol, the Viewer, stops here).
7. **Service** — `TaskService.CreateAsync` checks the assignee (non-member → 400, Viewer → 422), builds a `TaskItem` (`Status = Todo`, `CreatedById = Bob`, timestamps from `TimeProvider`), `SaveChangesAsync()`.
8. **Response** — `201 Created`, `Location: /api/projects/{projectId}/tasks/{taskId}`, body `{ success: true, data: TaskDto, errors: [] }`.
9. **Client** — `call()` unwraps `data`; the page reloads the list.

### 4.4 Authentication and token lifecycle

```mermaid
sequenceDiagram
    participant SPA
    participant API
    participant DB
    SPA->>API: POST /api/auth/login {email, password}
    API->>DB: Identity check (PBKDF2, lockout)
    API->>DB: store RefreshToken (SHA-256 hash, 7 days)
    API-->>SPA: accessToken (15 min) + refreshToken + user
    SPA->>API: GET /api/... (Bearer access token)
    API-->>SPA: 401 (token expired)
    SPA->>API: POST /api/auth/refresh {refreshToken}  (single-flight)
    API->>DB: old token RevokedAt + ReplacedByTokenId, new token stored
    API-->>SPA: new token pair
    SPA->>API: retry original request once
    Note over SPA,API: Reusing an already-rotated refresh token → all user's tokens revoked → 401 → SPA clears session → /login
    SPA->>API: POST /api/auth/logout
    API->>DB: rotate security stamp + revoke all refresh tokens
    API-->>SPA: 204
```

Events that end sessions immediately: **logout**, **deactivation** (stamp rotated + refresh tokens revoked), **global role change** (stamp rotated; refresh still works so the next token carries the new role).

### 4.5 Data model

```mermaid
erDiagram
    ApplicationUser ||--o{ ProjectMember : "belongs to"
    ApplicationUser ||--o{ RefreshToken : has
    Project ||--|{ ProjectMember : has
    Project ||--o{ TaskItem : contains
    TaskItem ||--o{ Comment : has
    TaskItem ||--o{ TimeLog : has
    ApplicationUser |o--o{ TaskItem : "assignee"

    ApplicationUser { Guid Id string Email string DisplayName bool IsActive DateTime CreatedAt }
    Project { Guid Id string Name string Description Guid CreatedByUserId bool IsDeleted }
    ProjectMember { Guid ProjectId Guid UserId ProjectRole Role DateTime JoinedAt }
    TaskItem { Guid Id string Title TaskStatus Status TaskPriority Priority Guid AssigneeId DateOnly DueDate DateTime CompletedAt bool IsDeleted }
    Comment { Guid Id Guid TaskId Guid AuthorId string Body }
    TimeLog { Guid Id Guid TaskId Guid UserId int Minutes DateOnly WorkDate string Note }
    RefreshToken { Guid Id Guid UserId string TokenHash DateTime ExpiresAt DateTime RevokedAt Guid ReplacedByTokenId }
```

- `ProjectMember` has a composite key `(ProjectId, UserId)`; it drives all project authorization.
- **Soft delete + global query filters** (`AppDbContext`): projects and tasks set `IsDeleted`; members, comments and time logs of a deleted project/task are hidden automatically. Comments, time logs and memberships themselves are hard-deleted.
- `TaskItem.SetStatus()` owns the rule "entering Done sets `CompletedAt`, leaving clears it".
- Demoting a member to Viewer or removing them **unassigns their tasks** in that project.

### 4.6 Frontend data flow

```
main.tsx → AuthProvider (AuthContext) → App routes
   /login, /register                      (public)
   RequireAuth → Layout
      /projects            ProjectsPage   → projectsApi.list/create
      /projects/:id        ProjectPage    → projectsApi, tasksApi, TaskList, TaskFormModal, TaskDetailModal
                                             (TaskDetailModal → commentsApi, timeLogsApi)
      /my-tasks            MyTasksPage    → tasksApi.mine
      /admin/users         RequireAdmin → AdminUsersPage → usersApi
```

- **State**: the session (tokens + user) lives in `api/session.ts` (localStorage + subscribers). Page data loads through `useAsync`; search input uses `useDebounced`.
- **Task filters live in the URL** (`tasks/taskQuery.ts`), so filtered views are shareable and survive reloads.
- **Permissions**: `lib/permissions.ts` mirrors the matrix using `myRole` from `ProjectDto` (the API already reports Owner for Admins). It only hides controls.
- **Errors**: non-2xx → `ApiError(status, errors[])`, shown with `errorMessages()`.

---

## 5. Tasks and milestones

### 5.1 Milestones (`specs/SETUP_PRO.md` §11)

| # | Milestone | Status |
|---|---|---|
| 1 | Skeleton: solution, EF Core + SQLite, Identity, JWT wiring, Swagger, `/health` | ✅ Done |
| 2 | Auth: register / login / logout / me, per-request session check (US-A1..A4) | ✅ Done |
| 3 | Global roles + Admin user management (US-B2), seed data | ✅ Done |
| 4 | Merge with TASKS.md: project roles + resource policies, refresh tokens, projects + membership, tasks with search/filter/sort, comments, time logs, `/api/me/tasks` | ✅ Done |
| 5 | React frontend (`web/`) with silent refresh and role-aware UI | ✅ Done |
| 6 | Hardening: coverage report (target ≥ 70% on Application + Api), README with curl examples | ⏳ **Open** |

### 5.2 Detailed task checklist

**Phase 1 — Scaffold**
- [x] `TaskTracker.slnx` with Domain / Application / Infrastructure / Api + test project
- [x] `AppDbContext` on SQLite, entities and enums, `InitialCreate` migration
- [x] Serilog console logging, Swagger with Bearer "Authorize", `/health`

**Phase 2 — Auth**
- [x] ASP.NET Identity user store (`ApplicationUser : IdentityUser<Guid>`), password ≥ 8, lockout 5 / 15 min
- [x] `JwtTokenService` (claims `sub`, `email`, `name`, `role`, hashed `security_stamp`, `jti`)
- [x] `POST /register`, `/login`, `/refresh`, `/logout`, `GET /me`
- [x] Refresh tokens: 64 random bytes, SHA-256 stored, rotation, reuse detection
- [x] `OnTokenValidated` per-request session check

**Phase 3 — Global roles and admin**
- [x] `Admin` / `User` roles, `AdminOnly` policy
- [x] `GET /api/users`, `PUT /{id}/role`, `/{id}/deactivate`, `/{id}/activate`
- [x] Last-active-Admin guard; audit log lines
- [x] Idempotent `DbInitializer` seed (Development)

**Phase 4 — Projects and membership**
- [x] Project CRUD (PATCH with `Optional<T>`, soft delete)
- [x] Member list / add by email / change role / remove / transfer ownership
- [x] Invariants → 409, unknown email → 404, transfer to non-member → 400
- [x] `ProjectRoleRequirement` + `ProjectRoleHandler`; `ProjectAccess` resource; Admin acts as Owner

**Phase 5 — Tasks**
- [x] Nested CRUD under `/api/projects/{projectId}/tasks`
- [x] Assignee rules (400 / 422); `CompletedAt` handling
- [x] Search (escaped `LIKE`), multi-value status/priority, `assigneeId|none`, due range, sorting, paging
- [x] `ProjectContributor` vs `ProjectOwner` (delete) policies

**Phase 6 — Comments and time logs**
- [x] Nested CRUD for comments and time logs, newest first, paged
- [x] `AuthorOrProjectOwnerRequirement` + handler over `AuthoredResource`
- [x] Time log always attributed to the caller

**Phase 7 — My tasks**
- [x] `GET /api/me/tasks` scoped to current memberships, with `projectName`

**Phase 8 — Frontend**
- [x] Vite + React 18 + TS + React Router 6 + Axios
- [x] Login/register, silent single-flight refresh, logout
- [x] Projects list (search, sort), project page (tasks + members), task detail (comments, time logs)
- [x] My tasks, Admin users page, role-aware controls, URL-based task filters
- [x] Vitest unit tests for client and logic

**Phase 9 — Hardening (open)**
- [ ] Coverage report, target ≥ 70% on Application + Api
- [ ] README with curl examples (current `README.md` is a copy of `PROJECT_BRIEF.md`)

### 5.3 Acceptance scenarios (TASKS.md §10) — all automated

| # | Scenario | Expected | Test |
|---|---|---|---|
| 1 | Anonymous `GET /api/projects` | 401 | S01 ✅ |
| 2 | Alice creates project | 201, Owner | S02 ✅ |
| 3 | Alice adds Bob (Member), Carol (Viewer) | 201 | S03 ✅ |
| 4 | Dave `GET /api/projects/{id}` | 404 | S04 ✅ |
| 5 | Carol `POST …/tasks` | 403 | S05 ✅ |
| 6 | Bob `POST …/tasks` | 201 | S06 ✅ |
| 7 | Bob PATCH status Done | 200, `completedAt` set | S07 ✅ |
| 8 | Bob `DELETE` task | 403 | S08 ✅ |
| 9 | Alice `DELETE` task | 204 | S09 ✅ |
| 10 | Carol `POST …/comments` | 403 | S10 ✅ |
| 11 | Bob creates and edits own comment | 201 → 200 | S11 ✅ |
| 12 | Bob edits Alice's comment | 403 | S12 ✅ |
| 13 | Alice edits Bob's comment | 200 | S13 ✅ |
| 14 | Bob edits own time log | 200 | S14 ✅ |
| 15 | Alice edits Bob's time log | 200 | S15 ✅ |
| 16 | `?search=login&status=Todo` | only matches | S16 ✅ |
| 17 | Alice removes herself as sole Owner | 409 | S17 ✅ |
| 18 | Transfer to Bob; Alice deletes task | 200; then 403 | S18 ✅ |
| 19 | Bob `GET /api/me/tasks` | only Bob's, with `projectName` | S19 ✅ |
| 20 | Expired token → refresh → works | 200 | S20 ✅ |

---

## 6. Implemented project (as built)

### 6.1 Tech stack

| Layer | Choice |
|---|---|
| Runtime / API | .NET 10, ASP.NET Core Web API (controllers) |
| Auth | ASP.NET Core Identity + JWT Bearer + rotating refresh tokens |
| Data | EF Core 10 + SQLite (`app.db`) |
| Validation | FluentValidation with auto-validation |
| Logging | Serilog (console) |
| Docs | Swashbuckle Swagger with Bearer auth |
| Tests | xUnit + `WebApplicationFactory` + FluentAssertions; Vitest for the SPA |
| Frontend | React 18.3, Vite 5, TypeScript 5.6, React Router 6, Axios, plain CSS (light/dark) |

### 6.2 Solution layout

```
TaskTracker/
├── TaskTracker.slnx
├── specs/                         SETUP_PRO.md (source of truth), TASKS.md, 001-task-tracker-baseline/spec.md
├── src/
│   ├── TaskTracker.Domain/
│   │   ├── Entities/              ApplicationUser, Project (+ProjectMember), TaskItem, Comment (+TimeLog, RefreshToken)
│   │   ├── Enums/TaskEnums.cs     TaskStatus, TaskPriority, ProjectRole
│   │   └── Roles.cs               Admin / User
│   ├── TaskTracker.Application/
│   │   ├── Auth/                  DTOs, validators, IAuthService
│   │   ├── Projects/ Tasks/ Activity/ Users/   contracts: DTOs, queries, validators, service interfaces
│   │   └── Common/                ApiResponse, ServiceResult, Optional<T>, Paging, Access (ProjectAccess, CurrentUser)
│   ├── TaskTracker.Infrastructure/
│   │   ├── Persistence/           AppDbContext (query filters), DbInitializer (seed), Migrations/
│   │   ├── Auth/                  AuthService, JwtTokenService, JwtOptions
│   │   ├── Projects/ Tasks/ Activity/ Users/   service implementations
│   │   ├── Common/QueryExtensions.cs           paging, escaped LIKE search
│   │   └── DependencyInjection.cs              AddInfrastructure()
│   └── TaskTracker.Api/
│       ├── Program.cs             pipeline, JWT events, policies, JSON, Swagger, exception handler
│       ├── Auth/Policies.cs       policy names, requirements, handlers
│       ├── Controllers/           Auth, Users, Projects, Tasks (+Me), Activity (Comments, TimeLogs), ApiControllerBase
│       └── Swagger/OptionalSchemas.cs
├── tests/TaskTracker.Api.Tests/   integration tests (see §7)
└── web/
    └── src/
        ├── api/                   client.ts (axios + refresh), endpoints.ts, session.ts, types.ts
        ├── auth/                  AuthContext, AuthPages (Login, Register, RequireAuth, RequireAdmin)
        ├── pages/                 ProjectsPage, ProjectPage, MyTasksPage, AdminUsersPage
        ├── tasks/                 TaskList, TaskFormModal, TaskDetailModal, taskQuery
        ├── components/            Layout, ui
        ├── lib/                   hooks, permissions
        └── __tests__/             client.test.ts, logic.test.ts
```

### 6.3 API surface

All under `/api`; Bearer token required except register/login/refresh/forgot-password/reset-password. Every response uses the envelope
`{ "success": bool, "data": ..., "errors": [] }`. Lists return `data = { items, page, pageSize, totalCount }`.

| Area | Method & route | Policy |
|---|---|---|
| Auth | `POST /auth/register` · `POST /auth/login` · `POST /auth/refresh` | anonymous |
| | `POST /auth/forgot-password` (always 202) · `POST /auth/reset-password` (204) | anonymous, rate-limited per IP |
| | `POST /auth/logout` · `GET /auth/me` | authenticated |
| Users | `GET /users` · `PUT /users/{id}/role` · `PUT /users/{id}/deactivate` · `PUT /users/{id}/activate` | AdminOnly |
| Projects | `GET /projects` · `POST /projects` | authenticated |
| | `GET /projects/{id}` · `GET /projects/{id}/members` | ProjectMember |
| | `PATCH` / `DELETE /projects/{id}` · `POST /projects/{id}/members` · `PATCH` / `DELETE /projects/{id}/members/{userId}` · `POST /projects/{id}/transfer-ownership` | ProjectOwner |
| Tasks | `GET /projects/{id}/tasks` · `GET …/tasks/{taskId}` | ProjectMember |
| | `POST …/tasks` · `PATCH …/tasks/{taskId}` | ProjectContributor |
| | `DELETE …/tasks/{taskId}` | ProjectOwner |
| My tasks | `GET /me/tasks` | authenticated |
| Comments | `GET` / `POST …/tasks/{taskId}/comments` | Member / Contributor |
| | `PATCH` / `DELETE …/comments/{commentId}` | CommentAuthorOrProjectOwner |
| Time logs | `GET` / `POST …/tasks/{taskId}/timelogs` | Member / Contributor |
| | `PATCH` / `DELETE …/timelogs/{logId}` | TimeLogAuthorOrProjectOwner |
| Health | `GET /health` | anonymous |

### 6.4 Key implementation patterns

| Pattern | Where | Why |
|---|---|---|
| `{ success, data, errors }` envelope | `Application/Common/ApiResponse.cs`, used by controllers, JWT challenge/forbidden events, exception handler | One response shape for the SPA |
| `ServiceResult<T>` → HTTP mapping | `ServiceResult.cs`, `ApiControllerBase.FromResult` | Services stay HTTP-agnostic; controllers translate status |
| Resource-based authorization | `ApiControllerBase.AuthorizeProjectAsync` + `Policies.cs` | 404 for non-members, 403 for low role, Admin override |
| `Optional<T>` for PATCH | `Application/Common/Optional.cs` + `Swagger/OptionalSchemas.cs` | Distinguishes "field absent" from "field set to null" |
| Soft delete via global query filters | `AppDbContext` | Deleted projects/tasks and their children disappear from every query |
| Escaped `LIKE` search | `Infrastructure/Common/QueryExtensions.cs` | `%`, `_`, `\` matched literally, no SQL concatenation |
| `TimeProvider` injection | services | Deterministic timestamps in tests |
| Hashed security stamp in JWT | `JwtTokenService`, `AuthService.IsSessionValidAsync` | Instant revocation without leaking the raw stamp |
| Audit log lines | `AuthService`, `ProjectService`, `UserAdminService`, `CommentService`, `TimeLogService` | "Audit: …" entries in Serilog output |
| Single-flight refresh | `web/src/api/client.ts` | Concurrent 401s share one refresh call |
| Email off the request path | `Infrastructure/Email/` (`ChannelEmailQueue` → `EmailDispatcher` → `SmtpEmailSender`) | Services enqueue after the DB save; SMTP outages never fail an API call |
| Assignment notifications | `Infrastructure/Email/TaskAssignmentNotifier.cs`, called by `TaskService` and `ProjectService` | One place for the skip rules (self-change, deactivated recipient) |
| Hashed, single-use reset codes | `PasswordResetToken` + `AuthService.ForgotPasswordAsync` / `ResetPasswordAsync` | Same pattern as refresh tokens; newer code supersedes older ones |
| Redacted request `ToString()` | `Application/Auth/AuthDtos.cs` | Trace-level argument logging never shows passwords, tokens or addresses |

### 6.5 Validation and status codes

| Code | When |
|---|---|
| 200 / 201 / 204 | success (201 + `Location` on create; 204 on delete and logout) |
| 400 | validation errors, bad query (enum, sortBy, date range, paging), assignee not a member, transfer to non-member, last-Admin guard |
| 401 | missing/invalid/expired token, invalidated session, bad credentials, reused refresh token |
| 403 | member with too low a role; non-Admin on `/api/users` |
| 404 | resource missing **or** caller not a member; unknown email on add member |
| 409 | already a member, granting Owner directly, removing/demoting the Owner |
| 422 | assignee is a Viewer |
| 429 | too many forgot/reset-password requests from one IP |
| 500 | unhandled exception (generic message, logged) |

### 6.6 Email & password reset (spec 002)

Details: [`specs/002-email-notifications-password-reset/`](specs/002-email-notifications-password-reset/) — especially
[`contracts/auth-password-reset.md`](specs/002-email-notifications-password-reset/contracts/auth-password-reset.md) and
[`contracts/emails.md`](specs/002-email-notifications-password-reset/contracts/emails.md).

- **Forgot password**: `POST /api/auth/forgot-password { email }` always answers `202` with the same message. For an active
  account it emails `{App:FrontendBaseUrl}/auth/reset-password?token=…` (single use, 60 min, max 3 per account per 15 min;
  a new request cancels earlier links). `POST /api/auth/reset-password { token, newPassword }` → `204`, ends every
  session and clears any lockout.
- **Assignment emails**: the new assignee gets "You were assigned: …"; the previous assignee gets "You were removed
  from: …" — including one email per task when they are removed from the project or demoted to Viewer.
  Nobody is emailed about their own change, and deactivated accounts get nothing.

| Setting | Default (Development) | Purpose |
|---|---|---|
| `App:FrontendBaseUrl` | `http://localhost:3000` (Next.js frontend) | Base of every link in emails (required, validated at startup) |
| `Email:Enabled` | `true` | `false` → emails are only logged (kind + user id), never sent |
| `Email:Delivery` | `PickupDirectory` | `PickupDirectory` writes `.eml` files (dev, no server needed); `Smtp` sends to Host/Port |
| `Email:PickupDirectory` | `App_Data/emails` | Folder for `.eml` files, relative to the API content root (git-ignored) |
| `Email:Host` / `Port` / `UseStartTls` | `localhost` / `1025` / `false` | SMTP server when `Delivery` = `Smtp` (Mailpit or a real provider); unreachable server → startup warning |
| `Email:Username` / `Password` | — | Use user-secrets or environment variables; never commit |
| `Email:FromAddress` / `FromName` | `no-reply@tasktracker.local` / `TaskTracker` | Sender |
| `PasswordReset:TokenLifetimeMinutes` | `60` | Reset link lifetime |
| `PasswordReset:MaxRequestsPerWindow` / `WindowMinutes` | `3` / `15` | Per-account email limit |
| `RateLimiting:PasswordResetPermitPerMinute` | `10` | Per-IP limit on both reset endpoints (`429` when exceeded) |

Queued emails live in memory: anything not yet sent is lost if the API restarts (accepted POC trade-off).

---

## 7. Testing

### API integration tests (`tests/TaskTracker.Api.Tests`) — 87 tests

Each test class gets a private in-memory SQLite database (`TaskTrackerWebAppFactory`), migrated and seeded. Helpers: `LoginAsync(email)`, `AuthenticateAs…()`, `CreateProjectWithCastAsync()`.

| File | Tests | Covers |
|---|---:|---|
| `Acceptance/TasksMdAcceptanceTests.cs` | 20 | TASKS.md §10 scenarios S01–S20 |
| `Projects/ProjectAndMembershipTests.cs` | 12 | project CRUD, membership invariants, scoping |
| `Tasks/TaskTests.cs` | 10 | task CRUD, assignee rules, search/filter/sort, validation |
| `Users/US_B2_UserManagementTests.cs` | 9 | admin list, role change, activate/deactivate |
| `Auth/RefreshTokenTests.cs` | 6 | rotation, reuse detection, expiry |
| `Auth/US_A4_ProtectedRoutesTests.cs` | 6 | 401 cases, no secrets in responses |
| `Activity/CommentAndTimeLogTests.cs` | 5 | comments and time logs, author/Owner rules |
| `Auth/US_A1_RegisterTests.cs` | 4 | registration |
| `Auth/US_A2_LoginTests.cs` | 4 | login, lockout, disabled account |
| `Users/US_B2_LastAdminGuardTests.cs` | 4 | last active Admin protection |
| `Auth/US_A3_LogoutTests.cs` | 3 | logout kills all sessions |
| `Seeding/SeedDataTests.cs` | 3 | demo data shape |
| `HealthTests.cs` | 1 | `/health` |

### SPA unit tests (`web/src/__tests__`) — 20 tests

| File | Covers |
|---|---|
| `client.test.ts` | token attach, refresh-and-retry, single-flight, envelope unwrap, `toQuery` |
| `logic.test.ts` | permissions, task query parsing, helpers |

---

## 8. How to run

```bash
dotnet run --project src/TaskTracker.Api --launch-profile http   # API + Swagger: http://localhost:5050/swagger
cd web && npm install && npm run dev                            # SPA: http://localhost:5173
dotnet test                                                     # API integration tests
cd web && npm test                                              # SPA unit tests
```

Sign in with `alice@example.com` / `Passw0rd!`. The Vite dev server proxies `/api` to `:5050` (override with `VITE_API_TARGET` in `web/.env.local`), so no CORS setup is needed.

---

## 9. Deviations from the original TASKS.md

| TASKS.md | As built | Why |
|---|---|---|
| No global roles | Global `Admin` / `User`; Admin acts as Owner everywhere | Keeps US-B2 |
| RFC 7807 `ProblemDetails` | `{ success, data, errors }` envelope, same status codes | Chosen convention |
| DataAnnotations | FluentValidation | Chosen convention |
| Single API project | 4-project layered solution | Existing structure |
| Hard delete with cascade | Soft delete for projects/tasks; children hidden by query filters | SETUP_PRO rule; same API behavior |
| Login returns `{ accessToken, refreshToken, expiresIn }` | `{ accessToken, expiresAtUtc, refreshToken, refreshTokenExpiresAtUtc, user }` | Superset |
| Logout revokes one refresh token | Revokes all + rotates stamp | Logout must kill access tokens too |
| Refresh token stored plain | SHA-256 hash with reuse detection | Safer |
| Seed alice/bob/carol/dave | Same + `admin@example.com` | Needed for US-B2 |

**Out of scope:** password reset, SSO/OAuth, multi-tenancy, attachments, activity feed, notifications, real-time, recycle bin, reporting, mobile, i18n, Docker/K8s, CI/CD, change password (US-A5).
