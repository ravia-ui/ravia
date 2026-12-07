using System.Text;
using System.Text.Json;

namespace Ravia.A2Ui;

/// <summary>
/// Strict A2UI v1.0 reflection-free <see cref="Utf8JsonReader"/> protocol parser and dynamic-value decoder.
/// </summary>
internal static partial class A2UiProtocolParser
{
    internal static bool TryProcessMessage(
        A2UiSession session,
        ReadOnlySpan<byte> utf8Json,
        out A2UiProtocolError error)
    {
        error = default;
        if (utf8Json.Length == 0)
        {
            error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Empty A2UI message payload.");
            return false;
        }

        if (utf8Json.Length > session.Limits.MaxMessageBytes)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.ResourceLimitExceeded,
                $"Message size {utf8Json.Length} B exceeds MaxMessageBytes ({session.Limits.MaxMessageBytes} B).");
            return false;
        }

        try
        {
            var options = new JsonReaderOptions
            {
                MaxDepth = Math.Clamp(session.Limits.MaxJsonDepth, 8, 256),
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = false,
            };
            var reader = new Utf8JsonReader(utf8Json, options);
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "A2UI v1.0 message must be a JSON object.");
                return false;
            }

            // Support optional outer { "agent_to_renderer": { ... } } wrapper cleanly.
            ReadOnlySpan<byte> effectiveSpan = utf8Json;
            if (TryUnwrapAgentToRenderer(utf8Json, options, out ReadOnlySpan<byte> unwrapped))
            {
                effectiveSpan = unwrapped;
                reader = new Utf8JsonReader(effectiveSpan, options);
                reader.Read();
            }

            // First pass: validate strict version == "1.0" and locate envelope key.
            string? version = null;
            string? envelopeKey = null;
            int envelopeStartOffset = -1;
            int envelopeLength = 0;

            var scan = new Utf8JsonReader(effectiveSpan, options);
            scan.Read(); // StartObject
            while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
            {
                if (scan.TokenType != JsonTokenType.PropertyName)
                {
                    error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Malformed A2UI message object.");
                    return false;
                }

                string propName = scan.GetString() ?? string.Empty;
                if (!scan.Read())
                {
                    error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of A2UI message.");
                    return false;
                }

                if (string.Equals(propName, "version", StringComparison.Ordinal))
                {
                    version = ReadStringOrSkip(ref scan);
                }
                else if (IsKnownIncomingEnvelope(propName))
                {
                    if (envelopeKey is not null)
                    {
                        error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "A2UI message must contain exactly one envelope key.");
                        return false;
                    }

                    envelopeKey = propName;
                    envelopeStartOffset = (int)scan.TokenStartIndex;
                    scan.Skip();
                    envelopeLength = (int)scan.BytesConsumed - envelopeStartOffset;
                }
                else
                {
                    scan.Skip();
                }
            }

            if (!string.Equals(version, A2UiConstants.ProtocolVersion, StringComparison.Ordinal))
            {
                error = new A2UiProtocolError(
                    A2UiErrorCode.UnsupportedVersion,
                    $"Unsupported A2UI protocol version '{version ?? "<missing>"}'; strict '{A2UiConstants.ProtocolVersion}' is required.");
                return false;
            }

            if (envelopeKey is null || envelopeStartOffset < 0 || envelopeLength <= 0)
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Missing recognized A2UI v1.0 envelope key.");
                return false;
            }

            ReadOnlySpan<byte> payloadSpan = effectiveSpan.Slice(envelopeStartOffset, envelopeLength);
            var payloadReader = new Utf8JsonReader(payloadSpan, options);
            if (!payloadReader.Read() || payloadReader.TokenType != JsonTokenType.StartObject)
            {
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Envelope '{envelopeKey}' must be a JSON object.");
                return false;
            }

            return envelopeKey switch
            {
                A2UiConstants.CreateSurfaceKey => ParseCreateSurface(session, payloadSpan, options, out error),
                A2UiConstants.UpdateComponentsKey => ParseUpdateComponents(session, payloadSpan, options, out error),
                A2UiConstants.UpdateDataModelKey => ParseUpdateDataModel(session, payloadSpan, options, out error),
                A2UiConstants.DeleteSurfaceKey => ParseDeleteSurface(session, ref payloadReader, out error),
                A2UiConstants.CallRendererFunctionKey => ParseCallRendererFunction(session, ref payloadReader, out error),
                A2UiConstants.AgentFunctionResponseKey => ParseAgentFunctionResponse(session, payloadSpan, options, out error),
                _ => FailInvalidEnvelope(envelopeKey, out error),
            };
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, $"Malformed JSON: {ex.Message}");
            return false;
        }
    }

    private static bool FailInvalidEnvelope(string key, out A2UiProtocolError error)
    {
        error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, $"Unrecognized A2UI envelope '{key}'.");
        return false;
    }

    private static bool IsKnownIncomingEnvelope(string key) =>
        key is A2UiConstants.CreateSurfaceKey
            or A2UiConstants.UpdateComponentsKey
            or A2UiConstants.UpdateDataModelKey
            or A2UiConstants.DeleteSurfaceKey
            or A2UiConstants.CallRendererFunctionKey
            or A2UiConstants.AgentFunctionResponseKey;

    private static bool TryUnwrapAgentToRenderer(
        ReadOnlySpan<byte> utf8Json,
        JsonReaderOptions options,
        out ReadOnlySpan<byte> inner)
    {
        inner = default;
        var scan = new Utf8JsonReader(utf8Json, options);
        if (!scan.Read() || scan.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        int count = 0;
        int start = -1;
        int len = 0;
        bool found = false;
        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
        {
            if (scan.TokenType != JsonTokenType.PropertyName)
            {
                return false;
            }

            string name = scan.GetString() ?? string.Empty;
            count++;
            if (!scan.Read())
            {
                return false;
            }

            if (string.Equals(name, "agent_to_renderer", StringComparison.Ordinal) &&
                scan.TokenType == JsonTokenType.StartObject)
            {
                start = (int)scan.TokenStartIndex;
                scan.Skip();
                len = (int)scan.BytesConsumed - start;
                found = true;
            }
            else
            {
                scan.Skip();
            }
        }

        if (found && count == 1 && start >= 0 && len > 0)
        {
            inner = utf8Json.Slice(start, len);
            return true;
        }

        return false;
    }

    private static bool ParseCreateSurface(
        A2UiSession session,
        ReadOnlySpan<byte> payloadSpan,
        JsonReaderOptions options,
        out A2UiProtocolError error)
    {
        error = default;
        string? surfaceId = null;
        string catalogId = A2UiConstants.BasicCatalogId;
        bool sendDataModel = false;
        int dataModelStart = -1;
        int dataModelLen = 0;
        int componentsStart = -1;
        int componentsLen = 0;

        var scan = new Utf8JsonReader(payloadSpan, options);
        scan.Read(); // StartObject
        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
        {
            string prop = scan.GetString() ?? string.Empty;
            if (!scan.Read())
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of createSurface.");
                return false;
            }

            switch (prop)
            {
                case "surfaceId":
                    surfaceId = ReadStringOrSkip(ref scan);
                    break;
                case "catalogId":
                    {
                        string? cid = ReadStringOrSkip(ref scan);
                        if (!string.IsNullOrWhiteSpace(cid))
                        {
                            catalogId = cid;
                        }

                        break;
                    }
                case "sendDataModel":
                    sendDataModel = ReadBoolOrSkip(ref scan);
                    break;
                case "dataModel":
                    dataModelStart = (int)scan.TokenStartIndex;
                    scan.Skip();
                    dataModelLen = (int)scan.BytesConsumed - dataModelStart;
                    break;
                case "components":
                    componentsStart = (int)scan.TokenStartIndex;
                    scan.Skip();
                    componentsLen = (int)scan.BytesConsumed - componentsStart;
                    break;
                default:
                    scan.Skip();
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(surfaceId))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "createSurface requires a non-empty 'surfaceId'.");
            return false;
        }

        if (!session.TryCreateSurfaceDraftInternal(surfaceId, catalogId, sendDataModel, out A2UiSurfaceState? state, out error) || state is null)
        {
            return false;
        }

        // Per A2UI v1.0: always apply inline dataModel BEFORE components so initial bindings resolve immediately.
        // Populate draft locally and commit only on complete success so malformed payloads never leak partial state.
        if (dataModelStart >= 0 && dataModelLen > 0)
        {
            var dmReader = new Utf8JsonReader(payloadSpan.Slice(dataModelStart, dataModelLen), options);
            dmReader.Read();
            if (!state.DataModel.TryApplyJson(A2UiConstants.RootPointer, ref dmReader, session.Limits.MaxJsonDepth, out error))
            {
                error = error with { SurfaceId = surfaceId };
                return false;
            }
        }

        if (componentsStart >= 0 && componentsLen > 0)
        {
            ReadOnlySpan<byte> compSpan = payloadSpan.Slice(componentsStart, componentsLen);
            if (!ApplyComponentsArray(state, compSpan, options, out error))
            {
                error = error with { SurfaceId = surfaceId };
                return false;
            }
        }

        state.BumpVersion();
        session.CommitSurfaceInternal(state);
        return true;
    }

    private static bool ParseUpdateComponents(
        A2UiSession session,
        ReadOnlySpan<byte> payloadSpan,
        JsonReaderOptions options,
        out A2UiProtocolError error)
    {
        error = default;
        string? surfaceId = null;
        int componentsStart = -1;
        int componentsLen = 0;

        var scan = new Utf8JsonReader(payloadSpan, options);
        scan.Read(); // StartObject
        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
        {
            string prop = scan.GetString() ?? string.Empty;
            if (!scan.Read())
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of updateComponents.");
                return false;
            }

            if (prop == "surfaceId")
            {
                surfaceId = ReadStringOrSkip(ref scan);
            }
            else if (prop == "components")
            {
                componentsStart = (int)scan.TokenStartIndex;
                scan.Skip();
                componentsLen = (int)scan.BytesConsumed - componentsStart;
            }
            else
            {
                scan.Skip();
            }
        }

        if (string.IsNullOrWhiteSpace(surfaceId))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "updateComponents requires 'surfaceId'.");
            return false;
        }

        if (!session.TryGetSurfaceInternal(surfaceId, out A2UiSurfaceState? state) || state is null)
        {
            error = new A2UiProtocolError(A2UiErrorCode.UnknownSurface, $"Unknown surface '{surfaceId}'.", SurfaceId: surfaceId);
            return false;
        }

        if (componentsStart < 0 || componentsLen <= 0)
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "updateComponents requires a 'components' array.", SurfaceId: surfaceId);
            return false;
        }

        if (!ApplyComponentsArray(state, payloadSpan.Slice(componentsStart, componentsLen), options, out error))
        {
            error = error with { SurfaceId = surfaceId };
            return false;
        }

        state.BumpVersion();
        session.NotifySurfaceChangedLocked(surfaceId);
        return true;
    }

    private readonly struct StagedComponent
    {
        public readonly string Id;
        public readonly string CatalogId;
        public readonly string ComponentType;
        public readonly A2UiBasicComponentKind BasicKind;
        public readonly IA2UiComponentBinder? Binder;
        public readonly IA2UiParsedProps Props;
        public readonly float? Weight;
        public readonly A2UiAccessibility Accessibility;
        public readonly A2UiCheckRule[]? Checks;

        public StagedComponent(
            string id,
            string catalogId,
            string componentType,
            A2UiBasicComponentKind basicKind,
            IA2UiComponentBinder? binder,
            IA2UiParsedProps props,
            float? weight,
            A2UiAccessibility accessibility,
            A2UiCheckRule[]? checks)
        {
            Id = id;
            CatalogId = catalogId;
            ComponentType = componentType;
            BasicKind = basicKind;
            Binder = binder;
            Props = props;
            Weight = weight;
            Accessibility = accessibility;
            Checks = checks;
        }
    }

    private static bool ApplyComponentsArray(
        A2UiSurfaceState state,
        ReadOnlySpan<byte> arraySpan,
        JsonReaderOptions options,
        out A2UiProtocolError error)
    {
        error = default;
        var reader = new Utf8JsonReader(arraySpan, options);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartArray)
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "'components' must be a JSON array.");
            return false;
        }

        var parseCtx = new A2UiParseContext(state.Limits);
        var staged = new List<StagedComponent>(8);
        HashSet<string>? newIds = null;
        int projectedCount = state.ComponentCount;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Each component entry must be a JSON object.");
                return false;
            }

            int compStart = (int)reader.TokenStartIndex;
            reader.Skip();
            int compLen = (int)reader.BytesConsumed - compStart;
            ReadOnlySpan<byte> compSpan = arraySpan.Slice(compStart, compLen);

            if (!ParseSingleComponent(state, compSpan, options, in parseCtx, out StagedComponent entry, out error))
            {
                return false;
            }

            if (!state.ContainsComponentId(entry.Id))
            {
                newIds ??= new HashSet<string>(StringComparer.Ordinal);
                if (newIds.Add(entry.Id))
                {
                    if (projectedCount >= state.Limits.MaxComponentsPerSurface)
                    {
                        error = new A2UiProtocolError(
                            A2UiErrorCode.ResourceLimitExceeded,
                            $"Surface '{state.SurfaceId}' exceeded MaxComponentsPerSurface ({state.Limits.MaxComponentsPerSurface}).",
                            SurfaceId: state.SurfaceId);
                        return false;
                    }

                    projectedCount++;
                }
            }

            staged.Add(entry);
        }

        // All entries validated and within capacity — commit atomically.
        for (int i = 0; i < staged.Count; i++)
        {
            StagedComponent c = staged[i];
            if (!state.TryUpsertComponent(c.Id, c.CatalogId, c.ComponentType, c.BasicKind, c.Binder, c.Props, c.Weight, c.Accessibility, c.Checks, out error))
            {
                return false;
            }
        }

        return true;
    }

    private static bool ParseSingleComponent(
        A2UiSurfaceState state,
        ReadOnlySpan<byte> compSpan,
        JsonReaderOptions options,
        in A2UiParseContext parseCtx,
        out StagedComponent staged,
        out A2UiProtocolError error)
    {
        staged = default;
        error = default;
        string? id = null;
        string? componentType = null;
        string catalogId = state.CatalogId;
        float? weight = null;
        A2UiAccessibility accessibility = default;
        A2UiCheckRule[]? checks = null;

        var env = new Utf8JsonReader(compSpan, options);
        env.Read(); // StartObject
        while (env.Read() && env.TokenType != JsonTokenType.EndObject)
        {
            string prop = env.GetString() ?? string.Empty;
            if (!env.Read())
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of component object.");
                return false;
            }

            switch (prop)
            {
                case "id":
                    id = ReadStringOrSkip(ref env);
                    break;
                case "component":
                    componentType = ReadStringOrSkip(ref env);
                    break;
                case "@catalogId":
                    {
                        string? cid = ReadStringOrSkip(ref env);
                        if (!string.IsNullOrWhiteSpace(cid))
                        {
                            catalogId = cid;
                        }

                        break;
                    }
                case "@weight":
                case "weight":
                    if (env.TokenType == JsonTokenType.Number)
                    {
                        weight = ReadFiniteFloat(ref env);
                    }
                    else
                    {
                        env.Skip();
                    }

                    break;
                case "@accessibility":
                case "accessibility":
                    accessibility = ReadAccessibility(ref env, state.Limits.MaxJsonDepth);
                    break;
                case "@checks":
                case "checks":
                    checks = ReadChecks(ref env, state.Limits.MaxJsonDepth);
                    break;
                default:
                    env.Skip();
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(componentType))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Each component requires non-empty 'id' and 'component' fields.");
            return false;
        }

        if (!state.Catalog.TryResolveComponent(catalogId, componentType, out IA2UiComponentBinder? binder))
        {
            // Fall back to Basic Catalog when surface default was custom but component is a standard primitive.
            state.Catalog.TryResolveComponent(A2UiConstants.BasicCatalogId, componentType, out binder);
        }

        IA2UiParsedProps parsedProps = A2UiEmptyProps.Instance;
        if (binder is not null)
        {
            var propsReader = new Utf8JsonReader(compSpan, options);
            propsReader.Read(); // StartObject
            parsedProps = binder.ParseProps(ref propsReader, in parseCtx);
        }

        A2UiBasicComponentKind basicKind = ResolveBasicKind(componentType, binder);
        staged = new StagedComponent(id, catalogId, componentType, basicKind, binder, parsedProps, weight, accessibility, checks);
        return true;
    }

    private static A2UiBasicComponentKind ResolveBasicKind(string componentType, IA2UiComponentBinder? binder)
    {
        if (binder is not A2UiBasicCatalogBinders.BasicBinderBase)
        {
            return A2UiBasicComponentKind.Custom;
        }

        return componentType switch
        {
            "Row" => A2UiBasicComponentKind.Row,
            "Column" => A2UiBasicComponentKind.Column,
            "List" => A2UiBasicComponentKind.List,
            "Card" => A2UiBasicComponentKind.Card,
            "Tabs" => A2UiBasicComponentKind.Tabs,
            "Modal" => A2UiBasicComponentKind.Modal,
            "Divider" => A2UiBasicComponentKind.Divider,
            "Text" => A2UiBasicComponentKind.Text,
            "Image" => A2UiBasicComponentKind.Image,
            "Icon" => A2UiBasicComponentKind.Icon,
            "Video" => A2UiBasicComponentKind.Video,
            "AudioPlayer" => A2UiBasicComponentKind.AudioPlayer,
            "Button" => A2UiBasicComponentKind.Button,
            "TextField" => A2UiBasicComponentKind.TextField,
            "CheckBox" => A2UiBasicComponentKind.CheckBox,
            "ChoicePicker" => A2UiBasicComponentKind.ChoicePicker,
            "Slider" => A2UiBasicComponentKind.Slider,
            "DateTimeInput" => A2UiBasicComponentKind.DateTimeInput,
            _ => A2UiBasicComponentKind.Custom,
        };
    }

    private static bool ParseUpdateDataModel(
        A2UiSession session,
        ReadOnlySpan<byte> payloadSpan,
        JsonReaderOptions options,
        out A2UiProtocolError error)
    {
        error = default;
        string? surfaceId = null;
        string path = A2UiConstants.RootPointer;
        int valueStart = -1;
        int valueLen = 0;

        var scan = new Utf8JsonReader(payloadSpan, options);
        scan.Read(); // StartObject
        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
        {
            string prop = scan.GetString() ?? string.Empty;
            if (!scan.Read())
            {
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of updateDataModel.");
                return false;
            }

            switch (prop)
            {
                case "surfaceId":
                    surfaceId = ReadStringOrSkip(ref scan);
                    break;
                case "path":
                    {
                        string? p = ReadStringOrSkip(ref scan);
                        if (!string.IsNullOrEmpty(p))
                        {
                            path = p;
                        }

                        break;
                    }
                case "value":
                    valueStart = (int)scan.TokenStartIndex;
                    scan.Skip();
                    valueLen = (int)scan.BytesConsumed - valueStart;
                    break;
                default:
                    scan.Skip();
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(surfaceId))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "updateDataModel requires 'surfaceId'.");
            return false;
        }

        // Strict A2UI v1.0: 'value' property is required (set "value": null explicitly to delete/splice).
        if (valueStart < 0 || valueLen <= 0)
        {
            error = new A2UiProtocolError(
                A2UiErrorCode.SchemaViolation,
                "A2UI v1.0 updateDataModel requires an explicit 'value' property (use null to delete).",
                SurfaceId: surfaceId,
                Path: path);
            return false;
        }

        if (!session.TryGetSurfaceInternal(surfaceId, out A2UiSurfaceState? state) || state is null)
        {
            error = new A2UiProtocolError(A2UiErrorCode.UnknownSurface, $"Unknown surface '{surfaceId}'.", SurfaceId: surfaceId, Path: path);
            return false;
        }

        var valReader = new Utf8JsonReader(payloadSpan.Slice(valueStart, valueLen), options);
        valReader.Read();
        if (!state.DataModel.TryApplyJson(path, ref valReader, session.Limits.MaxJsonDepth, out error))
        {
            error = error with { SurfaceId = surfaceId, Path = error.Path ?? path };
            return false;
        }

        state.BumpVersion();
        session.NotifySurfaceChangedLocked(surfaceId);
        return true;
    }

    private static bool ParseDeleteSurface(
        A2UiSession session,
        ref Utf8JsonReader reader,
        out A2UiProtocolError error)
    {
        error = default;
        string? surfaceId = null;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            if (prop == "surfaceId" && reader.TokenType == JsonTokenType.String)
            {
                surfaceId = reader.GetString();
            }
            else
            {
                reader.Skip();
            }
        }

        if (string.IsNullOrWhiteSpace(surfaceId))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "deleteSurface requires 'surfaceId'.");
            return false;
        }

        session.DeleteSurfaceInternal(surfaceId);
        return true;
    }

    private static bool ParseCallRendererFunction(
        A2UiSession session,
        ref Utf8JsonReader reader,
        out A2UiProtocolError error)
    {
        error = default;
        string? surfaceId = null;
        string? functionCallId = null;
        A2UiFunctionCall? call = null;

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string prop = reader.GetString() ?? string.Empty;
            if (!reader.Read())
            {
                break;
            }

            switch (prop)
            {
                case "surfaceId":
                    surfaceId = ReadStringOrSkip(ref reader);
                    break;
                case "functionCallId":
                    functionCallId = ReadStringOrSkip(ref reader);
                    break;
                case "call":
                    call = ReadFunctionCallObject(ref reader, session.Limits.MaxJsonDepth);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(functionCallId) || call is null)
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "callRendererFunction requires 'functionCallId' and 'call'.", SurfaceId: surfaceId);
            return false;
        }

        session.ExecuteRendererFunctionInternal(surfaceId, functionCallId, call);
        return true;
    }

    private static bool ParseAgentFunctionResponse(
        A2UiSession session,
        ReadOnlySpan<byte> payloadSpan,
        JsonReaderOptions options,
        out A2UiProtocolError error)
    {
        error = default;
        string? functionCallId = null;
        A2UiValue value = A2UiValue.Undefined;
        string? rawJsonValue = null;
        bool hasRemoteError = false;
        string? remoteCode = null;
        string? remoteMessage = null;

        var scan = new Utf8JsonReader(payloadSpan, options);
        scan.Read(); // StartObject
        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
        {
            string prop = scan.GetString() ?? string.Empty;
            if (!scan.Read())
            {
                break;
            }

            switch (prop)
            {
                case "functionCallId":
                    functionCallId = ReadStringOrSkip(ref scan);
                    break;
                case "value":
                    int vStart = (int)scan.TokenStartIndex;
                    value = ReadScalarOrRaw(ref scan);
                    int vLen = (int)scan.BytesConsumed - vStart;
                    if (vLen > 0)
                    {
                        rawJsonValue = Encoding.UTF8.GetString(payloadSpan.Slice(vStart, vLen));
                    }

                    break;
                case "error":
                    if (scan.TokenType == JsonTokenType.StartObject)
                    {
                        hasRemoteError = true;
                        while (scan.Read() && scan.TokenType != JsonTokenType.EndObject)
                        {
                            string ep = scan.GetString() ?? string.Empty;
                            if (!scan.Read()) break;
                            if (ep == "code" && scan.TokenType == JsonTokenType.String) remoteCode = scan.GetString();
                            else if (ep == "message" && scan.TokenType == JsonTokenType.String) remoteMessage = scan.GetString();
                            else scan.Skip();
                        }
                    }
                    else
                    {
                        scan.Skip();
                    }

                    break;
                default:
                    scan.Skip();
                    break;
            }
        }

        if (string.IsNullOrWhiteSpace(functionCallId))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "agentFunctionResponse requires 'functionCallId'.");
            return false;
        }

        A2UiAgentFunctionResult result = hasRemoteError
            ? new A2UiAgentFunctionResult(
                false,
                A2UiValue.Undefined,
                new A2UiProtocolError(A2UiErrorCode.ExpressionError, remoteMessage ?? remoteCode ?? "Agent function failed."),
                rawJsonValue)
            : new A2UiAgentFunctionResult(true, value, default, rawJsonValue);

        session.CompleteAgentFunctionInternal(functionCallId, result);
        return true;
    }
}
