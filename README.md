# Microsoft 365 Daily Activity

A **Blazor Server** web app built on **.NET 10** that fetches and displays your Microsoft 365 activity for any selected date — Teams messages, calendar events, emails, and Azure DevOps commits — all in one place via the Microsoft Graph API.

---

## Features

| Source | What is fetched |
|---|---|
| 💬 **Teams Messages** | 1:1 chats, group chats, and channel messages |
| 📅 **Calendar** | All meetings and events for the selected day |
| 📧 **Email** | Sent and received messages from Outlook |
| 🔧 **DevOps Commits** | Your commits across all Azure DevOps projects and repos |
| ✅ **Microsoft To Do** | Tasks created or completed on the selected day (read-only) |

- Interactive date picker — browse any past date
- Summary cards showing sent/received counts at a glance
- Microsoft sign-in via interactive browser (OAuth 2.0, token cached in memory)

---

## Tech Stack

| Layer | Technology |
|---|---|
| Framework | .NET 10 / ASP.NET Core |
| UI | Blazor Server + Bootstrap 5 |
| Microsoft 365 API | Microsoft Graph SDK v5 |
| Authentication | Azure.Identity — `InteractiveBrowserCredential` |
| DevOps API | Azure DevOps REST API v7.1 |

---

## Project Structure

```
TeamsMessageFetcher/
├── Program.cs                      # App startup & DI registration
├── App.razor                       # HTML shell (Bootstrap, favicon)
├── Routes.razor                    # Blazor router
├── _Imports.razor                  # Global @using directives
├── appsettings.json                # ASP.NET configuration / legacy import
│
├── Configuration/
│   └── AppConfig.cs                # Reads config from appsettings / env vars
│
├── Models/
│   ├── TeamMessage.cs              # Teams chat/channel message
│   ├── MailMessage.cs              # Email (sent or received)
│   ├── CalendarEvent.cs            # Calendar event / meeting
│   ├── DevOpsCommit.cs            # Azure DevOps commit
│   └── TodoTask.cs                 # Microsoft To Do task
│
├── Graph/
│   ├── GraphClientFactory.cs       # Builds the authenticated GraphServiceClient
│   └── GraphPaginator.cs          # Generic Graph pagination helper
│
├── Fetchers/
│   ├── MessageFetcher.cs           # Fetches Teams chats + channel messages
│   ├── MailFetcher.cs              # Fetches sent and received email
│   ├── CalendarFetcher.cs          # Fetches calendar events
│   ├── DevOpsFetcher.cs           # Fetches DevOps commits via REST API
│   └── TodoFetcher.cs             # Fetches Microsoft To Do tasks
│
├── Services/
│   └── DailyActivityService.cs     # Orchestrates all fetchers; used by the UI
│
├── Components/
│   ├── Layout/
│   │   └── MainLayout.razor        # Top navbar + page wrapper
│   └── Pages/
│       └── Home.razor              # Main page (date picker, cards, sections)
│
└── wwwroot/
    ├── app.css                     # Custom styles
    └── favicon.svg                 # App icon
```

---

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- A Microsoft 365 account (Teams + Outlook + Calendar)
- An Azure AD App Registration — see setup below
- *(Optional)* An Azure DevOps organisation + Personal Access Token

---

## Step 1 — Azure AD App Registration

1. Go to [portal.azure.com](https://portal.azure.com)
2. Navigate to **Microsoft Entra ID** → **App registrations** → **New registration**
3. Fill in:
   - **Name:** `TeamsMessageFetcher` (or any name)
   - **Supported account types:** Single tenant
   - **Redirect URI:** leave blank for now
4. Click **Register**, then copy the **Application (client) ID** and **Directory (tenant) ID**

### Authentication settings

In your app registration → **Authentication**:

- Click **Add a platform** → choose **Mobile and desktop applications**
- Add `http://localhost` as a redirect URI → **Save**
- Under **Advanced settings**, enable **Allow public client flows** → **Save**

### API Permissions

Go to **API permissions** → **Add a permission** → **Microsoft Graph** → **Delegated**:

| Permission | Purpose |
|---|---|
| `User.Read` | Read your profile and get your user ID |
| `Chat.Read` | Read your 1:1 and group chat messages |
| `Chat.ReadBasic` | List your chats |
| `ChannelMessage.Read.All` | Read messages in Teams channels |
| `Team.ReadBasic.All` | List your joined teams and channels |
| `Calendars.Read` | Read your calendar events |
| `Mail.Read` | Read your received emails |
| `Mail.ReadSent` | Read your sent emails |
| `Tasks.Read` | Read your Microsoft To Do tasks |

Click **Grant admin consent** (requires an admin, or request consent from yours).

> **Note:** `ChannelMessage.Read.All` typically requires admin consent in most organisations.

---

## Step 2 — Configure the App

Both applications use the same per-user data directory: `%LOCALAPPDATA%\DailyOverview` on Windows (the platform's local application data directory on other systems). Settings and cached activity are stored in `dailyoverview.db`, and encryption keys in its `keys` subdirectory. To use a different directory, set `DailyOverview__DataDirectory` to the same absolute path for **both** processes.

On the first start, the web app prompts for the tenant and client IDs and saves them. Configure the remaining settings in the web app's Settings page. The MCP server is non-interactive: start the web app first, or provide both IDs through environment variables as described below.

| Key | Required | Description |
|---|---|---|
| `TenantId` | ✅ | Your Azure AD Directory (tenant) ID |
| `ClientId` | ✅ | Your App Registration's Application (client) ID |
| `DevOpsOrganization` | ⬜ Optional | Your Azure DevOps organisation name (e.g. `contoso`) |
| `DevOpsPat` | ⬜ Optional | A PAT with **Code (read)** scope. Commits are skipped if absent. |
| `TodoListName` | ⬜ Optional | Name of the Microsoft To Do list to read tasks from. Defaults to `Tasks`. |

You can also override the IDs using environment variables (and `TEAMS_TODO_LIST` for the To Do list name):

```bash
# Windows
set TEAMS_TENANT_ID=xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx
set TEAMS_CLIENT_ID=xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx

# macOS / Linux
export TEAMS_TENANT_ID="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
export TEAMS_CLIENT_ID="xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx"
```

### Creating an Azure DevOps PAT

1. Go to `https://dev.azure.com/{your-org}` → top-right user icon → **Personal access tokens**
2. Click **New Token**
3. Set **Scopes** → **Code** → **Read**
4. Enter the token in the web app's Settings page. The PAT is stored encrypted in SQLite using ASP.NET Core Data Protection. On Windows the keys are additionally protected by DPAPI for the current user. On other platforms, protect the key directory with appropriate filesystem permissions.

### Upgrading from the previous version

Stop both old applications before upgrading. On first start, the application imports the previous web build's `appsettings.json`, SQLite database and key files into the shared directory; when started from this repository, the web output for the same build configuration is preferred. Otherwise the starting application's output directory is used. An explicit `DailyOverview__DataDirectory` uses that directory's existing data instead of searching other locations. Existing shared databases are never overwritten; if a database already exists, old cache data remains in the old database and a warning is printed.

The legacy JSON's plaintext PAT, if present, is removed only after it has been stored encrypted. Other copies (for example the project source `appsettings.json`, other build directories, and backups) are not modified; inspect and remove any plaintext tokens there separately. Legacy databases and keys are retained. For backups, include both `dailyoverview.db` and `keys`, and remember that Windows DPAPI keys normally require the original user profile to decrypt. Settings changed in one application take effect in the other after restart.

---

## Step 3 — Run

```bash
# Restore packages
dotnet restore

# Start the web server
dotnet run --project TeamsMessageFetcher
```

Then open your browser at **`https://localhost:5001`** (or `http://localhost:5000`).

On first use, clicking **Fetch Activity** opens a Microsoft sign-in browser tab. After signing in, the token is cached in memory for the session — subsequent fetches won't prompt again.

### MCP Server

The standalone `DailyOverview.McpServer` exposes tools over Streamable HTTP at `http://localhost:60714/mcp` (see its launch profile). Start it with:

```powershell
dotnet run --project DailyOverview.McpServer
```

No path is needed when both applications run as the same user. Initialize the shared settings with the web app, or set `TEAMS_TENANT_ID` and `TEAMS_CLIENT_ID` before first startup. Set `Mcp__ApiKey` to require an API key, then provide it using `X-Api-Key` or the `Authorization` header.

The repository `.mcp.json` registers this local HTTP endpoint; start the server before connecting.

- `get_daily_overview`: returns the enabled sections for one date (`yyyy-MM-dd`, default today) as compact JSON. Teams messages contain `bodyPreview` by default rather than `fullBody`; the `messageBodyMode` field identifies the mode. Set `includeFullMessageBodies: true` when full Teams message text is required. Other sections retain their existing fields. Response size depends on the number of entries and is not capped. Fetching still waits for the underlying services and may time out even with a smaller response.
- `start_data_load`: starts a background cache load and returns a `jobId`. Set `startDate` for one day, or also set `endDate` for an inclusive range of up to 14 days. Without dates, today is used. With `refresh: false` (default), sections already in the cache are skipped, including empty results; with `refresh: true`, enabled sections are fetched again. For example: `{"startDate":"2025-01-02","endDate":"2025-01-04","refresh":true}`.
- `get_data_load_status`: accepts the `jobId` and returns `queued`, `running`, `completed`, `completed_with_warnings`, `failed`, or `cancelled`, plus progress, warnings and errors. A section with fetch warnings is not saved, preserving any prior cached data. A failed section does not prevent attempts for other sections or dates.

Multiple jobs may run concurrently, with at most three days loading at once across all background jobs. Sections within a day are processed sequentially; overlapping dates wait for each other. Jobs are held in the server's memory and continue if the MCP client disconnects; stopping or restarting the MCP server cancels them and removes their status. Already saved cache entries remain. Login may open an interactive browser on the server machine. Today's and future entries can be preloaded, but the normal overview deliberately fetches those dates live rather than reading the cache. Only enabled sections are loaded.

The web app does not expose a separate REST API; use the MCP server for client integrations. Microsoft Graph and Azure DevOps are still used as external data sources.

---

## Usage

1. **Select a date** using the date picker (defaults to today)
2. Click **🔍 Fetch Activity** — a spinner shows while data is loading
3. View your activity grouped by source in the five sections below the summary cards

---

## Notes & Limitations

| Topic | Detail |
|---|---|
| **Chat date filtering** | The Graph API does not support `$filter` on chat messages — they are fetched in descending order and filtered client-side. Very active chats may be slower to process. |
| **Token caching** | `InteractiveBrowserCredential` caches the token in memory. Restarting the app requires signing in again. |
| **Rate limits** | The Graph API applies per-user throttling. If you have many teams or channels, occasional `429` responses are automatically retried by the SDK. |
| **Admin consent** | `ChannelMessage.Read.All` and `Mail.Read` typically require admin consent. Contact your Microsoft 365 administrator if permissions are denied. |
| **DevOps commits** | Commits are matched by the email address on your Microsoft 365 account (`me.Mail`). Ensure your DevOps commit author email matches. |
| **To Do filtering** | The Graph To Do API has limited server-side filter support for `createdDateTime`/`completedDateTime`, so tasks are fetched and then filtered client-side for the selected day. |

## Architektur

- `DailyOverview.Core`: Modelle, AppConfig, Interfaces (IActivityCache, IDailyActivityService, IConfigStore)
- `DailyOverview.Infrastructure`: EF Core/SQLite-Cache, Graph-/DevOps-Fetcher, Logging, JsonConfigStore
- `TeamsMessageFetcher` (Web): Blazor-UI, ViewModels (HomeViewModel, SettingsViewModel)
- `DailyOverview.McpServer`: Standalone Streamable-HTTP-MCP-Server mit `get_daily_overview`
- `DailyOverview.Tests`: xUnit v3 + NSubstitute, SQLite In-Memory

Tests ausfuehren: `dotnet test`
