using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.LineEndings;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced.Data;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.SnippetMatching;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Engines.Advanced;

public record GenerationResult(FilePathWrapper FilePath, string Content);

public record RepositoryInterfaceResult(
    string InterfaceName,
    string InterfaceCode,
    string DiRegistrationSnippet,
    string MockSetupSnippet
);

public record FluentBuilderResult(
    string BuilderClassName,
    string BuilderCode,
    string UsageExample,
    string? Error = null
) : IOperationResult
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsError => Error is not null;

    [System.Text.Json.Serialization.JsonIgnore]
    public ResultStatus Status => ResultStatusExtensions.FromFlag(IsError, Code);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Code => IsError ? ErrorCode ?? FailureCode.Exception : null;

    // Cause of Error when it is not an internal fault; null means Exception.
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ErrorCode
    {
        get; init;
    }

    [System.Text.Json.Serialization.JsonIgnore]
    public string? Message => Error;
}

public record DecoratorResult(
    string ClassName,
    string Namespace,
    string SourceCode,
    string SuggestedFileName
) : IOtherDataResult, RoslynSentinel.Common.Resolution.ISelectionResult
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public List<OtherDataItem>? OtherData { get; init; }

    /// <summary>The automatic pick of the interface; null when there was none.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public RoslynSentinel.Common.Resolution.SelectionFact? Selection { get; init; }

    public object WithOtherData(IReadOnlyList<OtherDataItem> items) => this with { OtherData = OtherDataItem.Merge(OtherData, items) };
}

public class CodeGenerationEngine
{
    private readonly IWorkspaceManager _workspaceManager;

    public CodeGenerationEngine(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
    }

    private readonly JsonSerializerOptions defaultJsonSerializerOptions = new()
    {
        WriteIndented = true
    };

    /// <summary>
    /// Generates C# classes from a JSON string.
    /// </summary>
    public GenerationResult GenerateClassesFromJson(string json, string rootClassName, string @namespace)
    {
        using var document = JsonDocument.Parse(json);
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("using System;");
        sb.AppendLine("using System.Collections.Generic;");
        sb.AppendLine("using System.Text.Json.Serialization;");
        sb.AppendLine();
        sb.AppendLine($"namespace {@namespace};");
        sb.AppendLine();

        ProcessElement(document.RootElement, rootClassName, sb);

        return new GenerationResult($"{rootClassName}.cs", sb.ToString());
    }

    private void ProcessElement(JsonElement element, string className, System.Text.StringBuilder sb)
    {
        sb.AppendLine($"public class {className}");
        sb.AppendLine("{");

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var type = GetCSharpType(property.Value, property.Name);
                sb.AppendLine($"    [JsonPropertyName(\"{property.Name}\")]");
                sb.AppendLine($"    public {type} {Capitalize(property.Name)} {{ get; set; }}");
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");
        sb.AppendLine();

        // Process nested objects
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    ProcessElement(property.Value, Capitalize(property.Name), sb);
                }
                else if (property.Value.ValueKind == JsonValueKind.Array && property.Value.GetArrayLength() > 0 && property.Value[0].ValueKind == JsonValueKind.Object)
                {
                    ProcessElement(property.Value[0], Capitalize(property.Name), sb);
                }
            }
        }
    }

    private string GetCSharpType(JsonElement element, string propertyName)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => "string",
            JsonValueKind.Number => "double",
            JsonValueKind.True => "bool",
            JsonValueKind.False => "bool",
            JsonValueKind.Object => Capitalize(propertyName),
            JsonValueKind.Array => $"List<{GetCSharpType(element.EnumerateArray().FirstInOrderOrDefault(), propertyName)}>",
            _ => "object"
        };
    }

    private string Capitalize(string name) => char.ToUpper(name[0]) + name.Substring(1);

    /// <summary>
    /// Returns true if <paramref name="receiverSyntax"/> is typed as IConfiguration (or variant).
    /// Uses semantic type resolution first; falls back to syntactic declaration text and identifier-name heuristics
    /// so test workspaces without full NuGet references still work.
    /// </summary>
    private static bool IsConfigurationReceiver(
        ExpressionSyntax receiverSyntax,
        SemanticModel semanticModel,
        HashSet<string> configTypeNames,
        SyntaxNode root,
        CancellationToken ct)
    {
        // Primary: semantic type info
        var resolved = semanticModel.GetTypeInfo(receiverSyntax, ct).Type;
        if (resolved != null)
        {
            return configTypeNames.Contains(resolved.Name);
        }

        // Fallback 1: look at the declared type text of the identifier in the syntax tree
        if (receiverSyntax is IdentifierNameSyntax id)
        {
            var receiverName = id.Identifier.Text;

            // Search parameter declarations, local variable declarations, and field declarations
            foreach (var paramSyntax in root.DescendantNodes().OfType<ParameterSyntax>())
            {
                if (paramSyntax.Identifier.Text == receiverName && paramSyntax.Type != null)
                {
                    var typeName = paramSyntax.Type.ToString();
                    if (configTypeNames.Any(n => typeName.Contains(n)))
                    {
                        return true;
                    }
                }
            }

            foreach (var varDecl in root.DescendantNodes().OfType<VariableDeclarationSyntax>())
            {
                foreach (var v in varDecl.Variables)
                {
                    if (v.Identifier.Text == receiverName)
                    {
                        var typeName = varDecl.Type.ToString();
                        if (configTypeNames.Any(n => typeName.Contains(n)))
                        {
                            return true;
                        }
                    }
                }
            }

            // Fallback 2: naming convention (config, configuration, _config, appConfiguration, etc.)
            return receiverName.IndexOf("onfig", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        return false;
    }

    public async Task<DocumentEditResult> GenerateConstructorAsync(FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classMatches = root?.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>();
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(classMatches, "Class", className);
        if (classNode == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);
        }

        if (classNode.Members.OfType<ConstructorDeclarationSyntax>().Any())
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                FilePath = filePath,
                UpdatedText = root!.ToFullString(),
                Message = "// Info: Constructor already exists."
            };
        }

        // DEFERRED (accepted 2026-10-22, finding #20): constructor generation ignores auto-properties; only fields are used.
        // Left as-is on purpose until the feature is scheduled; do not re-raise in reviews.
        var fields = classNode.Members
            .OfType<FieldDeclarationSyntax>()
            // const and static fields cannot be assigned through an instance constructor.
            .Where(f => !f.Modifiers.Any(m => m.IsKind(SyntaxKind.ConstKeyword) || m.IsKind(SyntaxKind.StaticKeyword)))
            .Where(f => f.Modifiers.Any(m => m.IsKind(SyntaxKind.PrivateKeyword)) ||
                        f.Modifiers.Any(m => m.IsKind(SyntaxKind.ReadOnlyKeyword)))
            .SelectMany(f => f.Declaration.Variables.Select(v => (
                Name: v.Identifier.Text,
                Type: f.Declaration.Type.ToString())))
            .ToList();

        if (fields.Count == 0)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.NoCandidatesFound,
                FilePath = filePath,
                UpdatedText = root!.ToFullString(),
                Message = "Info: No fields to initialize in constructor."
            };
        }

        var parameters = fields.Select(f =>
        {
            var paramName = f.Name.TrimStart('_');
            paramName = char.ToLower(paramName[0]) + paramName.Substring(1);
            return SyntaxFactory.Parameter(SyntaxFactory.Identifier(paramName))
                .WithType(SyntaxFactory.ParseTypeName(f.Type + " "));
        }).ToList();

        var assignments = fields.Select(f =>
        {
            var paramName = f.Name.TrimStart('_');
            paramName = char.ToLower(paramName[0]) + paramName.Substring(1);
            return (StatementSyntax)SyntaxFactory.ExpressionStatement(
                SyntaxFactory.AssignmentExpression(
                    SyntaxKind.SimpleAssignmentExpression,
                    SyntaxFactory.MemberAccessExpression(
                        SyntaxKind.SimpleMemberAccessExpression,
                        SyntaxFactory.ThisExpression(),
                        SyntaxFactory.IdentifierName(f.Name)),
                    SyntaxFactory.IdentifierName(paramName)));
        }).ToList();

        var accessibility = classNode.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
            ? SyntaxKind.PublicKeyword : SyntaxKind.InternalKeyword;

        var ctor = SyntaxFactory.ConstructorDeclaration(className)
            .AddModifiers(SyntaxFactory.Token(accessibility))
            .WithParameterList(SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList(parameters)))
            .WithBody(SyntaxFactory.Block(assignments))
            .WithAdditionalAnnotations(Formatter.Annotation);

        var updatedClass = classNode.AddMembers(ctor);
        var updatedRoot = root!.ReplaceNode(classNode, updatedClass);
        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, updatedRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        var updatedText = (await formatted.GetTextAsync(cancellationToken)).ToString();
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = updatedText,
            FilePath = filePath
        };
    }

    // Property name substrings that are likely to contain sensitive data and should be
    // excluded from ToString() output by default.
    private static readonly string[] SensitiveNameSubstrings =
    [
        "password", "passwd", "secret", "apikey", "api_key", "accesstoken", "access_token",
        "refreshtoken", "refresh_token", "privatekey", "private_key", "clientsecret",
        "client_secret", "token", "hash", "salt", "pin", "cvv", "ssn", "creditcard",
        "credit_card", "connectionstring", "connection_string"
    ];

    private static bool IsSensitivePropertyName(string name)
        => SensitiveNameSubstrings.Any(sub =>
            name.Contains(sub, StringComparison.OrdinalIgnoreCase));

    public async Task<GenerateToStringResult> GenerateToStringAsync(
        FilePathWrapper filePath,
        string className,
        string[]? excludeProperties = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classMatches = root?.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>();
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(classMatches, "Class", className);
        if (classNode == null)
        {
            return new GenerateToStringResult(string.Empty, [], [], $"Class '{className}' not found.");
        }

        var alreadyOverrides = classNode.Members
            .OfType<MethodDeclarationSyntax>()
            .Any(m => m.Identifier.Text == "ToString" &&
                      m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.OverrideKeyword)));
        if (alreadyOverrides)
        {
            return new GenerateToStringResult(root!.ToFullString(), [], [], "ToString() override already exists - nothing changed.");
        }

        var allPublicProps = classNode.Members
            .OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword)))
            .Select(p => p.Identifier.Text)
            .ToList();

        if (allPublicProps.Count == 0)
        {
            return new GenerateToStringResult(root!.ToFullString(), [], [], "No public properties found - nothing generated.");
        }

        var userExcluded = excludeProperties ?? [];
        var autoExcluded = allPublicProps.Where(IsSensitivePropertyName).ToList();
        var allExcluded = userExcluded.Union(autoExcluded, StringComparer.OrdinalIgnoreCase).ToList();
        var included = allPublicProps.Where(p => !allExcluded.Contains(p, StringComparer.OrdinalIgnoreCase)).ToList();

        if (included.Count == 0)
        {
            return new GenerateToStringResult(root!.ToFullString(), [], allExcluded,
                "All public properties were excluded (sensitive names or explicitly excluded). No ToString() generated.");
        }

        var parts = string.Join(", ", included.Select(p => p + " = {" + p + "}"));
        var returnStatement = "return $\"" + className + " {{ " + parts + " }}\";";

        var method = SyntaxFactory.MethodDeclaration(
                SyntaxFactory.PredefinedType(SyntaxFactory.Token(SyntaxKind.StringKeyword)),
                "ToString")
            .AddModifiers(
                SyntaxFactory.Token(SyntaxKind.PublicKeyword),
                SyntaxFactory.Token(SyntaxKind.OverrideKeyword))
            .WithBody(SyntaxFactory.Block(SyntaxFactory.ParseStatement(returnStatement)))
            .WithAdditionalAnnotations(Formatter.Annotation);

        var updatedClass = classNode.AddMembers(method);
        var updatedRoot = root!.ReplaceNode(classNode, updatedClass);
        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, updatedRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        var updatedContent = (await formatted.GetTextAsync(cancellationToken)).ToString();

        string? warning = allExcluded.Count > 0
            ? $"Excluded sensitive/specified properties: {string.Join(", ", allExcluded)}. These are NOT in the ToString() output."
            : null;

        return new GenerateToStringResult(updatedContent, included, allExcluded, warning);
    }

    /// <summary>
    /// Scans a project for configuration usage (e.g. config["Key"]) and generates a JSON config file.
    /// </summary>
    public async Task<DocumentEditResult> GenerateDefaultConfigJsonAsync(string projectName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var project = ProjectLookup.RequireProject(solution, projectName);
        var collectedKeys = new SortedSet<string>(StringComparer.Ordinal);

        // IConfiguration type names to recognise the receiver
        var configTypeNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "IConfiguration", "IConfigurationRoot", "IConfigurationSection",
            "ConfigurationManager"
        };
        // Method names used to read config values
        var getValueMethodNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "GetValue", "GetSection", "GetConnectionString", "GetChildren",
            "Get", "GetRequired", "GetRequiredSection"
        };

        foreach (var document in project.Documents)
        {
            var root = await document.GetSyntaxRootAsync(cancellationToken);
            if (root == null)
            {
                continue;
            }

            var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
            if (semanticModel == null)
            {
                continue;
            }

            // Pattern 1: config["Key"] -> only when receiver is IConfiguration
            foreach (var access in root.DescendantNodes().OfType<ElementAccessExpressionSyntax>())
            {
                if (access.ArgumentList.Arguments.Count != 1)
                {
                    continue;
                }

                if (access.ArgumentList.Arguments[0].Expression is not LiteralExpressionSyntax lit)
                {
                    continue;
                }

                if (!lit.IsKind(SyntaxKind.StringLiteralExpression))
                {
                    continue;
                }

                if (!IsConfigurationReceiver(access.Expression, semanticModel, configTypeNames, root, cancellationToken))
                {
                    continue;
                }

                collectedKeys.Add(lit.Token.ValueText);
            }

            // Pattern 2: config.GetValue<T>("Key"), config.GetSection("Key"), etc.
            foreach (var inv in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (inv.Expression is not MemberAccessExpressionSyntax ma)
                {
                    continue;
                }

                if (!getValueMethodNames.Contains(ma.Name.Identifier.Text))
                {
                    continue;
                }

                if (inv.ArgumentList.Arguments.Count == 0)
                {
                    continue;
                }

                if (inv.ArgumentList.Arguments[0].Expression is not LiteralExpressionSyntax keyLit)
                {
                    continue;
                }

                if (!keyLit.IsKind(SyntaxKind.StringLiteralExpression))
                {
                    continue;
                }

                if (!IsConfigurationReceiver(ma.Expression, semanticModel, configTypeNames, root, cancellationToken))
                {
                    continue;
                }

                collectedKeys.Add(keyLit.Token.ValueText);
            }
        }

        // Build nested JSON hierarchy: "Kroger:ClientId" -> { "Kroger": { "ClientId": "TODO" } }
        var root2 = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var key in collectedKeys)
        {
            var parts = key.Split(':');
            var current = root2;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (!current.TryGetValue(parts[i], out var child) || child is not Dictionary<string, object> childDict)
                {
                    childDict = new Dictionary<string, object>(StringComparer.Ordinal);
                    current[parts[i]] = childDict;
                }
                current = childDict;
            }
            var leafKey = parts[^1];
            if (!current.ContainsKey(leafKey))
            {
                current[leafKey] = "TODO: Set default value";
            }
        }

        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = JsonSerializer.Serialize(root2, defaultJsonSerializerOptions)
        };
    }

    /// <summary>
    /// Given a concrete repository class, generates: interface code, DI registration snippet, and Moq mock setup snippet.
    /// </summary>
    public async Task<RepositoryInterfaceResult> GenerateRepositoryInterfaceAsync(
        FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);
        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;
        var classMatches = root?.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList() ?? new System.Collections.Generic.List<ClassDeclarationSyntax>();
        var classNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(classMatches, "Class", className) ?? throw DeclarationNotFound.NotFound($"Class '{className}' not found.", "class", nameof(className), className, root?.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Class, className);

        // Determine namespace
        var ns = root?.DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .FirstInOrderOrDefault()?.Name.ToString() ?? "";

        var interfaceName = "I" + className;

        // Collect public instance methods
        var publicMethods = classNode.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                && !m.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)))
            .ToList();

        // Collect public instance properties
        var publicProperties = classNode.Members
            .OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.PublicKeyword))
                && !p.Modifiers.Any(mod => mod.IsKind(SyntaxKind.StaticKeyword)))
            .ToList();

        // Build interface code
        var sb = new System.Text.StringBuilder();
        if (!string.IsNullOrEmpty(ns))
        {
            sb.AppendLine($"namespace {ns};");
            sb.AppendLine();
        }
        sb.AppendLine($"/// <summary>Interface for <see cref=\"{className}\"/>.</summary>");
        sb.AppendLine($"public interface {interfaceName}");
        sb.AppendLine("{");

        foreach (var prop in publicProperties)
        {
            var hasGetter = prop.AccessorList?.Accessors
                .Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ?? true;
            var hasSetter = prop.AccessorList?.Accessors
                .Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) ?? false;
            var accessors = (hasGetter ? "get; " : "") + (hasSetter ? "set; " : "");
            sb.AppendLine($"    {prop.Type} {prop.Identifier.Text} {{ {accessors}}}");
        }

        foreach (var method in publicMethods)
        {
            var typeParams = method.TypeParameterList?.ToString() ?? "";
            var constraints = method.ConstraintClauses.Any()
                ? " " + string.Join(" ", method.ConstraintClauses.Select(c => c.ToString()))
                : "";
            sb.AppendLine($"    {method.ReturnType} {method.Identifier.Text}{typeParams}{method.ParameterList}{constraints};");
        }

        sb.AppendLine("}");

        // DI registration snippet
        var diSnippet = $"services.AddScoped<{interfaceName}, {className}>();";

        // Moq mock setup snippet
        var mockName = "mock" + className;
        var mockSb = new System.Text.StringBuilder();
        mockSb.AppendLine($"var {mockName} = new Mock<{interfaceName}>();");
        foreach (var method in publicMethods)
        {
            var methodName = method.Identifier.Text;
            var returnType = method.ReturnType.ToString().Trim();
            var paramPlaceholders = string.Join(", ", method.ParameterList.Parameters
                .Select(p => $"It.IsAny<{p.Type}>()"));

            if (returnType.StartsWith("Task<") && returnType.EndsWith(">"))
            {
                var inner = returnType[5..^1];
                mockSb.AppendLine($"// {mockName}.Setup(x => x.{methodName}({paramPlaceholders})).ReturnsAsync(default({inner}));");
            }
            else if (returnType == "Task")
            {
                mockSb.AppendLine($"// {mockName}.Setup(x => x.{methodName}({paramPlaceholders})).Returns(Task.CompletedTask);");
            }
            else if (returnType != "void")
            {
                mockSb.AppendLine($"// {mockName}.Setup(x => x.{methodName}({paramPlaceholders})).Returns(default({returnType}));");
            }
        }

        return new RepositoryInterfaceResult(
            InterfaceName: interfaceName,
            InterfaceCode: sb.ToString(),
            DiRegistrationSnippet: diSnippet,
            MockSetupSnippet: mockSb.ToString()
        );
    }

    public async Task<FluentBuilderResult> GenerateFluentBuilderAsync(
        FilePathWrapper filePath, string className, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken) as CompilationUnitSyntax;

        // Support both class and record declarations
        var typeMatches = root?.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Where(t => t.Identifier.Text == className && (t is ClassDeclarationSyntax || t is RecordDeclarationSyntax)).ToList() ?? new System.Collections.Generic.List<TypeDeclarationSyntax>();
        MemberDeclarationSyntax? typeNode = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(typeMatches, "Type", className);

        if (typeNode == null)
        {
            throw DeclarationNotFound.NotFound($"Class or record '{className}' not found in {Path.GetFileName(filePath)}.", "class or record", nameof(className), className, root?.DescendantNodes().OfType<TypeDeclarationSyntax>().Where(t => t is ClassDeclarationSyntax or RecordDeclarationSyntax).Select(t => t.Identifier.Text) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Type, className);
        }

        var ns = root?.DescendantNodes()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .FirstInOrderOrDefault()?.Name.ToString() ?? "";

        // Collect properties: explicit body properties + primary constructor parameters (records)
        var properties = new List<(string Name, string Type)>();

        // Primary constructor parameters (records) -> become positional init properties
        if (typeNode is RecordDeclarationSyntax recordNode && recordNode.ParameterList != null)
        {
            foreach (var param in recordNode.ParameterList.Parameters)
            {
                if (param.Type != null && param.Identifier.Text.Length > 0)
                {
                    properties.Add((param.Identifier.Text, param.Type.ToString()));
                }
            }
        }

        // Explicit body properties (class or record with property bodies)
        var bodyProps = typeNode.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Modifiers.Any(m => m.IsKind(SyntaxKind.PublicKeyword))
                && p.AccessorList?.Accessors.Any(a =>
                    a.IsKind(SyntaxKind.SetAccessorDeclaration) ||
                    a.IsKind(SyntaxKind.InitAccessorDeclaration)) == true)
            .Select(p => (Name: p.Identifier.Text, Type: p.Type.ToString()));
        // Avoid duplicates from primary constructor params already added
        foreach (var bp in bodyProps)
        {
            if (!properties.Any(p => p.Name == bp.Name))
            {
                properties.Add(bp);
            }
        }

        if (properties.Count == 0)
        {
            return new FluentBuilderResult("", "", "",
                Error: $"No settable public properties or primary constructor parameters found on '{className}'. " +
                       $"generate_fluent_builder is designed for POCOs and records with settable properties, not " +
                       $"DI-injected classes. Consider exposing public properties or using a record type.")
            {
                ErrorCode = FailureCode.TargetIneligible
            };
        }

        var builderClassName = className + "Builder";
        var sb = new System.Text.StringBuilder();

        if (!string.IsNullOrEmpty(ns))
        {
            sb.AppendLine($"namespace {ns};");
            sb.AppendLine();
        }

        sb.AppendLine($"public class {builderClassName}");
        sb.AppendLine("{");

        foreach (var (name, type) in properties)
        {
            var fieldName = "_" + char.ToLower(name[0]) + name.Substring(1);
            sb.AppendLine($"    private {type} {fieldName};");
        }

        if (properties.Count != 0)
        {
            sb.AppendLine();
        }

        foreach (var (name, type) in properties)
        {
            var fieldName = "_" + char.ToLower(name[0]) + name.Substring(1);
            var paramName = char.ToLower(name[0]) + name.Substring(1);
            sb.AppendLine($"    public {builderClassName} With{name}({type} {paramName})");
            sb.AppendLine("    {");
            sb.AppendLine($"        {fieldName} = {paramName};");
            sb.AppendLine("        return this;");
            sb.AppendLine("    }");
            sb.AppendLine();
        }

        sb.AppendLine($"    public {className} Build()"); // hint-ok: generated code text, not a tool call
        sb.AppendLine("    {");
        sb.AppendLine($"        return new {className}");
        sb.AppendLine("        {");
        foreach (var (name, _) in properties)
        {
            var fieldName = "_" + char.ToLower(name[0]) + name.Substring(1);
            sb.AppendLine($"            {name} = {fieldName},");
        }
        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        var chainParts = properties.Take(3).Select(p =>
        {
            var paramName = char.ToLower(p.Name[0]) + p.Name.Substring(1);
            return $".With{p.Name}({paramName})";
        });
        var instanceName = char.ToLower(className[0]) + className.Substring(1);
        var usageExample = $"var {instanceName} = new {builderClassName}(){string.Join("", chainParts)}.Build();"; // hint-ok: generated code text, not a tool call

        return new FluentBuilderResult(
            BuilderClassName: builderClassName,
            BuilderCode: sb.ToString(),
            UsageExample: usageExample
        );
    }

    // ── GenerateDecoratorClass ────────────────────────────────────────────────

    public async Task<DecoratorResult> GenerateDecoratorClassAsync(
        string interfaceName,
        string decoratorPrefix = "Logging",
        string? projectName = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);

        var lookup = await RoslynSentinel.Engines.Core.Resolution.TypeNameLookup.FindSingleAsync(solution, interfaceName, null, projectName, t => t.TypeKind == TypeKind.Interface, cancellationToken);
        var interfaceSymbol = lookup.Type;
        // The generated names come from the symbol: the argument may be dotted or arity-qualified.
        interfaceName = interfaceSymbol.Name;

        // NOTE: events, inherited interface members, ref/out/in/params, indexers and generic constraints are refused, not generated
        var methods = interfaceSymbol.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary).ToList();
        var unsupported = new List<string>();
        if (interfaceSymbol.GetMembers().OfType<IEventSymbol>().Any())
        {
            unsupported.Add("events");
        }

        if (interfaceSymbol.AllInterfaces.Any(i => i.GetMembers().Length > 0))
        {
            unsupported.Add("inherited interface members");
        }

        if (methods.Any(m => m.ReturnsByRef || m.ReturnsByRefReadonly || m.Parameters.Any(p => p.RefKind != RefKind.None || p.IsParams)))
        {
            unsupported.Add("ref/out/in/params");
        }

        if (interfaceSymbol.GetMembers().OfType<IPropertySymbol>().Any(p => p.IsIndexer))
        {
            unsupported.Add("indexers");
        }

        // NOTE: an init accessor cannot forward to _inner (CS8852), and a set accessor does not implement it (CS8854)
        if (interfaceSymbol.GetMembers().OfType<IPropertySymbol>().Any(p => p.SetMethod?.IsInitOnly == true))
        {
            unsupported.Add("init-only properties");
        }

        if (interfaceSymbol.IsGenericType || methods.SelectMany(m => m.TypeParameters).Any(t => t.HasReferenceTypeConstraint || t.HasValueTypeConstraint
            || t.HasUnmanagedTypeConstraint || t.HasNotNullConstraint || t.HasConstructorConstraint || t.ConstraintTypes.Length > 0))
        {
            unsupported.Add("generic interfaces or generic constraints");
        }

        if (unsupported.Count > 0)
        {
            throw new TargetIneligibleException($"Cannot generate a decorator for '{interfaceName}': unsupported shape ({string.Join(", ", unsupported)}).");
        }

        var ns = interfaceSymbol.ContainingNamespace?.IsGlobalNamespace == true
            ? null : interfaceSymbol.ContainingNamespace?.ToDisplayString();

        // Strip the leading 'I' from interface name only when it follows the IXxx interface naming convention
        // Use Substring(1) not TrimStart('I') to avoid stripping multiple I chars (IInventory -> nventory)
        var baseName = interfaceName.Length > 1 && interfaceName[0] == 'I' && char.IsUpper(interfaceName[1])
            ? interfaceName.Substring(1)
            : interfaceName;
        var decoratorClassName = decoratorPrefix + baseName + "Decorator";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("using System.Threading;");
        sb.AppendLine("using System.Threading.Tasks;");
        sb.AppendLine();
        if (!string.IsNullOrEmpty(ns))
        {
            sb.AppendLine($"namespace {ns};");
            sb.AppendLine();
        }
        sb.AppendLine($"/// <summary>");
        sb.AppendLine($"/// {decoratorPrefix} decorator for <see cref=\"{interfaceName}\"/>.");
        sb.AppendLine($"/// </summary>");
        sb.AppendLine($"public class {decoratorClassName} : {interfaceName}");
        sb.AppendLine("{");
        sb.AppendLine($"    private readonly {interfaceName} _inner;");
        sb.AppendLine();
        sb.AppendLine($"    public {decoratorClassName}({interfaceName} inner)");
        sb.AppendLine("    {");
        sb.AppendLine("        _inner = inner;");
        sb.AppendLine("    }");
        sb.AppendLine();

        foreach (var member in interfaceSymbol.GetMembers().Where(m => !m.IsImplicitlyDeclared))
        {
            if (member is IMethodSymbol method && method.MethodKind == MethodKind.Ordinary)
            {
                var returnType = method.ReturnType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                var typeParams = method.TypeParameters.Length > 0
                    ? "<" + string.Join(", ", method.TypeParameters.Select(tp => tp.Name)) + ">"
                    : "";
                var paramList = string.Join(", ", method.Parameters.Select(p =>
                    p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) + " " + p.Name));
                var argList = string.Join(", ", method.Parameters.Select(p => p.Name));

                sb.AppendLine($"    public {returnType} {method.Name}{typeParams}({paramList})");
                sb.AppendLine("    {");
                sb.AppendLine($"        // TODO: Add {decoratorPrefix.ToLowerInvariant()} cross-cutting concern here");
                if (returnType == "void")
                {
                    sb.AppendLine($"        _inner.{method.Name}{typeParams}({argList});");
                }
                else
                {
                    sb.AppendLine($"        return _inner.{method.Name}{typeParams}({argList});");
                }

                sb.AppendLine("    }");
                sb.AppendLine();
            }
            else if (member is IPropertySymbol property)
            {
                var propType = property.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                sb.AppendLine($"    public {propType} {property.Name}");
                sb.AppendLine("    {");
                if (!property.IsWriteOnly)
                {
                    sb.AppendLine($"        // TODO: Add {decoratorPrefix.ToLowerInvariant()} cross-cutting concern here");
                    sb.AppendLine($"        get => _inner.{property.Name};");
                }
                if (!property.IsReadOnly)
                {
                    sb.AppendLine($"        set => _inner.{property.Name} = value;");
                }
                sb.AppendLine("    }");
                sb.AppendLine();
            }
        }

        sb.AppendLine("}");

        return new DecoratorResult(
            ClassName: decoratorClassName,
            Namespace: ns ?? string.Empty,
            SourceCode: sb.ToString(),
            SuggestedFileName: decoratorClassName + ".cs"
        )
        { Selection = lookup.Selection };
    }

    public async Task<DocumentEditResult> ImplementInterfaceAsync(FilePathWrapper filePath, string className, string interfaceName, CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);
        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null || semanticModel == null)
        {
            throw new InvalidArgumentException("Could not load semantic model.");
        }

        var classMatches = root.DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Where(c => c.Identifier.Text == className).ToList();
        var classDecl = RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSingle(classMatches, "Class", className);
        if (classDecl == null)
        {
            throw DeclarationNotFound.NotFound($"Class '{className}' not found in file.", "class", nameof(className), className, root.DescendantNodes().OfType<ClassDeclarationSyntax>().Select(c => c.Identifier.Text), filePath.ToString(), MissingTargetKinds.Class, className);
        }

        var classSymbol = semanticModel.GetDeclaredSymbol(classDecl, cancellationToken: cancellationToken) as INamedTypeSymbol;
        if (classSymbol == null)
        {
            throw new TargetIneligibleException("Could not get class symbol.");
        }

        var ifaceMatches = classSymbol.AllInterfaces
            .Where(i => i.Name == interfaceName ||
                i.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) == interfaceName)
            .ToList();
        var exactMatches = ifaceMatches
            .Where(i => i.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat) == interfaceName)
            .ToList();
        if (exactMatches.Count == 1)
        {
            ifaceMatches = exactMatches;
        }
        if (ifaceMatches.Count > 1)
        {
            throw new RoslynSentinel.Common.ErrorVocabulary.AmbiguousTargetException($"Interface '{interfaceName}' matches {ifaceMatches.Count} interfaces on class: {string.Join(", ", ifaceMatches.Select(i => i.ToDisplayString()))}. Next: pass the full generic form, e.g. IFoo<int>.");
        }
        var ifaceSymbol = RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(ifaceMatches, "Interface", interfaceName);
        if (ifaceSymbol == null)
        {
            throw DeclarationNotFound.NotFound($"Interface '{interfaceName}' is not in the base list of class '{className}'.", "interface", nameof(interfaceName), interfaceName, classDecl.BaseList?.Types.Select(bt => bt.Type.ToString()) ?? Enumerable.Empty<string>(), filePath.ToString(), MissingTargetKinds.Interface, interfaceName);
        }

        var unimplemented = ifaceSymbol.GetMembers()
            .Where(m => m.Kind == SymbolKind.Method || m.Kind == SymbolKind.Property)
            .Where(m =>
            {
                var impl = classSymbol.FindImplementationForInterfaceMember(m);
                return impl == null || !impl.ContainingType.Equals(classSymbol, SymbolEqualityComparer.Default);
            })
            .ToList();

        if (unimplemented.Count == 0)
        {
            return new DocumentEditResult
            {
                Outcome = EditOutcome.AlreadyInTargetState,
                UpdatedText = root.ToFullString(),
                FilePath = filePath,
                Message = $"// Info: All members of '{interfaceName}' are already implemented."
            };
        }

        var newMembers = new List<MemberDeclarationSyntax>();
        foreach (var member in unimplemented)
        {
            if (member is IMethodSymbol method && method.MethodKind == MethodKind.Ordinary)
            {
                var returnTypeName = method.ReturnType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                var returnType = SyntaxFactory.ParseTypeName(returnTypeName);
                var methodParams = method.Parameters.Select(p =>
                    SyntaxFactory.Parameter(SyntaxFactory.Identifier(p.Name))
                        .WithType(SyntaxFactory.ParseTypeName(
                            p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)).WithTrailingTrivia(SyntaxFactory.Space))
                ).ToArray();

                var body = SyntaxFactory.Block(
                    SyntaxFactory.ThrowStatement(
                        SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName("NotImplementedException"))
                            .WithArgumentList(SyntaxFactory.ArgumentList())));

                MemberDeclarationSyntax methodDecl = SyntaxFactory.MethodDeclaration(returnType, method.Name)
                    .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
                    .WithParameterList(SyntaxFactory.ParameterList(SyntaxFactory.SeparatedList(methodParams)))
                    .WithBody(body);
                newMembers.Add(methodDecl.WithAdditionalAnnotations(Formatter.Annotation));
            }
            else if (member is IPropertySymbol prop)
            {
                var propType = SyntaxFactory.ParseTypeName(
                    prop.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
                var accessors = new List<AccessorDeclarationSyntax>();
                var throwBody = SyntaxFactory.Block(
                    SyntaxFactory.ThrowStatement(
                        SyntaxFactory.ObjectCreationExpression(SyntaxFactory.ParseTypeName("NotImplementedException"))
                            .WithArgumentList(SyntaxFactory.ArgumentList())));
                if (!prop.IsWriteOnly)
                {
                    accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration).WithBody(throwBody));
                }

                if (!prop.IsReadOnly)
                {
                    accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration).WithBody(throwBody));
                }

                MemberDeclarationSyntax propDecl = SyntaxFactory.PropertyDeclaration(propType, prop.Name)
                    .WithModifiers(SyntaxFactory.TokenList(SyntaxFactory.Token(SyntaxKind.PublicKeyword)))
                    .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(accessors)));
                newMembers.Add(propDecl.WithAdditionalAnnotations(Formatter.Annotation));
            }
        }

        var newClass = classDecl.AddMembers(newMembers.ToArray());
        var newRoot = root.ReplaceNode(classDecl, newClass);
        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = (await formatted.GetTextAsync(cancellationToken)).ToString(),
            FilePath = filePath
        };
    }

    /// <summary>
    /// Converts a property between auto-property and full property with backing field.
    /// Unlike the built-in convert_property, this preserves initializers on ToFullProperty and
    /// correctly handles all modifiers (virtual, override, new). direction: "ToFullProperty" or "ToAutoProperty".
    /// contextSnippet: optional verbatim substring to disambiguate when multiple properties share a name.
    /// </summary>
    public async Task<DocumentEditResult> ConvertPropertySafeAsync(
        FilePathWrapper filePath,
        string propertyName,
        string direction,
        string? contextSnippet = null,
        string? lineBefore = null,
        string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException($"Failed to get syntax root for '{filePath}'.");
        }

        // Compute name-based candidates first (same shape as BasicRefactoringEngine's
        // ResolveMemberByNameOrSnippet, duplicated here rather than shared cross-class): a
        // contextSnippet exists only to disambiguate 2+ same-named candidates, so a defensively
        // supplied or mismatched snippet must not block an otherwise-unambiguous resolution.
        var candidates = root.DescendantNodes().OfType<PropertyDeclarationSyntax>()
            .Where(p => p.Identifier.Text == propertyName).ToList();

        PropertyDeclarationSyntax? propNode;
        if (contextSnippet == null || candidates.Count <= 1)
        {
            propNode = contextSnippet == null && candidates.Count > 1
                ? RoslynSentinel.Engines.Core.Resolution.NameTargetLookup.RequireSinglePreferringInterfacePair(candidates, "Property", propertyName)
                // TODO: first-match: a single name candidate is taken without verifying it is the intended property (plan_resolver_writing_tools Step 18)
: RoslynSentinel.Engines.Core.Resolution.SingleElement.OrAmbiguous(candidates, "Property", propertyName);
        }
        else
        {
            var srcText = await document.GetTextAsync(cancellationToken);
            var propertyOk = SnippetLookup.TryResolve(srcText, contextSnippet, lineBefore, lineAfter, out var propertyResult);
            var pos = propertyOk ? propertyResult.Matches.ExactlyOne().Start : -1;
            if (pos < 0)
            {
                var propertyFormatted = SnippetErrorFormatter.Build(propertyResult, srcText, contextSnippet, "contextSnippet");
                throw new NotFoundException(propertyFormatted.Message, MissingTargetKinds.Snippet, propertyName) { Facts = propertyFormatted.Facts };
            }

            propNode = candidates.AnyOneOrDefault(p => p.Span.Contains(pos));
        }

        if (propNode == null)
        {
            throw DeclarationNotFound.NotFound($"Property '{propertyName}' not found.", "property", nameof(propertyName), propertyName, root.DescendantNodes().OfType<PropertyDeclarationSyntax>().Select(p => p.Identifier.Text), filePath.ToString(), MissingTargetKinds.Property, propertyName);
        }

        SyntaxNode newRoot = direction switch
        {
            "ToFullProperty" => BuildFullProperty(root, propNode),
            "ToAutoProperty" => BuildAutoProperty(root, propNode),
            _ => throw new InvalidArgumentException($"Unknown direction '{direction}'. Use 'ToFullProperty' or 'ToAutoProperty'.")
        };

        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            UpdatedText = (await formatted.GetTextAsync(cancellationToken)).ToString(),
            FilePath = filePath
        };
    }

    private static SyntaxNode BuildFullProperty(SyntaxNode root, PropertyDeclarationSyntax propNode)
    {
        var propName = propNode.Identifier.Text;
        var fieldName = "_" + char.ToLower(propName[0]) + propName.Substring(1);
        var propType = propNode.Type.WithoutTrivia();

        var initializer = propNode.Initializer;
        var varDeclarator = initializer != null
            ? SyntaxFactory.VariableDeclarator(fieldName).WithInitializer(initializer.WithoutTrivia())
            : SyntaxFactory.VariableDeclarator(fieldName);

        var fieldDecl = SyntaxFactory.FieldDeclaration(
                SyntaxFactory.VariableDeclaration(propType).AddVariables(varDeclarator))
            .AddModifiers(SyntaxFactory.Token(SyntaxKind.PrivateKeyword))
            .WithAdditionalAnnotations(Formatter.Annotation);

        bool hasGetter = propNode.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ?? true;
        bool hasSetter = propNode.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) ?? true;

        var accessors = new List<AccessorDeclarationSyntax>();
        if (hasGetter)
        {
            accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(SyntaxFactory.IdentifierName(fieldName)))
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
        }

        if (hasSetter)
        {
            accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                .WithExpressionBody(SyntaxFactory.ArrowExpressionClause(
                    SyntaxFactory.AssignmentExpression(
                        SyntaxKind.SimpleAssignmentExpression,
                        SyntaxFactory.IdentifierName(fieldName),
                        SyntaxFactory.IdentifierName("value"))))
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
        }

        var newPropNode = SyntaxFactory.PropertyDeclaration(propType, propNode.Identifier)
            .WithModifiers(propNode.Modifiers)
            .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(accessors)))
            .WithAdditionalAnnotations(Formatter.Annotation);

        return ReplacePropertyInType(root, propNode, newPropNode, fieldDecl);
    }

    private static SyntaxNode BuildAutoProperty(SyntaxNode root, PropertyDeclarationSyntax propNode)
    {
        var propName = propNode.Identifier.Text;
        var fieldName = "_" + char.ToLower(propName[0]) + propName.Substring(1);
        var propType = propNode.Type.WithoutTrivia();

        var typeDecl = propNode.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrder();
        var backingField = typeDecl.Members.OfType<FieldDeclarationSyntax>()
            .ExactlyOneOrDefault(f => f.Declaration.Variables.Any(v => v.Identifier.Text == fieldName));

        var fieldInitializer = backingField?.Declaration.Variables
            .ExactlyOneOrDefault(v => v.Identifier.Text == fieldName)?.Initializer;

        bool hasGetter = propNode.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.GetAccessorDeclaration)) ?? true;
        bool hasSetter = propNode.AccessorList?.Accessors.Any(a => a.IsKind(SyntaxKind.SetAccessorDeclaration)) ?? true;

        var accessors = new List<AccessorDeclarationSyntax>();
        if (hasGetter)
        {
            accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.GetAccessorDeclaration)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
        }

        if (hasSetter)
        {
            accessors.Add(SyntaxFactory.AccessorDeclaration(SyntaxKind.SetAccessorDeclaration)
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken)));
        }

        var newProp = SyntaxFactory.PropertyDeclaration(propType, propNode.Identifier)
            .WithModifiers(propNode.Modifiers)
            .WithAccessorList(SyntaxFactory.AccessorList(SyntaxFactory.List(accessors)));

        if (fieldInitializer != null)
        {
            newProp = newProp
                .WithInitializer(fieldInitializer.WithoutTrivia())
                .WithSemicolonToken(SyntaxFactory.Token(SyntaxKind.SemicolonToken));
        }

        var members = typeDecl.Members.ToList();
        var propIdx = members.FindIndex(m => ReferenceEquals(m, propNode));
        if (propIdx < 0)
        {
            return root;
        }

        members[propIdx] = newProp.WithAdditionalAnnotations(Formatter.Annotation);
        if (backingField != null)
        {
            var fieldIdx = members.FindIndex(m => ReferenceEquals(m, backingField));
            if (fieldIdx >= 0)
            {
                members.RemoveAt(fieldIdx);
            }
        }

        var newTypeDecl = SetTypeMembers(typeDecl, SyntaxFactory.List(members));
        return root.ReplaceNode(typeDecl, newTypeDecl);
    }

    private static SyntaxNode ReplacePropertyInType(
        SyntaxNode root, PropertyDeclarationSyntax propNode,
        PropertyDeclarationSyntax newPropNode, FieldDeclarationSyntax fieldDecl)
    {
        var typeDecl = propNode.Ancestors().OfType<TypeDeclarationSyntax>().FirstInOrder();
        var members = typeDecl.Members.ToList();
        var propIdx = members.FindIndex(m => ReferenceEquals(m, propNode));
        if (propIdx < 0)
        {
            return root;
        }

        members[propIdx] = newPropNode;
        members.Insert(propIdx, fieldDecl);

        var newTypeDecl = SetTypeMembers(typeDecl, SyntaxFactory.List(members));
        return root.ReplaceNode(typeDecl, newTypeDecl);
    }

    private static TypeDeclarationSyntax SetTypeMembers(TypeDeclarationSyntax typeDecl, SyntaxList<MemberDeclarationSyntax> members)
        => typeDecl switch
        {
            ClassDeclarationSyntax cls => cls.WithMembers(members),
            StructDeclarationSyntax str => str.WithMembers(members),
            InterfaceDeclarationSyntax ifc => ifc.WithMembers(members),
            RecordDeclarationSyntax rec => rec.WithMembers(members),
            _ => typeDecl
        };

    /// <summary>
    /// Converts a string.Format(...) call to an interpolated string ($"...").
    /// Unlike the built-in convert_to_interpolated_string, this resolves const string format arguments
    /// via the semantic model so it works even when the format string is not a literal.
    /// contextSnippet: verbatim substring identifying the string.Format call to convert.
    /// </summary>
    public async Task<DocumentEditResult> InterpolateStringAsync(
        FilePathWrapper filePath,
        string contextSnippet,
        string? lineBefore = null,
        string? lineAfter = null,
        CancellationToken cancellationToken = default)
    {
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, cancellationToken);
        var document = DocumentLookup.RequireDocument(solution, filePath);

        var root = await document.GetSyntaxRootAsync(cancellationToken);
        if (root == null)
        {
            throw new InvalidArgumentException($"Failed to get syntax root for '{filePath}'.");
        }

        var srcText = await document.GetTextAsync(cancellationToken);
        var interpOk = SnippetLookup.TryResolve(srcText, contextSnippet, lineBefore, lineAfter, out var interpResult);
        SnippetMatch? snippetMatch = interpOk ? interpResult.Matches.ExactlyOne() : null;
        var pos = snippetMatch?.Start ?? -1;
        if (pos < 0)
        {
            var interpFormatted = SnippetErrorFormatter.Build(interpResult, srcText, contextSnippet, "contextSnippet");
            throw new NotFoundException(interpFormatted.Message, MissingTargetKinds.Snippet) { Facts = interpFormatted.Facts };
        }

        var invocation = root.FindNode(new Microsoft.CodeAnalysis.Text.TextSpan(pos, 0))
            .AncestorsAndSelf()
            .OfType<InvocationExpressionSyntax>()
            .FirstInOrderOrDefault(IsStringFormatCall);

        if (invocation == null)
        {
            throw new NotFoundException(SnippetNodeKindError.Describe(srcText, root, snippetMatch!, "string.Format call", "directly contains the string.Format(...) call"), MissingTargetKinds.Expression);
        }

        var args = invocation.ArgumentList.Arguments;
        if (args.Count < 1)
        {
            throw new TargetIneligibleException("string.Format call has no arguments.");
        }

        var semanticModel = await document.GetSemanticModelAsync(cancellationToken);

        string? formatString = null;
        var formatArgExpr = args[0].Expression;

        if (formatArgExpr is LiteralExpressionSyntax lit && lit.IsKind(SyntaxKind.StringLiteralExpression))
        {
            formatString = lit.Token.ValueText;
        }
        else if (semanticModel != null)
        {
            try
            {
                var constVal = semanticModel.GetConstantValue(formatArgExpr, cancellationToken);
                if (constVal.HasValue && constVal.Value is string s)
                {
                    formatString = s;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Constant resolution failed (e.g., invalid const reference): report it as an ineligible target.
                throw new TargetIneligibleException($"Could not resolve format string constant. Data: {ex.Message}");
            }
        }

        if (formatString == null)
        {
            throw new TargetIneligibleException("Could not resolve the format string (not a string literal or const string).");
        }

        var fmtArgs = args.Skip(1).Select(a => a.Expression.ToString()).ToList();
        var interpolated = BuildInterpolatedString(formatString, fmtArgs);

        var replacement = SyntaxFactory.ParseExpression(interpolated).WithTriviaFrom(invocation)
            .WithAdditionalAnnotations(Formatter.Annotation);
        var newRoot = root.ReplaceNode(invocation, replacement);

        var formatted = await RoslynFormattingHelper.FormatAnnotatedSpansAsync(document, newRoot, await _workspaceManager.ResolveEolAsync(document, cancellationToken), cancellationToken);
        return new DocumentEditResult
        {
            Outcome = EditOutcome.Modified,
            FilePath = filePath,
            UpdatedText = (await formatted.GetTextAsync(cancellationToken)).ToString()
        };
    }

    private static bool IsStringFormatCall(InvocationExpressionSyntax invocation)
    {
        if (invocation.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.Text == "Format")
        {
            return (ma.Expression is PredefinedTypeSyntax pts && pts.Keyword.IsKind(SyntaxKind.StringKeyword))
                || (ma.Expression is IdentifierNameSyntax id && id.Identifier.Text is "String" or "string");
        }
        return false;
    }

    private static string BuildInterpolatedString(string format, List<string> args)
    {
        var sb = new System.Text.StringBuilder("$\"");
        int i = 0;
        while (i < format.Length)
        {
            if (i + 1 < format.Length && format[i] == '{' && format[i + 1] == '{')
            {
                sb.Append("{{");
                i += 2;
                continue;
            }
            if (i + 1 < format.Length && format[i] == '}' && format[i + 1] == '}')
            {
                sb.Append("}}");
                i += 2;
                continue;
            }
            if (format[i] == '{')
            {
                var end = format.IndexOf('}', i + 1);
                if (end > i)
                {
                    var spec = format.Substring(i + 1, end - i - 1);
                    var colonIdx = spec.IndexOf(':');
                    var indexStr = colonIdx >= 0 ? spec.Substring(0, colonIdx) : spec;
                    var formatSpec = colonIdx >= 0 ? string.Concat(":", spec.AsSpan(colonIdx + 1)) : "";
                    if (int.TryParse(indexStr.Trim(), out int idx) && idx < args.Count)
                    {
                        sb.Append('{').Append(args[idx]).Append(formatSpec).Append('}');
                        i = end + 1;
                        continue;
                    }
                }
            }
            if (format[i] == '"')
            {
                sb.Append("\\\"");
            }
            else
            {
                sb.Append(format[i]);
            }

            i++;
        }
        sb.Append('"');
        return sb.ToString();
    }
}
