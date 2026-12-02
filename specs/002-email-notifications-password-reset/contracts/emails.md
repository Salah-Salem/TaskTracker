# Contract: Outgoing Emails & Configuration

## Email messages

All emails have a text part and an HTML part. Every interpolated user-supplied value is HTML-encoded in the HTML part. `From` = `Email:FromName <Email:FromAddress>`.

### PasswordReset

- **To**: the account's email.
- **Subject**: `Reset your TaskTracker password`
- **Body must contain**:
  - the recipient's display name;
  - the reset link `{base}/auth/reset-password?token={code}`;
  - the lifetime ("This link expires in 60 minutes and can be used once.");
  - "If you didn't request this, you can ignore this email."
- **Must not contain**: the password, or any other user's data.

### TaskAssigned

- **To**: the new assignee.
- **Subject**: `You were assigned: {taskTitle}` (title truncated to 100 characters)
- **Body must contain**: task title, project name, actor display name, priority, due date (or "No due date"), and the link `{base}/admin/projects/{projectId}?task={taskId}`.

### TaskUnassigned

- **To**: the previous assignee.
- **Subject**: `You were removed from: {taskTitle}` (title truncated to 100 characters)
- **Body must contain**:
  - task title, project name and actor display name;
  - a reason line when the change was automatic: "because your role in {project} changed" or "because you were removed from {project}";
  - the task link, only when the recipient is still a project Owner or Member.

## Configuration (`appsettings*.json` / environment variables)

```jsonc
{
  "App": {
    "FrontendBaseUrl": "http://localhost:3000"     // Next.js frontend; include any NEXT_PUBLIC_BASE_PATH; no trailing slash
  },
  "Email": {
    "Enabled": true,                // false → LoggingEmailSender: logs kind and recipient id only, sends nothing
    "Delivery": "PickupDirectory",  // Development default: write .eml files, no mail server needed. "Smtp" → send to Host/Port
    "PickupDirectory": "App_Data/emails", // relative to the API content root; git-ignored (files hold live reset links)
    "Host": "localhost",            // used when Delivery = Smtp
    "Port": 1025,                   // Mailpit when Delivery = Smtp
    "UseStartTls": false,           // true for real providers on 587
    "Username": null,               // supply via user-secrets or environment variables, never committed
    "Password": null,
    "FromAddress": "no-reply@tasktracker.local",
    "FromName": "TaskTracker"
  },
  "PasswordReset": {
    "TokenLifetimeMinutes": 60,
    "MaxRequestsPerWindow": 3,
    "WindowMinutes": 15
  },
  "RateLimiting": {
    "PasswordResetPermitPerMinute": 10   // per client IP, both reset endpoints
  }
}
```

**Startup validation**: `App:FrontendBaseUrl` must be an absolute http(s) URL. When `Email:Enabled` is true, `Email:FromAddress` must be set, plus `Email:Host`/`Email:Port` for `Smtp` delivery or `Email:PickupDirectory` for `PickupDirectory` delivery. With `Smtp` delivery the dispatcher also tries a TCP connection at startup and logs a warning if the server is unreachable. Both checks use `ValidateOnStart()`, so a misconfigured deployment fails fast instead of silently dropping mail.
