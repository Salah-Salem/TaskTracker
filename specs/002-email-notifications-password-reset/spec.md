# Feature Specification: Task Assignment Emails & Forgot Password

**Feature Branch**: `002-email-notifications-password-reset`

**Created**: 2026-12-02

**Status**: Draft

**Input**: User description: "we need to integrate and implement 1- send email when assign task to user or remove user from task. 2- add new api for forget password method when the user in frontend make forget password it send reset password email."

> **Relation to baseline**: This feature extends `specs/001-task-tracker-baseline`, which lists
> "password reset by email" and "notifications" as out of scope. Those two items are brought into scope
> here, limited to what is described below. All baseline rules (roles, assignment eligibility, session
> handling) continue to apply unchanged unless stated otherwise.

## Clarifications

### Session 2026-12-02

- Q: Should a member who loses assignments because they are removed from a project or demoted to Viewer be emailed? → A: Yes, one removal email per affected task.
- Q: Which web application do email links target? → A: The Next.js frontend (`http://localhost:3000` in development). Reset page `/auth/reset-password?token=…`, request page `/auth/forgot-password`, task link `/admin/projects/{projectId}?task={taskId}` (the project page opens the task's detail view from the `task` query parameter).

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Reset a forgotten password by email (Priority: P1)

A person who cannot remember their password chooses "Forgot password" on the sign-in page and enters
their email. If an active account exists for that email, they receive an email with a reset link. Opening
the link lets them choose a new password, after which they can sign in with it. Every existing session
for that account is ended.

**Why this priority**: Without it, a user who forgets their password is permanently locked out unless an
administrator intervenes; it is also the more security-sensitive of the two capabilities.

**Independent Test**: Request a reset for `bob@example.com`, open the link from the received email, set a
new password, confirm the old password no longer works, the new one does, and Bob's previous sessions
are refused.

**Acceptance Scenarios**:

1. **Given** an active account for `bob@example.com`, **When** someone requests a password reset for that email (in any letter case), **Then** a reset email containing a single-use link is sent to that address and the requester sees a generic confirmation message.
2. **Given** an email that belongs to no account, or to a deactivated account, **When** a reset is requested, **Then** no email is sent and the requester sees exactly the same generic confirmation message as in scenario 1.
3. **Given** a valid, unexpired reset link, **When** the user submits a new password of at least 8 characters, **Then** the password is changed, the link stops working, and all of that user's existing sessions and renewal credentials are revoked.
4. **Given** a reset link that has expired, was already used, or was superseded by a newer reset request, **When** it is submitted, **Then** the reset is refused with a message saying the link is invalid or expired, and the password is unchanged.
5. **Given** a reset link, **When** the user submits a new password shorter than 8 characters, **Then** it is rejected with a validation message and the link remains usable until it expires.
6. **Given** an account temporarily locked after 5 failed sign-ins, **When** its owner completes a password reset, **Then** the lock is cleared and they can sign in immediately with the new password.
7. **Given** someone repeatedly requests resets for the same email, **When** more than 3 requests arrive within 15 minutes, **Then** further emails are not sent for that address until the window passes, while the requester still sees the generic confirmation message.

---

### User Story 2 - Get an email when I am assigned to a task (Priority: P2)

When a contributor assigns a task to a project member (on creation or by changing the assignee), the new
assignee receives an email telling them which task, in which project, who assigned it, its priority and
due date, and a link to open it.

**Why this priority**: Lets people learn about new work without having to check "My tasks"; useful but
the product is still usable without it.

**Independent Test**: As Alice (Owner), assign a task to Bob; confirm Bob receives exactly one assignment
email naming the task, project and Alice.

**Acceptance Scenarios**:

1. **Given** an Owner or Member, **When** they create a task with Bob as assignee, **Then** Bob receives one assignment email.
2. **Given** an unassigned task, **When** a contributor sets Bob as the assignee, **Then** Bob receives one assignment email.
3. **Given** a task assigned to Bob, **When** a contributor edits other fields but leaves the assignee unchanged, **Then** no assignment email is sent.
4. **Given** a contributor, **When** they assign a task to themselves, **Then** no assignment email is sent to them.
5. **Given** an assignment that is rejected (assignee not a member, or a Viewer), **When** the request fails, **Then** no email is sent.
6. **Given** a deactivated assignee, **When** a task is assigned to them, **Then** no email is sent.

---

### User Story 3 - Get an email when I am removed from a task (Priority: P2)

When a contributor removes the assignee from a task, or reassigns the task to someone else, the previous
assignee receives an email saying they are no longer assigned, naming the task, project and who made the
change.

**Why this priority**: Prevents people from continuing work that has been taken away from them; pairs
with User Story 2.

**Independent Test**: Reassign Bob's task to Alice; confirm Bob receives a removal email and Alice an
assignment email.

**Acceptance Scenarios**:

1. **Given** a task assigned to Bob, **When** a contributor clears the assignee, **Then** Bob receives one removal email.
2. **Given** a task assigned to Bob, **When** a contributor reassigns it to Carol, **Then** Bob receives one removal email and Carol receives one assignment email.
3. **Given** a task assigned to Bob, **When** Bob himself clears or changes the assignee, **Then** Bob receives no removal email (the new assignee, if any, still receives an assignment email).
4. **Given** a task assigned to Bob, **When** Bob is removed from the project or demoted to Viewer (causing automatic unassignment), **Then** Bob receives one removal email for each task he was unassigned from, the same as a manual removal.

---

### Edge Cases

- A failure to deliver any email MUST NOT cause the triggering action (task create/edit, reset request) to fail or roll back; the failure is recorded for operators.
- Emails must never contain the user's password, session credentials, or any reset link other than the recipient's own.
- A reset link is tied to one account; using it cannot change any other account's password.
- Requesting a new reset invalidates any earlier unused reset link for that account.
- A signed-in user may also use "Forgot password"; completing it ends their current session too.
- An admin changing a user's role or deactivating them does not send any email (out of scope).
- Deleting a task does not send removal emails.
- Response time and response body for a reset request must not differ in a way that reveals whether the email is registered.

## Requirements *(mandatory)*

### Functional Requirements

**Password reset**

- **FR-001**: System MUST let anyone request a password reset by submitting an email address, without being signed in.
- **FR-002**: System MUST always respond to a reset request with the same generic confirmation, regardless of whether the email belongs to an active account, a deactivated account, or no account.
- **FR-003**: System MUST send a reset email only when the email matches (case-insensitively) an active account.
- **FR-004**: The reset email MUST contain a link to the web interface's reset page carrying a single-use, unguessable reset code that expires 60 minutes after issue.
- **FR-005**: System MUST store reset codes only in a non-reversible form and MUST never write them to logs.
- **FR-006**: Issuing a new reset code MUST invalidate all earlier unused codes for that account.
- **FR-007**: System MUST let a holder of a valid reset code set a new password meeting the registration password rules (at least 8 characters).
- **FR-008**: A successful reset MUST mark the code as used, clear any sign-in lockout, and revoke all of that user's sessions and renewal credentials.
- **FR-009**: Expired, used, superseded or unknown codes MUST be refused with a single "invalid or expired link" message.
- **FR-010**: System MUST send at most 3 reset emails per email address per 15 minutes; excess requests receive the generic confirmation without an email.
- **FR-011**: System MUST record audit log entries for password-reset requests that produced an email and for completed resets.
- **FR-012**: The web interface MUST provide a "Forgot password" entry on the sign-in page, a page to request the reset email (`/auth/forgot-password`), and a page opened from the email link (`/auth/reset-password`) to set the new password, returning the user to sign-in on success. It MUST also open a task directly from an email link (`/admin/projects/{projectId}?task={taskId}`), sending signed-out users through sign-in and back to that task.

**Task assignment emails**

- **FR-013**: When a task gains an assignee (on creation or edit), System MUST send that assignee one assignment email, unless the assignee is the person making the change or is deactivated.
- **FR-014**: When a task's assignee is cleared or replaced, either by an Owner or Member or automatically because the assignee was removed from the project or demoted to Viewer, System MUST send the previous assignee one removal email per affected task, unless they made the change themselves or are deactivated.
- **FR-015**: Edits that do not change the assignee MUST NOT send assignment or removal emails.
- **FR-016**: Assignment and removal emails MUST state the task title, project name, who made the change, and (for assignment) the task's priority and due date, and MUST include a link to the task in the web interface.
- **FR-017**: Emails MUST be sent only after the triggering change has been saved successfully; rejected or failed changes MUST NOT send email.
- **FR-018**: Email delivery MUST NOT block or fail the triggering action; delivery failures MUST be logged without exposing recipient credentials or message secrets.

### Key Entities

- **Password Reset Code**: A single-use, expiring code issued to one user. Has the owning user, a non-reversible fingerprint of the code, issue time, expiry time, and used/superseded state.
- **Email Notification**: A message sent to one user about one event (password reset, task assigned, task unassigned). Has recipient, event type, related task/project when applicable, and send outcome (sent/failed) for troubleshooting.
- **User** *(existing)*: Gains no new user-visible attributes; reset clears its sign-in lockout state.
- **Task** *(existing)*: Assignee changes are the trigger for assignment/removal emails.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: A user who forgot their password can regain access (request, open email, set password, sign in) in under 3 minutes.
- **SC-002**: Reset emails and assignment/removal emails reach the outbox within 1 minute of the triggering action in 95% of cases.
- **SC-003**: In 100% of tests, a reset request for an unregistered or deactivated email produces a response indistinguishable from one for a registered active email.
- **SC-004**: After a successful reset, 0 requests using the user's previous sessions or renewal credentials are accepted.
- **SC-005**: 100% of reset links are refused after first use, after expiry, or after a newer link is issued.
- **SC-006**: Each assignee change produces exactly the expected emails (one per affected person, none for self-changes or unchanged assignees) across all acceptance scenarios.
- **SC-007**: When the email service is unavailable, 100% of task create/edit actions and reset requests still succeed for the user.
- **SC-008**: No reset code, password or session credential appears in any log line during the automated test suite.

## Assumptions

- Emails are sent from a single system sender address configured per environment; in development, emails are captured by a local test mail inbox rather than delivered.
- The web interface is the Next.js application in the `TaskTracker-Frontend` repository (development address `http://localhost:3000`). Its base address, including any configured base path, is set per environment so links in emails point to the correct reset and task pages.
- Emails are plain, English-only, and use a simple consistent layout; branding and localization are out of scope.
- Users cannot opt out of assignment or removal emails in this feature (notification preferences are out of scope).
- Only task assignment changes trigger notification emails (including automatic unassignment caused by a membership change); comments, status changes, due-date reminders and the membership change itself do not.
- Changing a password while signed in (knowing the current password) remains out of scope.
- Reset link lifetime (60 minutes) and request limit (3 per 15 minutes) are reasonable defaults and may be tuned by configuration.
