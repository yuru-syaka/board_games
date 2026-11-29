using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostReversa
{
    /// <summary>
    /// ゴースト・リバーサのルール。仕様は docs/games/ghostreversa.md(Anomie プロジェクト)。
    /// 判定の順: 指した人の同色 3 体表 → 相手の同色 3 体表 → 両者とも置けない → 手数の上限。
    /// </summary>
    public sealed class ReversaRules : IGameRules<ReversaState, ReversaMove>
    {
        // 手番の人の合法手
        public IReadOnlyList<ReversaMove> GetLegalMoves(ReversaState state) => state.GetLegalMoves(state.CurrentPlayer);

        // 合法手の一覧に入っていれば合法
        public bool IsLegal(ReversaState state, ReversaMove move) =>
            state != null && state.GetLegalMoves(state.CurrentPlayer).Contains(move);

        // 結果は局面が持っている
        public GameResult GetResult(ReversaState state) => state.Result;

        public ReversaState ApplyMove(ReversaState state, ReversaMove move)
        {
            if (!IsLegal(state, move)) throw new ArgumentException($"Illegal move {move}", nameof(move));

            // 手番の人と相手、盤と手駒の写し
            int p = state.CurrentPlayer;
            int opp = 1 - p;
            var cells = state.CopyCells();
            var blue = state.CopyBlue();
            var red = state.CopyRed();
            var discards = state.CopyDiscards();
            int ply = state.Ply + 1;

            switch (move.Kind)
            {
                // 捨てる: 両者が捨て終えたら対局を始める（先手から）
                case MoveKind.Discard:
                {
                    Take(blue, red, p, move.Piece);
                    discards[p] = move.Piece;
                    bool bothDone = discards[opp] != TileKind.Unknown;
                    return new ReversaState(cells, blue, red, discards, state.FirstPlayer,
                        bothDone ? state.FirstPlayer : opp, ply, bothDone ? GamePhase.Play : GamePhase.Discard,
                        GameResult.Ongoing, EndReason.None, move);
                }

                // パス: 手番を相手に渡すだけ
                case MoveKind.Pass:
                    return Finish(cells, blue, red, discards, state.FirstPlayer, opp, ply, GameResult.Ongoing, EndReason.None, move);

                default:
                {
                    // 置く: 上書きした相手の駒を手駒に戻し、使った手駒を減らす
                    ReversaBoard.ApplyPlacement(cells, p, move, out var returned);
                    if (returned.HasValue) Give(blue, red, returned.Value.Owner, returned.Value.Kind);
                    if (move.Piece != TileKind.Poltergeist) Take(blue, red, p, move.Piece);

                    // 自分の同色 3 体なら勝ち、相手の同色 3 体なら負け
                    if (ReversaBoard.HasWinningSet(cells, p))
                        return Finish(cells, blue, red, discards, state.FirstPlayer, opp, ply, GameResult.WinFor(p), EndReason.Completed, move);
                    if (ReversaBoard.HasWinningSet(cells, opp))
                        return Finish(cells, blue, red, discards, state.FirstPlayer, opp, ply, GameResult.WinFor(opp), EndReason.Gifted, move);

                    // 両者とも置けなければ引き分け
                    bool oppCan = ReversaBoard.HasPlacement(cells, opp, blue[opp], red[opp]);
                    bool selfCan = ReversaBoard.HasPlacement(cells, p, blue[p], red[p]);
                    if (!oppCan && !selfCan)
                        return Finish(cells, blue, red, discards, state.FirstPlayer, opp, ply, GameResult.Draw, EndReason.NoMoves, move);

                    // 相手が置けないときは、相手の合法手がパスだけになる(置けるのは自分なので、パスが続くことはない)
                    return Finish(cells, blue, red, discards, state.FirstPlayer, opp, ply, GameResult.Ongoing, EndReason.None, move);
                }
            }
        }

        // 手数の上限なら引き分けにして、新しい局面を作る
        static ReversaState Finish(Tile?[] cells, int[] blue, int[] red, TileKind[] discards, int first, int next, int ply,
            GameResult result, EndReason reason, ReversaMove move)
        {
            if (!result.IsOver && ply >= ReversaBoard.MaxPlies)
            {
                result = GameResult.Draw;
                reason = EndReason.TurnLimit;
            }
            return new ReversaState(cells, blue, red, discards, first, next, ply, GamePhase.Play, result, reason, move);
        }

        // 手駒を 1 つ減らす
        static void Take(int[] blue, int[] red, int player, TileKind kind)
        {
            if (kind == TileKind.Blue) blue[player]--;
            else if (kind == TileKind.Red) red[player]--;
        }

        // 手駒を 1 つ増やす（盤から戻ってきた）
        static void Give(int[] blue, int[] red, int player, TileKind kind)
        {
            if (kind == TileKind.Blue) blue[player]++;
            else if (kind == TileKind.Red) red[player]++;
        }
    }
}
