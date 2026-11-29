using System;

namespace BoardGames.Quarto
{
    // 行動の種類（置く・渡す）
    public enum MoveKind
    {
        /// <summary>渡された駒を (X, Y) に置く。</summary>
        Place,
        /// <summary>駒 Piece を相手に渡す。</summary>
        Give,
    }

    /// <summary>1 行動。Place のとき Piece は -1(置く駒は局面の手もちで決まる)、Give のとき X/Y は -1。</summary>
    public readonly struct QuartoMove : IEquatable<QuartoMove>
    {
        // 種類、置くマス (X, Y)、渡す駒
        public readonly MoveKind Kind;
        public readonly int X;
        public readonly int Y;
        public readonly int Piece;

        QuartoMove(MoveKind kind, int x, int y, int piece)
        {
            Kind = kind;
            X = x;
            Y = y;
            Piece = piece;
        }

        // 置く行動・渡す行動を作る
        public static QuartoMove Place(int x, int y) => new QuartoMove(MoveKind.Place, x, y, -1);

        public static QuartoMove Give(int piece) => new QuartoMove(MoveKind.Give, -1, -1, piece);

        // 置くか・渡すか、置くマスの番号
        public bool IsPlace => Kind == MoveKind.Place;
        public bool IsGive => Kind == MoveKind.Give;
        public int Cell => QuartoBoard.Index(X, Y);

        // 中身がすべて同じなら同じ行動
        public bool Equals(QuartoMove other) =>
            Kind == other.Kind && X == other.X && Y == other.Y && Piece == other.Piece;

        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is QuartoMove other && Equals(other);

        // 辞書やセットで使う番号
        public override int GetHashCode() => HashCode.Combine(Kind, X, Y, Piece);

        // ログやテストで読みやすい文字にする
        public override string ToString() => IsPlace ? $"place ({X},{Y})" : $"give #{Piece}";
    }
}
