namespace Ravia.Testing;

/// <summary>
/// Test-framework-agnostic assertion failure exception thrown by <c>Ravia.Testing</c> assertions,
/// visual linters, golden diff checks, and zero-GC gates.
/// </summary>
public sealed class RaviaAssertionException : Exception
{
    /// <summary>Creates a <see cref="RaviaAssertionException"/> with a diagnostic <paramref name="message"/>.</summary>
    public RaviaAssertionException(
        string message,
        IReadOnlyList<string>? artifactPaths = null,
        IReadOnlyList<VisualLintViolation>? lintViolations = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ArtifactPaths = artifactPaths ?? Array.Empty<string>();
        LintViolations = lintViolations ?? Array.Empty<VisualLintViolation>();
    }

    /// <summary>Optional failure artifact file paths (e.g., <c>.actual.png</c>, <c>.diff.png</c>, <c>.layout.json</c>).</summary>
    public IReadOnlyList<string> ArtifactPaths { get; }

    /// <summary>Optional visual/layout lint violations associated with this failure.</summary>
    public IReadOnlyList<VisualLintViolation> LintViolations { get; }
}
