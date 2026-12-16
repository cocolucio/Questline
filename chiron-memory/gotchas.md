# gotcha

A non-obvious pitfall or trap, learned the hard way.

## Test project needs the ASP.NET Core framework reference

What: tests/Questline.Tests declares `<FrameworkReference Include="Microsoft.AspNetCore.App" />` · Why: the test project uses the plain Microsoft.NET.Sdk, so MudBlazor's transitive Microsoft.AspNetCore.Components.Web 10.0.1 brings in Microsoft.Extensions.Validation 10.0.1, which has a known high-severity vulnerability (NU1903); the Web project doesn't see it because the shared framework replaces those packages there · Where: tests/Questline.Tests/Questline.Tests.csproj · Learned: a test project that references a web project should also reference Microsoft.AspNetCore.App, so its packages resolve the same way the web project's do
