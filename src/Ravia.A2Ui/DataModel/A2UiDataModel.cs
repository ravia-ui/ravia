using System.Text.Json;

namespace Ravia.A2Ui;

/// <summary>
/// Flat pooled, non-boxing reactive JSON data model backing a single A2UI v1.0 surface.
/// Supports RFC 6901 JSON Pointer navigation, ancestor-bubbled version epochs, free-list recursive
/// subtree reclamation on overwrite/deletion, monotonic per-node <see cref="A2UiValue.StableNodeId"/>s
/// for splice-stable template keys, and strict v1.0 <c>updateDataModel</c> semantics.
/// </summary>
public sealed partial class A2UiDataModel
{
    private struct ObjectProperty
    {
        public string Key;
        public A2UiValue Value;
    }

    private struct DataNode
    {
        public bool Active;
        public A2UiValueKind Kind;
        public int ParentHandle;
        public uint StableId;
        public uint Version;
        public ObjectProperty[]? Properties;
        public int PropertyCount;
        public A2UiValue[]? Items;
        public int ItemCount;
    }

    private readonly int _maxNodes;
    private DataNode[] _nodes;
    private int _allocatedCount;
    private int _liveNodeCount;
    private int[] _freeNodes;
    private int _freeCount;
    private int _rootHandle;
    private uint _nextStableId = 1u;
    private uint _version = 1u;

    /// <summary>Creates a new empty root-object <see cref="A2UiDataModel"/> bounded by <paramref name="maxNodes"/>.</summary>
    public A2UiDataModel(int maxNodes = 8_192)
    {
        _maxNodes = Math.Max(16, maxNodes);
        _nodes = new DataNode[32];
        _freeNodes = new int[16];
        _rootHandle = AllocateContainer(A2UiValueKind.Object, parentHandle: -1);
    }

    /// <summary>Monotonic global version bumped on every successful data-model mutation.</summary>
    public uint Version => _version;

    /// <summary>Number of currently live container and scalar entries (excludes reclaimed free-list slots).</summary>
    public int LiveNodeCount => _liveNodeCount;

    /// <summary>Handle of the root JSON object container.</summary>
    public int RootHandle => _rootHandle;

    /// <summary>Resets the data model back to an empty root object, reclaiming all prior nodes.</summary>
    public void Clear()
    {
        ReclaimSubtree(_rootHandle);
        _rootHandle = AllocateContainer(A2UiValueKind.Object, parentHandle: -1);
        _version++;
    }

    /// <summary>
    /// Resolves an RFC 6901 JSON Pointer (optionally relative to <paramref name="scopePrefix"/>)
    /// and outputs the matching <see cref="A2UiValue"/> and its containing node version epoch (0 B GC).
    /// </summary>
    public bool TryGetValue(string? pointer, out A2UiValue value, out uint nodeVersion, string? scopePrefix = null)
    {
        if (string.IsNullOrEmpty(pointer) || pointer == ".")
        {
            if (string.IsNullOrEmpty(scopePrefix) || scopePrefix == A2UiConstants.RootPointer)
            {
                ref readonly DataNode root = ref _nodes[_rootHandle];
                value = A2UiValue.FromContainer(root.Kind, _rootHandle, root.StableId);
                nodeVersion = root.Version;
                return true;
            }

            return TryWalkFromHandle(_rootHandle, scopePrefix.AsSpan(), requireLeadingSlash: true, out value, out nodeVersion);
        }

        if (pointer[0] == '/')
        {
            if (pointer.Length == 1)
            {
                ref readonly DataNode root = ref _nodes[_rootHandle];
                value = A2UiValue.FromContainer(root.Kind, _rootHandle, root.StableId);
                nodeVersion = root.Version;
                return true;
            }

            return TryWalkFromHandle(_rootHandle, pointer.AsSpan(), requireLeadingSlash: true, out value, out nodeVersion);
        }

        int startHandle = _rootHandle;
        if (!string.IsNullOrEmpty(scopePrefix) && scopePrefix != A2UiConstants.RootPointer)
        {
            if (!TryWalkFromHandle(_rootHandle, scopePrefix.AsSpan(), requireLeadingSlash: true, out A2UiValue scopeVal, out _) ||
                scopeVal.ContainerHandle < 0)
            {
                value = A2UiValue.Undefined;
                nodeVersion = 0u;
                return false;
            }

            startHandle = scopeVal.ContainerHandle;
        }

        return TryWalkFromHandle(startHandle, pointer.AsSpan(), requireLeadingSlash: false, out value, out nodeVersion);
    }

    /// <summary>
    /// Zero-allocation fast path resolving an already-normalized absolute RFC 6901 pointer span (e.g. <c>"/user/name"</c>).
    /// </summary>
    public bool TryGetValueAbsolute(ReadOnlySpan<char> absolutePointer, out A2UiValue value, out uint nodeVersion)
    {
        if (absolutePointer.IsEmpty || (absolutePointer.Length == 1 && absolutePointer[0] == '/'))
        {
            ref readonly DataNode root = ref _nodes[_rootHandle];
            value = A2UiValue.FromContainer(root.Kind, _rootHandle, root.StableId);
            nodeVersion = root.Version;
            return true;
        }

        return TryWalkFromHandle(_rootHandle, absolutePointer, requireLeadingSlash: true, out value, out nodeVersion);
    }

    /// <summary>Returns the current length of an array container handle, or <c>0</c> if invalid.</summary>
    public int GetArrayLength(int containerHandle)
    {
        if ((uint)containerHandle >= (uint)_allocatedCount)
        {
            return 0;
        }

        ref readonly DataNode node = ref _nodes[containerHandle];
        return node.Active && node.Kind == A2UiValueKind.Array ? node.ItemCount : 0;
    }

    /// <summary>Reads an element from an array container handle with 0 B GC.</summary>
    public bool TryGetArrayItem(int containerHandle, int index, out A2UiValue value)
    {
        if ((uint)containerHandle < (uint)_allocatedCount)
        {
            ref readonly DataNode node = ref _nodes[containerHandle];
            if (node.Active && node.Kind == A2UiValueKind.Array && (uint)index < (uint)node.ItemCount && node.Items is not null)
            {
                value = node.Items[index];
                return true;
            }
        }

        value = A2UiValue.Undefined;
        return false;
    }

    /// <summary>Reads a property from an object container handle with 0 B GC.</summary>
    public bool TryGetObjectProperty(int containerHandle, ReadOnlySpan<char> key, out A2UiValue value)
    {
        if ((uint)containerHandle < (uint)_allocatedCount)
        {
            ref readonly DataNode node = ref _nodes[containerHandle];
            if (node.Active && node.Kind == A2UiValueKind.Object && node.Properties is not null)
            {
                for (int i = 0; i < node.PropertyCount; i++)
                {
                    if (key.SequenceEqual(node.Properties[i].Key.AsSpan()))
                    {
                        value = node.Properties[i].Value;
                        return true;
                    }
                }
            }
        }

        value = A2UiValue.Undefined;
        return false;
    }

    /// <summary>Returns the version epoch of container <paramref name="containerHandle"/>.</summary>
    public uint GetContainerVersion(int containerHandle) =>
        (uint)containerHandle < (uint)_allocatedCount && _nodes[containerHandle].Active
            ? _nodes[containerHandle].Version
            : _version;

    private struct VivifyRollback
    {
        public int AnchorHandle;
        public string? AnchorKey;
        public bool HadPrevious;
        public A2UiValue PreviousValue;
        public int CreatedRootHandle;
        public bool Active;
    }

    /// <summary>Sets a scalar value at <paramref name="pointer"/> (auto-vivifying missing intermediate objects).</summary>
    public bool TrySetScalar(string? pointer, in A2UiValue value, out A2UiProtocolError error, string? scopePrefix = null)
    {
        error = default;
        string resolved = A2UiPointer.Resolve(pointer, scopePrefix);
        if (!A2UiPointer.TryParse(resolved, out string[] segments))
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Invalid RFC 6901 JSON Pointer '{resolved}'.", Path: resolved);
            return false;
        }

        if (segments.Length == 0)
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Root dataModel '/' must be a JSON object.", Path: "/");
            return false;
        }

        if (!TryNavigateOrVivifyParent(segments, createMissing: !value.IsNullOrUndefined, out int parentHandle, out VivifyRollback rollback, out error))
        {
            return false;
        }

        if (parentHandle < 0)
        {
            // Deleting a path whose parent doesn't exist is a clean no-op.
            return true;
        }

        string leaf = segments[segments.Length - 1];
        if (!TryApplyLeafMutation(parentHandle, leaf, in value, deleteOnNull: value.Kind == A2UiValueKind.Null, out error))
        {
            RollbackVivify(in rollback);
            return false;
        }

        BumpVersionAncestors(parentHandle);
        return true;
    }

    /// <summary>
    /// Sets an array of strings at <paramref name="pointer"/> (used by multi-select <c>ChoicePicker</c> 2-way binding).
    /// </summary>
    public bool TrySetStringArray(string? pointer, ReadOnlySpan<string> items, out A2UiProtocolError error, string? scopePrefix = null)
    {
        error = default;
        string resolved = A2UiPointer.Resolve(pointer, scopePrefix);
        if (!A2UiPointer.TryParse(resolved, out string[] segments) || segments.Length == 0)
        {
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Invalid target pointer '{resolved}' for string array.", Path: resolved);
            return false;
        }

        if (!TryNavigateOrVivifyParent(segments, createMissing: true, out int parentHandle, out VivifyRollback rollback, out error))
        {
            return false;
        }

        if (_liveNodeCount >= _maxNodes)
        {
            RollbackVivify(in rollback);
            error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, "Data model node limit exceeded.", Path: resolved);
            return false;
        }

        int arrHandle = AllocateContainer(A2UiValueKind.Array, parentHandle);
        for (int i = 0; i < items.Length; i++)
        {
            if (!TryAppendArrayItem(arrHandle, A2UiValue.FromString(items[i]), out error))
            {
                ReclaimSubtree(arrHandle);
                RollbackVivify(in rollback);
                return false;
            }
        }

        A2UiValue arrVal = A2UiValue.FromContainer(A2UiValueKind.Array, arrHandle, _nodes[arrHandle].StableId);
        if (!TryApplyLeafMutation(parentHandle, segments[segments.Length - 1], in arrVal, deleteOnNull: false, out error))
        {
            ReclaimSubtree(arrHandle);
            RollbackVivify(in rollback);
            return false;
        }

        BumpVersionAncestors(parentHandle);
        return true;
    }

    /// <summary>
    /// Applies a JSON value read from <paramref name="reader"/> at <paramref name="pointer"/> following strict A2UI v1.0
    /// <c>updateDataModel</c> semantics: <c>null</c> deletes object keys or splices array elements; root <c>"/"</c>
    /// requires a JSON object.
    /// </summary>
    public bool TryApplyJson(string? pointer, ref Utf8JsonReader reader, int maxDepth, out A2UiProtocolError error)
    {
        error = default;
        string normalized = string.IsNullOrEmpty(pointer) ? A2UiConstants.RootPointer : pointer;
        if (!A2UiPointer.TryParse(normalized, out string[] segments))
        {
            reader.Skip();
            error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Invalid RFC 6901 JSON Pointer '{normalized}'.", Path: normalized);
            return false;
        }

        if (segments.Length == 0)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                Clear();
                return true;
            }

            if (reader.TokenType != JsonTokenType.StartObject)
            {
                reader.Skip();
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Root dataModel '/' replacement must be a JSON object or null.", Path: "/");
                return false;
            }

            // Measure the replacement tree independently against _maxNodes while keeping oldRoot intact on failure.
            int priorLiveCount = _liveNodeCount;
            _liveNodeCount = 0;
            bool parsedOk = false;
            A2UiValue newRoot = A2UiValue.Undefined;
            try
            {
                parsedOk = TryReadJsonValue(ref reader, parentHandle: -1, depth: 0, maxDepth, out newRoot, out error);
            }
            finally
            {
                _liveNodeCount += priorLiveCount;
            }

            if (!parsedOk)
            {
                return false;
            }

            int oldRoot = _rootHandle;
            _rootHandle = newRoot.ContainerHandle;
            _nodes[_rootHandle].ParentHandle = -1;
            ReclaimSubtree(oldRoot);
            BumpVersionAncestors(_rootHandle);
            return true;
        }

        bool isNullDelete = reader.TokenType == JsonTokenType.Null;
        if (!TryNavigateOrVivifyParent(segments, createMissing: !isNullDelete, out int parentHandle, out VivifyRollback rollback, out error))
        {
            reader.Skip();
            return false;
        }

        if (parentHandle < 0)
        {
            reader.Skip();
            return true;
        }

        A2UiValue parsedValue;
        if (isNullDelete)
        {
            parsedValue = A2UiValue.Null;
        }
        else if (!TryReadJsonValue(ref reader, parentHandle, depth: 0, maxDepth, out parsedValue, out error))
        {
            RollbackVivify(in rollback);
            return false;
        }

        if (!TryApplyLeafMutation(parentHandle, segments[segments.Length - 1], in parsedValue, deleteOnNull: isNullDelete, out error))
        {
            if (parsedValue.ContainerHandle >= 0)
            {
                ReclaimSubtree(parsedValue.ContainerHandle);
            }

            RollbackVivify(in rollback);
            return false;
        }

        BumpVersionAncestors(parentHandle);
        return true;
    }

    private bool TryWalkFromHandle(
        int startHandle,
        ReadOnlySpan<char> pointer,
        bool requireLeadingSlash,
        out A2UiValue value,
        out uint nodeVersion)
    {
        value = A2UiValue.Undefined;
        nodeVersion = 0u;
        if (pointer.IsEmpty)
        {
            return false;
        }

        int start = 0;
        if (pointer[0] == '/')
        {
            start = 1;
        }
        else if (requireLeadingSlash)
        {
            return false;
        }

        int currentHandle = startHandle;
        for (int i = start; i <= pointer.Length; i++)
        {
            if (i != pointer.Length && pointer[i] != '/')
            {
                continue;
            }

            ReadOnlySpan<char> rawSeg = pointer.Slice(start, i - start);
            start = i + 1;

            ref readonly DataNode container = ref _nodes[currentHandle];
            if (!container.Active)
            {
                return false;
            }

            A2UiValue child;
            if (container.Kind == A2UiValueKind.Object)
            {
                if (!TryGetObjectPropertyUnescaped(in container, rawSeg, out child))
                {
                    return false;
                }
            }
            else if (container.Kind == A2UiValueKind.Array)
            {
                if (!TryParseArrayIndexSpan(rawSeg, out int idx) ||
                    idx < 0 ||
                    idx >= container.ItemCount ||
                    container.Items is null)
                {
                    return false;
                }

                child = container.Items[idx];
            }
            else
            {
                return false;
            }

            if (i >= pointer.Length)
            {
                value = child;
                nodeVersion = child.ContainerHandle >= 0 && (uint)child.ContainerHandle < (uint)_allocatedCount
                    ? _nodes[child.ContainerHandle].Version
                    : container.Version;
                return true;
            }

            if (child.ContainerHandle < 0)
            {
                return false;
            }

            currentHandle = child.ContainerHandle;
        }

        return false;
    }

    private static bool TryGetObjectPropertyUnescaped(in DataNode container, ReadOnlySpan<char> rawSeg, out A2UiValue value)
    {
        if (container.Properties is null)
        {
            value = A2UiValue.Undefined;
            return false;
        }

        if (rawSeg.IndexOf('~') < 0)
        {
            for (int i = 0; i < container.PropertyCount; i++)
            {
                if (rawSeg.SequenceEqual(container.Properties[i].Key.AsSpan()))
                {
                    value = container.Properties[i].Value;
                    return true;
                }
            }

            value = A2UiValue.Undefined;
            return false;
        }

        // Stack-unescape short escaped segments without GC allocation.
        if (rawSeg.Length <= 256)
        {
            Span<char> buf = stackalloc char[rawSeg.Length];
            int len = 0;
            for (int i = 0; i < rawSeg.Length; i++)
            {
                char c = rawSeg[i];
                if (c == '~')
                {
                    if (i + 1 >= rawSeg.Length)
                    {
                        value = A2UiValue.Undefined;
                        return false;
                    }

                    char next = rawSeg[++i];
                    if (next == '0')
                    {
                        buf[len++] = '~';
                    }
                    else if (next == '1')
                    {
                        buf[len++] = '/';
                    }
                    else
                    {
                        value = A2UiValue.Undefined;
                        return false;
                    }
                }
                else
                {
                    buf[len++] = c;
                }
            }

            ReadOnlySpan<char> decoded = buf.Slice(0, len);
            for (int i = 0; i < container.PropertyCount; i++)
            {
                if (decoded.SequenceEqual(container.Properties[i].Key.AsSpan()))
                {
                    value = container.Properties[i].Value;
                    return true;
                }
            }

            value = A2UiValue.Undefined;
            return false;
        }

        if (!A2UiPointer.TryUnescapeSegment(rawSeg, out string? unescaped) || unescaped is null)
        {
            value = A2UiValue.Undefined;
            return false;
        }

        for (int i = 0; i < container.PropertyCount; i++)
        {
            if (string.Equals(container.Properties[i].Key, unescaped, StringComparison.Ordinal))
            {
                value = container.Properties[i].Value;
                return true;
            }
        }

        value = A2UiValue.Undefined;
        return false;
    }

    private static bool TryParseArrayIndexSpan(ReadOnlySpan<char> segment, out int index)
    {
        if (segment.IsEmpty || (segment.Length > 1 && segment[0] == '0'))
        {
            index = -1;
            return false;
        }

        long acc = 0;
        for (int i = 0; i < segment.Length; i++)
        {
            char c = segment[i];
            if (c is < '0' or > '9')
            {
                index = -1;
                return false;
            }

            acc = (acc * 10) + (c - '0');
            if (acc > int.MaxValue)
            {
                index = -1;
                return false;
            }
        }

        index = (int)acc;
        return true;
    }

    private bool TryNavigateOrVivifyParent(
        string[] segments,
        bool createMissing,
        out int parentHandle,
        out VivifyRollback rollback,
        out A2UiProtocolError error)
    {
        error = default;
        rollback = default;
        int current = _rootHandle;
        for (int i = 0; i < segments.Length - 1; i++)
        {
            string seg = segments[i];
            A2UiValueKind kind = _nodes[current].Kind;
            if (kind == A2UiValueKind.Object)
            {
                if (TryGetObjectProperty(current, seg.AsSpan(), out A2UiValue existing))
                {
                    if (existing.ContainerHandle >= 0)
                    {
                        current = existing.ContainerHandle;
                        continue;
                    }

                    if (!createMissing)
                    {
                        parentHandle = -1;
                        return true;
                    }

                    if (_liveNodeCount >= _maxNodes)
                    {
                        RollbackVivify(in rollback);
                        rollback = default;
                        parentHandle = -1;
                        error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, "Data model node limit exceeded.");
                        return false;
                    }

                    int replaced = AllocateContainer(A2UiValueKind.Object, current);
                    TrySetObjectProperty(current, seg, A2UiValue.FromContainer(A2UiValueKind.Object, replaced, _nodes[replaced].StableId), out _);
                    if (!rollback.Active)
                    {
                        rollback = new VivifyRollback
                        {
                            AnchorHandle = current,
                            AnchorKey = seg,
                            HadPrevious = true,
                            PreviousValue = existing,
                            CreatedRootHandle = replaced,
                            Active = true,
                        };
                    }

                    current = replaced;
                }
                else
                {
                    if (!createMissing)
                    {
                        parentHandle = -1;
                        return true;
                    }

                    if (_liveNodeCount >= _maxNodes)
                    {
                        RollbackVivify(in rollback);
                        rollback = default;
                        parentHandle = -1;
                        error = new A2UiProtocolError(A2UiErrorCode.ResourceLimitExceeded, "Data model node limit exceeded.");
                        return false;
                    }

                    int created = AllocateContainer(A2UiValueKind.Object, current);
                    TrySetObjectProperty(current, seg, A2UiValue.FromContainer(A2UiValueKind.Object, created, _nodes[created].StableId), out _);
                    if (!rollback.Active)
                    {
                        rollback = new VivifyRollback
                        {
                            AnchorHandle = current,
                            AnchorKey = seg,
                            HadPrevious = false,
                            PreviousValue = default,
                            CreatedRootHandle = created,
                            Active = true,
                        };
                    }

                    current = created;
                }
            }
            else if (kind == A2UiValueKind.Array)
            {
                if (!A2UiPointer.TryParseArrayIndex(seg, out int idx, out bool isAppend) || isAppend)
                {
                    RollbackVivify(in rollback);
                    rollback = default;
                    parentHandle = -1;
                    error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Invalid intermediate array index '{seg}'.");
                    return false;
                }

                if (idx < 0 || idx >= _nodes[current].ItemCount || _nodes[current].Items is null)
                {
                    if (!createMissing)
                    {
                        parentHandle = -1;
                        return true;
                    }

                    RollbackVivify(in rollback);
                    rollback = default;
                    parentHandle = -1;
                    error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Array index {idx} out of bounds.");
                    return false;
                }

                A2UiValue item = _nodes[current].Items![idx];
                if (item.ContainerHandle < 0)
                {
                    RollbackVivify(in rollback);
                    rollback = default;
                    parentHandle = -1;
                    error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Array element at index {idx} is not a container.");
                    return false;
                }

                current = item.ContainerHandle;
            }
            else
            {
                RollbackVivify(in rollback);
                rollback = default;
                parentHandle = -1;
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Cannot traverse through non-container node.");
                return false;
            }
        }

        parentHandle = current;
        return true;
    }

    private bool TryApplyLeafMutation(int parentHandle, string leaf, in A2UiValue value, bool deleteOnNull, out A2UiProtocolError error)
    {
        error = default;
        A2UiValueKind parentKind = _nodes[parentHandle].Kind;
        if (parentKind == A2UiValueKind.Object)
        {
            if (deleteOnNull)
            {
                RemoveObjectProperty(parentHandle, leaf);
                return true;
            }

            return TrySetObjectProperty(parentHandle, leaf, in value, out error);
        }

        if (parentKind == A2UiValueKind.Array)
        {
            if (!A2UiPointer.TryParseArrayIndex(leaf, out int idx, out bool isAppend))
            {
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Invalid array index '{leaf}'.");
                return false;
            }

            ref DataNode arr = ref _nodes[parentHandle];
            if (deleteOnNull)
            {
                if (isAppend || idx < 0 || idx >= arr.ItemCount || arr.Items is null)
                {
                    error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Cannot delete array index '{leaf}': out of bounds.");
                    return false;
                }

                A2UiValue removed = arr.Items[idx];
                if (removed.ContainerHandle >= 0)
                {
                    ReclaimSubtree(removed.ContainerHandle);
                }
                else
                {
                    _liveNodeCount--;
                }

                for (int i = idx; i < arr.ItemCount - 1; i++)
                {
                    arr.Items[i] = arr.Items[i + 1];
                }

                arr.Items[--arr.ItemCount] = default;
                return true;
            }

            if (isAppend || idx == arr.ItemCount)
            {
                return TryAppendArrayItem(parentHandle, in value, out error);
            }

            if (idx < 0 || idx > arr.ItemCount || arr.Items is null)
            {
                error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, $"Array index {idx} out of bounds (length {arr.ItemCount}).");
                return false;
            }

            A2UiValue prev = arr.Items[idx];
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

            arr.Items[idx] = value;
            if (value.ContainerHandle >= 0)
            {
                _nodes[value.ContainerHandle].ParentHandle = parentHandle;
            }

            return true;
        }

        error = new A2UiProtocolError(A2UiErrorCode.SchemaViolation, "Target parent is not an object or array.");
        return false;
    }
}
