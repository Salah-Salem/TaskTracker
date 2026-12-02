# Quickstart: Validate Task Assignment Emails & Forgot Password

## Prerequisites

- .NET 10 SDK
- Nothing else for email: in Development emails are written to `src/TaskTracker.Api/App_Data/emails/*.eml`. *(Optional: Docker + Mailpit with `Email:Delivery=Smtp` for an inbox UI.)*

```bash
# optional inbox UI: docker run -d --name mailpit -p 1025:1025 -p 8025:8025 axllent/mailpit  (then set Email__Delivery=Smtp)
dotnet ef database update --project src/TaskTracker.Infrastructure --startup-project src/TaskTracker.Api   # applies AddPasswordResetTokens
dotnet run --project src/TaskTracker.Api
```

The development database seeds the demo users (password `Passw0rd!`):

- `alice@example.com`: Owner of "Website Redesign"
- `bob@example.com`: Member
- `carol@example.com`: Viewer
- `dave@example.com`: not a member

Open the newest `.eml` file in `src/TaskTracker.Api/App_Data/emails/` (or the Mailpit inbox at http://localhost:8025 when using SMTP). Endpoint shapes are in [contracts/auth-password-reset.md](contracts/auth-password-reset.md), and email content rules are in [contracts/emails.md](contracts/emails.md).

To click through the email links, also run the Next.js frontend (separate repository). Links point to `App:FrontendBaseUrl` = `http://localhost:3000`.

```bash
cd ../TaskTracker-Frontend
npm install
npm run dev          # http://localhost:3000; /api/* is rewritten to http://localhost:5050 (override with API_TARGET in .env.local)
```

## Automated validation

```bash
dotnet test
```

New test classes:

- `PasswordResetTests`
- `TaskAssignmentEmailTests`
- `MembershipUnassignEmailTests`
- `EmailFailureIsolationTests`

All must pass along with every existing baseline test. They use `CapturingEmailSender` (no SMTP) and wait briefly for the background dispatcher.

## Manual scenarios

| # | Steps | Expected |
|---|-------|----------|
| 1 | `POST /api/auth/forgot-password` `{ "email": "BOB@example.com" }` | `202` with the generic message; one email to bob in Mailpit with a `http://localhost:3000/auth/reset-password?token=` link |
| 2 | Repeat 1 with `nobody@example.com`, then with a deactivated user | Identical `202` body; **no** email |
| 3 | Sign in as bob (keep the tokens). Copy `token` from the email and `POST /api/auth/reset-password` `{ token, "newPassword": "NewPassw0rd!" }` | `204`. Bob's old access token gets `401` on `GET /api/auth/me`, and the old refresh token gets `401` on `/refresh`. Login with `NewPassw0rd!` succeeds; `Passw0rd!` fails. |
| 4 | Submit the same token again | `400 "Invalid or expired reset link"` |
| 5 | Request reset twice, then use the **first** link | `400` (superseded); the second link works |
| 6 | Request reset for bob 4 times within 15 minutes | All `202`; only 3 emails arrive |
| 7 | Lock bob out (5 bad logins), then complete a reset | Login with the new password succeeds immediately |
| 8 | As alice, create a task in Website Redesign assigned to bob | Bob receives "You were assigned: …" with project, alice's name, priority, due date and a task link `http://localhost:3000/admin/projects/{id}?task={taskId}` |
| 9 | As alice, `PATCH` that task with `assigneeId` = alice | Bob receives "You were removed from: …"; alice receives **nothing** (self-assignment) |
| 10 | As alice, `PATCH` only the title | No emails |
| 11 | Assign two tasks to bob, then as alice demote bob to Viewer | Bob receives 2 removal emails, each with the "role changed" reason |
| 12 | Stop Mailpit (`docker stop mailpit`), then assign a task | API returns `200`/`201` normally; the log shows an email failure with kind and user id only (no address, no body) |
| 13 | Search the console log for the reset token value from scenario 1 | Not found |
| 14 | Signed out, click the task link from scenario 8 in Mailpit | Lands on `/auth/sign-in?next=…`; after signing in as bob, the project page opens with that task's detail view |
| 15 | *(after the frontend pages are built)* On `/auth/sign-in` click "Forgot password?", submit bob's email, open the Mailpit link | `/auth/reset-password?token=…` accepts a new password and returns to sign-in; the new password works |
