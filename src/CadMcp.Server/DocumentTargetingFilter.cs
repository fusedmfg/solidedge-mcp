using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;

namespace CadMcp.Server;

/// <summary>
/// MCP server middleware helper (#44) that exposes optional <c>documentName</c> and <c>documentPath</c>
/// parameters on every document-scoped CAD tool and extracts them into a per-call target scope before
/// the tool executes inside the STA COM lock.
/// </summary>
public static class DocumentTargetingFilter
{
    public const string DocumentNameArg = "documentName";
    public const string DocumentPathArg = "documentPath";

    private const string DocumentNameDescription =
        "Optional open Solid Edge document name (filename or stem, e.g. 'Bracket.par' or 'master.asm') to target for this call. Activates that exact open document inside the STA COM lock and fails fast if it is not open.";

    private const string DocumentPathDescription =
        "Optional full file path of an open Solid Edge document to target for this call. Activates that exact open document inside the STA COM lock and fails fast if it is not open.";

    private static readonly HashSet<string> NonDocumentScopedTools = new(StringComparer.Ordinal)
    {
        "cad_connect",
        "cad_status",
        "cad_list_documents",
        "cad_select_document",
        "cad_new_part",
        "cad_new_assembly",
        "cad_new_sheet_metal",
        "cad_new_draft",
        "cad_open_document",
        "cad_list_materials",
        "cad_calculate_thread",
        "cad_list_standard_threads",
        "cad_calculate_gear",
        "cad_get_diagnostics"
    };

    public static bool IsDocumentScopedTool(string? toolName) =>
        !string.IsNullOrWhiteSpace(toolName) && !NonDocumentScopedTools.Contains(toolName);

    public static void AugmentTools(IList<Tool>? tools)
    {
        if (tools is null) return;
        foreach (var tool in tools)
        {
            if (tool is null || !IsDocumentScopedTool(tool.Name))
                continue;

            tool.InputSchema = AugmentInputSchema(tool.InputSchema);
        }
    }

    public static JsonElement AugmentInputSchema(JsonElement schema)
    {
        JsonObject? root = schema.ValueKind == JsonValueKind.Object
            ? JsonNode.Parse(schema.GetRawText()) as JsonObject
            : new JsonObject { ["type"] = "object" };

        if (root is null)
            return schema;

        if (root["properties"] is not JsonObject props)
        {
            props = new JsonObject();
            root["properties"] = props;
        }

        if (!props.ContainsKey(DocumentNameArg))
        {
            props[DocumentNameArg] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = DocumentNameDescription
            };
        }

        if (!props.ContainsKey(DocumentPathArg))
        {
            props[DocumentPathArg] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = DocumentPathDescription
            };
        }

        return JsonSerializer.SerializeToElement(root);
    }

    /// <summary>
    /// Extracts optional <c>documentName</c> / <c>documentPath</c> arguments from an incoming
    /// MCP tool call and returns a shallow copy of <see cref="CallToolRequestParams"/> with
    /// those targeting arguments stripped so the underlying C# tool method binder only receives
    /// its declared parameters.
    /// </summary>
    public static CallToolRequestParams? ExtractTargetArguments(
        CallToolRequestParams? requestParams,
        out string? documentName,
        out string? documentPath)
    {
        documentName = null;
        documentPath = null;

        if (requestParams?.Arguments is null || !IsDocumentScopedTool(requestParams.Name))
            return requestParams;

        bool hasName = requestParams.Arguments.TryGetValue(DocumentNameArg, out JsonElement nameEl);
        bool hasPath = requestParams.Arguments.TryGetValue(DocumentPathArg, out JsonElement pathEl);
        if (!hasName && !hasPath)
            return requestParams;

        if (hasName)
            documentName = ParseOptionalTargetString(nameEl, DocumentNameArg);
        if (hasPath)
            documentPath = ParseOptionalTargetString(pathEl, DocumentPathArg);

        var filtered = new Dictionary<string, JsonElement>(requestParams.Arguments.Count, StringComparer.Ordinal);
        foreach (var kvp in requestParams.Arguments)
        {
            if (string.Equals(kvp.Key, DocumentNameArg, StringComparison.Ordinal) ||
                string.Equals(kvp.Key, DocumentPathArg, StringComparison.Ordinal))
                continue;
            filtered[kvp.Key] = kvp.Value;
        }

        return new CallToolRequestParams
        {
            Name = requestParams.Name,
            Arguments = filtered,
            Meta = requestParams.Meta
        };
    }

    private static string? ParseOptionalTargetString(JsonElement element, string paramName)
    {
        if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;

        if (element.ValueKind != JsonValueKind.String)
            throw new ArgumentException($"Parameter '{paramName}' must be a string.", paramName);

        string? value = element.GetString();
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"Parameter '{paramName}' cannot be empty or whitespace.", paramName);

        return value.Trim();
    }
}
