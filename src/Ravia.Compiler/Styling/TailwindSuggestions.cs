using System;

namespace Ravia.Compiler.Styling;

internal static class TailwindSuggestions
{
    public static string FormatDidYouMean(string unknownToken)
    {
        string? best = null;
        int bestDist = 3; // Suggest only when Levenshtein distance <= 2.

        string[] vocab = TailwindTokenTables.KnownSuggestionVocabulary;
        for (int i = 0; i < vocab.Length; i++)
        {
            string candidate = vocab[i];
            if (Math.Abs(candidate.Length - unknownToken.Length) >= bestDist)
            {
                continue;
            }

            int dist = ComputeDistance(unknownToken, candidate);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
                if (dist == 1)
                {
                    break;
                }
            }
        }

        return best is null ? string.Empty : $" (did you mean '{best}'?)";
    }

    public static string FormatDidYouMeanFromList(string unknown, string[] candidates, int maxDistance = 3)
    {
        string? best = null;
        int bestDist = maxDistance + 1;

        for (int i = 0; i < candidates.Length; i++)
        {
            string candidate = candidates[i];
            if (Math.Abs(candidate.Length - unknown.Length) >= bestDist)
            {
                continue;
            }

            int dist = ComputeDistance(unknown, candidate);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = candidate;
                if (dist == 1)
                {
                    break;
                }
            }
        }

        return best is null ? string.Empty : $" (did you mean '{best}'?)";
    }

    internal static int ComputeDistance(string a, string b)
    {
        int m = a.Length;
        int n = b.Length;
        int[] prev = new int[n + 1];
        int[] curr = new int[n + 1];

        for (int j = 0; j <= n; j++)
        {
            prev[j] = j;
        }

        for (int i = 1; i <= m; i++)
        {
            curr[0] = i;
            for (int j = 1; j <= n; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int del = prev[j] + 1;
                int ins = curr[j - 1] + 1;
                int sub = prev[j - 1] + cost;
                curr[j] = Math.Min(Math.Min(del, ins), sub);
            }

            int[] tmp = prev;
            prev = curr;
            curr = tmp;
        }

        return prev[n];
    }
}
