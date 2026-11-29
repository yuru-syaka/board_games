using System;

namespace BoardGames.Gobblet
{
    /// <summary>
    /// 1 手。From == FromHand なら手持ちから Size の駒を置く。それ以外は From のマスの一番上の駒(大きさ Size)を To へ動かす。
    /// </summary>
    public readonly struct GobbletMove : IEquatable<GobbletMove>
    {
        // 手持ちから置く手の印
        public const int FromHand = -1;

        // 動かす元のマス（手持ちなら FromHand）、駒の大きさ、置く先のマス
        public readonly int From;
        public readonly PieceSize Size;
        public readonly int To;

        public GobbletMove(int from, PieceSize size, int to)
        {
            From = from;
            Size = size;
            To = to;
        }

        // 置く手・動かす手を作る
        public static GobbletMove Place(PieceSize size, int to) => new GobbletMove(FromHand, size, to);
        public static GobbletMove Move(int from, PieceSize size, int to) => new GobbletMove(from, size, to);

        // 手持ちから置く手か
        public bool IsFromHand => From == FromHand;

        // 元・大きさ・先が同じなら同じ手
        public bool Equals(GobbletMove other) => From == other.From && Size == other.Size && To == other.To;
        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is GobbletMove m && Equals(m);
        // 辞書やセットで使う番号
        public override int GetHashCode() => ((From + 1) * 3 + (int)Size) * 9 + To;
        // ログやテストで読みやすい文字にする
        public override string ToString() => IsFromHand ? $"Place({Size}->{To})" : $"Move({From}:{Size}->{To})";
    }
}
