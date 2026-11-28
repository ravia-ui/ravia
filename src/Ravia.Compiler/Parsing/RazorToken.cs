using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace Ravia.Compiler.Parsing;

internal readonly struct SourceSpan : IEquatable<SourceSpan>
{
    public readonly int StartOffset;
    public readonly int Length;
    public readonly int Line;   // 1-based
    public readonly int Column; // 1-based

    public SourceSpan(int startOffset, int length, int line, int column)
    {
        StartOffset = startOffset;
        Length = length < 0 ? 0 : length;
        Line = line < 1 ? 1 : line;
        Column = column < 1 ? 1 : column;
    }

    public Location ToLocation(string filePath)
    {
        int zeroLine = Line - 1;
        int zeroCol = Column - 1;
        var textSpan = new TextSpan(StartOffset, Length);
        var lineSpan = new LinePositionSpan(
            new LinePosition(zeroLine, zeroCol),
            new LinePosition(zeroLine, zeroCol + Length));
        return Location.Create(filePath, textSpan, lineSpan);
    }

    public bool Equals(SourceSpan other) =>
        StartOffset == other.StartOffset &&
        Length == other.Length &&
        Line == other.Line &&
        Column == other.Column;

    public override bool Equals(object? obj) => obj is SourceSpan other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StartOffset;
            h = (h * 397) ^ Length;
            h = (h * 397) ^ Line;
            h = (h * 397) ^ Column;
            return h;
        }
    }

    public static bool operator ==(SourceSpan left, SourceSpan right) => left.Equals(right);
    public static bool operator !=(SourceSpan left, SourceSpan right) => !left.Equals(right);
}

internal readonly struct RazorDiagnosticInfo : IEquatable<RazorDiagnosticInfo>
{
    public readonly string Id;
    public readonly SourceSpan Span;
    public readonly string Arg0;
    public readonly string? Arg1;

    public RazorDiagnosticInfo(string id, SourceSpan span, string arg0, string? arg1 = null)
    {
        Id = id;
        Span = span;
        Arg0 = arg0;
        Arg1 = arg1;
    }

    public bool Equals(RazorDiagnosticInfo other) =>
        string.Equals(Id, other.Id, StringComparison.Ordinal) &&
        Span.Equals(other.Span) &&
        string.Equals(Arg0, other.Arg0, StringComparison.Ordinal) &&
        string.Equals(Arg1, other.Arg1, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RazorDiagnosticInfo other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            int h = StringComparer.Ordinal.GetHashCode(Id);
            h = (h * 397) ^ Span.GetHashCode();
            h = (h * 397) ^ StringComparer.Ordinal.GetHashCode(Arg0);
            h = (h * 397) ^ (Arg1 is null ? 0 : StringComparer.Ordinal.GetHashCode(Arg1));
            return h;
        }
    }
}

internal readonly struct EquatableArray<T> : IEquatable<EquatableArray<T>>
    where T : IEquatable<T>
{
    public static readonly EquatableArray<T> Empty = new(ImmutableArray<T>.Empty);

    private readonly ImmutableArray<T> _array;

    public EquatableArray(ImmutableArray<T> array)
    {
        _array = array.IsDefault ? ImmutableArray<T>.Empty : array;
    }

    public int Length => _array.IsDefault ? 0 : _array.Length;

    public bool IsEmpty => Length == 0;

    public T this[int index] => _array[index];

    public ImmutableArray<T> AsImmutableArray() => _array.IsDefault ? ImmutableArray<T>.Empty : _array;

    public ImmutableArray<T>.Enumerator GetEnumerator() => AsImmutableArray().GetEnumerator();

    public static EquatableArray<T> FromList(List<T> items) =>
        items.Count == 0 ? Empty : new EquatableArray<T>(items.ToImmutableArray());

    public bool Equals(EquatableArray<T> other)
    {
        ImmutableArray<T> a = AsImmutableArray();
        ImmutableArray<T> b = other.AsImmutableArray();
        if (a.Length != b.Length)
        {
            return false;
        }

        for (int i = 0; i < a.Length; i++)
        {
            if (!EqualityComparer<T>.Default.Equals(a[i], b[i]))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => obj is EquatableArray<T> other && Equals(other);

    public override int GetHashCode()
    {
        unchecked
        {
            ImmutableArray<T> a = AsImmutableArray();
            int h = 17;
            for (int i = 0; i < a.Length; i++)
            {
                h = (h * 31) + (a[i] is null ? 0 : a[i].GetHashCode());
            }

            return h;
        }
    }

    public static bool operator ==(EquatableArray<T> left, EquatableArray<T> right) => left.Equals(right);
    public static bool operator !=(EquatableArray<T> left, EquatableArray<T> right) => !left.Equals(right);
}
