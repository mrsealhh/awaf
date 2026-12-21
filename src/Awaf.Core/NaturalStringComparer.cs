namespace Awaf.Core;

/// <summary>Case-insensitive natural ordering ("file2" before "file10") used for names.</summary>
public sealed class NaturalStringComparer : IComparer<string>
{
    public static readonly NaturalStringComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            char a = x[i], b = y[j];
            if (char.IsAsciiDigit(a) && char.IsAsciiDigit(b))
            {
                int ai = i, bj = j;
                while (ai < x.Length && x[ai] == '0') ai++;
                while (bj < y.Length && y[bj] == '0') bj++;
                int ae = ai;
                while (ae < x.Length && char.IsAsciiDigit(x[ae])) ae++;
                int be = bj;
                while (be < y.Length && char.IsAsciiDigit(y[be])) be++;
                int alen = ae - ai, blen = be - bj;
                if (alen != blen) return alen.CompareTo(blen);
                for (int k = 0; k < alen; k++)
                {
                    if (x[ai + k] != y[bj + k]) return x[ai + k].CompareTo(y[bj + k]);
                }
                int zeroA = ai - i, zeroB = bj - j;
                if (zeroA != zeroB) return zeroA.CompareTo(zeroB);
                i = ae;
                j = be;
                continue;
            }
            char ua = char.ToUpperInvariant(a), ub = char.ToUpperInvariant(b);
            if (ua != ub) return ua.CompareTo(ub);
            i++;
            j++;
        }
        return (x.Length - i).CompareTo(y.Length - j);
    }
}
