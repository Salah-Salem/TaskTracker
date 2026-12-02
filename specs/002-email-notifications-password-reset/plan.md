# Implementation Plan: Task Assignment Emails & Forgot Password

**Branch**: `002-email-notifications-password-reset` | **Date**: 2026-12-02 | **Spec**: [spec.md](spec.md)

**Input**: Feature specification from `specs/002-email-notifications-password-reset/spec.md`

## Summary

This feature adds two capabilities to the existing ASP.NET Core TaskTracker API:

1. **Forgot password**: two anonymous endpoints, `POST /api/auth/forgot-password` and `POST /api/auth/reset-password`.
   - Reset codes are single-use and live 60 minutes. They are stored only as SHA-256 hashes in a new `PasswordResetToken` table, and a newer code supersedes older ones.
   - A completed reset rotates the security stamp, revokes all refresh tokens and clears any lockout.
   - Abuse is limited per account (3 per 15 minutes, silently) and per IP (built-in rate limiter).
2. **Assignment emails**: "assigned" and "removed" emails when a task's assignee changes, including one removal email per task when a member is removed from a project or demoted to Viewer.

All mail goes through an in-process queue (`Channel` plus a `BackgroundService` dispatcher), sent with MailKit over SMTP, and is enqueued only after the database commit. Email failures therefore never affect API responses. Development uses Mailpit; tests use an in-memory capturing sender.

## Technical Context

**Language/Version**: C# / .NET 10 (`net10.0`)

**Primary Dependencies**:

- Existing: ASP.NET Core 10, EF Core 10 (SQLite), ASP.NET Core Identity, FluentValidation 11, Serilog
- New: **MailKit 4.x**
- Built-in, no package needed: `System.Threading.Channels`, `Microsoft.AspNetCore.RateLimiting`

**Storage**: SQLite through EF Core. One new table (`PasswordResetTokens`) via migration `AddPasswordResetTokens`.

**Testing**: xUnit, FluentAssertions, `WebApplicationFactory` with in-memory SQLite. `IEmailSender` is replaced by `CapturingEmailSender` in `TaskTrackerWebAppFactory`.

**Target Platform**: Cross-platform ASP.NET Core service (Kestrel). Mailpit SMTP catcher in development.

**Project Type**: Web service (backend API). The frontend is a separate Next.js (App Router) application in `TaskTracker-Frontend` (`http://localhost:3000` in development), which proxies `/api/*` to this API through `next.config.js` rewrites.

**Performance Goals**:

- Reset and task endpoints add under 5 ms on the request path (enqueue only).
- Emails are handed to SMTP within 1 minute in 95% of cases (SC-002); normally within seconds.

**Constraints**:

- Codes and email bodies never reach logs or the database in plaintext.
- `forgot-password` responses are identical for every email.
- SMTP outages never fail an API call.

**Scale/Scope**: Proof of concept: tens of users, low email volume. Queue capacity is 1,000, and queued mail is lost on restart (accepted; see research R3).

## Constitution Check

*GATE: Must pass before Phase 0 research. Re-check after Phase 1 design.*

`.specify/memory/constitution.md` is still the unfilled template: no principles have been ratified, so there are no project-specific gates. Instead, the baseline's established conventions (from `specs/SETUP_PRO.md` and spec 001) are used as gates:

| Gate (baseline convention) | Pre-design | Post-design |
|---|---|---|
| Layering: Domain ← Application (contracts) ← Infrastructure (implementations) ← Api | ✅ | ✅ Entity in Domain; `IEmailQueue`, DTOs and validators in Application; MailKit, dispatcher and services in Infrastructure; endpoints in Api |
| Every outcome goes through `ServiceResult` → `ApiResponse` envelope; validation via FluentValidation | ✅ | ✅ New DTOs get validators; `429` uses the envelope |
| No secrets in responses or logs (FR-002/SC-008 of baseline) | ✅ | ✅ Codes hashed; bodies and addresses never logged |
| Generic auth failure messages; no account enumeration | ✅ | ✅ Single `202` message; single "invalid or expired link" message |
| Session invalidation via security stamp plus refresh-token revocation | ✅ | ✅ Reset reuses both |
| Integration tests through `WebApplicationFactory` for every acceptance scenario | ✅ | ✅ Four new test classes mapped to the spec scenarios |
| Proof-of-concept simplicity: no new infrastructure services in production | ✅ | ✅ Only MailKit is added; no broker, no job store |

**Result**: PASS. No violations; Complexity Tracking is not needed.

## Project Structure

### Documentation (this feature)

```text
specs/002-email-notifications-password-reset/
├── spec.md
├── plan.md                         # this file
├── research.md                     # Phase 0
├── data-model.md                   # Phase 1
├── quickstart.md                   # Phase 1
├── contracts/
│   ├── auth-password-reset.md      # Phase 1: endpoints + frontend routes
│   └── emails.md                   # Phase 1: email content + configuration
├── checklists/requirements.md
└── tasks.md                        # Phase 2 (/speckit-tasks; not created here)
```

### Source Code (repository root)

```text
src/
├── TaskTracker.Domain/Entities/
│   └── PasswordResetToken.cs                         # NEW
├── TaskTracker.Application/
│   ├── Auth/
│   │   ├── AuthDtos.cs                               # + ForgotPasswordRequest, ResetPasswordRequest
│   │   ├── AuthValidators.cs                         # + validators for both
│   │   └── IAuthService.cs                           # + ForgotPasswordAsync, ResetPasswordAsync
│   └── Email/
│       ├── EmailMessage.cs                           # NEW record + EmailKind enum
│       └── IEmailQueue.cs                            # NEW (Enqueue, non-blocking)
├── TaskTracker.Infrastructure/
│   ├── Auth/
│   │   ├── AuthService.cs                            # + forgot/reset implementation
│   │   └── PasswordResetOptions.cs                   # NEW
│   ├── Email/                                        # NEW folder
│   │   ├── EmailOptions.cs / AppOptions.cs
│   │   ├── IEmailSender.cs
│   │   ├── SmtpEmailSender.cs                        # MailKit
│   │   ├── LoggingEmailSender.cs                     # Email:Enabled = false
│   │   ├── ChannelEmailQueue.cs
│   │   ├── EmailDispatcher.cs                        # BackgroundService, 3 attempts
│   │   ├── EmailTemplates.cs                         # HTML-encoded bodies
│   │   └── TaskAssignmentNotifier.cs                 # skip rules + message building
│   ├── Tasks/TaskService.cs                          # detect assignee change → notifier
│   ├── Projects/ProjectService.cs                    # UnassignAsync returns affected tasks → notifier after commit
│   ├── Persistence/AppDbContext.cs                   # + PasswordResetTokens config
│   ├── Persistence/Migrations/*_AddPasswordResetTokens.cs   # NEW
│   ├── DependencyInjection.cs                        # register options, queue, dispatcher, sender, notifier
│   └── TaskTracker.Infrastructure.csproj             # + MailKit
└── TaskTracker.Api/
    ├── Controllers/AuthController.cs                 # + 2 endpoints, [EnableRateLimiting("password-reset")]
    ├── Program.cs                                    # + AddRateLimiter (429 in envelope), UseRateLimiter
    └── appsettings.Development.json                  # + App, Email (Mailpit), PasswordReset, RateLimiting

tests/TaskTracker.Api.Tests/
├── Infrastructure/
│   ├── CapturingEmailSender.cs                       # NEW: records messages, WaitForAsync helper, can be set to throw
│   └── TaskTrackerWebAppFactory.cs                   # swap IEmailSender; raise rate limit for tests
├── Auth/PasswordResetTests.cs                        # NEW: US1 scenarios 1–7
├── Notifications/TaskAssignmentEmailTests.cs         # NEW: US2 + US3 scenarios 1–3
├── Notifications/MembershipUnassignEmailTests.cs     # NEW: US3 scenario 4
└── Notifications/EmailFailureIsolationTests.cs       # NEW: SC-007, SC-008
```

**Structure Decision**: Keep the existing four-project clean-architecture layout (`Domain`, `Application`, `Infrastructure`, `Api`) plus the single integration test project. Email is a new Infrastructure concern behind an Application-level `IEmailQueue`, so services depend on an abstraction and tests can substitute the sender. Frontend pages (FR-012) are implemented in the Next.js `TaskTracker-Frontend` repository under `src/app/auth/` against `contracts/auth-password-reset.md`. Task emails link to the existing `/admin/projects/{projectId}?task={taskId}` deep link.

## Key Design Notes

- **Order of operations in services**: validate → mutate → `SaveChangesAsync` / `CommitAsync` → *then* enqueue emails. Rejected or rolled-back changes never enqueue anything (FR-017).
- **`TaskService.UpdateAsync`**: capture `oldAssigneeId` before applying the patch. Notify only if `req.AssigneeId.IsSet && old != new`.
- **`ProjectService.UnassignAsync`**: select `(Id, Title)` of the affected tasks before the bulk `ExecuteUpdateAsync`, return them, and notify after `tx.CommitAsync()` with reason `RoleChanged` or `RemovedFromProject`.
- **`TaskAssignmentNotifier`**: loads recipient (email, display name, `IsActive`), actor display name and project name in one query. It applies the skip rules (actor == recipient, inactive recipient) and enqueues.
- **Reset flow**: `ForgotPasswordAsync` never returns an error after validation. `ResetPasswordAsync` runs in a transaction: verify code → `ResetPasswordAsync` with an internal Identity token (runs password validators, rotates stamp) → revoke refresh tokens → clear lockout → mark used.
- **Rate limiter partition**: `HttpContext.Connection.RemoteIpAddress`, falling back to `"unknown"`. The test factory raises the permit limit so suites are not throttled; one dedicated test lowers it to assert `429`.

## Complexity Tracking

No constitution violations to justify.
