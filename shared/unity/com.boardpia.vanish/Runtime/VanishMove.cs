using System;

namespace BoardGames.Vanish
{
    /// <summary>1 手 = 空いているマス Cell に自分の駒を置く。</summary>
    public readonly struct VanishMove : IEquatable<VanishMove>
    {
        // 置くマスの番号（0〜8。左上から右へ）
        public readonly int Cell;

        public VanishMove(int cell)
        {
            Cell = cell;
        }

        // マス cell に置く手を作る
        public static VanishMove Place(int cell) => new VanishMove(cell);

        // 同じマスなら同じ手
        public bool Equals(VanishMove other) => Cell == other.Cell;
        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is VanishMove m && Equals(m);
        // 辞書やセットで使う番号
        public override int GetHashCode() => Cell;
        // ログやテストで読みやすい文字にする
        public override string ToString() => $"Place({Cell})";
    }
}
