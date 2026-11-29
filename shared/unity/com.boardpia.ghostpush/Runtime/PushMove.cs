using System;

namespace BoardGames.GhostPush
{
    // 手の種類（おばけを動かす・墓穴を動かす）
    public enum MoveKind
    {
        /// <summary>自分のおばけを 1 マス動かす(前にいるおばけは押す)。</summary>
        Ghost = 0,
        /// <summary>墓穴を空いたマスへ 1 マス動かす。</summary>
        Hole = 1,
    }

    /// <summary>1 手。From はおばけ(または墓穴)のいるマス、Dir は動かす向き。</summary>
    public readonly struct PushMove : IEquatable<PushMove>
    {
        // 種類、元のマス、向き
        public readonly MoveKind Kind;
        public readonly int From;
        public readonly Dir Dir;

        public PushMove(MoveKind kind, int from, Dir dir)
        {
            Kind = kind;
            From = from;
            Dir = dir;
        }

        // おばけの手・墓穴の手を作る
        public static PushMove Ghost(int from, Dir dir) => new PushMove(MoveKind.Ghost, from, dir);
        public static PushMove Hole(int from, Dir dir) => new PushMove(MoveKind.Hole, from, dir);

        // 中身がすべて同じなら同じ手
        public bool Equals(PushMove other) => Kind == other.Kind && From == other.From && Dir == other.Dir;
        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is PushMove m && Equals(m);
        // 辞書やセットで使う番号
        public override int GetHashCode() => ((int)Kind * 64 + From) * 4 + (int)Dir;
        // == と != でも比べられるようにする
        public static bool operator ==(PushMove a, PushMove b) => a.Equals(b);
        public static bool operator !=(PushMove a, PushMove b) => !a.Equals(b);

        // ログやテストで読みやすい文字にする
        public override string ToString() =>
            $"{Kind}({PushBoard.X(From)},{PushBoard.Y(From)})->{Dir}";
    }
}
