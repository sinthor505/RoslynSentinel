using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Snippets;

namespace RoslynSentinel.Common;

/// <summary>
/// Builds the startup and runtime tools (<see cref="CreateSentinelTool"/>) with the schema patches below applied.
/// The patches supply a <see cref="AIJsonSchemaCreateOptions.TransformSchemaNode"/> that patches up the two known-broken
/// schema shapes <c>JsonSchemaExporter</c> produces for custom-converter wrapper types.
/// </summary>
/// <remarks>
/// Any tool parameter (or POCO property on a class used as a parameter) typed as a custom struct
/// with a <see cref="System.Text.Json.Serialization.JsonConverter{T}"/> that <c>JsonSchemaExporter</c>
/// can't build a normal schema for makes it fall back to one of two broken shapes, both handled below:
/// <list type="bullet">
/// <item>A converter implementing only <c>ReadAsPropertyName</c>/<c>WriteAsPropertyName</c> (e.g.
/// <see cref="FilePathWrapper"/>) makes the exporter emit the bare JSON Schema boolean <c>true</c> ->
/// legal JSON Schema 2020-12, but rejected outright by LM Studio's grammar converter with
/// "Unrecognized schema: true" the instant MCP tools are enabled.</item>
/// <item>A converter implementing only <c>Read</c>/<c>Write</c> (e.g. <see cref="ToolCallReason"/>)
/// makes the exporter emit an object with only the property's <c>description</c> and no <c>type</c>
/// at all -> not rejected outright, but silently unconstrained: LM Studio's grammar has nothing telling
/// it the value must be a string, so nothing stops a model from emitting a number/bool/object there
/// instead (confirmed live 2026-09-11: RunTest's <c>reason</c> parameter, the only <c>ToolCallReason</c>
/// in the schema missing a sibling <c>type</c> next to every other parameter's, letting a model supply
/// a bare float that then failed <see cref="ToolCallReasonJsonConverter"/>'s validation).</item>
/// </list>
/// The SDK's own <c>WithTools<T>()</c> never passes a
/// <see cref="McpServerToolCreateOptions.SchemaCreateOptions"/> (confirmed by decompiling
/// ModelContextProtocol.Core 2.2.0's <c>AIFunctionMcpServerTool</c>), so there is no way to plug this
/// fix in through the SDK's extension method -> <c>CreateSentinelTool</c> (called by
/// ToolSurfaceController.BuildStartupTools and the runtime toolset service) supplies that option instead.
/// </remarks>
public static class McpToolSchemaPatcher
{
    public static readonly AIJsonSchemaCreateOptions SchemaCreateOptions = new()
    {
        TransformSchemaNode = RewriteBrokenSchemaNode,
    };

    private static JsonNode RewriteBrokenSchemaNode(AIJsonSchemaCreateContext ctx, JsonNode node)
    {
        if (node is JsonValue value && value.TryGetValue(out bool boolValue) && boolValue)
        {
            return new JsonObject { ["type"] = "string" };
        }

        // A schema object with no "type" at all (only "description", possibly alongside "default")
        // is the exporter's other fallback for a custom-converter type it can't introspect further ->
        // every parameter built by CreateSentinelTool that DOES have a normal shape always carries a
        // "type", so an object missing one here is never an intentionally-untyped schema, always this
        // fallback. Defaulting it to "string" matches every current custom-converter wrapper type
        // (ToolCallReason, FilePathWrapper) being string-backed.
        if (node is JsonObject obj && !obj.ContainsKey("type") && !obj.ContainsKey("$ref") && !obj.ContainsKey("anyOf"))
        {
            obj["type"] = "string";
        }

        // DataTag chaining contract (proposal_datatag_chaining_contract.md): surface which
        // DataTag a property/parameter represents directly on its schema node, as a vendor
        // extension key (JSON Schema permits free-form keys; the SDK reserves none of its own).
        // A schema node could need both the type-fix above AND a tag injection here -> this is
        // deliberately additive to the existing fixups, not a replacement branch.
        if (!SchemaOptions.EmitDataTags && node is JsonObject defaultObj &&
            defaultObj.TryGetPropertyValue("default", out JsonNode? defaultValue) && defaultValue is null)
        {
            // proposal_reduce_tool_schema_token_cost.md Step 1: a null default is pure token cost
            // (the property's optionality is already expressed by its absence from "required").
            defaultObj.Remove("default");
        }

        if (SchemaOptions.EmitDataTags && node is JsonObject tagObj)
        {
            ICustomAttributeProvider? propertyProvider = ctx.PropertyAttributeProvider;
            if (propertyProvider is not null)
            {
                string[] producesTags = propertyProvider
                    .GetCustomAttributes(typeof(ProducesAttribute), inherit: true)
                    .Cast<ProducesAttribute>()
                    .Select(p => p.Tag.ToString())
                    .ToArray();
                if (producesTags.Length == 1)
                {
                    tagObj["x-produces-tag"] = producesTags[0];
                }
                else if (producesTags.Length > 1)
                {
                    tagObj["x-produces-tag"] = new JsonArray(producesTags.Select(t => (JsonNode)t).ToArray());
                }
            }

            ICustomAttributeProvider? parameterProvider = ctx.ParameterAttributeProvider;
            if (parameterProvider is not null)
            {
                string[] consumesTags = parameterProvider
                    .GetCustomAttributes(typeof(ConsumesAttribute), inherit: true)
                    .Cast<ConsumesAttribute>()
                    .Select(c => c.Tag.ToString())
                    .Concat(parameterProvider
                        .GetCustomAttributes(typeof(ExternalInputRequiredAttribute), inherit: true)
                        .Cast<ExternalInputRequiredAttribute>()
                        .Select(e => e.Tag.ToString()))
                    .ToArray();
                if (consumesTags.Length == 1)
                {
                    tagObj["x-consumes-tag"] = consumesTags[0];
                }
                else if (consumesTags.Length > 1)
                {
                    tagObj["x-consumes-tag"] = new JsonArray(consumesTags.Select(t => (JsonNode)t).ToArray());
                }
            }
        }

        return node;
    }

    /// <summary>
    /// The <see cref="McpServerToolAttribute"/> methods <paramref name="toolType"/> itself declares (a base class's tool
    /// method belongs to the base type, so it is not listed again for each derived type) that <paramref name="allowList"/>
    /// keeps, in reflection order (instance, static; public, then non-public), each with its tool name
    /// (the attribute's <c>Name</c>, else the method name). A null allow list keeps every tool. The one enumeration
    /// shared by the startup population (<see cref="ToolSurfaceController.BuildStartupTools"/>) and
    /// <see cref="DiscoverToolMethods"/>.
    /// </summary>
    /// <param name="toolType">The tool class to enumerate.</param>
    /// <param name="allowList">Optional allow list; a tool whose name it rejects is skipped. Null means no filtering.</param>
    /// <returns>The kept tool methods with their tool names, lazily enumerated.</returns>
    internal static IEnumerable<(MethodInfo Method, string ToolName)> ToolMethodsOf(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)] Type toolType) =>
#pragma warning disable CS0618 // the obsolete overload with a null allow list is the shared implementation until P2 deletes it
        ToolMethodsOf(toolType, null);
#pragma warning restore CS0618

    /// <summary>The allow-list form of <see cref="ToolMethodsOf(Type)"/>; P2 deletes it with <see cref="ToolAllowList"/>.</summary>
    [Obsolete("Use ToolSurfaceFilter")]
    internal static IEnumerable<(MethodInfo Method, string ToolName)> ToolMethodsOf(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)] Type toolType,
        ToolAllowList? allowList)
    {
        foreach (var toolMethod in toolType.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
        {
            var toolAttribute = toolMethod.GetCustomAttribute<McpServerToolAttribute>();
            if (toolAttribute is null)
            {
                continue;
            }

            var toolName = toolAttribute.Name ?? toolMethod.Name;
            if (allowList is not null && !allowList.Allows(toolName))
            {
                continue;
            }

            yield return (toolMethod, toolName);
        }
    }

    /// <summary>
    /// Builds one fully patched <see cref="McpServerTool"/> for <paramref name="toolMethod"/>: the SDK's
    /// own creation plus every schema patch the startup population applies at startup
    /// (x-tags, ReplaceSnippet limits, lean profile). Shared by the startup registration and by the
    /// runtime toolset service so a tool added later (McpToolsetControl) is byte-for-byte the same tool
    /// it would have been had it been registered at startup.
    /// </summary>
    public static McpServerTool CreateSentinelTool(
        MethodInfo toolMethod,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type toolType,
        IServiceProvider services,
        JsonSerializerOptions? serializerOptions = null) =>
        // ROSLYNSENTINEL_RESULT_MARSHALLER=off keeps the SDK's own creation path unchanged; the default (unset) is mode on.
        CreateSentinelTool(toolMethod, toolType, services, serializerOptions, ResultMarshallerOptions.Mode != ResultMarshallerMode.Off);

    /// <summary>
    /// As <see cref="CreateSentinelTool(MethodInfo, Type, IServiceProvider, JsonSerializerOptions?)"/>, with the factory chosen
    /// explicitly: <paramref name="useReplicatedFactory"/> builds the tool through <see cref="SentinelToolFactory"/> (our own
    /// <c>AIFunction</c> and <c>MarshalResult</c> hook), otherwise through the SDK's <c>McpServerTool.Create(MethodInfo, ...)</c>.
    /// <paramref name="services"/> may be null. The registered <c>IToolSchemaPatch</c> pipeline (the four defaults when none are registered) runs on the result either way.
    /// </summary>
    public static McpServerTool CreateSentinelTool(
        MethodInfo toolMethod,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type toolType,
        IServiceProvider services,
        JsonSerializerOptions? serializerOptions,
        bool useReplicatedFactory)
    {
        // The SDK path has no factory default of its own, and the SDK's default writes nulls.
        JsonSerializerOptions sdkPathOptions = serializerOptions ?? SentinelToolFactory.NullOmittingSdkOptions;

        McpServerTool tool;
        if (useReplicatedFactory)
        {
            tool = SentinelToolFactory.Create(toolMethod, toolType, CreateOptions(services, serializerOptions));
        }
        else if (toolMethod.IsStatic)
        {
            tool = McpServerTool.Create(toolMethod, target: null, CreateOptions(services, sdkPathOptions));
        }
        else
        {
            // Mirrors the SDK's own WithTools<T>() instance-method branch: construct a fresh
            // target per invocation via ActivatorUtilities (DI-aware constructor injection,
            // falling back to Activator.CreateInstance with no DI container), rather than
            // resolving a pre-registered singleton -> matches the SDK's documented "an instance
            // is constructed for each invocation" behavior for parity with WithTools<T>().
            tool = McpServerTool.Create(
                toolMethod,
                createTargetFunc: (RequestContext<CallToolRequestParams> request) => CreateTarget(((MessageContext)request).Services, toolType),
                CreateOptions(services, sdkPathOptions));
        }

        // An empty or missing registration falls back to the four defaults (same order, so schemas
        // are byte-identical); a null provider (reflection catalog, direct test construction) takes the same fallback.
        var patches = services?.GetService<IEnumerable<IToolSchemaPatch>>()?.ToList();
        if (patches is null || patches.Count == 0)
        {
            patches = [.. DefaultToolSchemaPatches.All];
        }

        foreach (var patch in patches.OrderBy(p => p.Order).ThenBy(p => p.Name, StringComparer.Ordinal))
        {
            patch.Apply(tool, toolMethod, services);
        }

        return tool;
    }

    /// <summary>
    /// Every <see cref="McpServerToolAttribute"/> method declared in <paramref name="assemblies"/>, with the
    /// declaring type and method so a tool can be created at runtime (see <see cref="CreateSentinelTool"/>).
    /// </summary>
    public static IReadOnlyList<(string ToolName, Type ToolType, MethodInfo Method)> DiscoverToolMethods(IEnumerable<Assembly> assemblies)
    {
        var discovered = new List<(string ToolName, Type ToolType, MethodInfo Method)>();

        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var type in assembly.GetTypes())
            {
                foreach (var (method, toolName) in ToolMethodsOf(type))
                {
                    discovered.Add((toolName, type, method));
                }
            }
        }

        return discovered;
    }

    /// <summary>
    /// Reflects over every type in <paramref name="assemblies"/> to find every method carrying
    /// <see cref="McpServerToolAttribute"/>, independent of whether that method's declaring class
    /// is currently DI-registered/mode-gated. Used by McpServerStatus to report ground truth on
    /// what tools exist in this process versus what is actually active for the current mode -
    /// a hand-maintained registry (ToolClassRegistry) only tracks whole classes, not methods, and
    /// can silently miss a gated or newly-added tool.
    /// </summary>
    public static IReadOnlyList<(string ToolName, string ClassName)> DiscoverAllDeclaredTools(params Assembly[] assemblies)
    {
        var discovered = new List<(string ToolName, string ClassName)>();

        foreach (var assembly in assemblies.Distinct())
        {
            foreach (var type in assembly.GetTypes())
            {
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    var toolAttribute = method.GetCustomAttribute<McpServerToolAttribute>();
                    if (toolAttribute is null)
                    {
                        continue;
                    }

                    discovered.Add((toolAttribute.Name ?? method.Name, type.Name));
                }
            }
        }

        return discovered;
    }

    private static McpServerToolCreateOptions CreateOptions(IServiceProvider services, JsonSerializerOptions? serializerOptions) => new()
    {
        Services = services,
        SerializerOptions = serializerOptions,
        SchemaCreateOptions = SchemaCreateOptions,
    };

    /// <summary>
    /// Post-processes <paramref name="tool"/>'s already-built <see cref="Tool.InputSchema"/> so every batch item
    /// property marked <see cref="BatchItemFieldAttribute"/> gets its description and, when required, a slot in
    /// the item's <c>required</c> array. Reparses by parameter name, as <see cref="ApplyConsumesTags"/> does.
    /// </summary>
    internal static void ApplyBatchItemFields(McpServerTool tool, MethodInfo toolMethod)
    {
        // Generic successor of PatchBatchEditItems' oldContent rule: any List/IEnumerable/array parameter whose element type has attributed properties.
        JsonNode? schemaNode = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText());
        if (schemaNode is not JsonObject schemaObj ||
            !schemaObj.TryGetPropertyValue("properties", out JsonNode? propertiesNode) ||
            propertiesNode is not JsonObject propertiesObj)
        {
            return;
        }

        bool anyChanged = false;
        foreach (ParameterInfo parameter in toolMethod.GetParameters())
        {
            Type paramType = parameter.ParameterType;
            Type? itemType = paramType.IsArray
                ? paramType.GetElementType()
                : paramType.IsGenericType && paramType.GetGenericArguments().Length == 1 &&
                  (paramType.GetGenericTypeDefinition() == typeof(List<>) || paramType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
                    ? paramType.GetGenericArguments()[0]
                    : null;
            if (itemType is null || parameter.Name is null ||
                !propertiesObj.TryGetPropertyValue(parameter.Name, out JsonNode? paramNode) ||
                paramNode is not JsonObject paramObj ||
                paramObj["items"] is not JsonObject itemsObj)
            {
                continue;
            }

            // The exporter may emit the item schema inline or as a $ref into $defs.
            JsonObject itemSchema = itemsObj;
            if (itemsObj["$ref"] is JsonValue refValue &&
                refValue.TryGetValue(out string? refPath) &&
                refPath is not null &&
                refPath.StartsWith("#/$defs/", StringComparison.Ordinal) &&
                schemaObj["$defs"] is JsonObject defsObj &&
                defsObj[refPath["#/$defs/".Length..]] is JsonObject resolved)
            {
                itemSchema = resolved;
            }

            if (itemSchema["properties"] is not JsonObject itemProps)
            {
                continue;
            }

            foreach (PropertyInfo property in itemType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                BatchItemFieldAttribute? field = property.GetCustomAttribute<BatchItemFieldAttribute>();
                if (field is null)
                {
                    continue;
                }

                string jsonName = property.GetCustomAttribute<System.Text.Json.Serialization.JsonPropertyNameAttribute>()?.Name
                    ?? JsonNamingPolicy.CamelCase.ConvertName(property.Name);
                if (!itemProps.TryGetPropertyValue(jsonName, out JsonNode? propNode) || propNode is not JsonObject propObj)
                {
                    continue;
                }

                if (propObj["description"] is null)
                {
                    propObj["description"] = field.Description;
                    anyChanged = true;
                }

                if (!field.Required)
                {
                    continue;
                }

                if (itemSchema["required"] is not JsonArray requiredArray)
                {
                    requiredArray = [];
                    itemSchema["required"] = requiredArray;
                    anyChanged = true;
                }

                bool alreadyRequired = requiredArray.Any(n =>
                    n is JsonValue v && v.TryGetValue(out string? s) && s == jsonName);
                if (!alreadyRequired)
                {
                    requiredArray.Add(jsonName);
                    anyChanged = true;
                }
            }
        }

        if (anyChanged)
        {
            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schemaNode);
        }
    }

    internal static object CreateTarget(IServiceProvider? services, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type type) =>
        services is null ? Activator.CreateInstance(type)! : ActivatorUtilities.CreateInstance(services, type);

    /// <summary>
    /// Post-processes <paramref name="tool"/>'s already-built <see cref="Tool.InputSchema"/> to add
    /// <c>x-consumes-tag</c> extensions for parameters carrying <see cref="ConsumesAttribute"/> or
    /// <see cref="ExternalInputRequiredAttribute"/>.
    /// </summary>
    /// <remarks>
    /// This cannot be done from <see cref="RewriteBrokenSchemaNode"/>: that callback receives an
    /// <see cref="AIJsonSchemaCreateContext"/> built from a JsonSchemaExporterContext, whose
    /// ParameterAttributeProvider only ever resolves for a record/class property's own constructor
    /// parameter (confirmed against Microsoft.Extensions.AI.Abstractions source) - never for a tool
    /// method's own top-level parameters, which are schema'd through a separate SDK path
    /// (AIJsonUtilities.CreateFunctionJsonSchema) that never threads its real ParameterInfo into that
    /// context. x-produces-tag works from that callback because [Produces] in practice sits on DTO
    /// properties, not tool parameters, so it stays on the reachable property path. This mirrors the
    /// SDK's own AIFunctionMcpServerTool.AddMcpHeaderExtensions - reparse the already-built InputSchema,
    /// look up each parameter by its schema name (ParameterInfo.Name; the SDK only overrides this via
    /// AIParameterNameAttribute, unused in this codebase), inject the vendor key, reassign.
    /// </remarks>
    internal static void ApplyConsumesTags(McpServerTool tool, MethodInfo toolMethod)
    {
        if (!SchemaOptions.EmitDataTags)
        {
            return;
        }

        ParameterInfo[] parameters = toolMethod.GetParameters();

        JsonNode? schemaNode = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText());
        if (schemaNode is not JsonObject schemaObj ||
            !schemaObj.TryGetPropertyValue("properties", out JsonNode? propertiesNode) ||
            propertiesNode is not JsonObject propertiesObj)
        {
            return;
        }

        bool anyTagged = false;
        foreach (ParameterInfo parameter in parameters)
        {
            if (parameter.Name is null ||
                !propertiesObj.TryGetPropertyValue(parameter.Name, out JsonNode? propNode) ||
                propNode is not JsonObject propObj)
            {
                continue;
            }

            string[] consumesTags = parameter
                .GetCustomAttributes(typeof(ConsumesAttribute), inherit: true)
                .Cast<ConsumesAttribute>()
                .Select(c => c.Tag.ToString())
                .Concat(parameter
                    .GetCustomAttributes(typeof(ExternalInputRequiredAttribute), inherit: true)
                    .Cast<ExternalInputRequiredAttribute>()
                    .Select(e => e.Tag.ToString()))
                .ToArray();

            if (consumesTags.Length == 1)
            {
                propObj["x-consumes-tag"] = consumesTags[0];
                anyTagged = true;
            }
            else if (consumesTags.Length > 1)
            {
                propObj["x-consumes-tag"] = new JsonArray(consumesTags.Select(t => (JsonNode)t).ToArray());
                anyTagged = true;
            }
        }

        if (anyTagged)
        {
            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schemaNode);
        }
    }

    /// <summary>
    /// Rewrites the model-visible text of <paramref name="tool"/>: its description and every <c>description</c> string
    /// in its input and output schema, each <paramref name="rewrites"/> phrase replaced (ordinal, in list order) by its
    /// replacement. Used by a host that hides a tool and so must not show its name in the other tools' text (the
    /// ReplaceRange eval arm). A phrase that no longer occurs is skipped silently; the host's test asserts the name is gone.
    /// </summary>
    internal static void ApplyTextRewrites(McpServerTool tool, IReadOnlyList<(string Phrase, string Replacement)> rewrites)
    {
        if (rewrites.Count == 0)
        {
            return;
        }

        if (tool.ProtocolTool.Description is { } description)
        {
            string rewritten = RewriteText(description, rewrites);
            if (!string.Equals(rewritten, description, StringComparison.Ordinal))
            {
                tool.ProtocolTool.Description = rewritten;
            }
        }

        JsonNode? inputNode = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText());
        if (inputNode is not null && RewriteDescriptions(inputNode, rewrites))
        {
            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(inputNode);
        }

        if (tool.ProtocolTool.OutputSchema is { } outputSchema)
        {
            JsonNode? outputNode = JsonNode.Parse(outputSchema.GetRawText());
            if (outputNode is not null && RewriteDescriptions(outputNode, rewrites))
            {
                tool.ProtocolTool.OutputSchema = JsonSerializer.SerializeToElement(outputNode);
            }
        }

        static string RewriteText(string text, IReadOnlyList<(string Phrase, string Replacement)> rewrites)
        {
            foreach (var (phrase, replacement) in rewrites)
            {
                text = text.Replace(phrase, replacement, StringComparison.Ordinal);
            }

            return text;
        }

        static bool RewriteDescriptions(JsonNode node, IReadOnlyList<(string Phrase, string Replacement)> rewrites)
        {
            bool changed = false;
            if (node is JsonObject obj)
            {
                foreach (string key in obj.Select(p => p.Key).ToList())
                {
                    JsonNode? child = obj[key];
                    if (key == "description" && child is JsonValue value && value.TryGetValue(out string? text) && text is not null)
                    {
                        string rewritten = RewriteText(text, rewrites);
                        if (!string.Equals(rewritten, text, StringComparison.Ordinal))
                        {
                            obj[key] = rewritten;
                            changed = true;
                        }
                    }
                    else if (child is not null)
                    {
                        changed |= RewriteDescriptions(child, rewrites);
                    }
                }
            }
            else if (node is JsonArray array)
            {
                foreach (JsonNode? item in array)
                {
                    if (item is not null)
                    {
                        changed |= RewriteDescriptions(item, rewrites);
                    }
                }
            }

            return changed;
        }
    }

    /// <summary>
    /// Post-processes <paramref name="tool"/>'s already-built <see cref="Tool.InputSchema"/> to inline
    /// the live <see cref="ReplaceSnippetOptions"/> line/char limits into the <c>oldContent</c>/
    /// <c>newContent</c> parameter descriptions of the <c>ReplaceSnippet</c> tool method.
    /// </summary>
    /// <remarks>
    /// Same reparse-by-parameter-name approach as <see cref="ApplyConsumesTags"/>, for the same reason:
    /// <c>oldContent</c>/<c>newContent</c> are the tool method's own top-level parameters (schema'd via
    /// AIJsonUtilities.CreateFunctionJsonSchema), not POCO properties, so RewriteBrokenSchemaNode's
    /// ParameterAttributeProvider path can't see which parameter is being rewritten there. The limits
    /// are runtime-configurable (ReplaceSnippetOptions.Configure, called from every server entry point
    /// before AddRoslynSentinelTools* runs), so they can't be baked into the
    /// [Description] const strings in ToolParams - only a post-build patch like this can surface them.
    /// </remarks>
    internal static void ApplyReplaceSnippetLimits(McpServerTool tool, MethodInfo toolMethod)
    {
        if (toolMethod.Name is not ("ReplaceSnippetTool" or "EditSnippetsTool"))
        {
            return;
        }

        JsonNode? schemaNode = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText());
        if (schemaNode is not JsonObject schemaObj ||
            !schemaObj.TryGetPropertyValue("properties", out JsonNode? propertiesNode) ||
            propertiesNode is not JsonObject propertiesObj)
        {
            return;
        }

        bool anyPatched = PatchDescription(
            propertiesObj,
            "oldContent",
            $"Text to find and replace; indentation and the amount of spacing may differ from the file. Limit: {ReplaceSnippetOptions.MaxOldContentLines} lines / {ReplaceSnippetOptions.MaxOldContentChars} chars (excluding leading indentation).");
        anyPatched |= PatchDescription(
            propertiesObj,
            "newContent",
            $"Replacement text, re-indented to the file. Limit: {ReplaceSnippetOptions.MaxNewContentLines} lines / {ReplaceSnippetOptions.MaxNewContentChars} chars (excluding leading indentation).");
        anyPatched |= PatchBatchLimitDescription(propertiesObj);
        // TODO: remove ReplaceSnippet's lineBefore/lineAfter parameters and SnippetEdit.LineBefore/LineAfter once no caller sends them (hidden from the schema 2026-11-09; widen oldContent or use matchLine instead).
        anyPatched |= RemoveAnchorProperties(schemaObj, propertiesObj);
        anyPatched |= PatchBatchEditItems(schemaObj, propertiesObj);

        if (anyPatched)
        {
            tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schemaNode);
        }

        // Each batchEdits item must carry oldContent (the top-level oldContent stays optional because
        // the batch form omits it), and its anchors get the same ReplaceSnippet-specific wording.
        static bool PatchBatchEditItems(JsonObject schemaObj, JsonObject propertiesObj)
        {
            // EditSnippets names its batch parameter 'edits' (proposal_edit_snippets_batch_only_ab_test); accept either name.
            string batchName = propertiesObj.ContainsKey("edits") ? "edits" : "batchEdits";
            if (!propertiesObj.TryGetPropertyValue(batchName, out JsonNode? batchNode) ||
                batchNode is not JsonObject batchObj ||
                batchObj["items"] is not JsonObject itemsObj)
            {
                return false;
            }

            // The exporter may emit the item schema inline or as a $ref into $defs.
            JsonObject itemSchema = itemsObj;
            if (itemsObj["$ref"] is JsonValue refValue &&
                refValue.TryGetValue(out string? refPath) &&
                refPath is not null &&
                refPath.StartsWith("#/$defs/", StringComparison.Ordinal) &&
                schemaObj["$defs"] is JsonObject defsObj &&
                defsObj[refPath["#/$defs/".Length..]] is JsonObject resolved)
            {
                itemSchema = resolved;
            }

            if (itemSchema["properties"] is not JsonObject itemProps || !itemProps.ContainsKey("oldContent"))
            {
                return false;
            }

            if (itemSchema["required"] is not JsonArray requiredArray)
            {
                requiredArray = [];
                itemSchema["required"] = requiredArray;
            }

            bool alreadyRequired = requiredArray.Any(n =>
                n is JsonValue v && v.TryGetValue(out string? s) && s == "oldContent");
            if (!alreadyRequired)
            {
                requiredArray.Add("oldContent");
            }

            RemoveAnchorProperties(itemSchema, itemProps);
            return true;
        }

        static bool RemoveAnchorProperties(JsonObject schemaObj, JsonObject propertiesObj)
        {
            bool removed = propertiesObj.Remove("lineBefore");
            removed |= propertiesObj.Remove("lineAfter");
            if (schemaObj["required"] is JsonArray requiredArray)
            {
                for (int i = requiredArray.Count - 1; i >= 0; i--)
                {
                    if (requiredArray[i] is JsonValue v && v.TryGetValue(out string? s) && (s is "lineBefore" or "lineAfter"))
                    {
                        requiredArray.RemoveAt(i);
                        removed = true;
                    }
                }
            }

            return removed;
        }

        static bool PatchDescription(JsonObject propertiesObj, string parameterName, string description)
        {
            if (!propertiesObj.TryGetPropertyValue(parameterName, out JsonNode? propNode) ||
                propNode is not JsonObject propObj)
            {
                return false;
            }

            propObj["description"] = description;
            return true;
        }

        // Appends the batch cap to the batch parameter's existing description (not replaced). Resolves the
        // batch parameter name like PatchBatchEditItems does; skips when the sentence is already present.
        static bool PatchBatchLimitDescription(JsonObject propertiesObj)
        {
            string batchName = propertiesObj.ContainsKey("edits") ? "edits" : "batchEdits";
            if (!propertiesObj.TryGetPropertyValue(batchName, out JsonNode? batchNode) ||
                batchNode is not JsonObject batchObj)
            {
                return false;
            }

            string sentence = $"Limit: {ReplaceSnippetOptions.MaxEditsPerBatch} edits per call; split larger batches.";
            string existing = batchObj["description"] is JsonValue existingValue &&
                existingValue.TryGetValue(out string? existingText) && existingText is not null
                ? existingText
                : string.Empty;
            if (existing.Contains(sentence, StringComparison.Ordinal))
            {
                return false;
            }

            batchObj["description"] = existing.Length == 0 ? sentence : $"{existing} {sentence}";
            return true;
        }
    }

    /// <summary>
    /// Removes the hidden parameters from <paramref name="tool"/>'s already-built top-level
    /// <see cref="Tool.InputSchema"/> (and from its <c>required</c> array). The names come from
    /// <see cref="ParameterSurface"/>: the Lean profile list (<c>--schema-profile=lean</c>), the <c>--hide-params</c>
    /// entries and any harness rules. Nothing is hidden when the surface hides nothing.
    /// </summary>
    /// <remarks>
    /// Only the top-level <c>properties</c> object is touched: nested item schemas (e.g.
    /// <c>batchEdits</c> items, which carry their own <c>lineBefore</c>/<c>lineAfter</c>) are left
    /// alone. The C# method keeps every parameter, so runtime binding is unchanged; the names that were
    /// actually stripped are recorded per tool instance in <see cref="StrippedToolParameters"/> (the snapshot's and the hint catalog's source)
    /// so the argument validator,
    /// which treats the emitted schema as its allow-list, still accepts them at call time.
    /// </remarks>
    internal static void ApplyHiddenParameters(McpServerTool tool, MethodInfo toolMethod, ParameterSurface surface)
    {
        if (!surface.HidesAnything)
        {
            return;
        }

        JsonNode? schemaNode = JsonNode.Parse(tool.ProtocolTool.InputSchema.GetRawText());
        if (schemaNode is not JsonObject schemaObj ||
            !schemaObj.TryGetPropertyValue("properties", out JsonNode? propertiesNode) ||
            propertiesNode is not JsonObject propertiesObj)
        {
            return;
        }

        var removed = new List<string>();
        foreach (string name in propertiesObj.Select(p => p.Key).ToList())
        {
            if (surface.ResolveHidden(tool.ProtocolTool.Name, name) is not null)
            {
                propertiesObj.Remove(name);
                removed.Add(name);
            }
        }

        if (removed.Count == 0)
        {
            return;
        }

        if (schemaObj.TryGetPropertyValue("required", out JsonNode? requiredNode) &&
            requiredNode is JsonArray requiredArray)
        {
            for (int i = requiredArray.Count - 1; i >= 0; i--)
            {
                if (requiredArray[i] is JsonValue value &&
                    value.TryGetValue(out string? requiredName) &&
                    requiredName is not null &&
                    removed.Contains(requiredName))
                {
                    requiredArray.RemoveAt(i);
                }
            }
        }

        tool.ProtocolTool.InputSchema = JsonSerializer.SerializeToElement(schemaNode);
        StrippedToolParameters.Record(tool, removed);
    }
}
