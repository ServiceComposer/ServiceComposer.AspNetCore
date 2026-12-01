using System.Text;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace ServiceComposer.AspNetCore.SourceGeneration;

class CompositionHandlerMethodInfo
{
    public MethodDeclarationSyntax Method { get; }
    public AttributeSyntax[] HttpAttributes { get; }
    public string Namespace { get; }
    public List<string> UserClassesHierarchy { get; }

    public CompositionHandlerMethodInfo(
        MethodDeclarationSyntax method,
        AttributeSyntax[] httpAttributes,
        string @namespace,
        List<string> userClassesHierarchy)
    {
        Method = method;
        HttpAttributes = httpAttributes;
        Namespace = @namespace;
        UserClassesHierarchy = userClassesHierarchy;
    }
}

/// <summary>
/// A value the wrapper passes to the user's handler method: either an argument
/// bound by model binding, or a request context value, e.g. the HttpRequest.
/// </summary>
class HandlerArgument
{
    HandlerArgument(string name, string type, ITypeSymbol? typeSymbol, string bindingSource, string? requestContextValue, IParameterSymbol? parameter)
    {
        Name = name;
        Type = type;
        TypeSymbol = typeSymbol;
        BindingSource = bindingSource;
        RequestContextValue = requestContextValue;
        Parameter = parameter;
    }

    public string Name { get; }
    public string Type { get; }
    public ITypeSymbol? TypeSymbol { get; }
    public string BindingSource { get; }

    /// <summary>
    /// The expression, in the wrapper's Handle method, that gives the request context value,
    /// or null for an argument bound by model binding.
    /// </summary>
    public string? RequestContextValue { get; }

    /// <summary>
    /// The user's handler method parameter the argument is passed to.
    /// </summary>
    public IParameterSymbol? Parameter { get; }

    public static HandlerArgument Bound((string parameterName, string parameterType, string bindingSource) boundParameter, ITypeSymbol? typeSymbol, IParameterSymbol? parameter)
        => new(boundParameter.parameterName, boundParameter.parameterType, typeSymbol, boundParameter.bindingSource, null, parameter);

    public static HandlerArgument FromRequestContext(string name, string value)
        => new(name, "", null, "", value, null);
}

[Generator]
public class CompositionHandlerWrapperGenerator : IIncrementalGenerator
{
    // The request context types, and the expressions that give their value in the wrapper's
    // Handle(HttpRequest request) method, after the composition context is assigned to ctx.
    // Handler methods get them as parameters by type, with no model binding.
    static readonly Dictionary<string, string> requestContextValues = new()
    {
        ["global::Microsoft.AspNetCore.Http.HttpRequest"] = "request",
        ["global::Microsoft.AspNetCore.Http.HttpContext"] = "request.HttpContext",
        ["global::System.Threading.CancellationToken"] = "request.HttpContext.RequestAborted",
        ["global::ServiceComposer.AspNetCore.ICompositionContext"] = "ctx"
    };

    static string? GetRequestContextValue(ITypeSymbol? type) =>
        type is not null && requestContextValues.TryGetValue(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), out var value)
            ? value
            : null;

    static readonly HashSet<string> supportedAttributes = [
        "HttpGet", "HttpPost", "HttpPatch", "HttpPut", "HttpDelete",
        "HttpGetAttribute", "HttpPostAttribute", "HttpPatchAttribute", "HttpPutAttribute", "HttpDeleteAttribute"
    ];

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        // Create a provider that finds methods in classes with [CompositionHandler] attribute
        var methodProvider = context.SyntaxProvider
            .CreateSyntaxProvider(
                predicate: static (node, _) => IsCompositionHandlerMethod(node),
                transform: static (ctx, _) => GetCompositionHandlerMethod(ctx))
            .Where(static m => m is not null)
            .Select(static (m, _) => m!);

        // Combine with compilation to get semantic information
        var compilationAndMethods = context.CompilationProvider.Combine(methodProvider.Collect());

        // Register source output
        context.RegisterSourceOutput(compilationAndMethods, 
            (spc, source) => Execute(spc, source.Left, source.Right));
    }

    internal static bool IsCompositionHandlerMethod(SyntaxNode node)
    {
        // Fast syntax-only check: method with attributes in a class that has CompositionHandler attribute
        if (node is not MethodDeclarationSyntax { AttributeLists.Count: > 0 } method)
            return false;
        
        if (method.SyntaxTree.FilePath.EndsWith(".g.cs"))
            return false;

        // Check if the containing class has an attribute that looks like CompositionHandler
        if (method.Parent is not ClassDeclarationSyntax classDeclaration)
            return false;

        // Quick syntax check for CompositionHandler attribute on the class
        foreach (var attributeList in classDeclaration.AttributeLists)
        {
            foreach (var attribute in attributeList.Attributes)
            {
                var attributeName = attribute.Name.ToString();
                if (attributeName is "CompositionHandler" or "CompositionHandlerAttribute")
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static CompositionHandlerMethodInfo? GetCompositionHandlerMethod(GeneratorSyntaxContext context)
    {
        if (context.Node is not MethodDeclarationSyntax methodDeclaration)
            return null;

        var httpAttributes = methodDeclaration.AttributeLists
            .SelectMany(al => al.Attributes)
            .Where(attributeSyntax => supportedAttributes.Contains(attributeSyntax.Name.ToString()))
            .ToArray();

        if (!httpAttributes.Any())
            return null;

        var userClassNamespace = GetNamespace(methodDeclaration);
        var userClassesHierarchy = GetUserClassesHierarchy(methodDeclaration);

        // Predicate already verified the class has [CompositionHandler] attribute
        var isTaskReturnType = methodDeclaration.ReturnType.ToString() == "Task";
        var isMethodPublic = methodDeclaration.Modifiers.Any(m => m.Text != "private");

        if (isMethodPublic && isTaskReturnType)
        {
            return new CompositionHandlerMethodInfo(
                methodDeclaration, 
                httpAttributes, 
                userClassNamespace!, 
                userClassesHierarchy);
        }

        return null;
    }

    static List<string> GetUserClassesHierarchy(MethodDeclarationSyntax methodSyntax)
    {
        var result = new List<string>();
        var potentialClassParent = methodSyntax.Parent;
        while (potentialClassParent != null)
        {
            if (potentialClassParent is ClassDeclarationSyntax classDeclarationSyntax)
            {
                result.Add(classDeclarationSyntax.Identifier.Text);
            }
            
            potentialClassParent = potentialClassParent.Parent;
        }

        result.Reverse();
        
        return result;
    }

    // TODO nested namespaces are not supported
    static string GetNamespace(MethodDeclarationSyntax methodSyntax)
    {
        var potentialNamespaceParent = methodSyntax.Parent;
        while (potentialNamespaceParent != null &&
               !(potentialNamespaceParent is NamespaceDeclarationSyntax || potentialNamespaceParent is FileScopedNamespaceDeclarationSyntax))
        {
            potentialNamespaceParent = potentialNamespaceParent?.Parent;
        }

        var nameSpace = potentialNamespaceParent switch
        {
            NamespaceDeclarationSyntax namespaceDeclaration => namespaceDeclaration.Name.ToString(),
            FileScopedNamespaceDeclarationSyntax filerScopedNamespaceDeclaration => filerScopedNamespaceDeclaration.Name.ToString(),
            _ => "UndefinedNamespace"
        };

        return nameSpace;
    }

    (string? typeName, string? namespaceName) GetTypeAndNamespaceName(SemanticModel semanticModel, TypeSyntax type)
    {
        var symbolInfo = semanticModel.GetSymbolInfo(type);
        var symbol = symbolInfo.Symbol;

        if (symbol is INamedTypeSymbol { IsGenericType: false } namedTypeSymbol)
        {
            return (GetClassNameIncludingParentClasses(namedTypeSymbol), namedTypeSymbol.ContainingNamespace.ToDisplayString());
        }

        // Generic types, e.g. List<T> or int?, and arrays are written fully qualified,
        // so that their type arguments and element types need no using directives
        var typeSymbol = semanticModel.GetTypeInfo(type).Type;
        if (typeSymbol is not null and not IErrorTypeSymbol)
        {
            return (typeSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), null);
        }

        return (null, null);
    }

    bool IsNestedClass(INamedTypeSymbol symbol)
    {
        bool isNestedClass = symbol is { TypeKind: TypeKind.Class, ContainingType: not null };
        return isNestedClass;
    }

    string GetClassNameIncludingParentClasses(INamedTypeSymbol symbol)
    {
        if (!IsNestedClass(symbol))
        {
            return symbol.Name;
        }

        List<string> hierarchy = [symbol.Name];
        var parent = symbol;
        while (parent.ContainingType != null)
        {
            hierarchy.Add(parent.ContainingType.Name);
            parent = parent.ContainingType;
        }
        
        hierarchy.Reverse();
        return string.Join(".", hierarchy);
    }

    string GetRouteTemplate(AttributeSyntax attribute)
    {
        string? routeTemplate = null;
        if (attribute.ArgumentList != null)
        {
            foreach (var argument in attribute.ArgumentList.Arguments)
            {
                if (argument.NameEquals != null)
                {
                    if (argument.NameEquals.Name.Identifier.Text == "template" &&
                        argument.Expression is LiteralExpressionSyntax literal)
                    {
                        routeTemplate = literal.Token.ValueText;
                        break;
                    }
                }
                else if (argument.Expression is LiteralExpressionSyntax literal)
                {
                    routeTemplate = literal.Token.ValueText;
                    break;
                }
            }
        }

        return routeTemplate ?? string.Empty;
    }

    bool TryGetHttpAttribute(SourceProductionContext context, MethodDeclarationSyntax method,
        AttributeSyntax[] attributes, out AttributeSyntax? attribute)
    {
        if (attributes.Length > 1)
        {
            var descriptor = new DiagnosticDescriptor(
                id: "SC002",
                title: "Configuration not supported",
                messageFormat:
                "The method {0} contains more than one Http* attribute. This version of ServiceComposer supports only one Http* per method.",
                category: "CodeGeneration",
                defaultSeverity: DiagnosticSeverity.Error,
                isEnabledByDefault: true
            );

            var diagnostic = Diagnostic.Create(
                descriptor,
                method.GetLocation(),
                method.Identifier.Text
            );

            context.ReportDiagnostic(diagnostic);

            attribute = null;
            return false;
        }

        attribute = attributes[0];
        return true;
    }

    void Execute(SourceProductionContext context, Compilation compilation, ImmutableArray<CompositionHandlerMethodInfo> methods)
    {
        try
        {
            // Properties are bound for every method of a class: their diagnostics are reported once
            var reportedDiagnostics = new HashSet<string>();
            foreach (var method in methods)
            {
                var semanticModel = compilation.GetSemanticModel(method.Method.SyntaxTree);
                
                var parameters = method.Method.ParameterList.Parameters;

                if (!TryGetHttpAttribute(context, method.Method, method.HttpAttributes, out var httpAttribute))
                {
                    return;
                }
                
                var generatedHandlerClassName = GetWrapperClassName(semanticModel, method);
                var generatedNamespace = GetWrapperNamespace(method);
                
                var userClassName = string.Join(".", method.UserClassesHierarchy);
                var userClassFullTypeName = $"{method.Namespace}.{userClassName}";
                var userMethodRouteTemplate = GetRouteTemplate(httpAttribute!);

                var source = GenerateWrapperClass(
                    context,
                    semanticModel,
                    generatedNamespace,
                    generatedHandlerClassName,
                    userClassFullTypeName,
                    method.Method,
                    userMethodRouteTemplate,
                    parameters,
                    reportedDiagnostics);
                context.AddSource($"{generatedHandlerClassName}.g.cs", SourceText.From(source, Encoding.UTF8));
            }
        }
        catch (Exception ex)
        {
            context.ReportDiagnostic(
                Diagnostic.Create(
                    new DiagnosticDescriptor(
                        "SG0003",
                        "Error",
                        "Generator failed: {0}",
                        "Generator",
                        DiagnosticSeverity.Error,
                        true
                    ),
                    Location.None,
                    ex.ToString()
                )
            );
        }
    }

    /// <summary>
    /// The name of the wrapper class generated for the given contract-less handler method.
    /// The components provider generator relies on it to register the wrappers.
    /// </summary>
    internal static string GetWrapperClassName(SemanticModel semanticModel, CompositionHandlerMethodInfo method)
    {
        var typeAndName = method.Method.ParameterList.Parameters.Select(p =>
        {
            var symbolInfo = semanticModel.GetSymbolInfo(p.Type!);

            // The symbol is null if the type doesn't resolve, e.g. a missing using directive:
            // the compiler reports that, so the name only has to be valid
            var fullName = symbolInfo.Symbol?.ToDisplayString() ?? p.Type!.ToString();
            return $"{ToIdentifier(fullName)}_{p.Identifier.Text}";
        });

        var flattenUserClassesHierarchy = string.Join("_", method.UserClassesHierarchy);
        return $"{flattenUserClassesHierarchy}_{method.Method.Identifier.Text}_{string.Join("_", typeAndName)}".TrimEnd('_');
    }

    /// <summary>
    /// Replaces the characters that can't be part of an identifier, e.g. the dots of a namespace,
    /// or the angle brackets, commas, and spaces of a generic type, with underscores.
    /// </summary>
    static string ToIdentifier(string typeName)
    {
        var builder = new StringBuilder(typeName.Length);
        foreach (var c in typeName)
        {
            builder.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
        }

        return builder.ToString();
    }

    internal static string GetWrapperNamespace(CompositionHandlerMethodInfo method) => $"{method.Namespace}.Generated";

    string GenerateWrapperClass(
        SourceProductionContext context,
        SemanticModel semanticModel,
        string generatedClassNamespace,
        string generatedClassName,
        string userClassFullTypeName,
        MethodDeclarationSyntax userMethod,
        string userMethodRouteTemplate,
        SeparatedSyntaxList<ParameterSyntax> parameters,
        HashSet<string> reportedDiagnostics
    )
    {
        var builder = new StringBuilder();
        
        List<string> requiredNamespaces =
        [
            "System.ComponentModel",
            "ServiceComposer.AspNetCore",
            "System.Threading.Tasks",
            "Microsoft.AspNetCore.Http",
            "Microsoft.AspNetCore.Mvc.ModelBinding"
        ];

        builder.AppendLine("// <auto-generated/>");
        builder.AppendLine("{usingDirectivesPlaceholder}");

        builder.AppendLine("#pragma warning disable SC0001");
        builder.AppendLine($"namespace {generatedClassNamespace}");
        builder.AppendLine("{");

        // The wrapper is the type ServiceComposer registers, so it carries the user class'
        // attributes, e.g. [Authorize], for them to become endpoint metadata. [CompositionHandler]
        // is left out, otherwise the wrapper would be a contract-less composition handler itself.
        if (userMethod.Parent is ClassDeclarationSyntax userClass)
        {
            // Class-level model binding attributes would bind arguments that the user's method,
            // which only gets its own parameters, can't read: they're left out, with a warning.
            var userClassAttributes = SerializeUserHandlerAttributeList(semanticModel, userClass.AttributeLists, requiredNamespaces,
                excludedAttribute: "ServiceComposer.AspNetCore.CompositionHandlerAttribute",
                skip: (attribute, attributeType) =>
                {
                    if (!IsBindModelAttribute(attributeType))
                    {
                        return false;
                    }

                    var descriptor = new DiagnosticDescriptor(
                        id: "SC004",
                        title: "Class-level model binding attributes aren't supported on contract-less composition handlers",
                        messageFormat: "{0} on the contract-less composition handler class {1} is ignored: declare a parameter on the composition handler method instead",
                        category: "CodeGeneration",
                        defaultSeverity: DiagnosticSeverity.Warning,
                        isEnabledByDefault: true);
                    context.ReportDiagnostic(Diagnostic.Create(descriptor, attribute.GetLocation(),
                        attributeType.Name, userClass.Identifier.Text));
                    return true;
                });
            foreach (var userClassAttribute in userClassAttributes)
            {
                builder.AppendLine($"    {userClassAttribute}");
            }
        }

        builder.AppendLine($"    [GeneratedCompositionHandler(typeof({userClassFullTypeName}), \"{userMethod.Identifier.Text}\")]");
        builder.AppendLine("    [EditorBrowsable(EditorBrowsableState.Never)]");
        builder.AppendLine($"    class {generatedClassName}({userClassFullTypeName} userHandler)");
        builder.AppendLine($"         : ICompositionRequestsHandler");
        builder.AppendLine("    {");

        var userMethodAttributes = SerializeUserHandlerAttributeList(semanticModel, userMethod.AttributeLists, requiredNamespaces);
        foreach (var userMethodAttribute in userMethodAttributes)
        {
            builder.AppendLine($"        {userMethodAttribute}");
        }

        var handlerArguments = AppendBindAttributes(context, semanticModel, builder, parameters, userMethodRouteTemplate, requiredNamespaces);
        var propertyAssignments = userMethod.Parent is ClassDeclarationSyntax declaringClass
                                  && semanticModel.GetDeclaredSymbol(declaringClass) is INamedTypeSymbol userClassSymbol
            ? AppendPropertyBindings(context, semanticModel.Compilation, userClassSymbol, builder, handlerArguments, reportedDiagnostics)
            : [];
        builder.AppendLine("        public Task Handle(HttpRequest request)");
        builder.AppendLine("        {");
        builder.AppendLine($"            var ctx = HttpRequestExtensions.GetCompositionContext(request);");
        builder.AppendLine("            var arguments = ctx.GetArguments(this);");

        List<string> generatedArgs = [];
        for (var i = 0; i < handlerArguments.Count; i++)
        {
            var handlerArgument = handlerArguments[i];
            if (handlerArgument.RequestContextValue is { } requestContextValue)
            {
                generatedArgs.Add(requestContextValue);
                continue;
            }

            var arg = $"p{i}_{handlerArgument.Name}";
            generatedArgs.Add(arg);
            var argumentLookup = handlerArgument.BindingSource is "BindingSource.Body" or "BindingSource.ModelBinding"
                ? $"(arguments, {handlerArgument.BindingSource})"
                : $"(arguments, \"{handlerArgument.Name}\", {handlerArgument.BindingSource})";

            // As in MVC and minimal APIs, a parameter with a default value gets
            // it when nothing is bound, e.g. when the query string has no value
            if (GetDefaultValue(handlerArgument.Parameter) is { } defaultValue)
            {
                var boundValueType = GetBoundValueType(handlerArgument.Parameter!.Type);
                builder.AppendLine($"            var {arg} = ModelBindingArgumentExtensions.Argument<object>{argumentLookup} is {boundValueType} {arg}_bound ? {arg}_bound : {defaultValue};");
            }
            else
            {
                builder.AppendLine($"            var {arg} = ModelBindingArgumentExtensions.Argument<{handlerArgument.Type}>{argumentLookup};");
            }
        }

        if (propertyAssignments.Count > 0)
        {
            builder.AppendLine();
            foreach (var propertyAssignment in propertyAssignments)
            {
                builder.AppendLine($"            {propertyAssignment}");
            }
        }

        builder.AppendLine();
        builder.AppendLine($"            return userHandler.{userMethod.Identifier.Text}({string.Join(", ", generatedArgs)});");
        builder.AppendLine("        }");
        builder.AppendLine("    }");
        builder.AppendLine("}");
        builder.AppendLine("#pragma warning restore SC0001");

        var code = builder.ToString();

        var usingsBuilder = new StringBuilder();
        foreach (var rn in requiredNamespaces.Where(n => !string.IsNullOrEmpty(n)).Distinct().OrderBy(n => n))
        {
            usingsBuilder.AppendLine($"using {rn};");
        }

        var withUsings = code.Replace("{usingDirectivesPlaceholder}", usingsBuilder.ToString());
        return withUsings;
    }

    /// <summary>
    /// The default value of the parameter, as an expression of the parameter's type,
    /// or null if the parameter has no default value.
    /// </summary>
    static string? GetDefaultValue(IParameterSymbol? parameter)
    {
        if (parameter is not { HasExplicitDefaultValue: true })
        {
            return null;
        }

        // Without nullable annotations: the generated code has no nullable context
        var type = parameter.Type.WithNullableAnnotation(NullableAnnotation.None)
            .ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var value = parameter.ExplicitDefaultValue;
        return value switch
        {
            // e.g. string s = null, int? i = null, or Guid g = default
            null => $"default({type})",
            decimal d => $"({type})({d.ToString(System.Globalization.CultureInfo.InvariantCulture)}m)",
            // Enum values are given as their underlying value, hence the cast
            _ => $"({type})({Microsoft.CodeAnalysis.CSharp.SymbolDisplay.FormatPrimitive(value, quoteStrings: true, useHexadecimalNumbers: false)})"
        };
    }

    /// <summary>
    /// The type a bound value is matched against: nullable value types are matched
    /// against their underlying type, since a nullable type can't be used in a pattern.
    /// </summary>
    static string GetBoundValueType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
        }

        return type.WithNullableAnnotation(NullableAnnotation.None).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
    }

    // Value types, e.g. int, Guid, or enums, nullable or not, and strings, nullable or not
    static bool IsSimpleType(ITypeSymbol? typeSymbol) =>
        typeSymbol is not null
        && (typeSymbol.IsValueType || typeSymbol.SpecialType == SpecialType.System_String);

    bool HasIncompatibleAttributes(ParameterSyntax parameter, string[] requiredAttributeNames)
    {
        var hasSupportedAttributes = parameter.AttributeLists
            .SelectMany(al => al.Attributes)
            .Any(a=> supportedBindingAttributes.Contains(a.Name.ToString()));
        
        var hasMatchingRequiredAttributes = parameter.AttributeLists
            .SelectMany(al => al.Attributes)
            .Any(a=> requiredAttributeNames.Contains(a.Name.ToString()));

        return hasSupportedAttributes && !hasMatchingRequiredAttributes;
    }

    bool TryAppendBindingFromForm(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, string _, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
        requiredNamespaces.Add(paramTypeFullName.namespaceName!);
        
        const string bindingSource = "BindingSource.Form";
        string[] attributeNames = ["FromForm", "FromFormAttribute"];
        if (HasIncompatibleAttributes(parameter, attributeNames))
        {
            boundParam = ("", "", "");
            return false;
        }

        var (attribute, nameArgument) = GetAttributeAndArgument(parameter, attributeNames, "Name");

        if (attribute is not null)
        {
            var paramName = nameArgument is null
                ? parameter.Identifier.Text
                : nameArgument.Expression.ToString().Trim('"');

            builder.AppendLine(
                $"        [BindFromForm<{paramTypeFullName.typeName}>(\"{paramName}\")]");
            boundParam = (paramName, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    bool TryAppendBindingFromBody(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, string _, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
        requiredNamespaces.Add(paramTypeFullName.namespaceName!);

        const string bindingSource = "BindingSource.Body";
        string[] attributeNames = ["FromBody", "FromBodyAttribute"];
        if (HasIncompatibleAttributes(parameter, attributeNames))
        {
            boundParam = ("", "", "");
            return false;
        }

        // TODO can we somehow support the EmptyBodyBehavior?
        var (attribute, _) = GetAttributeAndArgument(parameter, attributeNames, "EmptyBodyBehavior");

        if (attribute is not null)
        {
            builder.AppendLine($"        [BindFromBody<{paramTypeFullName.typeName}>()]");
            boundParam = (parameter.Identifier.Text, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    bool TryAppendBindingFromQuery(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, string _, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var typeSymbol = semanticModel.GetTypeInfo(parameter.Type!).Type;
        var isSimpleType = IsSimpleType(typeSymbol!);
        var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
        requiredNamespaces.Add(paramTypeFullName.namespaceName!);

        const string bindingSource = "BindingSource.Query";
        string[] attributeNames = ["FromQuery", "FromQueryAttribute"];
        if (HasIncompatibleAttributes(parameter, attributeNames))
        {
            boundParam = ("", "", "");
            return false;
        }

        var (attribute, nameArgument) = GetAttributeAndArgument(parameter, attributeNames, "Name");
        var addAttribute = attribute is not null || isSimpleType;
        var paramName = nameArgument is null
            ? parameter.Identifier.Text
            : nameArgument.Expression.ToString().Trim('"');

        if (addAttribute)
        {
            builder.AppendLine(
                $"        [BindFromQuery<{paramTypeFullName.typeName}>(\"{paramName}\")]");
            boundParam = (paramName, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    bool TryAppendBindingFromRoute(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, string userMethodRouteTemplate, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
        requiredNamespaces.Add(paramTypeFullName.namespaceName!);

        const string bindingSource = "BindingSource.Path";
        string[] attributeNames = ["FromRoute", "FromRouteAttribute"];
        if (HasIncompatibleAttributes(parameter, attributeNames))
        {
            boundParam = ("", "", "");
            return false;
        }

        var (_, nameArgument) = GetAttributeAndArgument(parameter, attributeNames, "Name");
        var appendAttribute = nameArgument is not null
                              || GetRouteParameterNames(userMethodRouteTemplate).Contains(parameter.Identifier.Text, StringComparer.OrdinalIgnoreCase);
        var paramName = nameArgument is null
            ? parameter.Identifier.Text
            : nameArgument.Expression.ToString().Trim('"');

        if (appendAttribute)
        {
            builder.AppendLine(
                $"        [BindFromRoute<{paramTypeFullName.typeName}>(\"{paramName}\")]");
            boundParam = (paramName, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    /// <summary>
    /// The names of the parameters of a route template, e.g. id, path, and page in
    /// "/items/{id:int}/{*path}/{page=1}". A parameter can be optional, "{id?}", have a default
    /// value, "{id=1}", constraints, "{id:int}", or be a catch-all, "{*path}" or "{**path}".
    /// Escaped braces, "{{" and "}}", are literals.
    /// </summary>
    internal static IEnumerable<string> GetRouteParameterNames(string routeTemplate)
    {
        var i = 0;
        while (i < routeTemplate.Length)
        {
            if (routeTemplate[i] != '{')
            {
                i++;
                continue;
            }

            if (i + 1 < routeTemplate.Length && routeTemplate[i + 1] == '{')
            {
                i += 2;
                continue;
            }

            var start = i + 1;
            while (start < routeTemplate.Length && routeTemplate[start] == '*')
            {
                start++;
            }

            var end = start;
            while (end < routeTemplate.Length && routeTemplate[end] is not (':' or '=' or '?' or '}'))
            {
                end++;
            }

            if (end > start)
            {
                yield return routeTemplate.Substring(start, end - start);
            }

            var close = routeTemplate.IndexOf('}', end);
            if (close < 0)
            {
                yield break;
            }

            i = close + 1;
        }
    }

    bool TryAppendBindingFromServices(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, string _, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
        requiredNamespaces.Add(paramTypeFullName.namespaceName!);

        const string bindingSource = "BindingSource.Services";
        string[] attributeNames = ["FromServices", "FromServicesAttribute"];
        if (HasIncompatibleAttributes(parameter, attributeNames))
        {
            boundParam = ("", "", "");
            return false;
        }

        var (attribute, _) = GetAttributeAndArgument(parameter, attributeNames, "");

        if (attribute is not null)
        {
            var paramName = parameter.Identifier.Text;
            builder.AppendLine($"        [BindFromServices<{paramTypeFullName.typeName}>(\"{paramName}\")]");
            boundParam = (paramName, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    bool TryAppendMultiSourceBinding(SemanticModel semanticModel, StringBuilder builder,
        ParameterSyntax parameter, List<string> requiredNamespaces,
        out (string parameterName, string parameterType, string bindingSource) boundParam)
    {
        var typeSymbol = semanticModel.GetTypeInfo(parameter.Type!).Type;
        var isSimpleType = IsSimpleType(typeSymbol!);

        if (!isSimpleType)
        {
            var paramTypeFullName = GetTypeAndNamespaceName(semanticModel, parameter.Type!);
            requiredNamespaces.Add(paramTypeFullName.namespaceName!);

            const string bindingSource = "BindingSource.ModelBinding";
            builder.AppendLine($"        [Bind<{paramTypeFullName.typeName}>()]");
            boundParam = (parameter.Identifier.Text, paramTypeFullName.typeName!, bindingSource);
            return true;
        }

        boundParam = ("", "", "");
        return false;
    }

    static (AttributeSyntax? attribute, AttributeArgumentSyntax? argument) GetAttributeAndArgument(
        ParameterSyntax parameter, string[] attributeNamesToMatch, string argumentName)
    {
        var attribute = parameter.AttributeLists
            .SelectMany(al => al.Attributes)
            .SingleOrDefault(a => attributeNamesToMatch.Any(attributeName => a.Name.ToString() == attributeName));
        var argument = attribute?.ArgumentList?.Arguments
            .SingleOrDefault(arg => arg.NameEquals != null && arg.NameEquals.Name.Identifier.Text == argumentName);
        return (attribute, argument);
    }

    List<string> supportedBindingAttributes = 
    [
        "FromRoute",
        "FromQuery",
        "FromBody",
        "FromForm",
        "FromServices",
        "FromRouteAttribute",
        "FromQueryAttribute",
        "FromBodyAttribute",
        "FromFormAttribute",
        "FromServicesAttribute"
    ];
    
    static void ReportRequestContextValueWithModelBindingAttribute(SourceProductionContext context, Location location,
        string attribute, string target, string type)
        => context.ReportDiagnostic(CreateRequestContextValueWithModelBindingAttribute(location, attribute, target, type));

    static Diagnostic CreateRequestContextValueWithModelBindingAttribute(Location location,
        string attribute, string target, string type)
    {
        var descriptor = new DiagnosticDescriptor(
            id: "SC005",
            title: "Model binding attributes on request context values are ignored",
            messageFormat: "{0} on {1}, of type {2}, is ignored: request context values get the current request's value, and aren't model bound. This will be an error from version 7.0.0.",
            category: "CodeGeneration",
            defaultSeverity: DiagnosticSeverity.Warning,
            isEnabledByDefault: true);

        return Diagnostic.Create(descriptor, location, attribute, target, type);
    }

    List<HandlerArgument> AppendBindAttributes(
        SourceProductionContext context, SemanticModel semanticModel, StringBuilder builder,
        SeparatedSyntaxList<ParameterSyntax> parameters, string userMethodRouteTemplate, List<string> requiredNamespaces)
    {
        List<HandlerArgument> handlerArguments = [];
        foreach (var param in parameters)
        {
            // Request context values, e.g. the HttpRequest, are recognized by type, before
            // model binding: otherwise they'd be bound as complex types from the request.
            var parameterType = semanticModel.GetTypeInfo(param.Type!).Type;
            var parameterSymbol = semanticModel.GetDeclaredSymbol(param) as IParameterSymbol;
            if (GetRequestContextValue(parameterType) is { } requestContextValue)
            {
                var bindingAttribute = param.AttributeLists
                    .SelectMany(al => al.Attributes)
                    .FirstOrDefault(a => supportedBindingAttributes.Contains(a.Name.ToString()));
                if (bindingAttribute is not null)
                {
                    ReportRequestContextValueWithModelBindingAttribute(context, bindingAttribute.GetLocation(),
                        $"[{bindingAttribute.Name}]", $"the {param.Identifier.Text} parameter", parameterType!.Name);
                }

                handlerArguments.Add(HandlerArgument.FromRequestContext(param.Identifier.Text, requestContextValue));
                continue;
            }

            if (TryAppendBindingFromRoute(semanticModel, builder, param, userMethodRouteTemplate, requiredNamespaces,
                    out var fromRouteBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(fromRouteBoundParam, parameterType, parameterSymbol));
                continue;
            }

            if (TryAppendBindingFromBody(semanticModel, builder, param, userMethodRouteTemplate, requiredNamespaces,
                    out var fromBodyBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(fromBodyBoundParam, parameterType, parameterSymbol));
                continue;
            }

            if (TryAppendBindingFromForm(semanticModel, builder, param, userMethodRouteTemplate, requiredNamespaces,
                    out var fromFormBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(fromFormBoundParam, parameterType, parameterSymbol));
                continue;
            }

            if (TryAppendBindingFromQuery(semanticModel, builder, param, userMethodRouteTemplate, requiredNamespaces,
                    out var fromQueryBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(fromQueryBoundParam, parameterType, parameterSymbol));
                continue;
            }

            if (TryAppendBindingFromServices(semanticModel, builder, param, userMethodRouteTemplate, requiredNamespaces,
                    out var fromServicesBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(fromServicesBoundParam, parameterType, parameterSymbol));
                continue;
            }

            if (TryAppendMultiSourceBinding(semanticModel, builder, param, requiredNamespaces,
                    out var multiSourceBoundParam))
            {
                handlerArguments.Add(HandlerArgument.Bound(multiSourceBoundParam, parameterType, parameterSymbol));
            }
        }

        return handlerArguments;
    }

    // The ASP.NET Core model binding attributes that bind properties, and the
    // ServiceComposer attributes and binding sources the generator emits for them
    static readonly Dictionary<string, (string BindAttribute, string BindingSource)> propertyBindingAttributes = new()
    {
        ["Microsoft.AspNetCore.Mvc.FromRouteAttribute"] = ("BindFromRoute", "BindingSource.Path"),
        ["Microsoft.AspNetCore.Mvc.FromQueryAttribute"] = ("BindFromQuery", "BindingSource.Query"),
        ["Microsoft.AspNetCore.Mvc.FromFormAttribute"] = ("BindFromForm", "BindingSource.Form"),
        ["Microsoft.AspNetCore.Mvc.FromBodyAttribute"] = ("BindFromBody", "BindingSource.Body"),
        ["Microsoft.AspNetCore.Mvc.FromServicesAttribute"] = ("BindFromServices", "BindingSource.Services")
    };

    /// <summary>
    /// The instance and static properties of the user's handler class, including the inherited ones.
    /// A property hidden or overridden in a derived class is returned once, the most derived.
    /// </summary>
    static IEnumerable<IPropertySymbol> GetProperties(INamedTypeSymbol type)
    {
        var names = new HashSet<string>();
        for (var current = type; current is { SpecialType: not SpecialType.System_Object }; current = current.BaseType)
        {
            foreach (var property in current.GetMembers().OfType<IPropertySymbol>())
            {
                if (!property.IsIndexer && names.Add(property.Name))
                {
                    yield return property;
                }
            }
        }
    }

    static bool CanBeSetByTheWrapper(IPropertySymbol property, Compilation compilation) =>
        property is { IsStatic: false, SetMethod: { IsInitOnly: false } setMethod }
        && compilation.IsSymbolAccessibleWithin(setMethod, compilation.Assembly);

    void ReportOnce(SourceProductionContext context, HashSet<string> reportedDiagnostics, Diagnostic diagnostic)
    {
        if (reportedDiagnostics.Add($"{diagnostic.Id}:{diagnostic.Location}:{diagnostic.GetMessage()}"))
        {
            context.ReportDiagnostic(diagnostic);
        }
    }

    /// <summary>
    /// Appends the Bind* attributes for the properties of the user's handler class that have a model
    /// binding attribute, and returns the statements that set them, and the request context
    /// properties, e.g. an HttpRequest one, on the user's handler instance.
    /// </summary>
    List<string> AppendPropertyBindings(SourceProductionContext context, Compilation compilation,
        INamedTypeSymbol userClass, StringBuilder builder, List<HandlerArgument> handlerArguments,
        HashSet<string> reportedDiagnostics)
    {
        List<string> assignments = [];
        foreach (var property in GetProperties(userClass))
        {
            var bindingAttribute = property.GetAttributes()
                .FirstOrDefault(a => a.AttributeClass is not null && propertyBindingAttributes.ContainsKey(a.AttributeClass.ToDisplayString()));
            if (bindingAttribute is null)
            {
                // Request context properties are set by type, with no attribute. Get-only ones,
                // e.g. HttpRequest Request => accessor.HttpContext.Request, are left alone.
                if (GetRequestContextValue(property.Type) is { } requestContextValue && CanBeSetByTheWrapper(property, compilation))
                {
                    assignments.Add($"userHandler.{property.Name} = {requestContextValue};");
                }

                continue;
            }

            var attributeName = $"[{bindingAttribute.AttributeClass!.Name.Replace("Attribute", "")}]";
            var location = bindingAttribute.ApplicationSyntaxReference?.GetSyntax().GetLocation()
                           ?? property.Locations.FirstOrDefault()
                           ?? Location.None;

            if (GetRequestContextValue(property.Type) is not null)
            {
                ReportOnce(context, reportedDiagnostics, CreateRequestContextValueWithModelBindingAttribute(location,
                    attributeName, $"the {property.Name} property", property.Type.Name));
                continue;
            }

            if (!CanBeSetByTheWrapper(property, compilation))
            {
                var descriptor = new DiagnosticDescriptor(
                    id: "SC006",
                    title: "Bound properties that can't be set are ignored",
                    messageFormat: "{0} on the {1} property is ignored: bound properties must be instance properties with a setter, not init-only, accessible from the composition handler's assembly. This will be an error from version 7.0.0.",
                    category: "CodeGeneration",
                    defaultSeverity: DiagnosticSeverity.Warning,
                    isEnabledByDefault: true);
                ReportOnce(context, reportedDiagnostics, Diagnostic.Create(descriptor, location, attributeName, property.Name));
                continue;
            }

            var (bindAttribute, bindingSource) = propertyBindingAttributes[bindingAttribute.AttributeClass.ToDisplayString()];
            var propertyType = property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

            // The body has no name, and services are resolved by type: they're
            // named after the property, as parameters are named after the parameter
            var nameArgument = bindingAttribute.NamedArguments.FirstOrDefault(a => a.Key == "Name").Value.Value as string;
            var modelName = bindingSource == "BindingSource.Body" ? "" : nameArgument ?? property.Name;

            // A property and a parameter with the same name and binding source share the binding:
            // the method's binding wins, so they must have the same type
            var conflictingParameter = handlerArguments.FirstOrDefault(argument =>
                argument.RequestContextValue is null
                && argument.BindingSource == bindingSource
                && (bindingSource == "BindingSource.Body" ? "" : argument.Name) == modelName
                && !SymbolEqualityComparer.Default.Equals(argument.TypeSymbol, property.Type));
            if (conflictingParameter is not null)
            {
                var descriptor = new DiagnosticDescriptor(
                    id: "SC007",
                    title: "Properties binding the same value as a parameter with a different type are ignored",
                    messageFormat: "The {0} property isn't bound: it and the {1} parameter both bind {2}, with different types. Bind it once, as a property or as a parameter. This will be an error from version 7.0.0.",
                    category: "CodeGeneration",
                    defaultSeverity: DiagnosticSeverity.Warning,
                    isEnabledByDefault: true);
                var boundValue = bindingSource == "BindingSource.Body" ? "the request body" : $"'{modelName}' from {bindingSource.Replace("BindingSource.", "")}";
                context.ReportDiagnostic(Diagnostic.Create(descriptor, location, property.Name, conflictingParameter.Name, boundValue));
                continue;
            }

            if (bindingSource == "BindingSource.Body")
            {
                builder.AppendLine($"        [{bindAttribute}<{propertyType}>()]");
                assignments.Add($"userHandler.{property.Name} = ModelBindingArgumentExtensions.Argument<{propertyType}>(arguments, {bindingSource});");
            }
            else
            {
                builder.AppendLine($"        [{bindAttribute}<{propertyType}>(\"{modelName}\")]");
                assignments.Add($"userHandler.{property.Name} = ModelBindingArgumentExtensions.Argument<{propertyType}>(arguments, \"{modelName}\", {bindingSource});");
            }
        }

        return assignments;
    }

    static bool IsBindModelAttribute(INamedTypeSymbol attributeType)
    {
        for (var type = attributeType.BaseType; type != null; type = type.BaseType)
        {
            if (type.ToDisplayString() == "ServiceComposer.AspNetCore.BindModelAttribute")
            {
                return true;
            }
        }

        return false;
    }

    List<string> SerializeUserHandlerAttributeList(SemanticModel semanticModel, SyntaxList<AttributeListSyntax> attributeLists, List<string> requiredNamespaces, string? excludedAttribute = null,
        Func<AttributeSyntax, INamedTypeSymbol, bool>? skip = null)
    {
        var serializedAttributes = new List<string>();

        foreach (var attributeList in attributeLists)
        {
            foreach (var attribute in attributeList.Attributes)
            {
                var symbolInfo = semanticModel.GetSymbolInfo(attribute);
                var attributeType = symbolInfo.Symbol as IMethodSymbol;

                if (attributeType?.ContainingType == null) continue;
                if (excludedAttribute != null && attributeType.ContainingType.ToDisplayString() == excludedAttribute) continue;
                if (skip != null && skip(attribute, attributeType.ContainingType)) continue;

                var attributeNamespace = attributeType.ContainingNamespace.ToDisplayString();
                requiredNamespaces.Add(attributeNamespace);
                var arguments = SerializeAttributeArguments(attribute, semanticModel, requiredNamespaces);

                // Fully qualified, so that attributes declared in nested types, or generic ones, resolve
                var fullyQualifiedAttributeName = attributeType.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                serializedAttributes.Add($"[{fullyQualifiedAttributeName}{arguments}]");
            }
        }

        return serializedAttributes;
    }

    string SerializeAttributeArguments(AttributeSyntax attribute, SemanticModel semanticModel, List<string> requiredNamespaces)
    {
        if (attribute.ArgumentList == null) return string.Empty;

        var arguments = attribute.ArgumentList.Arguments
            .Select(arg => SerializeAttributeArgument(arg, semanticModel, requiredNamespaces))
            .ToList();

        return arguments.Any() ? $"({string.Join(", ", arguments)})" : string.Empty;
    }

    string SerializeAttributeArgument(AttributeArgumentSyntax argument, SemanticModel semanticModel, List<string> requiredNamespaces)
    {
        // Handle enum values (before constant values,
        // because enum values are also constant values)
        var typeInfo = semanticModel.GetTypeInfo(argument.Expression);
        if (typeInfo.Type?.TypeKind == TypeKind.Enum)
        {
            var symbolInfo = semanticModel.GetSymbolInfo(argument.Expression);
            if (symbolInfo.Symbol is IFieldSymbol enumField)
            {
                var enumTypeName = enumField.ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var enumTypeNamespace = enumField.ContainingNamespace.ToDisplayString();
                requiredNamespaces.Add(enumTypeNamespace);

                return argument.NameEquals != null
                    ? $"{argument.NameEquals.Name} = {enumTypeName}.{enumField.Name}"
                    : $"{enumTypeName}.{enumField.Name}";
            }
        }
        
        var constantValue = semanticModel.GetConstantValue(argument.Expression);
        if (constantValue.HasValue)
        {
            return argument.NameEquals != null
                ? $"{argument.NameEquals.Name} = {FormatConstantValue(constantValue.Value!)}"
                : FormatConstantValue(constantValue.Value!);
        }

        return argument.ToString();
    }

    string FormatConstantValue(object value)
    {
        if (value == null) return "null";
        if (value is string stringValue) return $"\"{stringValue}\"";
        if (value is bool boolValue) return boolValue ? "true" : "false";
        return value.ToString();
    }
}