using System;

namespace ValcoSpreadsheets.Model
{
    /// <summary>A rectangle of cells (1-based, inclusive).</summary>
    public readonly struct CellRect
    {
        public readonly int R1, C1, R2, C2;
        public CellRect(int r1, int c1, int r2, int c2)
        {
            R1 = Math.Min(r1, r2); R2 = Math.Max(r1, r2); C1 = Math.Min(c1, c2); C2 = Math.Max(c1, c2);
        }
        public int Rows => R2 - R1 + 1;
        public int Cols => C2 - C1 + 1;
        public long Count => (long)Rows * Cols;
        public bool Contains(int r, int c) => r >= R1 && r <= R2 && c >= C1 && c <= C2;
        public bool Intersects(CellRect o) => !(o.R2 < R1 || o.R1 > R2 || o.C2 < C1 || o.C1 > C2);
        public bool IsWholeColumns => R1 == 1 && R2 == SheetLimits.Rows;
        public bool IsWholeRows => C1 == 1 && C2 == SheetLimits.Cols;
        public CellRect Union(CellRect o) => new CellRect(Math.Min(R1, o.R1), Math.Min(C1, o.C1), Math.Max(R2, o.R2), Math.Max(C2, o.C2));
        public string Address => R1 == R2 && C1 == C2 ? A1.Cell(R1, C1) : A1.Cell(R1, C1) + ":" + A1.Cell(R2, C2);
        public override string ToString() => Address;
    }

    public static class SheetLimits
    {
        public const int Rows = 1048576;
        public const int Cols = 16384;
    }

    /// <summary>A1-style addresses.</summary>
    public static class A1
    {
        public static string Col(int c)
        {
            var s = "";
            while (c > 0) { int m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; }
            return s;
        }
        public static string Cell(int r, int c) => Col(c) + r;

        public static int ColNumber(string letters)
        {
            int n = 0;
            foreach (var ch in letters.ToUpperInvariant()) { if (ch < 'A' || ch > 'Z') return -1; n = n * 26 + (ch - 'A' + 1); }
            return n;
        }

        /// <summary>Parses A1, $A$1, A1:B5, A:A, 1:3 (no sheet name). Returns false when it isn't an address.</summary>
        public static bool TryParse(string text, out CellRect rect)
        {
            rect = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            text = text.Replace("$", "").Trim().ToUpperInvariant();
            var parts = text.Split(':');
            if (parts.Length > 2) return false;
            if (!TryPart(parts[0], out int r1, out int c1)) return false;
            int r2 = r1, c2 = c1;
            if (parts.Length == 2 && !TryPart(parts[1], out r2, out c2)) return false;
            // whole columns (A:C) or rows (2:4)
            if (r1 == 0 && r2 == 0 && c1 > 0 && c2 > 0) { rect = new CellRect(1, c1, SheetLimits.Rows, c2); return true; }
            if (c1 == 0 && c2 == 0 && r1 > 0 && r2 > 0) { rect = new CellRect(r1, 1, r2, SheetLimits.Cols); return true; }
            if (r1 <= 0 || c1 <= 0 || r2 <= 0 || c2 <= 0) return false;
            if (r1 > SheetLimits.Rows || r2 > SheetLimits.Rows || c1 > SheetLimits.Cols || c2 > SheetLimits.Cols) return false;
            rect = new CellRect(r1, c1, r2, c2);
            return true;
        }

        static bool TryPart(string p, out int row, out int col)
        {
            row = 0; col = 0;
            int i = 0;
            while (i < p.Length && char.IsLetter(p[i])) i++;
            var letters = p.Substring(0, i);
            var digits = p.Substring(i);
            if (letters.Length > 3) return false;
            if (letters.Length > 0) { col = ColNumber(letters); if (col < 1) return false; }
            if (digits.Length > 0) { if (!int.TryParse(digits, out row) || row < 1) return false; }
            return letters.Length > 0 || digits.Length > 0;
        }
    }
}
