using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.Geister
{
    // ガイスターと同じジャンルのルール（正体を隠したおばけを動かし、善玉を逃がすか取り合う）
    public sealed class GeisterRules : IGameRules<GeisterState, GeisterMove>
    {
        // 指せる手の一覧（終わっていれば空）
        public IReadOnlyList<GeisterMove> GetLegalMoves(GeisterState state)
        {
            if (state.Result.IsOver) return Array.Empty<GeisterMove>();
            return GeisterBoard.GenerateMoves(state.Ghosts, state.CurrentPlayer);
        }

        // 指せる手の一覧に入っていれば合法
        public bool IsLegal(GeisterState state, GeisterMove move)
        {
            foreach (var m in GetLegalMoves(state))
                if (m.Equals(move)) return true;
            return false;
        }

        public GeisterState ApplyMove(GeisterState state, GeisterMove move)
        {
            if (!IsLegal(state, move)) throw new ArgumentException($"Illegal move: {move}");

            // 手番の人と相手、おばけの写し、動かすおばけ
            int mover = state.CurrentPlayer;
            int opponent = 1 - mover;
            var ghosts = state.CopyGhosts();
            int moverIndex = GeisterBoard.FindById(ghosts, move.GhostId);
            int capturedId = -1;
            GameResult result = GameResult.Ongoing;
            EndReason reason = EndReason.None;

            // 脱出したら、その人の勝ち
            if (move.IsEscape)
            {
                ghosts[moverIndex] = ghosts[moverIndex].WithStatus(GhostStatus.Escaped);
                result = GameResult.WinFor(mover);
                reason = EndReason.Escaped;
            }
            else
            {
                // 動いた先に相手のおばけがいれば取る
                int target = GeisterBoard.FindAt(ghosts, move.ToX, move.ToY);
                if (target >= 0)
                {
                    capturedId = ghosts[target].Id;
                    ghosts[target] = ghosts[target].WithStatus(GhostStatus.Captured);
                }
                ghosts[moverIndex] = ghosts[moverIndex].MovedTo(move.ToX, move.ToY);

                // 相手の善玉を全部取れば勝ち、相手の悪玉を全部取ってしまえば負け
                if (GeisterBoard.Count(ghosts, opponent, GhostType.Good, GhostStatus.Captured) == GeisterBoard.GoodPerPlayer)
                {
                    result = GameResult.WinFor(mover);
                    reason = EndReason.CapturedAllGood;
                }
                else if (GeisterBoard.Count(ghosts, opponent, GhostType.Evil, GhostStatus.Captured) == GeisterBoard.EvilPerPlayer)
                {
                    result = GameResult.WinFor(opponent);
                    reason = EndReason.LostAllEvil;
                }
            }

            int ply = state.Ply + 1;
            // 相手に指せる手がなければ指した側の勝ち、手数の上限なら引き分け
            if (!result.IsOver)
            {
                if (GeisterBoard.GenerateMoves(ghosts, opponent).Count == 0)
                {
                    result = GameResult.WinFor(mover);
                    reason = EndReason.NoMoves;
                }
                else if (ply >= GeisterBoard.MaxPlies)
                {
                    result = GameResult.Draw;
                    reason = EndReason.TurnLimit;
                }
            }

            return new GeisterState(ghosts, opponent, ply, result, reason, move, capturedId);
        }

        // 結果は局面が持っている
        public GameResult GetResult(GeisterState state) => state.Result;
    }
}
