using System.Diagnostics;
using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NuGet.Frameworks;

namespace ServiceComposer.AspNetCore.SourceGeneration.Tests;

static class StringExtensions
{
    public static string NormalizeLineEndings(this string text)
    {
        return text.Replace("\r\n", "\n").Replace("\r", "\n");
    }
}

public class Tester
{
    static (Version Version, string Name) GetTargetFramework()
    {
        var targetFrameworkAttribute = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<TargetFrameworkAttribute>();
        Debug.Assert(targetFrameworkAttribute?.FrameworkName != null, "targetFrameworkAttribute?.FrameworkName != null");
        var framework = new FrameworkName(targetFrameworkAttribute.FrameworkName);
        return (framework.Version, targetFrameworkAttribute.FrameworkName);
    }
    
    static bool IsManagedAssembly(string path)
    {
        try
        {
            AssemblyName.GetAssemblyName(path);
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    static Compilation CreateCompilation(string source, string assemblyName = "TestAssembly")
    {
        var compilation = CSharpCompilation.Create(
            assemblyName: assemblyName,
            syntaxTrees: [CSharpSyntaxTree.ParseText(source)],
            references:
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(Enumerable).Assembly.Location),
                MetadataReference.CreateFromFile(typeof(CompositionHandlerAttribute).Assembly.Location)
            ],
            options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        
        var references = new List<MetadataReference>();
        
        var trustedPlatformAssemblies = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")?.ToString()?.Split(Path.PathSeparator);
        if (trustedPlatformAssemblies != null)
        {
            var frameworkReferences = trustedPlatformAssemblies
                .Where(r => Path.GetFileName(r).StartsWith("System.") || 
                            Path.GetFileName(r) == "mscorlib.dll" ||
                            Path.GetFileName(r) == "netstandard.dll")
                .Select(p => MetadataReference.CreateFromFile(p));
            references.AddRange(frameworkReferences);
        }
        
        // The ASP.NET Core shared framework is installed next to the .NET one the tests
        // run on, e.g. <dotnet root>/shared/Microsoft.NETCore.App/10.0.x and
        // <dotnet root>/shared/Microsoft.AspNetCore.App/10.0.x
        var netCoreAppPath = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var aspNetCorePath = Path.GetFullPath(Path.Combine(netCoreAppPath, "..", "..", "Microsoft.AspNetCore.App"));
        if (!Directory.Exists(aspNetCorePath))
        {
            throw new DirectoryNotFoundException($"Could not find ASP.NET Core shared framework directory: {aspNetCorePath}");
        }

        if (Directory.Exists(aspNetCorePath))
        {
            var targetFrameworkVersion = GetTargetFramework();
            var latestPatch = Directory.GetDirectories(aspNetCorePath)
                .Select(d => new Version(Path.GetFileName(d)))
                .Where(v => v.Major == targetFrameworkVersion.Version.Major)
                .Max();

            Debug.Assert(latestPatch != null, nameof(latestPatch) + " != null");
            var aspNetCoreAssemblies = Directory.GetFiles(
                Path.Combine(aspNetCorePath, latestPatch.ToString()),
                "*.dll"
            );
            
            // On Windows, the shared framework also contains native libraries,
            // e.g. aspnetcorev2_inprocess.dll, that can't be referenced.
            foreach (var assembly in aspNetCoreAssemblies.Where(IsManagedAssembly))
            {
                references.Add(MetadataReference.CreateFromFile(assembly));
            }
        }

        return compilation.AddReferences(references);
    }

    [Fact]
    public async Task TestSourceGenerator()
    {
        var testFilesPath = Path.Combine(Directory.GetCurrentDirectory(), "TestFiles.CompositionHandlers");
        var allTestFiles = Directory.GetFiles(testFilesPath, "*.cs", SearchOption.TopDirectoryOnly);

        var generator = new CompositionHandlerWrapperGenerator();
        foreach (var testFile in allTestFiles)
        {
            var inputCode = await File.ReadAllTextAsync(testFile);
            var compilation = CreateCompilation(inputCode);
            
            GeneratorDriver driver = CSharpGeneratorDriver.Create(generator);
            driver = driver.RunGeneratorsAndUpdateCompilation(compilation, 
                out var outputCompilation, 
                out var diagnostics);
            
            var runResult = driver.GetRunResult();
            Assert.Empty(diagnostics);
            // The generated code must compile. The test files aren't complete programs, so errors
            // in them, e.g. missing using directives, are ignored.
            Assert.Empty(outputCompilation.GetDiagnostics()
                .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree is { } tree && runResult.GeneratedTrees.Contains(tree)));
            
            var generatedSource = runResult.GeneratedTrees[0].ToString();

            var targetFramework = GetTargetFramework();

            var nugetFramework = NuGetFramework.Parse(targetFramework.Name);
            var shortFolderName = nugetFramework.GetShortFolderName();
            
            await Verify(generatedSource.NormalizeLineEndings())
                .UseDirectory("ApprovedFiles")
                .UseFileName($"{Path.GetFileName(testFile)}.{shortFolderName}");
        }
    }
    [Fact]
    public void Class_level_model_binding_attributes_on_contract_less_handlers_are_ignored_with_a_warning()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            [BindFromQuery<int>("page")]
            [CompositionHandler]
            class PagedCompositionHandler
            {
                [HttpGet("/items/{id}")]
                public Task Get(int id) => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var outputCompilation, out var diagnostics);

        var warning = Assert.Single(diagnostics);
        Assert.Equal("SC004", warning.Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("PagedCompositionHandler", warning.GetMessage());
        Assert.DoesNotContain("BindFromQuery", driver.GetRunResult().GeneratedTrees[0].ToString());
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Model_binding_attributes_on_request_context_parameters_are_ignored_with_a_warning()
    {
        const string source = """
            using System.Threading;
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            [CompositionHandler]
            class ItemsCompositionHandler
            {
                [HttpGet("/items/{id}")]
                public Task Get(int id, [FromQuery] CancellationToken cancellationToken) => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var outputCompilation, out var diagnostics);

        var warning = Assert.Single(diagnostics);
        Assert.Equal("SC005", warning.Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("cancellationToken", warning.GetMessage());

        // The attribute is ignored: the wrapper passes the request's token
        var generatedSource = driver.GetRunResult().GeneratedTrees[0].ToString();
        Assert.Contains("request.HttpContext.RequestAborted", generatedSource);
        Assert.DoesNotContain("BindFromQuery", generatedSource);
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Bound_properties_that_cant_be_set_are_ignored_with_a_warning_reported_once_per_property()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            [CompositionHandler]
            class ItemsCompositionHandler
            {
                [FromQuery] public int InitOnly { get; init; }
                [FromQuery] public int PrivateSetter { get; private set; }
                [FromQuery] public int GetterOnly => 0;
                [FromQuery] public static int Static { get; set; }

                [HttpGet("/items/{id}")]
                public Task Get(int id) => Task.CompletedTask;

                [HttpGet("/items")]
                public Task List() => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var outputCompilation, out var diagnostics);

        // Two handler methods, one warning per property
        Assert.Equal(4, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("SC006", d.Id));
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Equal(["GetterOnly", "InitOnly", "PrivateSetter", "Static"],
            diagnostics.Select(d => new[] { "GetterOnly", "InitOnly", "PrivateSetter", "Static" }.Single(name => d.GetMessage().Contains($"the {name} property"))).Order());
        Assert.All(driver.GetRunResult().GeneratedTrees, tree => Assert.DoesNotContain("BindFromQuery", tree.ToString()));
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void A_property_binding_the_same_value_as_a_parameter_with_a_different_type_is_ignored_with_a_warning()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            public class Item { }
            public class OtherItem { }

            [CompositionHandler]
            class ItemsCompositionHandler
            {
                [FromQuery] public int Page { get; set; }
                [FromBody] public Item Item { get; set; } = null!;

                [HttpPost("/items")]
                public Task Post([FromQuery(Name = "Page")] string page, [FromBody] OtherItem other) => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var outputCompilation, out var diagnostics);

        Assert.Equal(2, diagnostics.Length);
        Assert.All(diagnostics, d => Assert.Equal("SC007", d.Id));
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticSeverity.Warning, d.Severity));
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var generatedSource = driver.GetRunResult().GeneratedTrees[0].ToString();
        Assert.DoesNotContain("userHandler.Page", generatedSource);
        Assert.DoesNotContain("userHandler.Item", generatedSource);
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("'Page' from Query"));
        Assert.Contains(diagnostics, d => d.GetMessage().Contains("the request body"));
    }

    [Fact]
    public void A_property_and_a_parameter_binding_the_same_value_with_the_same_type_share_the_binding()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            [CompositionHandler]
            class ItemsCompositionHandler
            {
                [FromQuery(Name = "page")] public int? Page { get; set; }

                [HttpGet("/items")]
                public Task List(int? page) => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out var outputCompilation, out var diagnostics);

        Assert.Empty(diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Model_binding_attributes_on_request_context_properties_are_ignored_with_a_warning()
    {
        const string source = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Microsoft.AspNetCore.Mvc;
            using ServiceComposer.AspNetCore;

            namespace Sample;

            [CompositionHandler]
            class ItemsCompositionHandler
            {
                [FromServices] public HttpRequest Request { get; set; } = null!;

                [HttpGet("/items")]
                public Task List() => Task.CompletedTask;
            }
            """;

        GeneratorDriver driver = CSharpGeneratorDriver.Create(new CompositionHandlerWrapperGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(CreateCompilation(source), out _, out var diagnostics);

        var warning = Assert.Single(diagnostics);
        Assert.Equal("SC005", warning.Id);
        Assert.Equal(DiagnosticSeverity.Warning, warning.Severity);
        Assert.Contains("the Request property", warning.GetMessage());
    }

    static string ReadComponentsProvidersTestFile(string fileName) =>
        File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "TestFiles.ComponentsProviders", fileName));

    static (GeneratorDriverRunResult RunResult, Compilation OutputCompilation, IReadOnlyList<Diagnostic> Diagnostics) RunComponentsProviderGenerator(string source)
        => RunComponentsProviderGenerator(CreateCompilation(source));

    static (GeneratorDriverRunResult RunResult, Compilation OutputCompilation, IReadOnlyList<Diagnostic> Diagnostics) RunComponentsProviderGenerator(Compilation compilation)
    {
        // The wrapper generator runs too: the provider must reference the
        // wrappers it generates for contract-less composition handlers.
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            new CompositionHandlerWrapperGenerator(),
            new CompositionComponentsProviderGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation,
            out var outputCompilation,
            out var diagnostics);

        return (driver.GetRunResult(), outputCompilation, diagnostics);
    }

    [Fact]
    public async Task TestComponentsProviderGenerator()
    {
        var (runResult, outputCompilation, diagnostics) = RunComponentsProviderGenerator(ReadComponentsProvidersTestFile("AllComponentKinds.cs"));

        Assert.Empty(diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var generatedSource = runResult.GeneratedTrees
            .Single(t => t.FilePath.EndsWith("GeneratedCompositionComponentsProvider.g.cs"))
            .ToString();

        var nugetFramework = NuGetFramework.Parse(GetTargetFramework().Name);
        await Verify(generatedSource.NormalizeLineEndings())
            .UseDirectory("ApprovedFiles")
            .UseFileName($"ComponentsProviders.AllComponentKinds.cs.{nugetFramework.GetShortFolderName()}");
    }

    [Fact]
    public void Components_provider_registers_contract_less_handlers_with_generic_parameter_types()
    {
        var source = File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(), "TestFiles.CompositionHandlers", "GenericParameterTypesCompositionHandler.cs"));

        var (runResult, outputCompilation, diagnostics) = RunComponentsProviderGenerator(source);

        Assert.Empty(diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error && d.Location.SourceTree is { } tree && runResult.GeneratedTrees.Contains(tree)));
        Assert.Contains(runResult.GeneratedTrees, t => t.FilePath.EndsWith("GeneratedCompositionComponentsProvider.g.cs"));
    }

    [Fact]
    public void No_components_provider_is_generated_for_assemblies_without_components()
    {
        var (runResult, _, diagnostics) = RunComponentsProviderGenerator(ReadComponentsProvidersTestFile("NoComponents.cs"));

        Assert.Empty(diagnostics);
        Assert.Empty(runResult.GeneratedTrees);
    }

    [Theory]
    [InlineData("Sales", "Sales")]
    [InlineData("Sales.ViewModelComposition", "Sales.ViewModelComposition")]
    [InlineData("My-Service.1Api", "My_Service._1Api")]
    [InlineData("Company.class", "Company.@class")]
    public void Provider_namespace_is_a_valid_identifier(string assemblyName, string expectedNamespace)
    {
        Assert.Equal(expectedNamespace, CompositionComponentsProviderGenerator.ToNamespace(assemblyName));
    }
    [Fact]
    public async Task TestReferencedComponentsRegistration()
    {
        // A service assembly, compiled with the generators, that gets a components provider
        var (_, serviceCompilation, serviceDiagnostics) = RunComponentsProviderGenerator(
            CreateCompilation(ReadComponentsProvidersTestFile("AllComponentKinds.cs"), "Sales.ViewModelComposition"));
        Assert.Empty(serviceDiagnostics);

        using var serviceAssembly = new MemoryStream();
        var emitResult = serviceCompilation.Emit(serviceAssembly);
        Assert.True(emitResult.Success, string.Join(Environment.NewLine, emitResult.Diagnostics));

        // A host that references the service assembly, and has components of its own
        const string hostSource = """
            using System.Threading.Tasks;
            using Microsoft.AspNetCore.Http;
            using Microsoft.AspNetCore.Mvc;
            using Microsoft.Extensions.DependencyInjection;
            using ServiceComposer.AspNetCore;

            namespace Host;

            class HostRequestsHandler : ICompositionRequestsHandler
            {
                [HttpGet("/host/{id}")]
                public Task Handle(HttpRequest request) => Task.CompletedTask;
            }

            static class Startup
            {
                static void Configure(IServiceCollection services)
                {
                    services.AddViewModelComposition(options => options.RegisterReferencedComponents());
                }
            }
            """;
        var hostCompilation = CreateCompilation(hostSource, "Host")
            .AddReferences(MetadataReference.CreateFromImage(serviceAssembly.ToArray()));

        var (runResult, outputCompilation, diagnostics) = RunComponentsProviderGenerator(hostCompilation);

        Assert.Empty(diagnostics);
        Assert.Empty(outputCompilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var generatedSource = runResult.GeneratedTrees
            .Single(t => t.FilePath.EndsWith("GeneratedReferencedComponentsRegistration.g.cs"))
            .ToString();

        var nugetFramework = NuGetFramework.Parse(GetTargetFramework().Name);
        await Verify(generatedSource.NormalizeLineEndings())
            .UseDirectory("ApprovedFiles")
            .UseFileName($"ComponentsProviders.ReferencedComponentsRegistration.{nugetFramework.GetShortFolderName()}");
    }
}