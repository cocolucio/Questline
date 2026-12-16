# convention

A rule the codebase follows — naming, patterns, and where things live.

## Component tests choose the user by subclassing CurrentUserService

What: bUnit tests register a CurrentUserService subclass that overrides the virtual GetAsync to return a chosen User (base ctor gets null! storage) · Why: ProtectedSessionStorage needs real JS interop and data protection, which bUnit cannot drive · Where: tests/Questline.Tests/QuestMapTests.cs, src/Questline/Components/Shared/CurrentUserService.cs
