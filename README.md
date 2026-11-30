# MeetAgain – `split-api` branch

**Group 5 – Ctrl + Alt + Elite** (IT 3206N)
Neil Francis Gabisay (Backend Lead) · Gabriel Sabang (Backend/Algorithm Developer) · Humphrey Manango (Frontend/Feature Developer) · Jericho Andreou (Frontend Lead, UI/UX)

MeetAgain helps friends find a time to meet. This branch separates the Blazor frontend from a dedicated backend API server, and this version is now the live site.

> **Branch purpose:** the original site was a single ASP.NET Core Blazor Server app (tag `single-app-final`). On this branch the application is split into a web server (UI only) and an API server (all business logic and database access), so each can be deployed and scaled on its own and the database credentials live only on the backend.

**Live site:** http://meetagain.ap-southeast-2.elasticbeanstalk.com · **API:** http://meetagain-api.ap-southeast-2.elasticbeanstalk.com

---

## Current status

Last updated: November 30, 2026

**Summary:** the separation is finished. The web server and the backend API run as separate AWS Elastic Beanstalk environments, the public URL serves the new version, and every automated test passed on the live site.

| Area | Status |
|---|---|
| Original app (all 6 checkpoints) | Complete (tag `single-app-final`) |
| Web server / backend API separation | Done and live |
| API on its own Elastic Beanstalk environment (`meetagain-api`) | Live |
| Web server on Elastic Beanstalk, pointed at the API with `Api__BaseUrl` | Live at the public URL (domain swapped Nov 30, 2026) |
| Web app free of Firestore and the Firebase Admin SDK | Done; the Firebase key exists only on the API |
| Security fixes (friends-only invites, RSVP validation, ownership checks) | Done |
| RSVP buttons (Going / Maybe / Can't go) and "Who's coming" list | Done |
| UI redesign (brand palette, logo, icons instead of emoji) | Done, see [UI design](#ui-design) |
| Old single-app environment | Kept 2–3 days as a rollback, then terminate it |
| Load balancer + HTTPS (AWS Certificate Manager) | Planned |
| AWS Secrets Manager for the Firebase service-account credentials | Planned |

**Tests on the live AWS deployment (Nov 30, 2026)**, two test accounts, test data deleted afterwards:

| Suite | Result |
|---|---|
| API checks: friends, availability, Find Best Times, meetup create/RSVP/edit/delete, notifications, permission checks | 28/28 passed |
| Anonymous access: `/` and `/health` return 200; protected endpoints return 401 without a valid token | Passed |
| Browser: login and all 8 pages for both accounts | 20/20 passed |
| Browser: full user flow (landing, availability, Find Best Times, create and invite, edit, delete, calendar, log out) | 13/13 passed |
| Browser: RSVP flow (Going, persists, change to Maybe, organizer notified) | 10/10 passed |

---

## Solution structure

```
MeetAgain-neil/
├── MeetAgain.Server   Blazor Server web app (UI only, no database access)
│                      wwwroot/css/site.css = theme, wwwroot/assets = logo and favicon
├── MeetAgain.Api      ASP.NET Core Web API (business logic, token verification, Firestore)
└── MeetAgain.Shared   Request/response models used by both projects
```

```
Browser
  │  SignalR (Blazor UI)
  ▼
MeetAgain.Server (web) ── HTTP/JSON + Bearer Firebase ID token ──▶ MeetAgain.Api
  │                                                                   │
  │ login / sign-up via Firebase REST (public API key)                │ verifies the token,
  ▼                                                                   │ enforces ownership
Firebase Authentication                                               ▼
                                                              Cloud Firestore
```

| Piece | Holds | Does not hold |
|---|---|---|
| Web (Blazor) | Pages, UI, the user's ID token, the public Firebase web API key | Firestore access, Admin SDK, service-account key |
| API | Service logic, token verification, ownership checks, Firestore credentials | The UI |
| Shared | Models | Logic |

The two servers communicate over plain HTTP with JSON (`HttpClient` via `IHttpClientFactory` and `System.Net.Http.Json`). The web app's `ApiClient` attaches `Authorization: Bearer <Firebase ID token>` to every call.

---

## Configuration

**Web (`MeetAgain.Server`)**

| Setting | Purpose |
|---|---|
| `Firebase:ApiKey` | Public Firebase web key (login and sign-up REST calls) |
| `Firebase:ProjectId` | Used to check the token's issuer and audience |
| `Api:BaseUrl` | Where MeetAgain.Api is hosted (on AWS: environment property `Api__BaseUrl`) |

The web app starts only if all three are set. It needs no service-account key.

**API (`MeetAgain.Api`)**

| Setting | Purpose |
|---|---|
| `FIREBASE_CREDENTIALS_B64` | Base64 of the Firebase service-account JSON (AWS). On a laptop, `Firebase:CredentialsFile` points to a local file instead |
| `Firebase:ProjectId` | Firestore project and token issuer/audience (`meetagain-50f2b`) |
| `Cors:AllowedOrigins` | Optional. Browser origins of other websites allowed to call the API (e.g. `Cors__AllowedOrigins__0=https://site.com`). None by default; the Blazor app calls server-to-server and doesn't need it |

Never commit the service-account credentials to the repository. On AWS they are supplied as Elastic Beanstalk environment properties (Secrets Manager is planned).

---

## Run locally

Use two terminals. Both programs stay running.

```bash
# Terminal 1: API
dotnet run --project MeetAgain.Api --urls http://localhost:5100

# Terminal 2: web app
dotnet run --project MeetAgain.Server
```

Local runs use the live Firestore project, so use clearly named test accounts and test data.

**Quick API check** (from a third terminal):

```bash
curl -i http://localhost:5100/health            # 200 {"status":"ok"}
curl -i http://localhost:5100/api/meetups       # 401 without a token
```

To call protected endpoints, sign in to Firebase (`accounts:signInWithPassword`) to get an ID token and send it as `Authorization: Bearer <token>`. Tokens expire after about an hour. Never paste tokens or passwords into chat, issues or commits.

---

## API endpoints

All endpoints require a valid Firebase ID token except `/` and `/health`.

### Program.cs (minimal APIs)

| Method | Route | Description |
|---|---|---|
| GET | `/` | Health check for the load balancer (anonymous) |
| GET | `/health` | Health check (anonymous) |
| GET | `/api/me` | Get signed-in user info (authorized) |

### UsersController (`api/users`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/users/me` | Get current user profile (404 if none exists) |
| POST | `/api/users/me` | Save/update current user profile (uid and email come from the token) |

### MeetupsController (`api/meetups`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/meetups` | Get current user's meetups |
| POST | `/api/meetups` | Create meetup |
| GET | `/api/meetups/{id}` | Get meetup record (with permission check) |
| GET | `/api/meetups/{id}/detail` | Get meetup detail (creator or participants only) |
| POST | `/api/meetups/{id}/respond` | RSVP / respond to meetup |
| PUT | `/api/meetups/{id}` | Update meetup (creator only, checked against the stored record) |
| DELETE | `/api/meetups/{id}` | Delete meetup (creator only) |

### FriendsController (`api/friends`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/friends` | Get current user's friends |
| DELETE | `/api/friends/{friendId}` | Remove friend |
| GET | `/api/friends/requests` | Get pending friend requests |
| POST | `/api/friends/requests` | Send friend request |
| POST | `/api/friends/requests/{fromUserId}/accept` | Accept friend request |
| POST | `/api/friends/requests/{fromUserId}/reject` | Reject friend request |
| GET | `/api/friends/search?email=` | Search user by email |

### GroupsController (`api/groups`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/groups` | Get current user's groups |
| POST | `/api/groups` | Create group |
| GET | `/api/groups/{id}` | Get group detail |
| GET | `/api/groups/{id}/member-ids` | Get group member IDs |
| POST | `/api/groups/{id}/members` | Add members to group |
| DELETE | `/api/groups/{id}/members/{memberId}` | Remove member from group |
| DELETE | `/api/groups/{id}` | Delete group |

### AvailabilityController (`api/availability`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/availability/{userId}` | Get user availability (permission-checked) |
| PUT | `/api/availability` | Save user availability |
| POST | `/api/availability/best-times` | Find best meetup times |

### NotificationsController (`api/notifications`)

| Method | Route | Description |
|---|---|---|
| GET | `/api/notifications` | Get current user's notifications |
| GET | `/api/notifications/unread-count` | Get unread notification count |
| POST | `/api/notifications/{id}/read` | Mark notification as read |
| POST | `/api/notifications/read-all` | Mark all notifications as read |
| DELETE | `/api/notifications/{id}` | Delete notification |

---

## Security notes

- The API is the security boundary. The web app cannot read or write Firestore, and the API decides what each signed-in user may do.
- User identity (uid, email) always comes from the verified token, never from the request body.
- Meetup update and delete check ownership against the stored meetup, not the client's copy. Meetup detail is limited to the creator and participants.
- The web server only checks a token's expiry, issuer and audience to build the UI's claims. It does not verify the signature. The API verifies the signature on every call.

- `POST /api/meetups` returns 400 if any invitee is not in the caller's friends list.
- `POST /api/meetups/{id}/respond` returns 400 unless the status is `accepted`, `declined` or `maybe`.

**Known items to review**
- Time zones: Blazor Server formats times with the server's clock, which is UTC on AWS. Meetup times display as entered, but the countdown and the "past event" check are 8 hours off for users in the Philippines. Fix by storing the user's time zone (or converting in the browser).
- Scheduling algorithm: if one participant has a meetup at a given time, every participant is treated as busy then (the conflict check does not filter by person).
- `POST /api/availability/best-times` accepts any user IDs, so it could reveal a non-friend's free times. It should be limited to the caller and their friends.
- `GET /api/groups/{id}` and `/api/groups/{id}/member-ids` do not check membership, so any signed-in user who knows a group's ID can read it.
- Web server to API traffic is plain HTTP until HTTPS is added, so ID tokens travel unencrypted between the two servers.
- Blazor's protected browser storage uses ASP.NET Data Protection keys that live on the instance's disk by default, so users are signed out after a redeploy or when running more than one instance.
- If the web environment ever runs on more than one instance, the load balancer needs sticky sessions because Blazor Server keeps a SignalR connection to one instance.

---

## Deployment

Both servers run in the Elastic Beanstalk application `meetagain` (region ap-southeast-2, platform .NET 9 on Amazon Linux 2023).

| Environment | Runs | Environment properties |
|---|---|---|
| `meetagain-api` | `MeetAgain.Api` (upload `meetagain-api.zip`) | `FIREBASE_CREDENTIALS_B64`, `Firebase__ProjectId` |
| Web environment at the public URL (`meetagain.ap-southeast-2.elasticbeanstalk.com`) | `MeetAgain.Server` (upload `meetagain-web.zip`) | `Api__BaseUrl` = the API URL; no Firebase credentials |
| Old single app (now on the staging URL) | Original app, rollback only | Terminate after 2–3 days |

**Redeploy after a change.** Build the zips from the solution folder, then use *Upload and deploy* on the environment that changed (a UI-only change needs only the web zip):

```bash
dotnet publish MeetAgain.Api    -c Release -o publish/api
dotnet publish MeetAgain.Server -c Release -o publish/web
# add a Procfile to each folder (web: dotnet MeetAgain.Api.dll / web: dotnet MeetAgain.Server.dll)
# zip the CONTENTS of each folder (not the folder itself) with forward-slash paths
```

**Rollback.** While the old environment exists, *Actions → Swap environment domain* between the two web environments points the public URL back at the old app.

**Next steps**
1. Terminate the old single-app environment once the new site has run cleanly for 2–3 days.
2. **HTTPS.** Add a load balancer with an AWS Certificate Manager certificate, then change `Api__BaseUrl` to `https://`. Enable sticky sessions if the web environment ever runs more than one instance.
3. **Secrets Manager.** Move `FIREBASE_CREDENTIALS_B64` into AWS Secrets Manager.
4. **Lock down the API (optional).** Allow inbound traffic to the API's security group only from the web environment's security group.
---

## Stack

.NET 9 · ASP.NET Core Blazor Server · ASP.NET Core Web API · Firebase Authentication · Cloud Firestore · AWS Elastic Beanstalk · Amazon CloudWatch · Bootstrap 5 · Bootstrap Icons
