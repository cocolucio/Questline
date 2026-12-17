# decision

A choice made and the reasoning behind it — the path taken over the alternatives.

## Help page gets the user's role from the query string, and shows numbers from the rule constants

What: /help is static SSR in PublicLayout; MainLayout's "?" button links to /help?role=<role>#<role> and the page highlights that role. Every number on it (levels, XP range, quiz sizes, GitHub check interval) is rendered from ProjectRules, QuizRules and GitHubPoller.Interval, and role texts come from Components/Shared/RoleInfo, shared with the home page · Why: a static page has no circuit, so it can't read the chosen user from ProtectedSessionStorage; it must stay static so anyone can open it without picking a user. Constants keep the help from drifting when a rule changes · Where: src/Questline/Components/Pages/Help.razor, src/Questline/Components/Layout/MainLayout.razor (HelpUrl), src/Questline/Components/Shared/RoleInfo.cs, tests/Questline.Tests/HelpPageTests.cs · Learned: when a rule's text changes, update the help page; when its number changes, nothing needs updating
