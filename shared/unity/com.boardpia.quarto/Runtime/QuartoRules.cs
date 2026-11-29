using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.Quarto
{
    // クアルトのルール（相手が選んだ駒を置き、共通の特徴で 4 つ並べたら勝ち）
    public sealed class QuartoRules : IGameRules<QuartoState, QuartoMove>
    {
        // 置く番なら空きマスすべて、渡す番なら渡せる駒すべて
        public IReadOnlyList<QuartoMove> GetLegalMoves(QuartoState state)
        {
            if (state.Result.IsOver) return Array.Empty<QuartoMove>();
            var moves = new List<QuartoMove>(QuartoBoard.CellCount);
            if (state.Phase == TurnPhase.Place)
            {
                for (int c = 0; c < QuartoBoard.CellCount; c++)
                    if (state.Cells[c] == QuartoBoard.Empty) moves.Add(QuartoMove.Place(QuartoBoard.X(c), QuartoBoard.Y(c)));
            }
            else
            {
                foreach (int p in state.AvailablePieces()) moves.Add(QuartoMove.Give(p));
            }
            return moves;
        }

        // 置く番の「置く」と、渡す番の「渡す」だけを受け付ける
        public bool IsLegal(QuartoState state, QuartoMove move)
        {
            if (state.Result.IsOver) return false;
            if (move.IsPlace)
            {
                return state.Phase == TurnPhase.Place && move.Piece == -1 && QuartoBoard.InBounds(move.X, move.Y) &&
                       state.Cells[move.Cell] == QuartoBoard.Empty;
            }
            return state.Phase == TurnPhase.Give && move.X == -1 && move.Y == -1 && state.IsAvailable(move.Piece);
        }

        // 確かめてから指す
        public QuartoState ApplyMove(QuartoState state, QuartoMove move)
        {
            if (!IsLegal(state, move)) throw new ArgumentException($"Illegal move: {move}");

            int mover = state.CurrentPlayer;
            int ply = state.Ply + 1;

            // 渡す: 相手の「置く」番になる
            if (move.IsGive)
            {
                return new QuartoState(state.CopyCells(), 1 - mover, TurnPhase.Place, move.Piece, ply, GameResult.Ongoing,
                    EndReason.None, move, null);
            }

            // 置く: 渡された駒を盤に置く
            var cells = state.CopyCells();
            cells[move.Cell] = state.PieceInHand;

            // 置く前はどのラインもそろっていないので、そろったラインは全て今置いた駒によるもの
            var lines = QuartoBoard.FindWinningLines(cells);
            if (lines.Count > 0)
            {
                return new QuartoState(cells, mover, TurnPhase.Place, -1, ply, GameResult.WinFor(mover), EndReason.Quarto, move,
                    lines.ToArray());
            }

            // 盤が埋まってもそろわなければ引き分け
            bool full = Array.IndexOf(cells, QuartoBoard.Empty) < 0;
            if (full)
                return new QuartoState(cells, mover, TurnPhase.Place, -1, ply, GameResult.Draw, EndReason.BoardFull, move, null);

            // そろわなければ、同じ人が次に渡す駒を選ぶ
            return new QuartoState(cells, mover, TurnPhase.Give, -1, ply, GameResult.Ongoing, EndReason.None, move, null);
        }

        // 結果は局面が持っている
        public GameResult GetResult(QuartoState state) => state.Result;
    }
}
