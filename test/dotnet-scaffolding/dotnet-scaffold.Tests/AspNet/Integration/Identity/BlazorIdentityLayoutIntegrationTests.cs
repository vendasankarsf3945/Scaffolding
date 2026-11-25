// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.IO;
using System.Threading.Tasks;
using Microsoft.DotNet.Tools.Scaffold.Tests.Helpers;
using Xunit;

namespace Microsoft.DotNet.Tools.Scaffold.Tests.AspNet.Integration.Identity;

public class BlazorIdentityLayoutIntegrationTests : BlazorIdentityIntegrationTestsBase
{
    protected override string TargetFramework => "net8.0";
    protected override string TestClassName => nameof(BlazorIdentityLayoutIntegrationTests);

    [Theory]
    [InlineData(true, false, "Shared")]
    [InlineData(false, true, "Components.Layout")]
    [InlineData(true, true, "Components.Layout")]
    public async Task Scaffold_BlazorIdentity_UsesExistingServerLayout(
        bool hasSharedLayout, bool hasComponentsLayout, string layoutNamespace)
    {
        File.WriteAllText(_testProjectPath, ProjectContent);
        File.WriteAllText(Path.Combine(_testProjectDir, "NuGet.config"), ScaffoldCliHelper.StableNuGetConfig);
        File.WriteAllText(Path.Combine(_testProjectDir, "Program.cs"), """
            using TestProject.Components;

            var builder = WebApplication.CreateBuilder(args);
            builder.Services.AddRazorComponents().AddInteractiveServerComponents();
            var app = builder.Build();
            app.MapRazorComponents<App>().AddInteractiveServerRenderMode();
            app.Run();
            """);
        ScaffoldCliHelper.SetupBlazorProjectStructure(_testProjectDir);
        if (hasSharedLayout)
        {
            var sharedDirectory = Directory.CreateDirectory(Path.Combine(_testProjectDir, "Shared"));
            File.WriteAllText(Path.Combine(sharedDirectory.FullName, "MainLayout.razor"),
                ScaffoldCliHelper.GetMainLayoutRazor());
        }

        if (!hasComponentsLayout)
        {
            Directory.Delete(Path.Combine(_testProjectDir, "Components"), recursive: true);
            File.WriteAllText(Path.Combine(_testProjectDir, "_Imports.razor"),
                ScaffoldCliHelper.GetBlazorImportsRazor() + "@using TestProject.Shared\n");
            File.WriteAllText(Path.Combine(_testProjectDir, "App.razor"), """
                <Router AppAssembly="typeof(Program).Assembly">
                    <Found Context="routeData">
                        <RouteView RouteData="routeData" DefaultLayout="typeof(MainLayout)" />
                    </Found>
                </Router>
                """);
            var pagesDirectory = Directory.CreateDirectory(Path.Combine(_testProjectDir, "Pages"));
            File.WriteAllText(Path.Combine(pagesDirectory.FullName, "_Host.cshtml"), """
                @page "/"
                @namespace TestProject.Pages
                @addTagHelper *, Microsoft.AspNetCore.Mvc.TagHelpers
                <component type="typeof(TestProject.App)" render-mode="ServerPrerendered" />
                """);
            File.WriteAllText(Path.Combine(_testProjectDir, "Program.cs"), """
                var builder = WebApplication.CreateBuilder(args);
                builder.Services.AddRazorPages();
                builder.Services.AddServerSideBlazor();
                var app = builder.Build();
                app.MapBlazorHub();
                app.MapFallbackToPage("/_Host");
                app.Run();
                """);
            Assert.False(File.Exists(Path.Combine(_testProjectDir, "Components", "Routes.razor")));
        }

        var (exitCode, output, error) = await ScaffoldCliHelper.RunScaffoldAsync(
            TargetFramework,
            "blazor-identity",
            "--project", _testProjectPath,
            "--dataContext", "TestDbContext",
            "--dbProvider", "sqlite-efcore");

        Assert.True(exitCode == 0, $"CLI scaffold should succeed.\nOutput: {output}\nError: {error}");
        Assert.Contains($"@layout TestProject.{layoutNamespace}.MainLayout",
            File.ReadAllText(Path.Combine(_testProjectDir, "Components", "Account", "Shared", "AccountLayout.razor")));

        var (buildExitCode, buildOutput, buildError) = await RunBuildAsync(_testProjectDir);
        Assert.True(buildExitCode == 0,
            $"Project should build after scaffolding.\nOutput: {buildOutput}\nError: {buildError}");
    }
}
