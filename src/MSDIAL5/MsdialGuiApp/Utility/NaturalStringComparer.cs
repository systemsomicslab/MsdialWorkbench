using System;
using System.Collections.Generic;

namespace CompMs.App.Msdial.Utility
{
    /// <summary>
    /// Orders strings the way Windows Explorer orders file names: runs of digits compare as numbers,
    /// so "s2" comes before "s10". Text between the numbers compares with the current culture, ignoring case.
    /// Strings that differ only in leading zeros or case still get a fixed order.
    /// </summary>
    public sealed class NaturalStringComparer : IComparer<string>
    {
        public static NaturalStringComparer Instance { get; } = new NaturalStringComparer();

        private NaturalStringComparer() { }

        public int Compare(string x, string y) {
            if (ReferenceEquals(x, y)) return 0;
            if (x is null) return -1;
            if (y is null) return 1;

            int i = 0, j = 0;
            while (i < x.Length && j < y.Length) {
                var xDigit = char.IsDigit(x[i]);
                var yDigit = char.IsDigit(y[j]);
                int iEnd = RunEnd(x, i, xDigit), jEnd = RunEnd(y, j, yDigit);
                int result;
                if (xDigit && yDigit) {
                    result = CompareNumbers(x, i, iEnd, y, j, jEnd);
                }
                else if (xDigit != yDigit) {
                    // A number sorts before text at the same position, as in Explorer.
                    return xDigit ? -1 : 1;
                }
                else {
                    result = string.Compare(x.Substring(i, iEnd - i), y.Substring(j, jEnd - j), StringComparison.CurrentCultureIgnoreCase);
                }
                if (result != 0) return result;
                i = iEnd;
                j = jEnd;
            }
            if (i < x.Length) return 1;
            if (j < y.Length) return -1;
            return string.CompareOrdinal(x, y);
        }

        private static int RunEnd(string s, int start, bool digit) {
            var end = start;
            while (end < s.Length && char.IsDigit(s[end]) == digit) end++;
            return end;
        }

        private static int CompareNumbers(string x, int i, int iEnd, string y, int j, int jEnd) {
            while (i < iEnd - 1 && x[i] == '0') i++;
            while (j < jEnd - 1 && y[j] == '0') j++;
            var lengthResult = (iEnd - i).CompareTo(jEnd - j);
            if (lengthResult != 0) return lengthResult;
            for (; i < iEnd; i++, j++) {
                if (x[i] != y[j]) return x[i].CompareTo(y[j]);
            }
            return 0;
        }
    }

    /// <summary>
    /// A string that sorts with <see cref="NaturalStringComparer"/>, for DataGrid columns sorted through SortMemberPath.
    /// </summary>
    public sealed class NaturalSortKey : IComparable, IComparable<NaturalSortKey>
    {
        public NaturalSortKey(string value) {
            Value = value;
        }

        public string Value { get; }

        public int CompareTo(NaturalSortKey other) => NaturalStringComparer.Instance.Compare(Value, other?.Value);

        public int CompareTo(object obj) => CompareTo(obj as NaturalSortKey);

        public override string ToString() => Value;
    }
}
