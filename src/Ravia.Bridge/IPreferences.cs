namespace Ravia.Bridge;

/// <summary>
/// Native lightweight key-value application preferences storage (<c>NSUserDefaults</c> on Apple platforms,
/// <c>SharedPreferences</c> on Android). Not intended for secrets — use <see cref="ISecureStore"/> for credentials.
/// </summary>
public interface IPreferences
{
    /// <summary>True when this host backs preferences with persistent OS storage.</summary>
    bool IsSupported { get; }

    /// <summary>Returns <c>true</c> if <paramref name="key"/> exists in the default or named suite.</summary>
    bool ContainsKey(string key, string? sharedName = null);

    /// <summary>Removes <paramref name="key"/> from the default or named suite.</summary>
    void Remove(string key, string? sharedName = null);

    /// <summary>Clears all entries from the default or named preference suite.</summary>
    void Clear(string? sharedName = null);

    /// <summary>Gets a string preference or returns <paramref name="defaultValue"/> when absent.</summary>
    string? GetString(string key, string? defaultValue = null, string? sharedName = null);

    /// <summary>Stores a string preference under <paramref name="key"/>.</summary>
    void SetString(string key, string value, string? sharedName = null);

    /// <summary>Gets a boolean preference or returns <paramref name="defaultValue"/> when absent.</summary>
    bool GetBool(string key, bool defaultValue = false, string? sharedName = null);

    /// <summary>Stores a boolean preference under <paramref name="key"/>.</summary>
    void SetBool(string key, bool value, string? sharedName = null);

    /// <summary>Gets a 32-bit integer preference or returns <paramref name="defaultValue"/> when absent.</summary>
    int GetInt(string key, int defaultValue = 0, string? sharedName = null);

    /// <summary>Stores a 32-bit integer preference under <paramref name="key"/>.</summary>
    void SetInt(string key, int value, string? sharedName = null);

    /// <summary>Gets a 64-bit floating-point preference or returns <paramref name="defaultValue"/> when absent.</summary>
    double GetDouble(string key, double defaultValue = 0.0, string? sharedName = null);

    /// <summary>Stores a 64-bit floating-point preference under <paramref name="key"/>.</summary>
    void SetDouble(string key, double value, string? sharedName = null);
}
