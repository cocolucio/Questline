# gotcha

A non-obvious pitfall or trap, learned the hard way.

## Test project needs the ASP.NET Core framework reference

What: tests/Questline.Tests declares `<FrameworkReference Include="Microsoft.AspNetCore.App" />` · Why: the test project uses the plain Microsoft.NET.Sdk, so MudBlazor's transitive Microsoft.AspNetCore.Components.Web 10.0.1 brings in Microsoft.Extensions.Validation 10.0.1, which has a known high-severity vulnerability (NU1903); the Web project doesn't see it because the shared framework replaces those packages there · Where: tests/Questline.Tests/Questline.Tests.csproj · Learned: a test project that references a web project should also reference Microsoft.AspNetCore.App, so its packages resolve the same way the web project's do
## Overlapping ProgressChanged reloads can leave a page on stale state

What: Pages built on ProgressAwareComponentBase that reload in OnProgressChangedAsync must drop the result of any load superseded by a newer notification (e.g. a load counter checked after the await) · Why: two quick completions start two reloads; the older can finish last and overwrite the newer state, so the map stayed on pre-completion data — found by a flaky bUnit test, not by reading the code · Where: src/Questline/Components/Pages/QuestMap.razor (OnProgressChangedAsync) · Learned: any await-then-assign handler fed by a singleton event needs last-wins protection
## bUnit tests that render MudBlazor inputs must dispose asynchronously

What: a BunitContext test class whose components render MudTextField/MudSelect etc. implements IAsyncLifetime and disposes via `await DisposeAsync()` instead of overriding Dispose(bool) · Why: those inputs register MudBlazor.PointerEventsNoneService, which only implements IAsyncDisposable, so xUnit's synchronous Dispose throws and fails every test · Where: tests/Questline.Tests/ProjectEditorPageTests.cs · Learned: the QuestMap tests got away with sync Dispose only because that page renders no Mud inputs
## bUnit tests that render MudRadio must dispose asynchronously

What: a BunitContext test class whose components render MudRadio/MudRadioGroup implements IAsyncLifetime and does its cleanup in `IAsyncLifetime.DisposeAsync` (await the context's DisposeAsync, then delete the SQLite file) instead of overriding Dispose(bool) · Why: MudRadio pulls in MudBlazor's KeyInterceptorService, which only implements IAsyncDisposable; xUnit's synchronous Dispose then throws "type only implements IAsyncDisposable" and fails every test in the class · Where: tests/Questline.Tests/QuizComponentTests.cs · Learned: QuestMapTests' sync Dispose(bool) pattern only works while no rendered component uses an async-only MudBlazor service
## Integration tests load the developer's GitHub user-secrets

What: Tests built on QuestlineAppFactory that depend on GitHub being configured or not must set GitHubOptions themselves (services.Configure<GitHubOptions>) and replace IGitHubActivityService · Why: WebApplicationFactory runs the app in Development, which loads the project's user-secrets, so a token a developer set for the demo would turn "not configured" tests into real GitHub calls · Where: tests/Questline.Tests/GitHubNotConfiguredTests.cs, GitHubPollerTests.cs, src/Questline/Questline.csproj (UserSecretsId) · Learned: never assume the test host's configuration is empty
## Static SSR pages can't use MainLayout or Navigation.NotFound()

What: pages marked `[ExcludeFromInteractiveRouting]` (App.razor then renders them as static SSR) must use PublicLayout, and signal 404 by setting the cascaded HttpContext's status code rather than calling Navigation.NotFound() · Why: MainLayout reads ProtectedSessionStorage in OnInitializedAsync, which throws in a static render; NotFound() renders NotFound.razor (MainLayout) in that same static render, so it returned 500 · Where: src/Questline/Components/Pages/Graduation.razor, src/Questline/Components/Layout/PublicLayout.razor, src/Questline/Components/App.razor · Learned: anything in a static page's render tree must avoid JS interop, including the not-found page
## Dockerfile must not publish with --no-restore after a csproj-only restore

What: the Dockerfile's `dotnet publish` runs its own restore after the sources are copied (no `--no-restore`) · Why: the SDK only restores the Microsoft.AspNetCore.App.Internal.Assets pack, which supplies `_framework/blazor.web.js`, when the project has .razor files (RequiresAspNetWebAssets). The restore layer sees only the csproj, so publishing with --no-restore produced an image where blazor.web.js returned 404 and no circuit ever started, while the build and /healthz looked fine · Where: Dockerfile · Learned: check a Blazor container image by loading the page in a browser, not just by the HTTP status

## bUnit tests that pick a user need a real ProtectedSessionStorage

What: to exercise CurrentUserService.SetAsync/ClearAsync in bUnit (e.g. picking a user on Home), construct it with `new ProtectedSessionStorage(JSInterop.JSRuntime, new EphemeralDataProtectionProvider())` and loose JSInterop, and register it in the test constructor · Why: the usual `new CurrentUserService(null!, null!, null!)` throws on SetAsync, and BunitContext refuses new service registrations once any service has been resolved (the constructors resolve the DbContext factory to seed) · Where: tests/Questline.Tests/HomePageTests.cs, src/Questline/Components/Shared/CurrentUserService.cs
## A confirm-before-off MudSwitch shows "off" after Cancel unless it is rebuilt

What: a MudSwitch with Value + ValueChanged that only asks for confirmation (doesn't save) needs `@key` tied to the confirm flag, e.g. `@key="_confirmDueDatesOff"` · Why: MudBlazor keeps the clicked value internally and ignores the unchanged Value parameter on re-render, so after Cancel the switch looks off while the project is on, and the next "off" click fires no ValueChanged · Where: src/Questline/Components/Pages/ProjectEditor.razor (Due dates switch) · Learned: the Awards switch on the same page uses the pattern without the key and has this bug; a bUnit test that cancels then checks the `checked` attribute catches it
