using Xunit;

namespace Ravia.Controls.Tests;

[Collection("GlobalRegistryAndZeroGc")]
public sealed class M4b2bZeroGcTests
{
    [Fact]
    public void PickerSearchMatcher_LongFilterOver256Bytes_MatchesExactFullQueryWithZeroGc()
    {
        byte[] longFilter = System.Text.Encoding.UTF8.GetBytes(" " + new string('a', 319) + "z ");
        var tooShort = new SelectOption("v1", new string('a', 300), Description: "desc");
        var wrongTail = new SelectOption("v2", new string('a', 319) + "x", Description: "desc");
        var exactMatch = new SelectOption("v3", "prefix-" + new string('A', 319) + "Z-suffix", Description: "desc");
        Span<char> scratch = stackalloc char[PickerSearchMatcher.MaxFilterChars];

        // Warm up JIT.
        ReadOnlySpan<char> warmQuery = PickerSearchMatcher.DecodeFilter(longFilter, scratch, out bool warmTrunc);
        Assert.True(warmTrunc);
        Assert.False(PickerSearchMatcher.MatchesDecoded(in tooShort, warmQuery, longFilter, warmTrunc));
        Assert.False(PickerSearchMatcher.MatchesDecoded(in wrongTail, warmQuery, longFilter, warmTrunc));
        Assert.True(PickerSearchMatcher.MatchesDecoded(in exactMatch, warmQuery, longFilter, warmTrunc));
        Assert.True(PickerSearchMatcher.Matches(in exactMatch, longFilter));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
        {
            ReadOnlySpan<char> query = PickerSearchMatcher.DecodeFilter(longFilter, scratch, out bool truncated);
            Assert.False(PickerSearchMatcher.MatchesDecoded(in tooShort, query, longFilter, truncated));
            Assert.False(PickerSearchMatcher.MatchesDecoded(in wrongTail, query, longFilter, truncated));
            Assert.True(PickerSearchMatcher.MatchesDecoded(in exactMatch, query, longFilter, truncated));
            Assert.False(PickerSearchMatcher.Matches(in tooShort, longFilter));
            Assert.True(PickerSearchMatcher.Matches(in exactMatch, longFilter));
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }
}
