using System.Text.Json;

namespace Ravia.A2Ui;

public sealed partial class A2UiDataModel
{
    /// <summary>Serializes the entire data model (or a specific container/value) to <paramref name="writer"/> with zero reflection.</summary>
    public void WriteTo(Utf8JsonWriter writer) => WriteContainer(writer, _rootHandle);

    /// <summary>Serializes a single <see cref="A2UiValue"/> (including nested arrays/objects) to <paramref name="writer"/>.</summary>
    public void WriteValue(Utf8JsonWriter writer, in A2UiValue value)
    {
        switch (value.Kind)
        {
            case A2UiValueKind.Null:
            case A2UiValueKind.Undefined:
                writer.WriteNullValue();
                break;
            case A2UiValueKind.Boolean:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case A2UiValueKind.Number:
                if (double.IsFinite(value.NumberValue))
                {
                    writer.WriteNumberValue(value.NumberValue);
                }
                else
                {
                    writer.WriteNullValue();
                }

                break;
            case A2UiValueKind.String:
                writer.WriteStringValue(value.AsUtf8Span());
                break;
            case A2UiValueKind.Array:
            case A2UiValueKind.Object:
                WriteContainer(writer, value.ContainerHandle);
                break;
        }
    }

    private void WriteContainer(Utf8JsonWriter writer, int handle)
    {
        if ((uint)handle >= (uint)_allocatedCount || !_nodes[handle].Active)
        {
            writer.WriteNullValue();
            return;
        }

        ref readonly DataNode node = ref _nodes[handle];
        if (node.Kind == A2UiValueKind.Object)
        {
            writer.WriteStartObject();
            if (node.Properties is not null)
            {
                for (int i = 0; i < node.PropertyCount; i++)
                {
                    writer.WritePropertyName(node.Properties[i].Key);
                    WriteValue(writer, in node.Properties[i].Value);
                }
            }

            writer.WriteEndObject();
        }
        else if (node.Kind == A2UiValueKind.Array)
        {
            writer.WriteStartArray();
            if (node.Items is not null)
            {
                for (int i = 0; i < node.ItemCount; i++)
                {
                    WriteValue(writer, in node.Items[i]);
                }
            }

            writer.WriteEndArray();
        }
        else
        {
            writer.WriteNullValue();
        }
    }

    private bool TryReadJsonValue(ref Utf8JsonReader reader, int parentHandle, int depth, int maxDepth, out A2UiValue result, out A2UiProtocolError error)
    {
        error = default;
        if (depth > maxDepth)
        {
            reader.Skip();
            result = A2UiValue.Undefined;
            error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, $"JSON nesting depth exceeded limit ({maxDepth}).");
            return false;
        }

        switch (reader.TokenType)
        {
            case JsonTokenType.Null:
                result = A2UiValue.Null;
                return true;

            case JsonTokenType.True:
                result = A2UiValue.True;
                return true;

            case JsonTokenType.False:
                result = A2UiValue.False;
                return true;

            case JsonTokenType.Number:
                if (!reader.TryGetDouble(out double num) || !double.IsFinite(num))
                {
                    result = A2UiValue.Undefined;
                    error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "JSON number is outside the finite IEEE-754 double range.");
                    return false;
                }

                result = A2UiValue.FromNumber(num);
                return true;

            case JsonTokenType.String:
                result = A2UiValue.FromString(reader.GetString());
                return true;

            case JsonTokenType.StartObject:
                {
                    if (_liveNodeCount >= _maxNodes)
                    {
                        reader.Skip();
                        result = A2UiValue.Undefined;
                        error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, $"Data model exceeded max node limit ({_maxNodes}).");
                        return false;
                    }

                    int objHandle = AllocateContainer(A2UiValueKind.Object, parentHandle);
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonTokenType.EndObject)
                        {
                            result = A2UiValue.FromContainer(A2UiValueKind.Object, objHandle, _nodes[objHandle].StableId);
                            return true;
                        }

                        if (reader.TokenType != JsonTokenType.PropertyName)
                        {
                            ReclaimSubtree(objHandle);
                            result = A2UiValue.Undefined;
                            error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Expected property name inside JSON object.");
                            return false;
                        }

                        string propName = reader.GetString() ?? string.Empty;
                        if (!reader.Read())
                        {
                            ReclaimSubtree(objHandle);
                            result = A2UiValue.Undefined;
                            error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unexpected end of JSON object.");
                            return false;
                        }

                        if (!TryReadJsonValue(ref reader, objHandle, depth + 1, maxDepth, out A2UiValue childVal, out error))
                        {
                            ReclaimSubtree(objHandle);
                            result = A2UiValue.Undefined;
                            return false;
                        }

                        if (!TrySetObjectProperty(objHandle, propName, in childVal, out error))
                        {
                            if (childVal.ContainerHandle >= 0)
                            {
                                ReclaimSubtree(childVal.ContainerHandle);
                            }

                            ReclaimSubtree(objHandle);
                            result = A2UiValue.Undefined;
                            return false;
                        }
                    }

                    ReclaimSubtree(objHandle);
                    result = A2UiValue.Undefined;
                    error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unterminated JSON object.");
                    return false;
                }

            case JsonTokenType.StartArray:
                {
                    if (_liveNodeCount >= _maxNodes)
                    {
                        reader.Skip();
                        result = A2UiValue.Undefined;
                        error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, $"Data model exceeded max node limit ({_maxNodes}).");
                        return false;
                    }

                    int arrHandle = AllocateContainer(A2UiValueKind.Array, parentHandle);
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonTokenType.EndArray)
                        {
                            result = A2UiValue.FromContainer(A2UiValueKind.Array, arrHandle, _nodes[arrHandle].StableId);
                            return true;
                        }

                        if (!TryReadJsonValue(ref reader, arrHandle, depth + 1, maxDepth, out A2UiValue itemVal, out error))
                        {
                            ReclaimSubtree(arrHandle);
                            result = A2UiValue.Undefined;
                            return false;
                        }

                        if (!TryAppendArrayItem(arrHandle, in itemVal, out error))
                        {
                            if (itemVal.ContainerHandle >= 0)
                            {
                                ReclaimSubtree(itemVal.ContainerHandle);
                            }

                            ReclaimSubtree(arrHandle);
                            result = A2UiValue.Undefined;
                            return false;
                        }
                    }

                    ReclaimSubtree(arrHandle);
                    result = A2UiValue.Undefined;
                    error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, "Unterminated JSON array.");
                    return false;
                }

            default:
                result = A2UiValue.Undefined;
                error = new A2UiProtocolError(A2UiErrorCode.InvalidMessage, $"Unexpected JSON token '{reader.TokenType}'.");
                return false;
        }
    }

    private void RollbackVivify(in VivifyRollback rollback)
    {
        if (!rollback.Active || rollback.AnchorKey is null)
        {
            return;
        }

        ref DataNode anchor = ref _nodes[rollback.AnchorHandle];
        if (anchor.Active && anchor.Kind == A2UiValueKind.Object && anchor.Properties is not null)
        {
            for (int i = 0; i < anchor.PropertyCount; i++)
            {
                if (string.Equals(anchor.Properties[i].Key, rollback.AnchorKey, StringComparison.Ordinal))
                {
                    if (rollback.HadPrevious)
                    {
                        anchor.Properties[i].Value = rollback.PreviousValue;
                        if (rollback.PreviousValue.ContainerHandle < 0)
                        {
                            _liveNodeCount++;
                        }
                    }
                    else
                    {
                        for (int j = i; j < anchor.PropertyCount - 1; j++)
                        {
                            anchor.Properties[j] = anchor.Properties[j + 1];
                        }

                        anchor.Properties[--anchor.PropertyCount] = default;
                    }

                    break;
                }
            }
        }

        ReclaimSubtree(rollback.CreatedRootHandle);
    }

    private int AllocateContainer(A2UiValueKind kind, int parentHandle)
    {
        int handle;
        if (_freeCount > 0)
        {
            handle = _freeNodes[--_freeCount];
        }
        else
        {
            handle = _allocatedCount++;
            if (handle >= _nodes.Length)
            {
                Array.Resize(ref _nodes, _nodes.Length * 2);
            }
        }

        uint stableId = _nextStableId++;
        if (stableId == 0u)
        {
            stableId = _nextStableId++;
        }

        _nodes[handle] = new DataNode
        {
            Active = true,
            Kind = kind,
            ParentHandle = parentHandle,
            StableId = stableId,
            Version = _version,
            Properties = null,
            PropertyCount = 0,
            Items = null,
            ItemCount = 0,
        };
        _liveNodeCount++;
        return handle;
    }

    private void ReclaimSubtree(int handle)
    {
        if ((uint)handle >= (uint)_allocatedCount || !_nodes[handle].Active)
        {
            return;
        }

        ref DataNode node = ref _nodes[handle];
        if (node.Kind == A2UiValueKind.Object && node.Properties is not null)
        {
            ObjectProperty[] props = node.Properties;
            int count = node.PropertyCount;
            node.Properties = null;
            node.PropertyCount = 0;
            for (int i = 0; i < count; i++)
            {
                if (props[i].Value.ContainerHandle >= 0)
                {
                    ReclaimSubtree(props[i].Value.ContainerHandle);
                }
                else
                {
                    _liveNodeCount--;
                }

                props[i] = default;
            }
        }
        else if (node.Kind == A2UiValueKind.Array && node.Items is not null)
        {
            A2UiValue[] items = node.Items;
            int count = node.ItemCount;
            node.Items = null;
            node.ItemCount = 0;
            for (int i = 0; i < count; i++)
            {
                if (items[i].ContainerHandle >= 0)
                {
                    ReclaimSubtree(items[i].ContainerHandle);
                }
                else
                {
                    _liveNodeCount--;
                }

                items[i] = default;
            }
        }

        node = default;
        _liveNodeCount--;
        if (_freeCount == _freeNodes.Length)
        {
            Array.Resize(ref _freeNodes, _freeNodes.Length * 2);
        }

        _freeNodes[_freeCount++] = handle;
    }

    private bool TrySetObjectProperty(int objHandle, string key, in A2UiValue value, out A2UiProtocolError error)
    {
        error = default;
        ref DataNode node = ref _nodes[objHandle];
        if (node.Properties is not null)
        {
            for (int i = 0; i < node.PropertyCount; i++)
            {
                if (string.Equals(node.Properties[i].Key, key, StringComparison.Ordinal))
                {
                    A2UiValue prev = node.Properties[i].Value;
                    if (prev.ContainerHandle >= 0)
                    {
                        if (prev.ContainerHandle != value.ContainerHandle)
                        {
                            ReclaimSubtree(prev.ContainerHandle);
                        }

                        if (value.ContainerHandle < 0)
                        {
                            _liveNodeCount++;
                        }
                    }
                    else if (value.ContainerHandle >= 0)
                    {
                        _liveNodeCount--;
                    }

                    node.Properties[i].Value = value;
                    if (value.ContainerHandle >= 0)
                    {
                        _nodes[value.ContainerHandle].ParentHandle = objHandle;
                    }

                    return true;
                }
            }
        }

        if (value.ContainerHandle < 0)
        {
            if (_liveNodeCount >= _maxNodes)
            {
                error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, $"Data model exceeded max node limit ({_maxNodes}).");
                return false;
            }

            _liveNodeCount++;
        }

        if (node.Properties is null)
        {
            node.Properties = new ObjectProperty[4];
        }
        else if (node.PropertyCount == node.Properties.Length)
        {
            Array.Resize(ref node.Properties, node.Properties.Length * 2);
        }

        node.Properties[node.PropertyCount++] = new ObjectProperty { Key = key, Value = value };
        if (value.ContainerHandle >= 0)
        {
            _nodes[value.ContainerHandle].ParentHandle = objHandle;
        }

        return true;
    }

    private void RemoveObjectProperty(int objHandle, string key)
    {
        ref DataNode node = ref _nodes[objHandle];
        if (node.Properties is null)
        {
            return;
        }

        for (int i = 0; i < node.PropertyCount; i++)
        {
            if (string.Equals(node.Properties[i].Key, key, StringComparison.Ordinal))
            {
                A2UiValue prev = node.Properties[i].Value;
                if (prev.ContainerHandle >= 0)
                {
                    ReclaimSubtree(prev.ContainerHandle);
                }
                else
                {
                    _liveNodeCount--;
                }

                for (int j = i; j < node.PropertyCount - 1; j++)
                {
                    node.Properties[j] = node.Properties[j + 1];
                }

                node.Properties[--node.PropertyCount] = default;
                return;
            }
        }
    }

    private bool TryAppendArrayItem(int arrHandle, in A2UiValue value, out A2UiProtocolError error)
    {
        error = default;
        if (value.ContainerHandle < 0)
        {
            if (_liveNodeCount >= _maxNodes)
            {
                error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, $"Data model exceeded max node limit ({_maxNodes}).");
                return false;
            }

            _liveNodeCount++;
        }

        ref DataNode node = ref _nodes[arrHandle];
        if (node.Items is null)
        {
            node.Items = new A2UiValue[4];
        }
        else if (node.ItemCount == node.Items.Length)
        {
            Array.Resize(ref node.Items, node.Items.Length * 2);
        }

        node.Items[node.ItemCount++] = value;
        if (value.ContainerHandle >= 0)
        {
            _nodes[value.ContainerHandle].ParentHandle = arrHandle;
        }

        return true;
    }

    private void BumpVersionAncestors(int handle)
    {
        uint next = ++_version;
        int cur = handle;
        int guard = 0;
        while ((uint)cur < (uint)_allocatedCount && _nodes[cur].Active && guard++ < 256)
        {
            _nodes[cur].Version = next;
            cur = _nodes[cur].ParentHandle;
        }
    }
}
