using System;

namespace BoardGames.GhostDerby
{
    // 手の種類
    public enum MoveKind
    {
        /// <summary>先賭け(A = おばけ、B = コイン)。</summary>
        Bet,
        /// <summary>いたずら札を山札へ(A = カード、B = 相手のおばけ。追い風は -1)。</summary>
        Trick,
        /// <summary>追い賭け(A = おばけ、B = コイン)。</summary>
        Chase,
        /// <summary>追い賭けをしない。</summary>
        Pass,
    }

    // 手（種類と 2 つの値）
    public readonly struct DerbyMove : IEquatable<DerbyMove>
    {
        // 種類と値
        public readonly MoveKind Kind;
        public readonly int A;
        public readonly int B;

        DerbyMove(MoveKind kind, int a, int b)
        {
            Kind = kind;
            A = a;
            B = b;
        }

        // 手を作る近道
        public static DerbyMove Bet(int runner, int amount) => new DerbyMove(MoveKind.Bet, runner, amount);
        public static DerbyMove Trick(int card, int target) => new DerbyMove(MoveKind.Trick, card, target);
        public static DerbyMove Chase(int runner, int amount) => new DerbyMove(MoveKind.Chase, runner, amount);
        public static DerbyMove Pass => new DerbyMove(MoveKind.Pass, -1, 0);

        /// <summary>通信から作る(合法かどうかはルールが判断する)。</summary>
        public static DerbyMove Create(MoveKind kind, int a, int b) => new DerbyMove(kind, a, b);

        // 中身がすべて同じなら同じ手
        public bool Equals(DerbyMove o) => Kind == o.Kind && A == o.A && B == o.B;
        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is DerbyMove m && Equals(m);
        // 辞書やセットで使う番号
        public override int GetHashCode() => ((int)Kind * 397 ^ A) * 397 ^ B;
        // ログやテストで読みやすい文字にする
        public override string ToString() => $"{Kind}({A},{B})";
    }
}
