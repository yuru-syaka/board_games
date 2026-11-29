using System;

namespace BoardGames.Geister
{
    /// <summary>1 手。IsEscape のとき盤外への脱出を表し、ToX/ToY は From と同じ。</summary>
    public readonly struct GeisterMove : IEquatable<GeisterMove>
    {
        // 動かすおばけの番号、元のマス、先のマス、脱出か
        public readonly int GhostId;
        public readonly int FromX;
        public readonly int FromY;
        public readonly int ToX;
        public readonly int ToY;
        public readonly bool IsEscape;

        GeisterMove(int ghostId, int fromX, int fromY, int toX, int toY, bool isEscape)
        {
            GhostId = ghostId;
            FromX = fromX;
            FromY = fromY;
            ToX = toX;
            ToY = toY;
            IsEscape = isEscape;
        }

        // 1 マス動く手を作る
        public static GeisterMove Step(int ghostId, int fromX, int fromY, int toX, int toY) =>
            new GeisterMove(ghostId, fromX, fromY, toX, toY, false);

        // 脱出する手を作る
        public static GeisterMove Escape(int ghostId, int x, int y) =>
            new GeisterMove(ghostId, x, y, x, y, true);

        // 中身がすべて同じなら同じ手
        public bool Equals(GeisterMove other) =>
            GhostId == other.GhostId && FromX == other.FromX && FromY == other.FromY &&
            ToX == other.ToX && ToY == other.ToY && IsEscape == other.IsEscape;

        // 同じ型で中身が同じなら等しい
        public override bool Equals(object obj) => obj is GeisterMove other && Equals(other);

        // 辞書やセットで使う番号
        public override int GetHashCode() =>
            HashCode.Combine(GhostId, FromX, FromY, ToX, ToY, IsEscape);

        // ログやテストで読みやすい文字にする
        public override string ToString() =>
            IsEscape ? $"#{GhostId} escape from ({FromX},{FromY})" : $"#{GhostId} ({FromX},{FromY})->({ToX},{ToY})";
    }
}
