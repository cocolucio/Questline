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
| Riley Novak | Newcomer | Graduated                                                                |
| Sam Ortiz   | Buddy    | Buddy of both newcomers                                                  |
| Morgan Lee  | Lead     | Owns the "Standard onboarding" template and the "Acme Storefront" demo project |

Your choice is kept per browser tab: reloading keeps it, a new tab asks again. Use **Switch** in the header to choose someone else.

## Reset the demo

Stop the app, delete `src/Questline/questline.db` (and any `questline.db-*` files next to it) and run it again.

## Layout

- `src/Questline/Domain`: entities and the quest rules (unlocking, XP, badges, progress, graduation). Pure C#, no UI and no EF.
- `src/Questline/Infrastructure`: EF Core (SQLite, created with `EnsureCreated`, no migrations), demo seed, mission completion and quest state services, GitHub contracts.
- `src/Questline/Components`: Blazor (interactive server) pages and components using MudBlazor.
- `tests/Questline.Tests`: xUnit unit tests and `WebApplicationFactory` integration tests.
