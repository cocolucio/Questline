# convention

A rule the codebase follows — naming, patterns, and where things live.

## Component tests choose the user by subclassing CurrentUserService

What: bUnit tests register a CurrentUserService subclass that overrides the virtual GetAsync to return a chosen User (base ctor gets null! storage) · Why: page tests only need a chosen user, and the storage path is covered separately; to test the real service, build ProtectedSessionStorage on bUnit's JSInterop.JSRuntime with an EphemeralDataProtectionProvider and stub "sessionStorage.getItem" · Where: tests/Questline.Tests/QuestMapTests.cs, tests/Questline.Tests/CurrentUserServiceTests.cs, src/Questline/Components/Shared/CurrentUserService.cs
