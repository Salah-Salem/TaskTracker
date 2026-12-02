---

description: "Task list for Task Assignment Emails & Forgot Password"
---

# Tasks: Task Assignment Emails & Forgot Password

**Input**: Design documents from `specs/002-email-notifications-password-reset/`

**Prerequisites**: plan.md, spec.md, research.md, data-model.md, contracts/auth-password-reset.md, contracts/emails.md, quickstart.md

**Tests**: Included. plan.md names four integration test classes, and the spec's success criteria (SC-003 to SC-008) are verified "across the automated test suite". Tests follow the existing `WebApplicationFactory` pattern in `tests/TaskTracker.Api.Tests/`.

**Organization**: Tasks are grouped by user story so each story can be implemented and tested on its own.

## Format: `[ID] [P?] [Story] Description`

- **[P]**: Can run in parallel (different files, no dependencies on incomplete tasks)
- **[Story]**: US1 = Forgot password (P1), US2 = Assignment email (P2), US3 = Removal email (P2)

## Path Conventions

Existing clean-architecture layout: `src/TaskTracker.{Domain,Application,Infrastructure,Api}/` and `tests/TaskTracker.Api.Tests/`.

---

## Phase 1: Setup (Shared Infrastructure)

**Purpose**: Dependencies and configuration that every story uses.

- [X] T001 Add the MailKit 4.x package reference (latest stable) to `src/TaskTracker.Infrastructure/TaskTracker.Infrastructure.csproj` and run `dotnet restore` (research.md R1)
- [X] T002 [P] Add the `App`, `Email` (Mailpit: `localhost:1025`, no TLS), `PasswordReset` and `RateLimiting` sections with the defaults from `contracts/emails.md` § Configuration to `src/TaskTracker.Api/appsettings.Development.json`. Do not put SMTP credentials in any committed file.
- [X] T003 [P] Add a "Local email (Mailpit)" note to `README.md`: the `docker run` command from `quickstart.md` § Prerequisites and the inbox URL `http://localhost:8025`.

---

## Phase 2: Foundational (Blocking Prerequisites)

**Purpose**: The email pipeline (queue → dispatcher → sender) and test harness that all three stories depend on.

**⚠️ CRITICAL**: No user story work can begin until this phase is complete.

- [X] T004 [P] Create `EmailKind` enum (`PasswordReset`, `TaskAssigned`, `TaskUnassigned`) and the `EmailMessage` record in `src/TaskTracker.Application/Email/EmailMessage.cs`. Fields are defined in data-model.md `EmailMessage.Kind`, `EmailMessage.RecipientUserId`, `EmailMessage.ToAddress`, `EmailMessage.ToName`, `EmailMessage.Subject`, `EmailMessage.TextBody`, `EmailMessage.HtmlBody`. Override `ToString()` so it never includes `ToAddress`, `TextBody` or `HtmlBody`.
- [X] T005 [P] Create the `IEmailQueue` interface with a non-blocking `bool TryEnqueue(EmailMessage message)` in `src/TaskTracker.Application/Email/IEmailQueue.cs`.
- [X] T006 [P] Create options classes in `src/TaskTracker.Infrastructure/Email/EmailOptions.cs`:
  - `AppOptions` (section `App`: `FrontendBaseUrl`)
  - `EmailOptions` (section `Email`: `Enabled`, `Host`, `Port`, `UseStartTls`, `Username`, `Password`, `FromAddress`, `FromName`)

  Validation follows `contracts/emails.md` § Startup validation: `FrontendBaseUrl` must be an absolute http(s) URL, trailing slash trimmed; when `Enabled`, `Host`, `Port` and `FromAddress` are required.
- [X] T007 [P] Create the internal `IEmailSender` interface (`Task SendAsync(EmailMessage, CancellationToken)`) in `src/TaskTracker.Infrastructure/Email/IEmailSender.cs`.
- [X] T008 Implement `SmtpEmailSender : IEmailSender` with MailKit in `src/TaskTracker.Infrastructure/Email/SmtpEmailSender.cs`. Build a `MimeMessage` with text and HTML parts from `EmailMessage`, with `From` = `FromName <FromAddress>`. Connect with `SecureSocketOptions.StartTls` when `UseStartTls`, otherwise `None`. Authenticate only when `Username` is set. Depends on T001, T004, T006, T007.
- [X] T009 [P] Implement `LoggingEmailSender : IEmailSender` in `src/TaskTracker.Infrastructure/Email/LoggingEmailSender.cs`, used when `Email:Enabled` is false. It logs only `Kind` and `RecipientUserId`, per data-model.md `EmailMessage.TextBody` and `EmailMessage.HtmlBody` (never logged) and `EmailMessage.ToAddress`.
- [X] T010 Implement `ChannelEmailQueue : IEmailQueue` in `src/TaskTracker.Infrastructure/Email/ChannelEmailQueue.cs`. Use a bounded `Channel<EmailMessage>` with capacity 1,000 and `BoundedChannelFullMode.DropWrite`. Log a warning (kind and user id only) when a write is dropped. Expose a `ChannelReader` for the dispatcher (research.md R3).
- [X] T011 Implement `EmailDispatcher : BackgroundService` in `src/TaskTracker.Infrastructure/Email/EmailDispatcher.cs`.
  - Read from `ChannelEmailQueue`, and resolve `IEmailSender` from a new DI scope per message.
  - Make up to 3 attempts with delays of 2 s and 10 s between them (30 s cap). Delays come from an injectable `TimeProvider` or options so tests run fast.
  - Log `Email {Kind} to user {RecipientUserId} sent` or `failed after {Attempts} attempts`, with the exception type only.
  - Never let an exception escape the loop.
- [X] T012 Register everything in `src/TaskTracker.Infrastructure/DependencyInjection.cs`:
  - `AppOptions` and `EmailOptions` with `.ValidateOnStart()`
  - `ChannelEmailQueue` as singleton, exposed as `IEmailQueue`
  - `EmailDispatcher` via `AddHostedService`
  - `IEmailSender` → `SmtpEmailSender` or `LoggingEmailSender`, depending on `Email:Enabled`
- [X] T013 [P] Create `CapturingEmailSender : IEmailSender` in `tests/TaskTracker.Api.Tests/Infrastructure/CapturingEmailSender.cs`. It needs:
  - a thread-safe list of sent messages
  - `Task<EmailMessage> WaitForAsync(Func<EmailMessage,bool> match, TimeSpan? timeout = 5s)`
  - `Task AssertNoneAsync(Func<EmailMessage,bool> match, TimeSpan? wait = 500ms)`
  - `Clear()`
  - a `ThrowOnSend` switch that makes sends fail
- [X] T014 Update `tests/TaskTracker.Api.Tests/Infrastructure/TaskTrackerWebAppFactory.cs`:
  - Replace `IEmailSender` with a singleton `CapturingEmailSender`, exposed as a `Emails` property.
  - Set `App:FrontendBaseUrl` = `http://frontend.test` and `Email:Enabled` = `true`.
  - Set `RateLimiting:PasswordResetPermitPerMinute` = `1000` so suites are not throttled.
  - Set dispatcher retry delays to near zero.

  Depends on T012, T013.
- [X] T015 Run `dotnet build` and `dotnet test`, and confirm all existing baseline tests still pass with the dispatcher hosted.

**Checkpoint**: The email pipeline works end to end with no behavior change yet. User stories can start.

---

## Phase 3: User Story 1 - Reset a forgotten password by email (Priority: P1) 🎯 MVP

**Goal**: Anonymous `forgot-password` and `reset-password` endpoints. Single-use, 60-minute, superseding codes; generic responses; per-account and per-IP limits. A completed reset ends all sessions and clears lockout.

**Independent Test**: `quickstart.md` manual scenarios 1–7, plus `PasswordResetTests` passing.

### Tests for User Story 1 ⚠️

> Write these first and confirm they fail before implementing.

- [X] T016 [P] [US1] Write `PasswordResetTests` in `tests/TaskTracker.Api.Tests/Auth/PasswordResetTests.cs`, covering spec US1 acceptance scenarios 1–7 and the contract in `contracts/auth-password-reset.md`:
  - A request for an active user (mixed-case email) returns `202` with the generic message, and one `PasswordReset` email to bob has a `http://frontend.test/reset-password?token=` link (extract the token from it).
  - Unknown and deactivated emails return a byte-identical `202` body and send no email.
  - A valid reset returns `204`. The old access token gets `401` on `/api/auth/me`, the old refresh token gets `401` on `/refresh`, the new password logs in and the old one fails.
  - The same token used twice returns `400 "Invalid or expired reset link"`.
  - The first of two issued tokens returns `400` (superseded); the second works.
  - A short new password returns `400` and the token still works afterwards.
  - An expired token returns `400`. Use a factory override of `PasswordReset:TokenLifetimeMinutes` or `TimeProvider`.
  - A locked-out user (5 bad logins) can sign in right after a reset.
  - A 4th request within 15 minutes returns `202` but sends no 4th email.
  - Missing or malformed email returns `400`.
- [X] T017 [P] [US1] Write `PasswordResetRateLimitTests` in `tests/TaskTracker.Api.Tests/Auth/PasswordResetRateLimitTests.cs`. Use its own factory subclass with `RateLimiting:PasswordResetPermitPerMinute` = `2`: the third `forgot-password` request in the window returns `429` with the envelope `{ success:false, errors:["Too many requests. Try again later."] }` (research.md R5).

### Implementation for User Story 1

- [X] T018 [P] [US1] Create the `PasswordResetToken` entity in `src/TaskTracker.Domain/Entities/PasswordResetToken.cs`, as defined by data-model.md `PasswordResetToken.Id`, `PasswordResetToken.UserId`, `PasswordResetToken.TokenHash`, `PasswordResetToken.CreatedAt`, `PasswordResetToken.ExpiresAt`, `PasswordResetToken.UsedAt`, `PasswordResetToken.RevokedAt`. Include a navigation `User` and an `IsUsable(DateTime utcNow)` helper implementing data-model.md "Valid code" (without the user-active part, which the service checks).
- [X] T019 [US1] Configure the entity in `src/TaskTracker.Infrastructure/Persistence/AppDbContext.cs`:
  - Add a `DbSet<PasswordResetToken> PasswordResetTokens`.
  - Key, max length 64 and unique index per data-model.md `PasswordResetToken.TokenHash`.
  - Non-unique index on (`UserId`, `CreatedAt`) per data-model.md § Indexes.
  - Cascade-delete FK per data-model.md `PasswordResetToken.UserId`.

  Depends on T018.
- [X] T020 [US1] Generate the EF migration `AddPasswordResetTokens` in `src/TaskTracker.Infrastructure/Persistence/Migrations/` with `dotnet ef migrations add AddPasswordResetTokens --project src/TaskTracker.Infrastructure --startup-project src/TaskTracker.Api`. Review that it creates only the `PasswordResetTokens` table and its indexes. Depends on T019.
- [X] T021 [P] [US1] Create `PasswordResetOptions` (section `PasswordReset`: `TokenLifetimeMinutes` = 60, `MaxRequestsPerWindow` = 3, `WindowMinutes` = 15, all > 0) in `src/TaskTracker.Infrastructure/Auth/PasswordResetOptions.cs`, and register it with `ValidateOnStart()` in `src/TaskTracker.Infrastructure/DependencyInjection.cs`.
- [X] T022 [P] [US1] Add the `ForgotPasswordRequest(string Email)`, `ResetPasswordRequest(string Token, string NewPassword)` and `ForgotPasswordResponse(string Message)` records to `src/TaskTracker.Application/Auth/AuthDtos.cs`. Add `ForgotPasswordAsync` and `ResetPasswordAsync` to `src/TaskTracker.Application/Auth/IAuthService.cs`. The forgot method returns `ServiceResult<ForgotPasswordResponse>`; the reset method returns `ServiceResult<bool>`.
- [X] T023 [P] [US1] Add `ForgotPasswordRequestValidator` and `ResetPasswordRequestValidator` to `src/TaskTracker.Application/Auth/AuthValidators.cs`, following `contracts/auth-password-reset.md`:
  - email: NotEmpty, EmailAddress, max 256
  - token: NotEmpty, max 128
  - newPassword: NotEmpty, 8–128, the same as `RegisterRequestValidator`
- [X] T024 [US1] Add the `PasswordReset` template to a new `src/TaskTracker.Infrastructure/Email/EmailTemplates.cs`, following `contracts/emails.md` § PasswordReset:
  - subject `Reset your TaskTracker password`
  - display name, link `{FrontendBaseUrl}/reset-password?token={Uri.EscapeDataString(code)}`, the 60-minute single-use line and the "ignore" line
  - HTML-encode all interpolated values with `HtmlEncoder.Default` (research.md R9)
  - strip CR/LF from the subject per data-model.md `EmailMessage.Subject`
- [X] T025 [US1] Implement `ForgotPasswordAsync` in `src/TaskTracker.Infrastructure/Auth/AuthService.cs` (research.md R4–R6).
  - Inject `IEmailQueue`, `IOptions<PasswordResetOptions>` and `IOptions<AppOptions>`.
  - Find the user by normalized email. If the user is missing or inactive, return the generic `ForgotPasswordResponse` right away.
  - Count the user's rows with `CreatedAt > now − WindowMinutes` (data-model.md § Rate-limit rule). If the count is ≥ `MaxRequestsPerWindow`, return the generic response.
  - Otherwise, with `ExecuteUpdateAsync`, set `RevokedAt = now` on the user's rows where `UsedAt == null && RevokedAt == null`, per data-model.md `PasswordResetToken.RevokedAt`.
  - Generate 32 random bytes as a base64url code and insert a row with `TokenHash = TokenHasher.Hash(code)` and `ExpiresAt = now + TokenLifetimeMinutes` (data-model.md `PasswordResetToken.TokenHash`, `PasswordResetToken.ExpiresAt`), then `SaveChangesAsync`.
  - After saving, enqueue the `PasswordReset` email and log `Audit: password reset requested for user {UserId}`.
  - Never log the code or the email address.
  - Always return the generic message constant `ResetRequestedMessage`.

  Depends on T019–T024.
- [X] T026 [US1] Implement `ResetPasswordAsync` in `src/TaskTracker.Infrastructure/Auth/AuthService.cs` (research.md R7).
  - Look up the row by `TokenHash.Hash(req.Token)`. If it is missing, not `IsUsable(now)` (data-model.md `PasswordResetToken.UsedAt`, `PasswordResetToken.RevokedAt`, `PasswordResetToken.ExpiresAt`), or the user is inactive, return `BadRequest(InvalidResetLink = "Invalid or expired reset link")`.
  - Otherwise, inside a transaction:
    1. Run `users.ResetPasswordAsync(user, await users.GeneratePasswordResetTokenAsync(user), req.NewPassword)`. On Identity errors, return `BadRequest` with their descriptions and leave the code unused.
    2. Call `RevokeAllRefreshTokensAsync`.
    3. Call `SetLockoutEndDateAsync(user, null)` and `ResetAccessFailedCountAsync(user)`.
    4. Set `UsedAt = now`.
    5. Commit.
  - Log `Audit: password reset completed for user {UserId}`.

  Depends on T025.
- [X] T027 [US1] Configure the rate limiter in `src/TaskTracker.Api/Program.cs` (research.md R5):
  - `AddRateLimiter` with fixed-window policy `password-reset`, partitioned by `RemoteIpAddress` (falling back to `"unknown"`), with permit limit `RateLimiting:PasswordResetPermitPerMinute` (default 10) per 1-minute window.
  - `RejectionStatusCode = 429`, and an `OnRejected` that writes `ApiResponse.Fail("Too many requests. Try again later.")`.
  - Add `app.UseRateLimiter()` after `UseRouting`/before `MapControllers`.
- [X] T028 [US1] Add the endpoints to `src/TaskTracker.Api/Controllers/AuthController.cs`, following `contracts/auth-password-reset.md`. Both are `[AllowAnonymous]` and `[EnableRateLimiting("password-reset")]`, with `ProducesResponseType` attributes.
  - `POST forgot-password` returns `StatusCode(202, ApiResponse.Ok(result.Data))`.
  - `POST reset-password` returns `NoContent()` on success, otherwise `FromResult(result)`.

  Depends on T026, T027.
- [X] T029 [US1] Run `dotnet test tests/TaskTracker.Api.Tests` for `PasswordResetTests` and `PasswordResetRateLimitTests` until green. Confirm no baseline test regressed.

**Checkpoint**: Forgot password works end to end. This is the MVP and can ship on its own.

---

## Phase 4: User Story 2 - Get an email when I am assigned to a task (Priority: P2)

**Goal**: The new assignee gets one `TaskAssigned` email when a task is created with an assignee or its assignee changes. No email for self-assignment, unchanged assignee, rejected requests, or inactive recipients.

**Independent Test**: `quickstart.md` manual scenarios 8 and 10, plus the US2 cases in `TaskAssignmentEmailTests`.

### Tests for User Story 2 ⚠️

- [X] T030 [P] [US2] Write the assignment cases in `tests/TaskTracker.Api.Tests/Notifications/TaskAssignmentEmailTests.cs`, covering spec US2 scenarios 1–6:
  - Alice creates a task assigned to bob: one `TaskAssigned` email to bob. Its body contains the task title, "Website Redesign", alice's display name, the priority, the due date, and the link `http://frontend.test/projects/{pid}/tasks/{tid}`.
  - Alice patches an unassigned task to bob: one email.
  - A title-only patch, or a patch with the same assignee: no email.
  - Alice assigns herself: no email.
  - Assigning a Viewer (422) or a non-member (400): no email.
  - An admin deactivates bob, then a task is assigned to bob: no email. Set this up before deactivation, or assign through the DB if the API blocks it.
  - A task title containing `<script>` appears HTML-encoded in `HtmlBody`.

### Implementation for User Story 2

- [X] T031 [P] [US2] Add the `TaskAssigned` template to `src/TaskTracker.Infrastructure/Email/EmailTemplates.cs`, following `contracts/emails.md` § TaskAssigned:
  - subject `You were assigned: {title truncated to 100}`
  - body with title, project name, actor name, priority, due date or "No due date", and link `{FrontendBaseUrl}/projects/{projectId}/tasks/{taskId}`
  - every user-supplied value HTML-encoded per data-model.md `EmailMessage.HtmlBody`
- [X] T032 [US2] Create `ITaskAssignmentNotifier` and `TaskAssignmentNotifier` in `src/TaskTracker.Infrastructure/Email/TaskAssignmentNotifier.cs` (research.md R8).
  - Method `Task NotifyAssignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId)`.
  - Apply the skip rules first: recipient == actor → return.
  - Load in one query the task (title, priority, due date, project id and name), the recipient (email, display name, `IsActive`) and the actor's display name. If the recipient is inactive, return.
  - Build the message with `EmailTemplates` and call `IEmailQueue.TryEnqueue`.

  Register it as scoped in `src/TaskTracker.Infrastructure/DependencyInjection.cs`. Depends on T031.
- [X] T033 [US2] Update `src/TaskTracker.Infrastructure/Tasks/TaskService.cs`. Inject `ITaskAssignmentNotifier`.
  - In `CreateAsync`, after `SaveChangesAsync`, call `NotifyAssignedAsync` when `task.AssigneeId` is set.
  - In `UpdateAsync`, capture `var oldAssigneeId = task.AssigneeId` before the patch. After `SaveChangesAsync`, when `req.AssigneeId.IsSet && oldAssigneeId != task.AssigneeId && task.AssigneeId is { } newId`, call `NotifyAssignedAsync(task.Id, newId, user.Id)`.
  - Wrap the notifier call so a notifier exception is logged and never fails the request (FR-018).

  Depends on T032.
- [X] T034 [US2] Run `dotnet test tests/TaskTracker.Api.Tests` for `TaskAssignmentEmailTests` (assignment cases) and the existing `TaskTests` until green.

**Checkpoint**: Assignment emails work, and US1 is unaffected.

---

## Phase 5: User Story 3 - Get an email when I am removed from a task (Priority: P2)

**Goal**: The previous assignee gets a `TaskUnassigned` email when the assignee is cleared or replaced, or when they are removed from the project or demoted to Viewer (one email per affected task, with a reason line). No email for self-removal, inactive recipients, or task deletion.

**Independent Test**: `quickstart.md` manual scenarios 9 and 11, plus the US3 cases in `TaskAssignmentEmailTests` and `MembershipUnassignEmailTests`.

**Depends on**: `TaskAssignmentNotifier` from T032 (US2), which is extended here.

### Tests for User Story 3 ⚠️

- [X] T035 [P] [US3] Add the removal cases to `tests/TaskTracker.Api.Tests/Notifications/TaskAssignmentEmailTests.cs`, covering spec US3 scenarios 1–3:
  - Alice clears bob's assignee: one `TaskUnassigned` email to bob, naming the task, project and alice, with no reason line.
  - Alice reassigns bob → alice: bob gets an unassigned email, and alice gets nothing (self).
  - Alice reassigns bob → another Member: bob gets unassigned, the other Member gets assigned.
  - Bob clears his own assignment: no email to bob.
  - Deleting bob's task: no email.
- [X] T036 [P] [US3] Write `MembershipUnassignEmailTests` in `tests/TaskTracker.Api.Tests/Notifications/MembershipUnassignEmailTests.cs`, covering spec US3 scenario 4:
  - Assign 2 tasks to bob, then alice demotes bob to Viewer: exactly 2 `TaskUnassigned` emails, each with the "role in {project} changed" reason.
  - With bob holding 2 assignments, alice removes him from the project: 2 emails with the "removed from {project}" reason and **no** task link.
  - Removing a member who has no assignments: no email.

### Implementation for User Story 3

- [X] T037 [P] [US3] Add the `TaskUnassigned` template and an `UnassignReason` enum (`Manual`, `RoleChanged`, `RemovedFromProject`) to `src/TaskTracker.Infrastructure/Email/EmailTemplates.cs`, following `contracts/emails.md` § TaskUnassigned:
  - subject `You were removed from: {title truncated to 100}`
  - reason line only for `RoleChanged` or `RemovedFromProject`
  - task link only when the recipient is still an Owner or Member
  - HTML-encoded per data-model.md `EmailMessage.HtmlBody`
- [X] T038 [US3] Add `Task NotifyUnassignedAsync(Guid taskId, Guid recipientUserId, Guid actorUserId, UnassignReason reason)` to `src/TaskTracker.Infrastructure/Email/TaskAssignmentNotifier.cs`. It uses the same skip rules and single query as `NotifyAssignedAsync`, plus the recipient's current project role (to decide the link). Load the task with `IgnoreQueryFilters()` only to the extent needed: it must still exclude deleted tasks. Depends on T032, T037.
- [X] T039 [US3] Update `UpdateAsync` in `src/TaskTracker.Infrastructure/Tasks/TaskService.cs`: when `req.AssigneeId.IsSet && oldAssigneeId != task.AssigneeId && oldAssigneeId is { } oldId`, call `NotifyUnassignedAsync(task.Id, oldId, user.Id, UnassignReason.Manual)` after save, before the assigned call. Use the same exception guard as T033. Depends on T033, T038.
- [X] T040 [US3] Update `src/TaskTracker.Infrastructure/Projects/ProjectService.cs`:
  - Change `UnassignAsync` to first select the affected task ids (`ProjectId == projectId && AssigneeId == userId`), then run the existing `ExecuteUpdateAsync`, and return the id list.
  - In `ChangeMemberRoleAsync` (Viewer branch) and `RemoveMemberAsync`, keep the list. After `tx.CommitAsync()`, call `NotifyUnassignedAsync` per task id with `RoleChanged` or `RemovedFromProject` and `actor = user.Id`, with exceptions logged, never thrown.
  - Inject `ITaskAssignmentNotifier`.

  Depends on T038.
- [X] T041 [US3] Run `dotnet test tests/TaskTracker.Api.Tests` for `TaskAssignmentEmailTests`, `MembershipUnassignEmailTests` and the existing `ProjectAndMembershipTests` until green.

**Checkpoint**: All three stories work independently.

---

## Phase 6: Polish & Cross-Cutting Concerns

**Purpose**: Failure isolation, secret hygiene, documentation and end-to-end validation.

- [X] T042 [P] Write `EmailFailureIsolationTests` in `tests/TaskTracker.Api.Tests/Notifications/EmailFailureIsolationTests.cs`, covering SC-007 and SC-008.
  - With `CapturingEmailSender.ThrowOnSend = true`: creating an assigned task returns `201`, patching the assignee returns `200`, and `forgot-password` returns `202`.
  - With a test `ILoggerProvider` capturing all log output across a full reset flow: neither the reset token, the new password, nor the recipient email address appears in any log message.
- [X] T043 [P] Document the new endpoints and the `App`/`Email`/`PasswordReset`/`RateLimiting` settings in `PROJECT_DOCUMENTATION.md`. Link to `specs/002-email-notifications-password-reset/contracts/`.
- [X] T044 [P] Update `specs/001-task-tracker-baseline/spec.md` § Assumptions: replace "Password reset by email … notifications … are out of scope" with a note that password reset and task-assignment emails are delivered by spec 002.
- [X] T045 Run the full `dotnet test` suite, then walk through `quickstart.md` manual scenarios 1–13 against Mailpit and record any deviation.

---

## Phase 7: Align with the Next.js frontend (spec clarification 2026-12-02)

**Purpose**: The frontend is now the Next.js app at `http://localhost:3000`. Email links must match its routes (`contracts/auth-password-reset.md` § Frontend (Next.js) routes).

### Backend (this repository)

- [X] T046 Change the reset link to `{FrontendBaseUrl}/auth/reset-password?token={code}` and the task link to `{FrontendBaseUrl}/admin/projects/{projectId}?task={taskId}` in `src/TaskTracker.Infrastructure/Email/EmailTemplates.cs`, following `contracts/emails.md`.
- [X] T047 [P] Set `App:FrontendBaseUrl` to `http://localhost:3000` in `src/TaskTracker.Api/appsettings.Development.json`.
- [X] T048 Update the link assertions in `tests/TaskTracker.Api.Tests/Auth/PasswordResetTests.cs` (including `ExtractToken`) and `tests/TaskTracker.Api.Tests/Notifications/TaskAssignmentEmailTests.cs` to the new routes. Run `dotnet test tests/TaskTracker.Api.Tests`. Depends on T046.
- [X] T049 [P] Update the frontend references in `specs/SETUP_PRO.md` (stack table, milestone 5, run instructions) and the `App:FrontendBaseUrl` default in `PROJECT_DOCUMENTATION.md` § 6.6 to the Next.js app on port 3000.

### Frontend (`TaskTracker-Frontend` repository, paths relative to its root)

- [X] T050 [P] [US1] Add `forgotPassword(email)` and `resetPassword(token, newPassword)` to `authApi` in `src/lib/api/endpoints.ts`. Both are anonymous calls to `/auth/forgot-password` and `/auth/reset-password`.
- [X] T051 [US1] Create `src/app/auth/forgot-password/page.tsx`. It uses the same `DefaultAuthLayout` as sign-in, has an email form, always shows the returned generic message on `202`, and shows errors on `400`/`429`. Depends on T050.
- [X] T052 [US1] Create `src/app/auth/reset-password/page.tsx`.
  - Read `token` from `useSearchParams` inside `<Suspense>`.
  - Show an "invalid or expired" state with a link to `/auth/forgot-password` when the token is missing or the API returns `400 "Invalid or expired reset link"`.
  - Validate the new password (8–128 characters) with a confirmation field.
  - On `204`, clear any stored session and go to `/auth/sign-in?reset=1`.

  Depends on T050.
- [X] T053 [P] [US1] Add a "Forgot password?" link to `/auth/forgot-password` in `src/app/auth/sign-in/page.tsx`, and show a "Password changed, please sign in" notice when `?reset=1` is present.
- [X] T054 [P] [US1] Add `headers()` to `next.config.js` that sends `Referrer-Policy: no-referrer` for `/auth/reset-password`.
- [ ] T055 Run `quickstart.md` scenarios 14–15 end to end: API, Mailpit and `npm run dev` on port 3000. *(Scenario 15 verified 2026-12-02 over HTTP through the Next.js proxy: pages 200, `Referrer-Policy: no-referrer`, forgot → .eml → reset 204 → reuse 400 → new password signs in. Still to do: an in-browser click-through of both scenarios.)*

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup (Phase 1)**: none.
- **Foundational (Phase 2)**: after T001. Blocks every story.
- **US1 (Phase 3)**: after Phase 2. Independent of US2 and US3.
- **US2 (Phase 4)**: after Phase 2. Independent of US1.
- **US3 (Phase 5)**: after Phase 2 **and** T032/T033 from US2 (it extends the notifier and `UpdateAsync`).
- **Polish (Phase 6)**: after the stories you intend to ship.
- **Next.js alignment (Phase 7)**: backend tasks T046–T049 after Phase 6. Frontend tasks T050–T054 need only the backend endpoints from US1. T055 runs last.

### Within-story order

- **US1**: T016–T017 (tests, failing) → T018 → T019 → T020; T021–T024 run in parallel with T018–T020 → T025 → T026 → T027 → T028 → T029.
- **US2**: T030 (tests) → T031 → T032 → T033 → T034.
- **US3**: T035–T036 (tests) → T037 → T038 → T039 and T040 (different files, both after T038) → T041.

### Shared-file notes (why some tasks are not [P])

- `EmailTemplates.cs` is created in T024 (US1) and extended in T031 and T037. If US2 starts before US1, T031 creates the file instead.
- `DependencyInjection.cs` is touched by T012, T021 and T032. Do these one at a time.
- `TaskService.cs` is touched by T033 and then T039. `AuthService.cs` is touched by T025 and then T026.

---

## Parallel Example: Phase 2

```text
Task: "T004 EmailMessage + EmailKind in src/TaskTracker.Application/Email/EmailMessage.cs"
Task: "T005 IEmailQueue in src/TaskTracker.Application/Email/IEmailQueue.cs"
Task: "T006 AppOptions/EmailOptions in src/TaskTracker.Infrastructure/Email/EmailOptions.cs"
Task: "T007 IEmailSender in src/TaskTracker.Infrastructure/Email/IEmailSender.cs"
Task: "T013 CapturingEmailSender in tests/TaskTracker.Api.Tests/Infrastructure/CapturingEmailSender.cs"
```

## Parallel Example: User Story 1

```text
Task: "T016 PasswordResetTests in tests/TaskTracker.Api.Tests/Auth/PasswordResetTests.cs"
Task: "T017 PasswordResetRateLimitTests in tests/TaskTracker.Api.Tests/Auth/PasswordResetRateLimitTests.cs"
Task: "T018 PasswordResetToken entity in src/TaskTracker.Domain/Entities/PasswordResetToken.cs"
Task: "T021 PasswordResetOptions in src/TaskTracker.Infrastructure/Auth/PasswordResetOptions.cs"
Task: "T022 DTOs + IAuthService in src/TaskTracker.Application/Auth/"
Task: "T023 Validators in src/TaskTracker.Application/Auth/AuthValidators.cs"
```

## Parallel Example: User Stories 2 + 3 tests

```text
Task: "T030 assignment cases in tests/.../Notifications/TaskAssignmentEmailTests.cs"
Task: "T036 MembershipUnassignEmailTests in tests/.../Notifications/MembershipUnassignEmailTests.cs"
```

---

## Implementation Strategy

### MVP First (User Story 1 only)

1. Phase 1 (T001–T003) → Phase 2 (T004–T015).
2. Phase 3 (T016–T029): forgot password.
3. **Stop and validate**: quickstart scenarios 1–7. Ship.

### Incremental Delivery

1. Add US2 (T030–T034) → validate scenarios 8 and 10 → ship.
2. Add US3 (T035–T041) → validate scenarios 9 and 11 → ship.
3. Polish (T042–T045).

### Parallel Team Strategy

After Phase 2, developer A takes US1 while developer B takes US2 and then US3 (US3 extends B's notifier). Coordinate on `EmailTemplates.cs` and `DependencyInjection.cs`.

---

## Notes

- Commit after each task or logical group.
- Never log reset codes, passwords, email addresses or email bodies (FR-005, SC-008).
- Every email is enqueued only **after** the database save or commit succeeds (FR-017).
- Frontend pages for FR-012 (T050–T054) live in the Next.js `TaskTracker-Frontend` repository. See research.md R10 and `contracts/auth-password-reset.md`.
