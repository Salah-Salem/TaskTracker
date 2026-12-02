# Contract: Password Reset API

Both endpoints are anonymous (`[AllowAnonymous]`), live on the existing `AuthController` (`/api/auth`), use the standard `ApiResponse` envelope (`{ success, data, errors }`), and are covered by the `password-reset` rate-limit policy.

---

## POST `/api/auth/forgot-password`

Request a reset email.

**Request body**

```json
{ "email": "bob@example.com" }
```

| Field | Rules |
|-------|-------|
| `email` | Required; valid email format; ≤ 256 characters. Matched case-insensitively. |

**Responses**

| Status | When | Body |
|--------|------|------|
| `202 Accepted` | **Always** after validation passes: active account, inactive account, unknown email, or per-account limit reached | `{ "success": true, "data": { "message": "If an account exists for that email, a reset link has been sent." }, "errors": [] }` |
| `400 Bad Request` | Missing or malformed email | `{ "success": false, "errors": ["..."] }` |
| `429 Too Many Requests` | Per-IP limit exceeded (default 10/min) | `{ "success": false, "errors": ["Too many requests. Try again later."] }` |

**Side effects** (only for an active account under the per-account limit):

1. Revoke the user's earlier unused codes.
2. Insert a new `PasswordResetToken`.
3. Queue a `PasswordReset` email.
4. Write the audit log line `Audit: password reset requested for user {UserId}`.

---

## POST `/api/auth/reset-password`

Set a new password using the code from the email link.

**Request body**

```json
{ "token": "<43-char base64url code from the link>", "newPassword": "N3wPassw0rd!" }
```

| Field | Rules |
|-------|-------|
| `token` | Required; ≤ 128 characters |
| `newPassword` | Required; 8–128 characters (same as registration) |

**Responses**

| Status | When | Body |
|--------|------|------|
| `204 No Content` | Password changed | (none) |
| `400 Bad Request` | Validation failure (for example, password too short). The code is **not** consumed. | `{ "success": false, "errors": ["..."] }` |
| `400 Bad Request` | Code unknown, expired, used, revoked, or user inactive | `{ "success": false, "errors": ["Invalid or expired reset link"] }` |
| `429 Too Many Requests` | Per-IP limit exceeded | as above |

**Side effects on 204** (one transaction):

1. Change the password hash and rotate the security stamp, so every access token fails on its next use.
2. Revoke all of the user's refresh tokens.
3. Clear the lockout and the failed-attempt count.
4. Set the code's `UsedAt`.
5. Write the audit log line `Audit: password reset completed for user {UserId}`.

---

## Frontend (Next.js) routes

The frontend is the Next.js App Router application in `TaskTracker-Frontend`, served at `http://localhost:3000` in development. The browser calls relative `/api/...` URLs, and `next.config.js` rewrites them to the API (`API_TARGET`, default `http://localhost:5050`), so the API needs no CORS configuration. The backend only builds the URLs below; the pages are owned by the frontend.

`{base}` = `App:FrontendBaseUrl`. If the frontend sets `NEXT_PUBLIC_BASE_PATH`, `{base}` must include that path (for example `https://host/tracker`).

| Purpose | Route | Linked from email | Status in frontend |
|---------|-------|-------------------|--------------------|
| Request reset email | `/auth/forgot-password` | — (linked from `/auth/sign-in`) | **To build** |
| Set new password | `/auth/reset-password?token={code}` | PasswordReset | **To build** |
| Task detail | `/admin/projects/{projectId}?task={taskId}` | TaskAssigned, TaskUnassigned | Exists: the project page opens `TaskDetailModal` from the `task` query parameter |

**Frontend behavior required by this contract**:

- `/auth/sign-in` shows a "Forgot password?" link to `/auth/forgot-password`.
- `/auth/forgot-password` and `/auth/reset-password` are pages under `src/app/auth/` (same auth layout as sign-in). They are reachable without a session, so they must not sit under `/admin`, whose layout redirects signed-out visitors.
- The forgot-password page posts `{ email }` to `/api/auth/forgot-password` as an anonymous call. On `202` it always shows the returned generic message. On `429` it shows the returned error.
- The reset page reads `token` from the query string. If the token is missing, it shows the "invalid or expired" state with a link to request a new email. It posts `{ token, newPassword }` to `/api/auth/reset-password` as an anonymous call. On `204` it clears any stored session and goes to `/auth/sign-in` with a success notice. On `400` it shows the returned errors.
- The reset page is served with `Referrer-Policy: no-referrer`, set via `headers()` in `next.config.js` for `/auth/reset-password`, so the code cannot leak to third parties through the `Referer` header.
- Task links: a signed-out visitor opening `/admin/projects/{projectId}?task={taskId}` is sent to `/auth/sign-in?next=…` with the full path and query preserved, then returned to the task. This already works through the `/admin` layout.
