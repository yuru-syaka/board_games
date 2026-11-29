using System;

namespace BoardGames.GhostGold
{
    /// <summary>「進む」か「帰る」か。</summary>
    public enum Choice
    {
        /// <summary>まだ決めていない(または、ほかの人からは見えない)。</summary>
        None = -1,
        Go = 0,
        Return = 1,
    }

    /// <summary>手。探検中の人が「進む」か「帰る」かを決める、の 1 種類だけ。</summary>
    public readonly struct GoldMove : IEquatable<GoldMove>
    {
        // 決定
        public readonly Choice Choice;

        // 外からは下の Go・Return・Create で作る
        GoldMove(Choice choice)
        {
            Choice = choice;
        }

        // 進む手・帰る手
        public static GoldMove Go => new GoldMove(Choice.Go);
        public static GoldMove Return => new GoldMove(Choice.Return);

        /// <summary>通信などから作る。Go・Return 以外は不正な手(合法手にはならない)。</summary>
        public static GoldMove Create(Choice choice) => new GoldMove(choice);

        // 進むか帰るかのどちらかなら正しい手
        public bool IsValid => Choice == Choice.Go || Choice == Choice.Return;

        // 決定が同じなら同じ手
        public bool Equals(GoldMove other) => Choice == other.Choice;
        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is GoldMove m && Equals(m);
        // 辞書やセットで使う番号
        public override int GetHashCode() => (int)Choice;
        // ログやテストで読みやすい文字にする
        public override string ToString() => Choice.ToString();
    }
}
