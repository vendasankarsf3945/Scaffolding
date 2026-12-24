// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.DotNet.Scaffolding.Shared.ProjectModel;
using Microsoft.VisualStudio.Web.CodeGeneration;
using Microsoft.VisualStudio.Web.CodeGeneration.Utils;
using Newtonsoft.Json;
using Xunit;

namespace Microsoft.VisualStudio.Web.CodeGenerators.Mvc
{
    public class RoslynWorkspaceTests
    {
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(true, true)]
        public async Task CompilationRunsSourceGeneratorsAfterDocumentChanges(bool includeGeneratorInputs, bool separateDependency)
        {
            using var files = new TemporaryFileProvider();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path))
                .ToArray();

            var helperDirectory = separateDependency
                ? Directory.CreateDirectory(Path.Combine(files.Root, "shared dependencies")).FullName
                : files.Root;
            var helperPath = Path.Combine(helperDirectory, "GeneratorDependency.dll");
            EmitAssembly("GeneratorDependency", "public static class GeneratorDependency { public static string Value => \"7\"; }", helperPath, references);
            var generatorPath = Path.Combine(files.Root, "TestGenerator.dll");
            EmitAssembly("TestGenerator", @"
using System.Linq;
using Microsoft.CodeAnalysis;

[Generator]
public sealed class TestGenerator : ISourceGenerator
{
    public void Initialize(GeneratorInitializationContext context) { }

    public void Execute(GeneratorExecutionContext context)
    {
        var value = GeneratorDependency.Value;
        if (context.AnalyzerConfigOptions.GlobalOptions.TryGetValue(""build_property.TestValue"", out var configuredValue))
        {
            value = configuredValue + context.AdditionalFiles.Single().GetText().ToString();
        }

        context.AddSource(""Probe.g.cs"", ""public partial class Probe { public static partial int Value() => "" + value + ""; }"");
    }
}", generatorPath, references.Append(MetadataReference.CreateFromFile(helperPath)).ToArray());

            files.Add("Probe.cs", "public partial class Probe { public static partial int Value(); }");
            files.Add("values.txt", "2");
            files.Add("generator.globalconfig", "is_global = true\nbuild_property.TestValue = 4\n");
            var context = new CommonProjectContext
            {
                ProjectName = "Test",
                AssemblyName = "Test",
                ProjectFullPath = Path.Combine(files.Root, "Test.csproj"),
                CompilationItems = new[] { "Probe.cs" },
                CompilationAssemblies = references.Select(reference => new ResolvedReference(
                    Path.GetFileName(reference.FilePath), reference.FilePath)),
                AnalyzerItems = separateDependency
                    ? new[] { "TestGenerator.dll", generatorPath, helperPath }
                    : new[] { "TestGenerator.dll", generatorPath },
                AdditionalFiles = includeGeneratorInputs ? new[] { "values.txt" } : null,
                AnalyzerConfigFiles = includeGeneratorInputs ? new[] { "generator.globalconfig" } : null
            };

            var transferredContext = JsonConvert.DeserializeObject<CommonProjectContext>(
                System.Text.Json.JsonSerializer.Serialize(context));
            using var workspace = new RoslynWorkspace(transferredContext.AddPackageDependencies(null));
            var project = workspace.CurrentSolution.Projects.Single();
            var compilation = await project.GetCompilationAsync();
            AssertCompiles(compilation);
            var generated = Assert.Single(await project.GetSourceGeneratedDocumentsAsync());
            Assert.Contains(includeGeneratorInputs ? "=> 42;" : "=> 7;", (await generated.GetTextAsync()).ToString());

            var document = project.Documents.Single();
            var updatedProject = project.Solution.WithDocumentText(document.Id, SourceText.From(
                "public partial class Probe { public static partial int Value(); public int Other => Value(); }"))
                .GetProject(project.Id);
            AssertCompiles(await updatedProject.GetCompilationAsync());
            var invalidProject = updatedProject.AddDocument("Invalid.cs", "public class Invalid { public UnknownType Value; }").Project;
            Assert.Contains((await invalidProject.GetCompilationAsync()).GetDiagnostics(), diagnostic => diagnostic.Id == "CS0246");
        }

        private static void EmitAssembly(string name, string source, string path, MetadataReference[] references)
        {
            var compilation = CSharpCompilation.Create(name,
                new[] { CSharpSyntaxTree.ParseText(source) },
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            var result = compilation.Emit(path);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        }

        private static void AssertCompiles(Compilation compilation)
        {
            using var stream = new MemoryStream();
            var result = compilation.WithOptions(compilation.Options.WithOutputKind(OutputKind.DynamicallyLinkedLibrary)).Emit(stream);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        }
    }
}
