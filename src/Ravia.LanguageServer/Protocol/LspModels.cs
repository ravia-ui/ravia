using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ravia.LanguageServer.Protocol;

internal static class LspJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };
}

internal sealed class JsonRpcMessage
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; set; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; set; }

    [JsonPropertyName("method")]
    public string? Method { get; set; }

    [JsonPropertyName("params")]
    public JsonElement? Params { get; set; }

    [JsonPropertyName("result")]
    public object? Result { get; set; }

    [JsonPropertyName("error")]
    public JsonRpcError? Error { get; set; }
}

internal sealed class JsonRpcSuccessResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement Id { get; init; }

    [JsonPropertyName("result")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public object? Result { get; init; }
}

internal sealed class JsonRpcErrorResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement Id { get; init; }

    [JsonPropertyName("error")]
    public required JsonRpcError Error { get; init; }
}

internal sealed class CancelRequestParams
{
    [JsonPropertyName("id")]
    public JsonElement Id { get; set; }
}

internal sealed class JsonRpcError
{
    [JsonPropertyName("code")]
    public int Code { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

internal readonly record struct LspPosition(
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("character")] int Character);

internal readonly record struct LspRange(
    [property: JsonPropertyName("start")] LspPosition Start,
    [property: JsonPropertyName("end")] LspPosition End);

internal readonly record struct LspLocation(
    [property: JsonPropertyName("uri")] string Uri,
    [property: JsonPropertyName("range")] LspRange Range);

internal sealed class LspDiagnostic
{
    [JsonPropertyName("range")]
    public LspRange Range { get; set; }

    [JsonPropertyName("severity")]
    public int Severity { get; set; } = 1;

    [JsonPropertyName("code")]
    public string? Code { get; set; }

    [JsonPropertyName("source")]
    public string Source { get; set; } = "ravia";

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;
}

internal sealed class PublishDiagnosticsParams
{
    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public int? Version { get; set; }

    [JsonPropertyName("diagnostics")]
    public List<LspDiagnostic> Diagnostics { get; set; } = new();
}

internal sealed class TextDocumentIdentifier
{
    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;
}

internal sealed class VersionedTextDocumentIdentifier
{
    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public int Version { get; set; }
}

internal sealed class TextDocumentItem
{
    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("languageId")]
    public string LanguageId { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

internal sealed class DidOpenTextDocumentParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentItem TextDocument { get; set; } = new();
}

internal sealed class TextDocumentContentChangeEvent
{
    [JsonPropertyName("text")]
    public string Text { get; set; } = string.Empty;
}

internal sealed class DidChangeTextDocumentParams
{
    [JsonPropertyName("textDocument")]
    public VersionedTextDocumentIdentifier TextDocument { get; set; } = new();

    [JsonPropertyName("contentChanges")]
    public List<TextDocumentContentChangeEvent> ContentChanges { get; set; } = new();
}

internal sealed class DidCloseTextDocumentParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();
}

internal sealed class DidSaveTextDocumentParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();

    [JsonPropertyName("text")]
    public string? Text { get; set; }
}

internal sealed class FileEvent
{
    [JsonPropertyName("uri")]
    public string Uri { get; set; } = string.Empty;

    [JsonPropertyName("type")]
    public int Type { get; set; }
}

internal sealed class DidChangeWatchedFilesParams
{
    [JsonPropertyName("changes")]
    public List<FileEvent> Changes { get; set; } = new();
}

internal sealed class TextDocumentPositionParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();

    [JsonPropertyName("position")]
    public LspPosition Position { get; set; }
}

internal sealed class LspCompletionItem
{
    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public int Kind { get; set; } = 1;

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("documentation")]
    public LspMarkupContent? Documentation { get; set; }

    [JsonPropertyName("insertText")]
    public string? InsertText { get; set; }

    [JsonPropertyName("textEdit")]
    public LspTextEdit? TextEdit { get; set; }

    [JsonPropertyName("sortText")]
    public string? SortText { get; set; }
}

internal sealed class LspCompletionList
{
    [JsonPropertyName("isIncomplete")]
    public bool IsIncomplete { get; set; }

    [JsonPropertyName("items")]
    public List<LspCompletionItem> Items { get; set; } = new();
}

internal sealed class LspMarkupContent
{
    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "markdown";

    [JsonPropertyName("value")]
    public string Value { get; set; } = string.Empty;
}

internal sealed class LspHover
{
    [JsonPropertyName("contents")]
    public LspMarkupContent Contents { get; set; } = new();

    [JsonPropertyName("range")]
    public LspRange? Range { get; set; }
}

internal sealed class SemanticTokensParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();
}

internal sealed class SemanticTokensResult
{
    [JsonPropertyName("data")]
    public int[] Data { get; set; } = Array.Empty<int>();
}

internal sealed class CodeActionContext
{
    [JsonPropertyName("diagnostics")]
    public List<LspDiagnostic> Diagnostics { get; set; } = new();
}

internal sealed class CodeActionParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();

    [JsonPropertyName("range")]
    public LspRange Range { get; set; }

    [JsonPropertyName("context")]
    public CodeActionContext Context { get; set; } = new();
}

internal sealed class LspTextEdit
{
    [JsonPropertyName("range")]
    public LspRange Range { get; set; }

    [JsonPropertyName("newText")]
    public string NewText { get; set; } = string.Empty;
}

internal sealed class LspWorkspaceEdit
{
    [JsonPropertyName("changes")]
    public Dictionary<string, List<LspTextEdit>> Changes { get; set; } = new(StringComparer.Ordinal);
}

internal sealed class LspCodeAction
{
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "quickfix";

    [JsonPropertyName("diagnostics")]
    public List<LspDiagnostic>? Diagnostics { get; set; }

    [JsonPropertyName("isPreferred")]
    public bool IsPreferred { get; set; } = true;

    [JsonPropertyName("edit")]
    public LspWorkspaceEdit? Edit { get; set; }
}

internal sealed class PrepareRenameResult
{
    [JsonPropertyName("range")]
    public LspRange Range { get; set; }

    [JsonPropertyName("placeholder")]
    public string Placeholder { get; set; } = string.Empty;
}

internal sealed class RenameParams
{
    [JsonPropertyName("textDocument")]
    public TextDocumentIdentifier TextDocument { get; set; } = new();

    [JsonPropertyName("position")]
    public LspPosition Position { get; set; }

    [JsonPropertyName("newName")]
    public string NewName { get; set; } = string.Empty;
}

internal sealed class LspRequestException(int errorCode, string message) : Exception(message)
{
    public int ErrorCode { get; } = errorCode;
}

internal static class LspCompletionItemKind
{
    public const int Method = 2;
    public const int Field = 5;
    public const int Variable = 6;
    public const int Class = 7;
    public const int Interface = 8;
    public const int Property = 10;
    public const int Value = 12;
    public const int Enum = 13;
    public const int Keyword = 14;
    public const int Color = 16;
    public const int Struct = 22;
    public const int Event = 23;
    public const int TypeParameter = 25;
}
