# Phase 0 Research: Task Assignment Emails & Forgot Password

All Technical Context unknowns are resolved below. Each entry: **Decision**, **Rationale**, **Alternatives considered**.

## R1. Email transport library

- **Decision**: Use **MailKit** (4.x, latest stable, pinned at implementation) behind an `IEmailSender` abstraction in Infrastructure, sending over SMTP.
- **Rationale**: Microsoft marks `System.Net.Mail.SmtpClient` as not recommended for new development and points to MailKit. MailKit handles STARTTLS/SSL and authentication, and rejects CR/LF header injection.
- **Alternatives considered**: `System.Net.Mail.SmtpClient` (discouraged, weak TLS handling); a provider SDK such as SendGrid (adds a vendor and an account to a proof of concept; SMTP works with any provider, including SendGrid's SMTP relay).

## R2. Development and test mail delivery

- **Decision** (revised 2026-12-02): In development, write each email as an `.eml` file to `App_Data/emails` (`Email:Delivery` = `PickupDirectory`, using MimeKit `WriteToAsync`), so no mail server is needed. Mailpit (`localhost:1025` SMTP, `localhost:8025` UI) remains an option with `Email:Delivery` = `Smtp`. In integration tests, replace `IEmailSender` with an in-memory `CapturingEmailSender` registered in `TaskTrackerWebAppFactory`.
- **Rationale**: The first design required Mailpit in Docker. On a machine without Docker nothing listened on port 1025, so every reset email failed silently (the endpoint always answers 202 and sending is asynchronous). A pickup folder works with zero setup. With `Smtp` delivery the dispatcher now also warns at startup when the server is unreachable. Tests can still check recipients, subjects and links without network I/O.
- **Alternatives considered**: Mailpit-only (needs Docker or a separate binary; the cause of the original silent failure); smtp4dev (equivalent to Mailpit, heavier).

## R3. Keeping email off the request path (FR-017, FR-018, SC-007)

- **Decision**: Use an **in-process queue**: a singleton `ChannelEmailQueue` (`System.Threading.Channels`, bounded, capacity 1,000, `DropWrite` with a warning log) feeding an `EmailDispatcher : BackgroundService`. The dispatcher sends each message with up to **3 attempts** (back-off 2 s, 10 s, 30 s) and logs the final outcome. Services enqueue **only after** `SaveChangesAsync`/`CommitAsync` succeeds.
- **Rationale**: The request never waits on SMTP, and an SMTP outage cannot fail or roll back the triggering action. Enqueuing after commit guarantees rejected or rolled-back changes send nothing. This needs no schema and keeps no secrets at rest, which suits the proof-of-concept scope. Queued mail is lost on restart, which is acceptable here.
- **Alternatives considered**:
  - *Transactional outbox table plus poller*: durable and exactly-after-commit, but it would store reset links (live secrets) in the database. That breaks FR-005 unless bodies are encrypted with Data Protection and purged, which is too much for a proof of concept. It is the documented upgrade path if delivery must survive restarts.
  - *Send inline with `await`*: simplest, but SMTP latency and failures leak into API responses and break SC-007.
  - *Hangfire/Quartz*: a new dependency plus job storage, unnecessary at this scale.

## R4. Reset code generation, storage and lifetime (FR-004 to FR-009)

- **Decision**: Add a custom **`PasswordResetToken`** table. Each code is 32 bytes from `RandomNumberGenerator`, base64url-encoded (43 characters), and stored only as SHA-256 via the existing `TokenHasher`, the same pattern as refresh tokens. Columns: `ExpiresAt = CreatedAt + 60 min`, `UsedAt`, `RevokedAt`. Issuing a new code sets `RevokedAt` on every earlier unused code for that user. To complete a reset, look up the code by hash, then change the password through `UserManager.ResetPasswordAsync` using an Identity token generated internally on the spot, so Identity's password validators run and the security stamp rotates.
- **Rationale**:
  - Identity's built-in `DataProtectorTokenProvider` cannot supersede earlier codes without rotating the security stamp. Rotating the stamp on *request* would let anyone sign out any user just by knowing their email.
  - Its lifetime setting is global, which would also affect other token purposes.
  - The custom table gives exact single-use, supersede and 60-minute semantics, reuses the proven refresh-token pattern, and makes the rate-limit count (R5) a simple query.
- **Alternatives considered**: Identity's `GeneratePasswordResetTokenAsync` sent directly in the email (no supersede, long opaque token, stamp coupling); a signed JWT reset token (cannot be revoked or made single-use without server state anyway).

## R5. Abuse protection for "forgot password" (FR-010, SC-003)

- **Decision**: Two layers.
  1. **Per account:** before issuing a code, count `PasswordResetToken` rows for the user created in the last 15 minutes. If there are 3 or more, skip silently and return the same generic response.
  2. **Per client IP:** the ASP.NET Core built-in rate limiter (`AddRateLimiter`, fixed window) on `forgot-password` and `reset-password`, default **10 requests per minute per IP**, configurable. It returns `429` in the standard envelope.
- **Rationale**: Layer 1 meets FR-010 without revealing whether an account exists. Layer 2 limits email-bombing of random addresses and brute force against the reset endpoint, and its response is the same for every email. Both come with the framework, so there is no new package.
- **Alternatives considered**: an in-memory per-email counter (lost on restart, and the table already records issue times); CAPTCHA (frontend scope, overkill for a proof of concept).

## R6. Equal responses for unknown or inactive emails (FR-002, SC-003)

- **Decision**: `forgot-password` always returns `202 Accepted` with the fixed message *"If an account exists for that email, a reset link has been sent."* Validation runs first and covers format only. Account lookup, code creation and enqueueing happen behind the same response. Email sending is asynchronous (R3), so SMTP time never shows in response timing. The only remaining difference is one indexed insert, under a millisecond, which is accepted.
- **Rationale**: Response body, status and timing are effectively identical for all cases.
- **Alternatives considered**: artificial random delay (adds latency for everyone, unnecessary once sending is asynchronous).

## R7. Ending sessions and lockout on a successful reset (FR-008, SC-004)

- **Decision**: After `ResetPasswordAsync` succeeds (it rotates the security stamp, which kills access tokens on their next use through the existing `OnTokenValidated` check), also:
  - call `AuthService.RevokeAllRefreshTokensAsync`;
  - call `SetLockoutEndDateAsync(user, null)` and `ResetAccessFailedCountAsync(user)`;
  - mark the code `UsedAt = now`.
  All of this happens in one database transaction.
- **Rationale**: Reuses the exact mechanisms that logout already relies on, so SC-004 follows from tested code.
- **Alternatives considered**: none worth considering.

## R8. Detecting assignment changes, including automatic unassignment (FR-013 to FR-015)

- **Decision**:
  - **`TaskService.CreateAsync`:** if `AssigneeId` is set, notify "assigned".
  - **`TaskService.UpdateAsync`:** capture `oldAssigneeId` before applying changes. If `req.AssigneeId.IsSet` and the value differs, notify "unassigned" to the old assignee (if any) and "assigned" to the new one (if any).
  - **`ProjectService.ChangeMemberRoleAsync` (to Viewer) and `RemoveMemberAsync`:** in `UnassignAsync`, read the affected `(TaskId, Title)` list **before** the `ExecuteUpdateAsync`. After `CommitAsync`, notify "unassigned" once per task.
  - **Skip rules**, applied in a single `TaskAssignmentNotifier`: recipient is the actor; recipient is inactive; no change.
  - **Task deletion** sends nothing.
- **Rationale**: A single notifier keeps the skip rules in one place and testable. Reading the tasks before the bulk update is the only way to know which tasks were affected.
- **Alternatives considered**: EF `SaveChanges` interceptor or domain events (would miss `ExecuteUpdateAsync` bulk updates, which bypass the change tracker, and add indirection).

## R9. Email content and safety

- **Decision**: Plain-text plus simple HTML bodies, built by a small static `EmailTemplates` class. Every user-supplied value (task title, project name, display names) is HTML-encoded with `HtmlEncoder.Default`. Links are built from configured `App:FrontendBaseUrl`:
  - reset: `/auth/reset-password?token={code}`
  - task: `/admin/projects/{projectId}?task={taskId}` (the Next.js project page opens the task from the `task` query parameter)
  Bodies are never logged. Dispatcher logs include only message kind, recipient user id and outcome, never the address or body.
- **Rationale**: Prevents HTML injection through task titles, keeps secrets out of logs (FR-005, SC-008), and avoids a templating dependency.
- **Alternatives considered**: Razor or Fluid templates (a new dependency for three short emails).

## R10. Frontend scope

- **Decision**: This repository delivers the API and the email links. The frontend is the **Next.js (App Router) application** in the separate `TaskTracker-Frontend` repository, served at `http://localhost:3000` in development, with `/api/*` rewritten to the API by `next.config.js`. The FR-012 pages are built there against [contracts/auth-password-reset.md](contracts/auth-password-reset.md):
  - `src/app/auth/forgot-password/page.tsx`
  - `src/app/auth/reset-password/page.tsx`
  - a "Forgot password?" link on `src/app/auth/sign-in/page.tsx`
  - `authApi.forgotPassword` / `authApi.resetPassword` in `src/lib/api/endpoints.ts`
  - a `Referrer-Policy: no-referrer` header for `/auth/reset-password` via `headers()` in `next.config.js`
  Task links reuse the existing deep link `/admin/projects/{projectId}?task={taskId}`, which already opens `TaskDetailModal` and survives the sign-in redirect (`/auth/sign-in?next=…`).
- **Rationale**: The backend repository has no UI code. The contract fixes the paths that emails link to. Reusing the existing `?task=` deep link means task emails need no frontend change.
- **Alternatives considered**: a dedicated `/admin/projects/{projectId}/tasks/{taskId}` route (the app has none; tasks open as a modal on the project page).
