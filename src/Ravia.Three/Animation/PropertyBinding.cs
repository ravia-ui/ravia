// Ported from three.js r186 (src/animation/PropertyBinding.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape: a fixed table of properties instead of JavaScript's lookup by name, so nothing uses reflection.

namespace Ravia.Three;

/// <summary>Helpers for the paths of keyframe tracks, such as <c>"Arm.quaternion"</c> or <c>"Lamp.material.color"</c>.</summary>
public static class PropertyBinding
{
    private const string Reserved = "[].:/";

    /// <summary>A name that can be used in a path: white space becomes <c>_</c>, the characters <c>[ ] . : /</c> go away.</summary>
    public static string SanitizeNodeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return string.Concat(name.Where(static c => !Reserved.Contains(c)).Select(static c => char.IsWhiteSpace(c) ? '_' : c));
    }

    /// <summary>The object a path means: the root itself, or its first descendant with this name or UUID.</summary>
    public static Object3D? FindNode(Object3D root, string? nodeName)
    {
        ArgumentNullException.ThrowIfNull(root);
        return nodeName is null or "" or "." || root.Matches(nodeName) ? root : Below(root, nodeName);

        static Object3D? Below(Object3D parent, string name)
        {
            foreach (Object3D child in parent.Children)
                if ((child.Matches(name) ? child : Below(child, name)) is { } found) return found;
            return null;
        }
    }

    /// <summary>Whether <see cref="SanitizeNodeName"/> makes <paramref name="path"/> of a name. Allocates nothing.</summary>
    internal static bool IsSanitized(string name, string path)
    {
        int at = 0;
        foreach (char c in name)
        {
            if (Reserved.Contains(c)) continue;
            if (at == path.Length || path[at++] != (char.IsWhiteSpace(c) ? '_' : c)) return false;
        }

        return at == path.Length && at > 0;
    }

    /// <summary>
    /// Splits <c>directory/node.object[index].property[index]</c>. A dot may be part of a node's name; only <c>material</c>,
    /// <c>materials</c>, <c>bones</c> and <c>map</c> after it mean an object.
    /// </summary>
    internal static bool TryParse(string path, out TrackPath result)
    {
        result = default;
        ReadOnlySpan<char> rest = path;
        string? propertyIndex = TakeIndex(ref rest), objectIndex = null, target = null;
        int dot = rest.LastIndexOf('.');
        if (dot < 0 || !IsName(rest[(dot + 1)..])) return false;
        string property = rest[(dot + 1)..].ToString();
        rest = rest[..dot];
        if (rest is [.., ']'])
        {
            objectIndex = TakeIndex(ref rest);
            dot = rest.LastIndexOf('.');
            if (objectIndex == null || dot < 0 || !IsName(rest[(dot + 1)..])) return false;
            target = rest[(dot + 1)..].ToString();
            rest = rest[..dot];
        }
        else if ((dot = rest.LastIndexOf('.')) >= 0 && rest[(dot + 1)..] is "material" or "materials" or "bones" or "map")
        {
            target = rest[(dot + 1)..].ToString();
            rest = rest[..dot];
        }

        rest = rest[(rest.LastIndexOfAny('/', ':') + 1)..];
        if (rest.ContainsAny('[', ']')) return false;
        result = new TrackPath(rest.ToString(), target, objectIndex, property, propertyIndex);
        return true;

        static bool IsName(ReadOnlySpan<char> text) => !text.IsEmpty && !text.ContainsAny(Reserved);

        static string? TakeIndex(ref ReadOnlySpan<char> text)
        {
            if (text is not [.., ']']) return null;
            int open = text.LastIndexOf('[');
            if (open < 0 || open == text.Length - 2) return null;
            string index = text[(open + 1)..^1].ToString();
            text = text[..open];
            return index;
        }
    }
}

/// <summary>A path in its parts.</summary>
internal readonly record struct TrackPath(string Node, string? Object, string? ObjectIndex, string Property, string? Index);
