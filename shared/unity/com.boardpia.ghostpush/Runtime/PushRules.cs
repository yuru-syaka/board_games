using System;
using System.Collections.Generic;
using BoardGames.Core;

namespace BoardGames.GhostPush
{
    /// <summary>
    /// ゴースト・プッシュのルール。仕様は docs/games/ghostpush.md(GhostPush プロジェクト)。
    /// 判定の順: 落ちたのが親分 → 落ちた人のおばけが LossLimit 体 → 次の人に手がない → 手数の上限。
    /// 1 手で落ちるのは多くても 1 体なので、両者が同時に負けることはない。
    /// </summary>
    public sealed class PushRules : IGameRules<PushState, PushMove>
    {
        public IReadOnlyList<PushMove> GetLegalMoves(PushState state) => state.GetLegalMoves(state.CurrentPlayer);

        public bool IsLegal(PushState state, PushMove move) => state != null && state.IsLegal(move);

        public GameResult GetResult(PushState state) => state.Result;

        public PushState ApplyMove(PushState state, PushMove move)
        {
            if (!IsLegal(state, move)) throw new ArgumentException($"Illegal move {move}", nameof(move));
            PushBoard.TrySimulate(state.Cells, state.Hole, move, out var o);

            int p = state.CurrentPlayer;
            int next = 1 - p;
            int ply = state.Ply + 1;
            var lost = state.CopyLost();
            var result = GameResult.Ongoing;
            var reason = EndReason.None;

            if (o.Fallen != Cell.Empty)
            {
                int owner = PushBoard.OwnerOf(o.Fallen);
                lost[owner]++;
                if (PushBoard.IsBoss(o.Fallen))
                {
                    result = GameResult.WinFor(1 - owner);
                    reason = EndReason.BossFell;
                }
                else if (lost[owner] >= PushBoard.LossLimit)
                {
                    result = GameResult.WinFor(1 - owner);
                    reason = EndReason.TwoFell;
                }
            }

            var after = new PushState(o.Cells, o.Hole, lost, state.FirstPlayer, next, ply, result, reason, move, o.Fallen, state.Key);
            if (result.IsOver) return after;

            if (after.GetLegalMoves(next).Count == 0)
                return With(after, GameResult.WinFor(p), EndReason.NoMoves);

            if (ply >= PushBoard.MaxPlies)
            {
                var limit = lost[0] == lost[1] ? GameResult.Draw : GameResult.WinFor(lost[0] < lost[1] ? 0 : 1);
                return With(after, limit, EndReason.TurnLimit);
            }
            return after;
        }

        static PushState With(PushState s, GameResult result, EndReason reason) =>
            new PushState(s.Cells, s.Hole, s.CopyLost(), s.FirstPlayer, s.CurrentPlayer, s.Ply, result, reason, s.LastMove,
                s.LastFallen, s.BackKey);
    }

    /// <summary>最初の局面。P0 は下の列(y=4)、P1 は上の列(y=0)。親分は列の真ん中。墓穴は盤の真ん中。</summary>
    public static class PushSetup
    {
        public static PushState Create(int firstPlayer)
        {
            if (firstPlayer != 0 && firstPlayer != 1) throw new ArgumentOutOfRangeException(nameof(firstPlayer));
            var cells = new Cell[PushBoard.CellCount];
            for (int x = 0; x < PushBoard.Size; x++)
            {
                cells[PushBoard.Index(x, 4)] = x == 2 ? Cell.Boss0 : Cell.Ghost0;
                cells[PushBoard.Index(x, 0)] = x == 2 ? Cell.Boss1 : Cell.Ghost1;
            }
            return new PushState(cells, PushBoard.Index(2, 2), new int[2], firstPlayer, firstPlayer, 0, GameResult.Ongoing,
                EndReason.None, null, Cell.Empty, "");
        }

        public static PushState CreateRandom(Random rng) => Create((rng ?? new Random()).Next(2));
    }
}
