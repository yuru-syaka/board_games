using System.Collections.Generic;

namespace BoardGames.Core
{
    /// <summary>
    /// 全ゲーム共通のルールインターフェース。状態は不変として扱い、ApplyMove は新しい状態を返す。
    /// </summary>
    public interface IGameRules<TState, TMove>
    {
        // 今の局面で指せる手の一覧
        IReadOnlyList<TMove> GetLegalMoves(TState state);
        // 手を指したあとの新しい局面（元の局面は変えない）
        TState ApplyMove(TState state, TMove move);
        // 勝ち負けがついたか
        GameResult GetResult(TState state);
    }
}
