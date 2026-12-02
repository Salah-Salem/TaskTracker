# Data Model: Task Assignment Emails & Forgot Password

## New persisted entity

### PasswordResetToken (`TaskTracker.Domain.Entities`)

| Field | Type | Rules |
|-------|------|-------|
| `Id` | `Guid` | Primary key |
| `UserId` | `Guid` | Foreign key to `AspNetUsers.Id`, **cascade delete** |
| `TokenHash` | `string(64)` | SHA-256 of the raw code, base64 (`TokenHasher.Hash`, 44 chars); **unique index**; raw code never stored |
| `CreatedAt` | `DateTime` (UTC) | Set from `TimeProvider` |
| `ExpiresAt` | `DateTime` (UTC) | `CreatedAt + PasswordReset:TokenLifetimeMinutes` (default 60) |
| `UsedAt` | `DateTime?` | Set when a reset completes with this code |
| `RevokedAt` | `DateTime?` | Set when a newer code is issued for the same user (superseded) |

**Indexes**: unique `(TokenHash)`; non-unique `(UserId, CreatedAt)` for the rate-limit count and the supersede update.

**Valid code** = `UsedAt == null && RevokedAt == null && ExpiresAt > now`, and the owning user `IsActive`.

**State transitions**:

```text
          issue                      reset completes
(none) ─────────▶ Active ──────────────────────────▶ Used      (terminal)
                    │  newer code issued for user
                    ├──────────────────────────────▶ Revoked   (terminal)
                    │  now ≥ ExpiresAt
                    └──────────────────────────────▶ Expired   (derived, terminal)
```

**Rate-limit rule**: a code is issued only if `COUNT(*) WHERE UserId = @u AND CreatedAt > now − 15 min` is under `PasswordReset:MaxRequestsPerWindow` (default 3). Revoked and used rows still count.

**Retention**: rows are small and are not purged in this feature (proof-of-concept scale). A cleanup job is a later concern.

**Migration**: `AddPasswordResetTokens` (EF Core, SQLite).

## Changes to existing entities

| Entity | Change |
|--------|--------|
| `ApplicationUser` | No schema change. A completed reset updates `PasswordHash` and `SecurityStamp`, clears `LockoutEnd`, and sets `AccessFailedCount = 0` (Identity columns). |
| `RefreshToken` | No schema change. All of the user's active rows get `RevokedAt = now` on a completed reset. |
| `TaskItem` | No schema change. Assignee transitions trigger notifications (see below). |

## Transient (not persisted) types

### EmailMessage (`TaskTracker.Application.Email`)

| Field | Type | Notes |
|-------|------|-------|
| `Kind` | `EmailKind` enum: `PasswordReset`, `TaskAssigned`, `TaskUnassigned` | Logged |
| `RecipientUserId` | `Guid` | Logged; the address is never logged |
| `ToAddress` | `string` | |
| `ToName` | `string` | Display name |
| `Subject` | `string` | No CR/LF |
| `TextBody` | `string` | Never logged |
| `HtmlBody` | `string` | Never logged; all user-supplied values HTML-encoded |

Messages live only in the in-process queue (`ChannelEmailQueue`, capacity 1,000). The delivery outcome (`sent`, or `failed after N attempts`) is written to the structured log with `Kind` and `RecipientUserId`. This is the troubleshooting record for the spec's "Email Notification" entity.

### Assignment change → notifications

| Trigger | Previous assignee | New assignee |
|---------|-------------------|--------------|
| Task created with an assignee | none | `TaskAssigned` |
| Assignee set where it was empty | none | `TaskAssigned` |
| Assignee changed from A to B | `TaskUnassigned` to A | `TaskAssigned` to B |
| Assignee cleared | `TaskUnassigned` | none |
| Member removed or demoted to Viewer | `TaskUnassigned` per affected task | none |
| Assignee field sent with the same value, or not sent | none | none |
| Task deleted | none | none |

**Skip rules** (applied per recipient): recipient is the acting user, or the recipient account is inactive.
