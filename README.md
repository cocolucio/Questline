# Questline
Turn project onboarding into an adventure: quests, XP and badges that complete themselves when you make your first commit or PR.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (pinned in `global.json`)

## Run

```sh
dotnet run --project src/Questline
```

On first start the app creates `src/Questline/questline.db` (SQLite) and seeds a demo. Open the URL printed in the console, pick a role, then a user. No login and no other setup is needed.

## Test

```sh
dotnet test
```

## Demo users

| User        | Role     | State                                                                    |
|-------------|----------|--------------------------------------------------------------------------|
| Jamie Chen  | Newcomer | Mid-quest: level 1 done, level 2 in progress, one mission awaiting approval |
| Riley Novak | Newcomer | Graduated; one award delivered, one requested                            |
| Sam Ortiz   | Buddy    | Buddy of both newcomers                                                  |
| Morgan Lee  | Lead     | Owns the "Standard onboarding" template and the "Acme Storefront" demo project |

Your choice is kept per browser tab: reloading keeps it, a new tab asks again. Use **Switch** in the header to choose someone else.

## Reset the demo

Stop the app, delete `src/Questline/questline.db` (and any `questline.db-*` files next to it) and run it again.

The database is created from the model with `EnsureCreated`, without migrations, so an existing file never gets new tables or columns. A `questline.db` created before Awards or due dates were added must be deleted this way, or the app fails when it reads awards or missions.

## GitHub

The "Make your first commit" (AutoCommit) and "Get your first PR merged" (AutoPr) missions complete themselves. Every 60 seconds the app checks one GitHub repository for each newcomer who has a GitHub username:

- **AutoCommit**: the repository has at least one commit whose author is the newcomer's GitHub login.
- **AutoPr**: the repository has at least one merged pull request opened by the newcomer.

A mission is only checked once its level is unlocked. When it completes, an open quest map updates without a refresh.

### Configure

Two settings, never committed to the repository:

- `GitHub:Token`: a GitHub personal access token.
- `GitHub:Repo`: the repository to watch, as `owner/name`.

With `dotnet user-secrets` (kept outside the repository, used when running in Development, which `dotnet run` does by default):

```sh
dotnet user-secrets --project src/Questline set "GitHub:Token" "<your token>"
dotnet user-secrets --project src/Questline set "GitHub:Repo" "owner/name"
```

Or with environment variables (bash, then PowerShell):

```sh
export GitHub__Token="<your token>"
export GitHub__Repo="owner/name"
```

```powershell
$env:GitHub__Token = "<your token>"
$env:GitHub__Repo = "owner/name"
```

Restart the app after changing them.

### Token permissions

The token only needs read access to the repository's contents (commits) and pull requests:

- Fine-grained token: select the repository, then **Contents: Read-only** and **Pull requests: Read-only**.
- Classic token: no scope for a public repository; `repo` for a private one.

### Not configured

If the token or the repository is missing, the app still runs but makes no GitHub calls (unauthenticated calls are limited to 60 per hour). Auto missions then show "GitHub not configured" and never complete. A newcomer with no GitHub username sees "Ask your lead to set your GitHub username". Errors from GitHub (rate limit, network, unknown repository, invalid token) are logged with the repository and username, and the next check goes on.

## Deploy to Render

The repository includes a `Dockerfile` and a `render.yaml` Blueprint for one free Render web service. It is built with Docker, redeployed on every push to `main` and health-checked at `/healthz`.

1. Sign in to [Render](https://render.com) with GitHub and give it access to this repository.
2. Choose **New > Blueprint**, select the repository and apply `render.yaml`. Or create a **Web Service** by hand: pick the repository, Docker runtime, the **Free** instance type, branch `main` and health check path `/healthz`.
3. Open the `onrender.com` URL once the first deploy finishes.

What to expect on the free tier:

- **Sleep**: the instance sleeps after 15 minutes without traffic. The next visit wakes it, which takes about 30–60 seconds.
- **Data resets**: the disk is not kept. The SQLite database is recreated and reseeded with the demo data on every restart and deploy, so changes made in the demo do not last.
- **No login**: anyone with the link can pick any user, including the lead.

To make the GitHub missions work, open the service in Render, go to **Environment** and add two secret environment variables. Never commit them to the repository or put them in `render.yaml`:

- `GitHub__Token`: a GitHub personal access token (see [Token permissions](#token-permissions)).
- `GitHub__Repo`: the repository to watch, as `owner/name`.

Saving them redeploys the service. Without them, auto missions show "GitHub not configured".

## Layout

- `src/Questline/Domain`: entities and the quest rules (unlocking, XP, badges, progress, graduation). Pure C#, no UI and no EF.
- `src/Questline/Infrastructure`: EF Core (SQLite, created with `EnsureCreated`, no migrations), demo seed, mission completion and quest state services, GitHub activity (Octokit) and the 60s poller.
- `src/Questline/Components`: Blazor (interactive server) pages and components using MudBlazor.
- `tests/Questline.Tests`: xUnit unit tests and `WebApplicationFactory` integration tests.
